using System;
using UnityEngine;

/// <summary>
/// Semua sprite UI dari artist (Assets/Art/UI) dalam satu aset: Assets/Resources/UISkin.asset.
/// Kode UI membaca dari sini, jadi kalau artist mengganti gambar cukup drag sprite baru di Inspector.
/// Mockup susunan layar ada di Assets/Art/UI/_Reference.
/// </summary>
[CreateAssetMenu(fileName = "UISkin", menuName = "GIMERSIA/UI Skin")]
public class UISkin : ScriptableObject
{
    [Header("HUD")]
    public Sprite insightPlate;
    public Sprite insightIcon;
    public Sprite wallPlate;
    public Sprite wallFill;
    public Sprite pauseNormal;
    public Sprite pausePressed;

    [Header("Tombol (normal / ditekan)")]
    public Sprite exitNormal;
    public Sprite exitPressed;
    public Sprite nextNormal;
    public Sprite nextPressed;
    public Sprite quitNormal;
    public Sprite quitPressed;
    public Sprite restartNormal;
    public Sprite restartPressed;
    public Sprite startNow;

    [Header("Menu Pause")]
    public Sprite pausePanel;
    public Sprite volumeArrowLeft;
    public Sprite volumeArrowRight;
    public Sprite volumeLeafEmpty;
    [Tooltip("6 daun berwarna, urutan kiri ke kanan")]
    public Sprite[] volumeLeaves = new Sprite[6];

    [Header("Kartu tower & deskripsi (urutan: Red, Orange, Yellow, Green, Blue, Purple)")]
    public Sprite[] cards = new Sprite[6];
    public Sprite[] undeployedDescriptions = new Sprite[6];

    [Header("Panel info tower terpasang (per warna & tier)")]
    public TowerInfoArt[] towerInfo = new TowerInfoArt[0];

    [Header("Wave")]
    [Tooltip("Gambar 'WAVE N IS STARTING IN...', index 0 = wave 1")]
    public Sprite[] waveCountdown = new Sprite[3];
    public WavePlateArt[] wavePlates = new WavePlateArt[0];

    [Header("Kursor")]
    [Tooltip("Tekstur kursor (import type: Cursor). Kosong = kursor bawaan OS")]
    public Texture2D cursor;
    [Tooltip("Titik klik kursor, relatif 0..1 dari pojok KIRI-ATAS gambar (ujung panah)")]
    public Vector2 cursorHotspot = new Vector2(0.2f, 0.17f);

    [Header("Main menu")]
    [Tooltip("Video latar home screen sebelum pemain menamatkan game (path di dalam Assets/StreamingAssets)")]
    public string menuVideoBefore = "Video/home-screen-before.mp4";
    [Tooltip("Video latar home screen setelah pemain menamatkan game (path di dalam Assets/StreamingAssets)")]
    public string menuVideoAfter = "Video/home-screen-after.mp4";
    [Tooltip("Gambar latar layar penuh (1920x1080). Kosong = latar hutan 3D")]
    public Sprite menuBackground;
    public Sprite menuLogo;
    [Tooltip("Karakter di pojok main menu (Taduh)")]
    public Sprite menuCharacter;
    [Tooltip("Tombol kayu bertulisan (teks sudah ada di gambar)")]
    public Sprite menuStartButton;
    public Sprite menuSettingsButton;
    public Sprite menuQuitButton;
    public Sprite menuTitleSign;
    [Tooltip("Panel settings 795x629 (seperti panel pause, tanpa judul & teks tombol)")]
    public Sprite menuSettingsPanel;

    [Header("Dialog (visual novel & tutorial)")]
    [Tooltip("Kotak dialog narasi / pembicara lain (980x235)")]
    public Sprite storyDialogueBar;
    [Tooltip("Kotak dialog Taduh: kotak 980x235 di pixel (187,135) + potret & nama Taduh (1167x506)")]
    public Sprite storyTaduhBar;
    [Tooltip("Papan kayu panduan Taduh saat gameplay (1167x293)")]
    public Sprite tutorialTaduhBar;
    [Tooltip("Latar cerita bawaan kalau baris dialog tidak punya CG")]
    public Sprite storyBackground;

    [Header("Layar akhir")]
    public Sprite victoryBanner;
    public Sprite defeatedBanner;

    private static UISkin cached;

    /// <summary>Dimuat dari Resources/UISkin. Null kalau aset belum ada (UI memakai gaya placeholder).</summary>
    public static UISkin Current
    {
        get
        {
            if (cached == null) cached = Resources.Load<UISkin>("UISkin");
            return cached;
        }
    }

    public Sprite Card(TowerColor color) => Pick(cards, (int)color);
    public Sprite Description(TowerColor color) => Pick(undeployedDescriptions, (int)color);
    public Sprite Countdown(int waveNumber) => Pick(waveCountdown, waveNumber - 1);

    public TowerInfoArt InfoFor(TowerColor color, int tier)
    {
        foreach (TowerInfoArt art in towerInfo)
        {
            if (art != null && art.color == color && art.tier == tier) return art;
        }
        return null;
    }

    public Sprite WavePlate(int current, int total)
    {
        foreach (WavePlateArt plate in wavePlates)
        {
            if (plate != null && plate.current == current && plate.total == total) return plate.sprite;
        }
        return null;
    }

    private static Sprite Pick(Sprite[] list, int index)
    {
        return list != null && index >= 0 && index < list.Length ? list[index] : null;
    }
}

[Serializable]
public class TowerInfoArt
{
    public TowerColor color;
    [Range(1, 3)] public int tier = 1;
    public Sprite sprite;
    [Tooltip("Posisi label di gambar (pixel dari KIRI-ATAS): tengah baris 'ATK:' / 'HP:' dan ujung kanan labelnya")]
    public Vector2 atkLabel;
    public Vector2 hpLabel;
}

[Serializable]
public class WavePlateArt
{
    public int current = 1;
    public int total = 3;
    public Sprite sprite;
}
