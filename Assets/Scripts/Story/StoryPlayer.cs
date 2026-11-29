using System;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.Video;

/// <summary>
/// Pemutar visual novel (overlay layar penuh, dibangun lewat kode).
///  - Teks muncul huruf per huruf; klik / Spasi / Enter = lanjut (atau langsung tampilkan teks penuh)
///  - CG per baris (atau warna latar placeholder), efek getar untuk ledakan, fade masuk/keluar
///  - Game di-pause selama cerita (Time.timeScale = 0), dikembalikan setelah selesai
/// Pemakaian: StoryPlayer.Play(dialogue, () => { ...lanjut gameplay... });
/// </summary>
public class StoryPlayer : MonoBehaviour
{
    public static bool IsPlaying { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticsOnPlay()
    {
        IsPlaying = false;
    }

    private const float CharsPerSecond = 45f;
    private const float FadeDuration = 0.35f;
    private const float EyeOpenDuration = 2.6f;
    private const float SceneFadeDuration = 0.7f;
    private static readonly Vector2 ArrowRest = new Vector2(-56f, 40f);

    private DialogueData dialogue;
    private Action onFinished;
    private float previousTimeScale;

    private CanvasGroup group;
    private RectTransform shakeRoot;
    private Image background;
    private Image cg;
    private RawImage video;
    private VideoPlayer videoPlayer;
    private RenderTexture videoTexture;
    private AspectRatioFitter videoFit;
    private string currentVideo;
    private string loadedVideo;
    private bool videoReady;
    private Image blurGhost;
    private Image lidTop;
    private Image lidBottom;
    private Image sceneFade;
    private float eyeTimer = EyeOpenDuration;
    private float sceneFadeTimer = SceneFadeDuration;
    private float shakeDuration = 0.45f;
    private float shakeStrength = 18f;
    private Sprite shownCg;
    private string shownVideo;
    private GameObject nameTag;
    private TextMeshProUGUI nameText;
    private TextMeshProUGUI bodyText;
    private RectTransform continueArrow;
    private Image plainBar;
    private Image taduhBar;

    // Kotak dialog dari artist: 980x235 px, diperbesar supaya pas layar 1920x1080
    private const float BarScale = 1.33f;
    private static readonly Vector2 BarPixels = new Vector2(980f, 235f);
    // Posisi kotak di dalam gambar "Taduh Dialogue Bar" (1167x506) & posisi teks
    private static readonly Vector2 TaduhBarOffset = new Vector2(187f, 135f);

    private int lineIndex = -1;
    private float typed;
    private int totalChars;
    private float shakeTimer;
    private float fade;
    private bool closing;

    public static void Play(DialogueData data, Action finished)
    {
        if (data == null || data.lines == null || data.lines.Length == 0)
        {
            finished?.Invoke();
            return;
        }

        UIKit.EnsureEventSystem();
        GameObject go = new GameObject("Story Player");
        StoryPlayer player = go.AddComponent<StoryPlayer>();
        player.dialogue = data;
        player.onFinished = finished;
        player.Build();
        player.Begin();
    }

    private void Begin()
    {
        IsPlaying = true;
        previousTimeScale = Time.timeScale;
        Time.timeScale = 0f;
        fade = 0f;
        AudioManager.StoryStarted();
        ShowLine(0);
    }

    // ------------------------------------------------------------------
    // UI
    // ------------------------------------------------------------------

    private void Build()
    {
        Canvas canvas = UIKit.CreateCanvas("Story Canvas", 100);
        canvas.transform.SetParent(transform, false);
        RectTransform root = (RectTransform)canvas.transform;
        group = canvas.gameObject.AddComponent<CanvasGroup>();

        shakeRoot = UIKit.Stretch(UIKit.Rect("Shake Root", root));

        background = UIKit.Panel("Background", shakeRoot, Color.black);
        UIKit.Stretch(background.rectTransform, -40f); // sedikit lebih besar supaya tepi tidak terlihat saat bergetar

        cg = UIKit.Panel("CG", shakeRoot, Color.white, false);
        UIKit.Stretch(cg.rectTransform);
        cg.preserveAspect = true;

        // Video latar (mis. hutan pulih di Ending), di atas CG; tampil setelah siap diputar
        GameObject videoGo = new GameObject("Video", typeof(RectTransform), typeof(RawImage));
        videoGo.transform.SetParent(shakeRoot, false);
        video = videoGo.GetComponent<RawImage>();
        video.raycastTarget = false;
        video.enabled = false;
        UIKit.Stretch(video.rectTransform);
        videoFit = videoGo.AddComponent<AspectRatioFitter>();
        videoFit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        videoFit.aspectRatio = 16f / 9f;

        // Efek buka mata: bayangan CG yang bergeser (pandangan kabur/berbayang) + kelopak hitam atas & bawah
        blurGhost = UIKit.Panel("Blur Ghost", shakeRoot, Color.white, false);
        UIKit.Stretch(blurGhost.rectTransform);
        blurGhost.preserveAspect = true;
        blurGhost.enabled = false;
        lidTop = Lid("Eyelid Top", 1f);
        lidBottom = Lid("Eyelid Bottom", 0f);

        // Transisi antar adegan: layar hitam memudar
        sceneFade = UIKit.Panel("Scene Fade", shakeRoot, Color.black, false);
        UIKit.Stretch(sceneFade.rectTransform, -40f);
        sceneFade.enabled = false;

        // Area klik seluruh layar untuk lanjut
        Button advance = background.gameObject.AddComponent<Button>();
        advance.transition = Selectable.Transition.None;
        advance.onClick.AddListener(Advance);

        // Kotak dialog (art: kotak gelap transparan; khusus Taduh ada potret & namanya)
        UISkin skin = UISkin.Current;
        Vector2 barSize = BarPixels * BarScale;
        RectTransform box = UIKit.Rect("Dialogue Box", shakeRoot);
        UIKit.Place(box, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 60f), barSize);

        // Lapisan gelap di belakang kotak dialog (art-nya cukup transparan) supaya teks mudah dibaca
        Image shade = UIKit.Panel("Shade", box, new Color(0f, 0f, 0f, 0.4f), false);
        UIKit.Stretch(shade.rectTransform);

        plainBar = UIKit.Panel("Bar", box, new Color(0f, 0f, 0f, 0.5f), false);
        if (skin != null && skin.storyDialogueBar != null) { plainBar.sprite = skin.storyDialogueBar; plainBar.color = Color.white; }
        UIKit.Stretch(plainBar.rectTransform);

        if (skin != null && skin.storyTaduhBar != null)
        {
            taduhBar = UIKit.ArtImage("Taduh Bar", box, skin.storyTaduhBar, BarScale);
            RectTransform t = taduhBar.rectTransform;
            t.anchorMin = t.anchorMax = new Vector2(0f, 1f);
            t.pivot = new Vector2(0f, 1f);
            t.anchoredPosition = new Vector2(-TaduhBarOffset.x, TaduhBarOffset.y) * BarScale;
        }

        // Nama pembicara selain Taduh (nama Taduh sudah ada di gambarnya)
        Image tag = UIKit.Panel("Name Tag", box, new Color(0f, 0f, 0f, 0f), false);
        UIKit.Place(tag.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(60f, -22f), new Vector2(500f, 56f));
        nameTag = tag.gameObject;
        nameText = UIKit.ArtLabel("Name", tag.transform, "", 44f, TextAlignmentOptions.Left);
        UIKit.Stretch(nameText.rectTransform);

        bodyText = UIKit.Label("Text", box, "", 30f, TextAlignmentOptions.TopLeft, UIKit.TextColor);
        bodyText.textWrappingMode = TextWrappingModes.Normal;

        // Segitiga "lanjut" (Next button dari artist, diputar menghadap bawah), memantul saat teks selesai
        Sprite arrowSprite = skin != null ? skin.nextNormal : null;
        if (arrowSprite != null)
        {
            Image arrow = UIKit.ArtImage("Continue", box, arrowSprite, 0.8f);
            continueArrow = arrow.rectTransform;
            continueArrow.localRotation = Quaternion.Euler(0f, 0f, -90f);
        }
        else
        {
            TextMeshProUGUI hint = UIKit.Label("Continue", box, "▼", 30f, TextAlignmentOptions.Center, UIKit.TextColor);
            continueArrow = hint.rectTransform;
            continueArrow.sizeDelta = new Vector2(40f, 40f);
        }
        continueArrow.anchorMin = continueArrow.anchorMax = new Vector2(1f, 0f);
        continueArrow.pivot = new Vector2(0.5f, 0.5f);
        continueArrow.anchoredPosition = ArrowRest;

    }

