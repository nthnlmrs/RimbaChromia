using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Pemutar musik & efek suara (dibuat otomatis, hidup lintas scene).
/// - Musik: main menu / gameplay dipilih dari nama scene, berganti dengan fade.
/// - Efek suara dipanggil dari mana saja: AudioManager.Play(lib => lib.towerPlaced).
///   Suara yang sama dibatasi jaraknya (tidak menumpuk saat banyak tower menembak bersamaan).
/// - Volume mengikuti menu Settings: SOUND untuk efek, MUSIC untuk musik.
/// - Hening di awal klip efek suara dipotong otomatis saat start, jadi suara langsung terdengar saat dipanggil.
/// Klip diatur di Assets/Resources/AudioLibrary.asset.
/// </summary>
public class AudioManager : MonoBehaviour
{
    private const string MainMenuScene = "mainMenu";
    private const float MusicFade = 1.2f;

    private static AudioManager instance;

    private AudioLibrary library;
    private AudioSource musicSource;
    private const int SfxVoices = 16;
    private readonly AudioSource[] sfxPool = new AudioSource[SfxVoices];
    private int nextSfx;
    private AudioSource fireLoop;
    private AudioSource ambienceSource;
    private AudioSource typingSource;
    private float ambienceLevel;
    private float ambienceTarget;
    private float fireLevel;
    private AudioClip currentMusic;
    private float musicFadeLevel = 1f;
    private Coroutine musicRoutine;
    private readonly Dictionary<AudioClip, float> lastPlayed = new Dictionary<AudioClip, float>();
    private bool waitingForStoryCue;
    private bool introPending;
    private bool storyAfterCue; // cerita pembuka sudah lewat ledakan: musik "before" jalan sampai cerita selesai
    private AudioClip ambienceClip;
    private bool storyFire;
    private bool storyMuted;
    private float ambienceTargetBeforeStory;
    private AudioClip ambienceBeforeFire;
    private float ambienceTargetBeforeFire;
    private Coroutine introRoutine;
    private readonly Dictionary<AudioClip, AudioClip> trimmed = new Dictionary<AudioClip, AudioClip>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticsOnPlay()
    {
        instance = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        Ensure();
    }

    private static AudioManager Ensure()
    {
        if (instance != null) return instance;
        GameObject go = new GameObject("Audio Manager");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<AudioManager>();
        instance.Init();
        return instance;
    }

