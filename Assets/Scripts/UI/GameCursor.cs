using UnityEngine;

/// <summary>
/// Kursor kayu dari artist (UISkin.cursor) dipasang otomatis saat game mulai, berlaku di semua scene.
/// Tekstur di-import sebagai tipe Cursor 64x64 (Assets/Art/UI/Cursor).
/// </summary>
public static class GameCursor
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Apply()
    {
        UISkin skin = UISkin.Current;
        if (skin == null || skin.cursor == null) return;

        // Hotspot disimpan relatif (0..1, dari kiri-atas) supaya tetap pas berapa pun ukuran import teksturnya
        Vector2 hotspot = new Vector2(skin.cursorHotspot.x * skin.cursor.width, skin.cursorHotspot.y * skin.cursor.height);
        Cursor.SetCursor(skin.cursor, hotspot, CursorMode.Auto);
    }
}