    private Image Lid(string name, float edge)
    {
        Image lid = UIKit.Panel(name, shakeRoot, Color.black, false);
        RectTransform t = lid.rectTransform;
        t.anchorMin = new Vector2(0f, edge);
        t.anchorMax = new Vector2(1f, edge);
        t.pivot = new Vector2(0.5f, edge);
        t.offsetMin = new Vector2(-40f, t.offsetMin.y);
        t.offsetMax = new Vector2(40f, t.offsetMax.y);
        t.anchoredPosition = new Vector2(0f, edge > 0.5f ? 40f : -40f);
        lid.enabled = false;
        return lid;
    }

    private void ShowLine(int index)
    {
        lineIndex = index;
        DialogueLine line = dialogue.lines[index];

        // Ganti adegan (gambar/video berbeda) = transisi dari hitam, kecuali baris pertama (sudah fade masuk)
        string lineVideo = string.IsNullOrWhiteSpace(line.video) ? null : line.video.Trim();
        if (index > 0 && !line.shake && !line.openEyes && (line.cg != shownCg || lineVideo != shownVideo)) sceneFadeTimer = 0f;
        shownCg = line.cg;
        shownVideo = lineVideo;

        background.color = line.backgroundColor;
        cg.sprite = line.cg;
        cg.enabled = line.cg != null;
        cg.color = Color.white;
        SetVideo(lineVideo);
        // Siapkan video adegan berikutnya dari sekarang supaya langsung tampil tanpa jeda
        if (lineVideo == null && index + 1 < dialogue.lines.Length && !string.IsNullOrWhiteSpace(dialogue.lines[index + 1].video))
            LoadVideo(dialogue.lines[index + 1].video.Trim());

        AudioManager.StoryFire(line.fireAmbience);
        AudioManager.StoryForest(line.forestAmbience);
        if (line.music != null) AudioManager.StoryMusic(line.music);

        bool hasSpeaker = !string.IsNullOrWhiteSpace(line.speaker);
        bool taduh = hasSpeaker && taduhBar != null && line.speaker.Trim().Equals("Taduh", StringComparison.OrdinalIgnoreCase);
        if (taduhBar != null) taduhBar.gameObject.SetActive(taduh);
        plainBar.enabled = !taduh;
        nameTag.SetActive(hasSpeaker && !taduh);
        nameText.text = hasSpeaker ? line.speaker : "";

        // Teks: di kanan potret Taduh, atau dari kiri kotak; turun sedikit kalau ada nama
        Vector2 barSize = BarPixels * BarScale;
        float left = taduh ? 290f : 60f;
        float top = taduh || hasSpeaker ? 92f : 50f;
        UIKit.Place(bodyText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(left, -top),
            new Vector2(barSize.x - left - 90f, barSize.y - top - 30f));

        // Narasi (tanpa pembicara) ditulis miring
        bodyText.fontStyle = hasSpeaker ? FontStyles.Normal : FontStyles.Italic;
        bodyText.text = line.text;
        bodyText.ForceMeshUpdate();
        totalChars = bodyText.textInfo.characterCount;
        bodyText.maxVisibleCharacters = 0;
        typed = 0f;

        if (line.openEyes)
        {
            eyeTimer = 0f;
            blurGhost.sprite = line.cg;
            typed = -EyeOpenDuration * 0.8f * CharsPerSecond; // teks muncul setelah mata hampir terbuka
            UpdateEyes(0f);
        }
        else if (eyeTimer < EyeOpenDuration)
        {
            eyeTimer = EyeOpenDuration;
            UpdateEyes(0f);
        }

        if (line.tremble)
        {
            shakeTimer = shakeDuration = 1.6f;
            shakeStrength = 7f;
        }

        if (line.shake)
        {
            shakeTimer = shakeDuration = 0.6f;
            shakeStrength = 22f;
            SpawnExplosions();
            AudioManager.Explosion(); // GDD: "(bunyi ledakan)"
            AudioManager.StoryCue();  // musik gameplay mulai membangun setelah ledakan
        }
    }