    private void Init()
    {
        library = Resources.Load<AudioLibrary>("AudioLibrary");

        musicSource = gameObject.AddComponent<AudioSource>();
        musicSource.loop = true;
        musicSource.playOnAwake = false;
        musicSource.spatialBlend = 0f;
        musicSource.ignoreListenerPause = true;

        // Prioritas (0 = paling penting): efek suara > musik > loop latar. Kalau voice audio Unity penuh,
        // yang dikorbankan loop latar, bukan suara aksi pemain, jadi efek suara tidak pernah "masuk telat".
        musicSource.priority = 32;
        for (int i = 0; i < SfxVoices; i++)
        {
            AudioSource s = gameObject.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.spatialBlend = 0f;
            s.priority = 0;
            s.loop = false;
            sfxPool[i] = s;
        }

        // Suara api: berulang terus, volume mengikuti banyaknya tile terbakar
        fireLoop = gameObject.AddComponent<AudioSource>();
        fireLoop.loop = true;
        fireLoop.playOnAwake = false;
        fireLoop.spatialBlend = 0f;
        fireLoop.volume = 0f;
        fireLoop.priority = 200;

        // Suara hutan di gameplay: berulang, masuk/keluar pelan
        ambienceSource = gameObject.AddComponent<AudioSource>();
        ambienceSource.loop = true;
        ambienceSource.playOnAwake = false;
        ambienceSource.spatialBlend = 0f;
        ambienceSource.ignoreListenerPause = true;
        ambienceSource.volume = 0f;
        ambienceSource.priority = 220;

        // Suara ketik dialog: berulang selama teks sedang diketik
        typingSource = gameObject.AddComponent<AudioSource>();
        typingSource.loop = true;
        typingSource.playOnAwake = false;
        typingSource.spatialBlend = 0f;
        typingSource.ignoreListenerPause = true;
        typingSource.priority = 16;

        StartCoroutine(PrepareLibraryClips());

        GameSettings.OnChanged += ApplyVolume;
        SceneManager.sceneLoaded += OnSceneLoaded;
        ApplyVolume();
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    private void OnDestroy()
    {
        GameSettings.OnChanged -= ApplyVolume;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (instance == this) instance = null;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (library == null) return;
        waitingForStoryCue = false;
        storyAfterCue = false;
        storyFire = false;
        storyMuted = false;
        introPending = false;
        SetTyping(false);
        if (introRoutine != null) StopCoroutine(introRoutine);
        introRoutine = null;
        if (scene.name == MainMenuScene)
        {
            // Home screen sebelum tamat = hutan terbakar (suara api), setelah tamat = suara hutan
            bool burning = !GameProgress.Completed && library.fireIgnite != null;
            ambienceClip = burning ? library.fireIgnite : library.forestAmbience;
            ambienceTarget = burning ? library.menuFireVolume : library.menuAmbienceVolume;
            PlayMusic(MenuMusic());
            return;
        }
        ambienceClip = library.forestAmbience;
        ambienceTarget = library.ambienceVolume;
        introPending = true;
        introRoutine = StartCoroutine(StartGameplayMusicUnlessIntro());
    }

    /// <summary>Musik main menu: "before" sampai pemain menamatkan game, setelah itu Gymnopedie.</summary>
    private AudioClip MenuMusic()
    {
        return !GameProgress.Completed && library.menuMusicBefore != null ? library.menuMusicBefore : library.menuMusic;
    }

    /// <summary>Main menu dibuka ulang (mis. status tamat berubah): pastikan musiknya sesuai.</summary>
    public static void RefreshMenuMusic()
    {
        AudioManager m = Ensure();
        if (m.library != null && SceneManager.GetActiveScene().name == MainMenuScene) m.PlayMusic(m.MenuMusic());
    }

    /// <summary>
    /// Scene stage: cerita pembuka baru dimulai setelah grid selesai dibuat (bisa lebih dari 1 frame).
    /// Selama menunggu, musik yang sedang jalan dibiarkan. Kalau cerita mulai, StoryStarted yang mengatur musik;
    /// kalau tidak ada cerita, musik gameplay masuk.
    /// </summary>
    private IEnumerator StartGameplayMusicUnlessIntro()
    {
        float waited = 0f;
        while (introPending && waited < 2f && !StoryPlayer.IsPlaying)
        {
            waited += Time.unscaledDeltaTime;
            yield return null;
        }
        introRoutine = null;
        if (!introPending) yield break; // cerita sudah mulai
        introPending = false;
        if (!StoryPlayer.IsPlaying) PlayMusic(library.gameplayMusic);
    }

    /// <summary>
    /// Cerita dimulai (dipanggil StoryPlayer). Cerita pembuka stage: Gymnopedie diputar (atau diteruskan dari menu),
    /// ambience dikecilkan, lalu musik gameplay masuk saat ledakan (StoryCue) / cerita selesai.
    /// </summary>
    public static void StoryStarted()
    {
        AudioManager m = Ensure();
        if (m.library == null) return;
        if (!m.introPending)
        {
            // Cerita di akhir stage (Ending): tanpa suara hutan & kicau burung
            if (!m.storyMuted)
            {
                m.storyMuted = true;
                m.ambienceTargetBeforeStory = m.ambienceTarget;
                m.ambienceTarget = 0f;
            }
            return;
        }
        m.introPending = false;
        m.waitingForStoryCue = true;
        m.ambienceTarget = m.library.menuAmbienceVolume;
        m.PlayMusic(m.library.menuMusic);
    }

    /// <summary>
    /// Momen dramatis di cerita pembuka (BOOM): Gymnopedie berhenti, musik "home before" masuk
    /// dan terus jalan sampai cerita selesai. Musik gameplay baru mulai setelah cerita.
    /// </summary>
    public static void StoryCue()
    {
        AudioManager m = Ensure();
        if (!m.waitingForStoryCue || m.library == null) return;
        m.waitingForStoryCue = false;
        AudioClip tense = m.library.menuMusicBefore != null ? m.library.menuMusicBefore : m.library.gameplayMusic;
        m.storyAfterCue = tense != m.library.gameplayMusic;
        m.PlayMusic(tense, fadeIn: 2.5f, fadeOut: 0.4f);
    }

    /// <summary>Suara kebakaran di cutscene (menggantikan ambience sementara). false = ambience sebelumnya kembali.</summary>
    public static void StoryFire(bool on)
    {
        AudioManager m = Ensure();
        if (m.library == null || m.library.fireIgnite == null || on == m.storyFire) return;
        m.storyFire = on;
        if (on)
        {
            m.ambienceBeforeFire = m.ambienceClip;
            m.ambienceTargetBeforeFire = m.ambienceTarget;
            m.ambienceClip = m.library.fireIgnite;
            m.ambienceTarget = m.library.storyFireVolume;
        }
        else
        {
            m.ambienceClip = m.ambienceBeforeFire;
            m.ambienceTarget = m.ambienceTargetBeforeFire;
        }
    }

    /// <summary>Cerita Ending: suara hutan & kicau burung kembali terdengar di baris tertentu (hutan sudah pulih).</summary>
    public static void StoryForest(bool on)
    {
        AudioManager m = Ensure();
        if (!m.storyMuted || m.library == null || m.storyFire) return;
        m.ambienceClip = m.library.forestAmbience;
        m.ambienceTarget = on ? m.ambienceTargetBeforeStory : 0f;
    }

    /// <summary>Cutscene mengganti musik (mis. Gymnopedie saat hutan pulih di Ending). Musik ini tetap jalan setelah cerita.</summary>
    public static void StoryMusic(AudioClip clip)
    {
        AudioManager m = Ensure();
        if (clip == null || m.library == null) return;
        m.waitingForStoryCue = false;
        m.storyAfterCue = false;
        m.PlayMusic(clip, fadeIn: 2.5f, fadeOut: 1.2f);
    }

    /// <summary>Cerita pembuka selesai: musik gameplay jalan.</summary>
    public static void StoryFinished()
    {
        AudioManager m = Ensure();
        if (m.storyMuted)
        {
            m.storyMuted = false;
            m.ambienceTarget = m.ambienceTargetBeforeStory;
        }
        if ((!m.waitingForStoryCue && !m.storyAfterCue) || m.library == null) return;
        m.waitingForStoryCue = false;
        m.storyAfterCue = false;
        m.ambienceTarget = m.library.ambienceVolume;
        m.PlayMusic(m.library.gameplayMusic);
    }

    private void ApplyVolume()
    {
        float musicBase = library == null ? 0.55f
            : currentMusic != null && (currentMusic == library.menuMusic || currentMusic == library.menuMusicBefore) ? library.menuMusicVolume : library.musicVolume;
        if (musicSource != null) musicSource.volume = musicBase * GameSettings.MusicVolume * musicFadeLevel;
        if (typingSource != null) typingSource.volume = (library != null ? library.typingVolume : 0.35f) * GameSettings.SoundVolume;
    }

    private void Update()
    {
        // Api: makin banyak tile terbakar makin keras (maks. di ~8 tile), hening saat tidak ada api / game dijeda
        FireManager fire = FireManager.Instance;
        int burning = fire != null ? fire.BurningCount : 0;
        float target = burning > 0 && Time.timeScale > 0f ? Mathf.Lerp(0.45f, 1f, Mathf.Clamp01((burning - 1) / 7f)) : 0f;
        fireLevel = Mathf.MoveTowards(fireLevel, target, Time.unscaledDeltaTime * 0.8f);

        AudioClip clip = library != null ? library.fireIgnite : null;
        if (clip != null && fireLevel > 0.001f)
        {
            if (fireLoop.clip != clip) fireLoop.clip = clip;
            if (!fireLoop.isPlaying) fireLoop.Play();
        }
        else if (fireLoop.isPlaying && fireLevel <= 0.001f)
        {
            fireLoop.Stop();
        }
        fireLoop.volume = fireLevel * (library != null ? library.fireVolume : 0.45f) * GameSettings.SoundVolume;

        UpdateAmbience();
    }

    private void UpdateAmbience()
    {
        AudioClip clip = ambienceClip;
        // Ganti jenis ambience (api <-> hutan): kecilkan dulu sampai hening, baru tukar klip
        bool switching = ambienceSource.isPlaying && ambienceSource.clip != clip;
        float target = clip != null && !switching ? ambienceTarget : 0f;
        // Kebakaran di cutscene langsung terdengar; ambience biasa masuk pelan
        float rise = switching ? 0.6f : storyFire ? 0.6f : 0.15f;
        ambienceLevel = Mathf.MoveTowards(ambienceLevel, target, Time.unscaledDeltaTime * rise);
        if (clip != null && (ambienceLevel > 0.001f || switching))
        {
            if (switching && ambienceLevel <= 0.001f) ambienceSource.Stop();
            if (ambienceSource.clip != clip && !ambienceSource.isPlaying) ambienceSource.clip = clip;
            if (!ambienceSource.isPlaying && ambienceTarget > 0f) ambienceSource.Play();
        }
        else if (ambienceSource.isPlaying && ambienceLevel <= 0.001f)
        {
            ambienceSource.Stop();
        }
        ambienceSource.volume = ambienceLevel * GameSettings.SoundVolume;
    }

    // ------------------------------------------------------------------
    // Musik
    // ------------------------------------------------------------------

    private void PlayMusic(AudioClip clip, float fadeIn = MusicFade, float fadeOut = MusicFade)
    {
        if (clip == currentMusic && musicSource.isPlaying) return;
        if (musicRoutine != null) StopCoroutine(musicRoutine);
        musicRoutine = StartCoroutine(SwitchMusic(clip, fadeIn, fadeOut));
    }

    private IEnumerator SwitchMusic(AudioClip clip, float fadeIn = MusicFade, float fadeOut = MusicFade)
    {
        // Fade keluar musik lama (waktu unscaled: tetap jalan saat game dijeda)
        while (musicSource.isPlaying && musicFadeLevel > 0f)
        {
            musicFadeLevel = Mathf.MoveTowards(musicFadeLevel, 0f, Time.unscaledDeltaTime / Mathf.Max(0.05f, fadeOut));
            ApplyVolume();
            yield return null;
        }

        musicSource.Stop();
        musicFadeLevel = 0f;
        ApplyVolume();
        currentMusic = clip;
        if (clip == null) yield break;

        musicSource.clip = clip;
        musicSource.Play();
        while (musicFadeLevel < 1f)
        {
            // Fade masuk dengan kurva (pelan di awal, membesar di akhir) untuk efek crescendo
            musicFadeLevel = Mathf.MoveTowards(musicFadeLevel, 1f, Time.unscaledDeltaTime / Mathf.Max(0.05f, fadeIn));
            ApplyVolume();
            yield return null;
        }
        musicRoutine = null;
    }

    /// <summary>Musik memudar (dipakai saat Victory / Defeat supaya jingle terdengar jelas).</summary>
    public static void FadeOutMusic()
    {
        AudioManager m = Ensure();
        if (m.musicRoutine != null) m.StopCoroutine(m.musicRoutine);
        m.musicRoutine = m.StartCoroutine(m.SwitchMusic(null));
    }

    // ------------------------------------------------------------------
    // Efek suara
    // ------------------------------------------------------------------

    /// <param name="minInterval">Jeda minimum antar pemutaran klip yang sama (detik, waktu nyata).</param>
    public static void Play(System.Func<AudioLibrary, AudioClip> pick, float volume = 1f, float minInterval = 0.05f)
    {
        AudioManager m = Ensure();
        if (m.library == null || pick == null) return;
        AudioClip clip = m.Prepared(pick(m.library));
        if (clip == null) return;

        float now = Time.unscaledTime;
        if (m.lastPlayed.TryGetValue(clip, out float last) && now - last < minInterval) return;
        m.lastPlayed[clip] = now;

        m.PlayVoice(clip, Mathf.Clamp01(volume) * GameSettings.SoundVolume);
    }

    /// <summary>Putar di voice efek suara yang kosong (kalau semua terpakai, timpa yang paling lama).</summary>
    private void PlayVoice(AudioClip clip, float volume)
    {
        AudioSource source = null;
        for (int i = 0; i < SfxVoices; i++)
        {
            AudioSource s = sfxPool[(nextSfx + i) % SfxVoices];
            if (!s.isPlaying) { source = s; break; }
        }
        if (source == null) source = sfxPool[nextSfx];
        nextSfx = (System.Array.IndexOf(sfxPool, source) + 1) % SfxVoices;

        source.Stop();
        source.clip = clip;
        source.volume = volume;
        source.Play();
    }

    /// <summary>Siapkan klip lebih awal (dimuat + hening awal dipotong), mis. suara serangan musuh saat musuh muncul.</summary>
    public static void Warm(AudioClip clip)
    {
        if (clip != null) Ensure().Prepared(clip);
    }

    private static float Vol(System.Func<AudioLibrary, float> pick)
    {
        AudioManager m = Ensure();
        return m.library != null ? pick(m.library) : 1f;
    }

    // Pintasan yang dipakai kode game
    public static void Click() => Play(l => l.buttonClick, Vol(l => l.uiVolume), 0.05f);
    public static void TowerPlaced() => Play(l => l.towerPlaced, Vol(l => l.towerVolume), 0.05f);
    public static void TowerMerged() => Play(l => l.towerMerge, Vol(l => l.towerVolume), 0.05f);
    public static void BlueShoot() => Play(l => l.blueShoot, Vol(l => l.shootVolume), 0.08f);
    public static void BlueSplash() => Play(l => l.blueSplash, Vol(l => l.shootVolume), 0.08f);
    public static void Explosion() => Play(l => l.explosion, Vol(l => l.towerVolume), 0.15f);
    public static void FireOut() => Play(l => l.fireOut, Vol(l => l.fireVolume), 0.3f);
    public static void WallHit() => Play(l => l.wallHit, Vol(l => l.towerVolume), 0.7f);
    public static void WaveStart() => Play(l => l.waveStart, Vol(l => l.jingleVolume), 1f);
    public static void CardSelect() => Play(l => l.cardSelect, Vol(l => l.uiVolume), 0.05f);
    public static void ShieldUp() => Play(l => l.shieldUp, Vol(l => l.towerVolume), 0.2f);
    public static void TowerVanish() => Play(l => l.towerVanish, Vol(l => l.towerVolume), 0.08f);
    public static void TowerHover() => Play(l => l.towerHover, Vol(l => l.uiVolume), 0.06f);
    public static void InvalidPlace() => Play(l => l.invalidPlace, Vol(l => l.uiVolume), 0.25f);
    public static void PurpleAttack() => Play(l => l.purpleAttack, Vol(l => l.shootVolume), 0.15f);
    public static void EnemyDeath() => Play(l => l.enemyDeath, Vol(l => l.enemyVolume), 0.08f);
    public static void EnemyStep()
    {
        if (Time.timeScale <= 0f) return;
        Play(l => l.enemyStep, Vol(l => l.stepVolume), 0.4f);
    }

    /// <summary>Suara serangan khusus musuh (EnemyData.attackSound).</summary>
    public static void EnemyAttack(AudioClip clip)
    {
        if (clip == null) return;
        Play(_ => clip, Vol(l => l.enemyVolume), 0.12f);
    }

    /// <summary>Hitung mundur sebelum wave: number = 3, 2, atau 1.</summary>
    public static void Countdown(int number)
    {
        Play(l => l.countdown != null && number >= 1 && number <= l.countdown.Length ? l.countdown[l.countdown.Length - number] : null,
            Vol(l => l.jingleVolume), 0.5f);
    }

    /// <summary>Nyalakan / matikan suara ketik dialog.</summary>
    public static void SetTyping(bool on)
    {
        AudioManager m = instance;
        if (m == null || m.typingSource == null) return;
        AudioClip clip = m.Prepared(m.library != null ? m.library.typing : null);
        if (on && clip != null)
        {
            if (m.typingSource.clip != clip) m.typingSource.clip = clip;
            if (!m.typingSource.isPlaying) m.typingSource.Play();
        }
        else if (m.typingSource.isPlaying)
        {
            m.typingSource.Stop();
        }
    }

    public static void Victory()
    {
        FadeOutMusic();
        Play(l => l.victory, Vol(l => l.jingleVolume), 1f);
    }

    public static void Defeat()
    {
        FadeOutMusic();
        Play(l => l.defeat, Vol(l => l.jingleVolume), 1f);
    }

    // ------------------------------------------------------------------
    // Tanpa jeda di awal: hening di depan klip dipotong sekali saat start
    // ------------------------------------------------------------------

    /// <summary>
    /// Siapkan semua klip efek suara di AudioLibrary saat game mulai: dimuat ke memori dulu (ditunggu sampai siap),
    /// lalu hening awal dipotong. Musik, ambience & api dilewati (diputar berulang / streaming).
    /// </summary>
    private IEnumerator PrepareLibraryClips()
    {
        if (library == null) yield break;
        List<AudioClip> clips = new List<AudioClip>();
        foreach (System.Reflection.FieldInfo field in typeof(AudioLibrary).GetFields())
        {
            if (field.Name == nameof(AudioLibrary.menuMusic) || field.Name == nameof(AudioLibrary.gameplayMusic)
                || field.Name == nameof(AudioLibrary.menuMusicBefore)
                || field.Name == nameof(AudioLibrary.forestAmbience) || field.Name == nameof(AudioLibrary.fireIgnite)) continue;

            if (field.FieldType == typeof(AudioClip) && field.GetValue(library) is AudioClip c) clips.Add(c);
            else if (field.FieldType == typeof(AudioClip[]) && field.GetValue(library) is AudioClip[] list)
                foreach (AudioClip item in list) if (item != null) clips.Add(item);
        }

        foreach (AudioClip c in clips) if (c.loadState == AudioDataLoadState.Unloaded) c.LoadAudioData();

        float waited = 0f;
        foreach (AudioClip c in clips)
        {
            while (c.loadState == AudioDataLoadState.Loading && waited < 5f)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            Prepared(c);
        }
    }

    /// <summary>Versi klip tanpa hening di awal (dibuat sekali lalu disimpan). Klip yang tidak bisa dibaca dipakai apa adanya.</summary>
    private AudioClip Prepared(AudioClip clip)
    {
        if (clip == null) return null;
        if (trimmed.TryGetValue(clip, out AudioClip ready)) return ready;

        if (clip.loadState != AudioDataLoadState.Loaded)
        {
            if (clip.loadState == AudioDataLoadState.Unloaded) clip.LoadAudioData();
            if (clip.loadState != AudioDataLoadState.Loaded) return clip; // belum siap: coba lagi lain kali
        }

        AudioClip result = TrimLeadingSilence(clip);
        trimmed[clip] = result;
        return result;
    }

    private static AudioClip TrimLeadingSilence(AudioClip clip)
    {
        int channels = Mathf.Max(1, clip.channels);
        int frames = clip.samples;
        if (frames <= 0 || clip.loadType == AudioClipLoadType.Streaming) return clip;

        float[] data = new float[frames * channels];
        if (!clip.GetData(data, 0)) return clip;

        float peak = 0f;
        for (int i = 0; i < data.Length; i++) peak = Mathf.Max(peak, Mathf.Abs(data[i]));
        if (peak <= 0f) return clip;

        float threshold = Mathf.Max(0.003f, peak * 0.03f);
        int first = 0;
        while (first < data.Length && Mathf.Abs(data[first]) < threshold) first++;

        int startFrame = first / channels - clip.frequency / 500; // sisakan 2 ms supaya tidak bunyi "klik"
        if (startFrame < clip.frequency / 200) return clip;        // hening < 5 ms: tidak perlu dipotong

        int newFrames = frames - startFrame;
        float[] cut = new float[newFrames * channels];
        System.Array.Copy(data, startFrame * channels, cut, 0, cut.Length);

        AudioClip result = AudioClip.Create(clip.name, newFrames, channels, clip.frequency, false);
        result.SetData(cut, 0);
        return result;
    }
}
