using UnityEngine;

/// <summary>
/// Progres pemain yang disimpan (PlayerPrefs).
/// Completed = pemain sudah menamatkan game (menang di stage terakhir). Dipakai main menu:
/// belum tamat = home screen & musik "before", sudah tamat = home screen & musik "after".
/// </summary>
public static class GameProgress
{
    private const string CompletedKey = "progress.completed";

    public static bool Completed
    {
        get => PlayerPrefs.GetInt(CompletedKey, 0) == 1;
        set
        {
            PlayerPrefs.SetInt(CompletedKey, value ? 1 : 0);
            PlayerPrefs.Save();
        }
    }
}