    /// <summary>BOOM: beberapa ledakan oranye (sprite artist) muncul bergantian di layar, di depan gambar cerita.</summary>
    private void SpawnExplosions()
    {
        VfxArt art = VfxArt.Current;
        Sprite[] frames = art != null ? VfxArt.Slice(art.orangeExplosion) : null;
        if (frames == null) return;

        int index = sceneFade != null ? sceneFade.transform.GetSiblingIndex() : 1; // di atas gambar, di bawah kotak dialog
        float aspect = frames[0].rect.height / Mathf.Max(1f, frames[0].rect.width);
        Spawn(new Vector2(0f, 80f), 1300f, 0f);
        Spawn(new Vector2(-600f, -40f), 820f, 0.14f);
        Spawn(new Vector2(620f, 150f), 900f, 0.28f);
        Spawn(new Vector2(80f, 220f), 700f, 0.45f);

        void Spawn(Vector2 position, float size, float delay)
        {
            Image image = UIKit.Panel("Explosion", shakeRoot, Color.white, false);
            image.raycastTarget = false;
            UIKit.Place(image.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), position, new Vector2(size, size * aspect));
            image.transform.SetSiblingIndex(index);
            image.gameObject.AddComponent<UISheetAnimation>().Play(frames, art.explosionFps, delay);
        }
    }

    // ------------------------------------------------------------------
    // Alur
    // ------------------------------------------------------------------

    private void Update()
    {
        float dt = Time.unscaledDeltaTime;

        // Fade masuk / keluar
        fade = Mathf.MoveTowards(fade, closing ? 0f : 1f, dt / FadeDuration);
        group.alpha = fade;
        if (closing && fade <= 0f)
        {
            End();
            return;
        }

        UpdateEyes(dt);

        // Transisi antar adegan: hitam memudar
        if (sceneFadeTimer < SceneFadeDuration)
        {
            sceneFadeTimer += dt;
            float a = 1f - Mathf.Clamp01(sceneFadeTimer / SceneFadeDuration);
            sceneFade.enabled = a > 0f;
            sceneFade.color = new Color(0f, 0f, 0f, a);
        }
        else if (sceneFade.enabled)
        {
            sceneFade.enabled = false;
        }

        // Ketik huruf per huruf
        if (!closing && bodyText.maxVisibleCharacters < totalChars)
        {
            typed += dt * CharsPerSecond;
            bodyText.maxVisibleCharacters = Mathf.Clamp(Mathf.FloorToInt(typed), 0, totalChars);
        }
        // Segitiga muncul & memantul naik-turun setelah teks selesai diketik
        bool done = bodyText.maxVisibleCharacters >= totalChars;
        AudioManager.SetTyping(!done && !closing && typed > 0f); // diam selama mata baru terbuka (teks belum muncul)
        continueArrow.gameObject.SetActive(done);
        if (done) continueArrow.anchoredPosition = ArrowRest + new Vector2(0f, Mathf.Abs(Mathf.Sin(Time.unscaledTime * 4f)) * 10f);

        // Getar layar
        if (shakeTimer > 0f)
        {
            shakeTimer -= dt;
            float s = shakeStrength * Mathf.Clamp01(shakeTimer / shakeDuration);
            shakeRoot.anchoredPosition = new Vector2(UnityEngine.Random.Range(-s, s), UnityEngine.Random.Range(-s, s));
        }
        else
        {
            shakeRoot.anchoredPosition = Vector2.zero;
        }

        Keyboard kb = Keyboard.current;
        if (kb != null && (kb.spaceKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame))
        {
            Advance();
        }
    }

    /// <summary>
    /// Buka mata: kelopak terbuka sedikit, berkedip, lalu terbuka penuh. Pandangan awalnya gelap & berbayang (kabur).
    /// </summary>
    private void UpdateEyes(float dt)
    {
        bool active = eyeTimer < EyeOpenDuration;
        if (active) eyeTimer += dt;
        float t = eyeTimer;
        active = t < EyeOpenDuration;

        float open;
        if (t < 0.45f) open = 0f;
        else if (t < 1.05f) open = Mathf.SmoothStep(0f, 0.32f, (t - 0.45f) / 0.6f);
        else if (t < 1.3f) open = Mathf.SmoothStep(0.32f, 0.04f, (t - 1.05f) / 0.25f);
        else open = Mathf.SmoothStep(0.04f, 1f, (t - 1.3f) / (EyeOpenDuration - 1.3f));
        if (!active) open = 1f;

        float half = (shakeRoot.rect.height > 0f ? shakeRoot.rect.height : 1080f) * 0.5f + 40f;
        float lid = half * (1f - open);
        lidTop.enabled = lidBottom.enabled = active;
        lidTop.rectTransform.sizeDelta = new Vector2(lidTop.rectTransform.sizeDelta.x, lid);
        lidBottom.rectTransform.sizeDelta = new Vector2(lidBottom.rectTransform.sizeDelta.x, lid);

        // Fokus: makin lama makin jelas
        float focus = Mathf.Clamp01(t / EyeOpenDuration);
        float k = active ? focus * focus : 1f;
        cg.color = Color.Lerp(new Color(0.45f, 0.4f, 0.4f), Color.white, k);
        blurGhost.enabled = active && blurGhost.sprite != null;
        if (blurGhost.enabled)
        {
            float drift = 1f - k;
            blurGhost.color = new Color(1f, 1f, 1f, 0.55f * drift);
            blurGhost.rectTransform.anchoredPosition = new Vector2(Mathf.Sin(Time.unscaledTime * 1.7f) * 26f * drift, -10f * drift);
            blurGhost.rectTransform.localScale = Vector3.one * (1f + 0.05f * drift);
        }
    }

    /// <summary>Video latar dari StreamingAssets (null = tanpa video).</summary>
    private void SetVideo(string file)
    {
        if (string.IsNullOrEmpty(file))
        {
            if (currentVideo != null && videoPlayer != null)
            {
                videoPlayer.Stop();
                loadedVideo = null;
                videoReady = false;
            }
            video.enabled = false;
            currentVideo = null;
            return;
        }
        if (file == currentVideo) return;
        currentVideo = file;
        LoadVideo(file);
        if (videoReady && loadedVideo == file)
        {
            video.enabled = true;
            videoPlayer.Play();
        }
    }

    /// <summary>Muat video (belum ditampilkan sampai adegannya tiba).</summary>
    private void LoadVideo(string file)
    {
        if (videoPlayer == null)
        {
            videoPlayer = video.gameObject.AddComponent<VideoPlayer>();
            videoPlayer.playOnAwake = false;
            videoPlayer.isLooping = true;
            videoPlayer.source = VideoSource.Url;
            videoPlayer.audioOutputMode = VideoAudioOutputMode.None; // musik dari AudioManager
            videoPlayer.renderMode = VideoRenderMode.RenderTexture;
            videoPlayer.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime; // game dijeda selama cerita
            videoPlayer.skipOnDrop = true;
            videoPlayer.prepareCompleted += player =>
            {
                int w = Mathf.Max(16, (int)player.width);
                int h = Mathf.Max(16, (int)player.height);
                if (videoTexture == null || videoTexture.width != w || videoTexture.height != h)
                {
                    if (videoTexture != null) videoTexture.Release();
                    videoTexture = new RenderTexture(w, h, 0);
                }
                player.targetTexture = videoTexture;
                video.texture = videoTexture;
                videoFit.aspectRatio = (float)w / h;
                videoReady = true;
                if (currentVideo != null && currentVideo == loadedVideo)
                {
                    video.enabled = true;
                    player.Play();
                }
            };
            videoPlayer.errorReceived += (player, message) => Debug.LogWarning($"Video cerita gagal diputar: {message}");
        }
        if (loadedVideo == file) return;
        loadedVideo = file;
        videoReady = false;
        video.enabled = false;
        videoPlayer.Stop();
        videoPlayer.url = System.IO.Path.Combine(Application.streamingAssetsPath, file);
        videoPlayer.Prepare();
    }

    private void Advance()
    {
        if (closing) return;

        // Teks belum selesai diketik -> tampilkan penuh dulu
        if (bodyText.maxVisibleCharacters < totalChars)
        {
            bodyText.maxVisibleCharacters = totalChars;
            typed = totalChars;
            return;
        }

        if (lineIndex + 1 < dialogue.lines.Length) ShowLine(lineIndex + 1);
        else Finish();
    }

    private void Finish()
    {
        closing = true;
    }

    private void End()
    {
        IsPlaying = false;
        AudioManager.SetTyping(false);
        AudioManager.StoryFire(false); // sebelum StoryFinished: ambience gameplay yang dipakai setelahnya
        AudioManager.StoryFinished();
        Time.timeScale = previousTimeScale;
        Action callback = onFinished;
        onFinished = null;
        Destroy(gameObject);
        callback?.Invoke();
    }

    private void OnDestroy()
    {
        // Jaga-jaga kalau scene berganti saat cerita masih jalan
        AudioManager.SetTyping(false);
        AudioManager.StoryFire(false);
        if (videoTexture != null) videoTexture.Release();
        if (IsPlaying)
        {
            IsPlaying = false;
            Time.timeScale = previousTimeScale;
        }
    }
}

/// <summary>Animasi spritesheet di UI, sekali main lalu hilang (waktu nyata: tetap jalan saat game dijeda).</summary>
public class UISheetAnimation : MonoBehaviour
{
    private Image image;
    private Sprite[] frames;
    private float fps;
    private float time;

    public void Play(Sprite[] sheetFrames, float framesPerSecond, float delay = 0f)
    {
        image = GetComponent<Image>();
        frames = sheetFrames;
        fps = Mathf.Max(1f, framesPerSecond);
        time = -delay;
        image.sprite = frames[0];
        image.enabled = delay <= 0f;
    }

    private void Update()
    {
        if (image == null || frames == null) return;
        time += Time.unscaledDeltaTime;
        if (time < 0f) return;

        int frame = Mathf.FloorToInt(time * fps);
        if (frame >= frames.Length)
        {
            Destroy(gameObject);
            return;
        }
        image.enabled = true;
        image.sprite = frames[frame];
    }
}
