using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Spritesheet efek serangan dari artist (Assets/Art/Vfx) dalam satu aset: Assets/Resources/VfxArt.asset.
/// Format sheet: frame persegi berjajar ke kanan (tinggi sheet = ukuran 1 frame).
/// Kosong = efek pixel buatan kode (PixelArt) dipakai seperti sebelumnya.
/// </summary>
[CreateAssetMenu(fileName = "VfxArt", menuName = "GIMERSIA/Vfx Art")]
public class VfxArt : ScriptableObject
{
    [Header("Peluru tower (tetes, ujung kepala di BAWAH gambar)")]
    [Tooltip("Tetes air Blue")]
    public Texture2D blueShot;
    [Tooltip("Tetes air Green (memadamkan api)")]
    public Texture2D greenShot;
    public float shotFps = 12f;
    [Tooltip("Ukuran peluru di dunia (1 = 1 frame selebar 1 unit)")]
    public float shotScale = 0.9f;

    [Header("Serangan area")]
    [Tooltip("Serangan AoE Purple")]
    public Texture2D purpleAttack;
    public float purpleFps = 14f;

    [Header("Ledakan")]
    [Tooltip("Ledakan oranye: trap Orange & BOOM di cerita pembuka")]
    public Texture2D orangeExplosion;
    public float explosionFps = 16f;

    private static VfxArt cached;
    private static readonly Dictionary<Texture2D, Sprite[]> Frames = new Dictionary<Texture2D, Sprite[]>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        cached = null;
        Frames.Clear();
    }

    /// <summary>Dimuat dari Resources/VfxArt. Null kalau aset belum ada.</summary>
    public static VfxArt Current
    {
        get
        {
            if (cached == null) cached = Resources.Load<VfxArt>("VfxArt");
            return cached;
        }
    }

    /// <summary>Potong sheet jadi frame (pivot tengah, 64 PPU = frame 64px selebar 1 unit). Hasil di-cache.</summary>
    public static Sprite[] Slice(Texture2D sheet)
    {
        if (sheet == null) return null;
        if (Frames.TryGetValue(sheet, out Sprite[] frames) && frames != null && frames.Length > 0 && frames[0] != null) return frames;

        int size = sheet.height;
        int count = Mathf.Max(1, sheet.width / size);
        frames = new Sprite[count];
        for (int i = 0; i < count; i++)
        {
            frames[i] = Sprite.Create(sheet, new Rect(i * size, 0f, size, size), new Vector2(0.5f, 0.5f), size, 0, SpriteMeshType.FullRect);
            frames[i].name = $"{sheet.name}_{i}";
        }
        Frames[sheet] = frames;
        return frames;
    }
}
