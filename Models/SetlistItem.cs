namespace ChurchStage.Models;

/// <summary>
/// Jenis item yang dapat dimasukkan ke dalam jadwal ibadah (setlist).
/// </summary>
public enum SetlistItemType
{
    /// <summary>
    /// Item berupa lagu pujian.
    /// </summary>
    Song,

    /// <summary>
    /// Item berupa bacaan ayat Alkitab.
    /// </summary>
    Bible,

    /// <summary>
    /// Item berupa media gambar atau video.
    /// </summary>
    Media
}

/// <summary>
/// Merepresentasikan satu item dalam daftar urutan ibadah (setlist).
/// </summary>
public class SetlistItem
{
    /// <summary>
    /// ID unik item setlist.
    /// </summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>
    /// Tipe item (Lagu, Alkitab, atau Media).
    /// </summary>
    public SetlistItemType Type { get; set; }

    /// <summary>
    /// Judul utama yang tampil di daftar setlist.
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Keterangan tambahan di bawah judul item.
    /// </summary>
    public string Subtitle { get; set; } = string.Empty;

    /// <summary>
    /// ID lagu jika item bertipe <see cref="SetlistItemType.Song"/>.
    /// </summary>
    public int? SongId { get; set; }

    /// <summary>
    /// Referensi ayat (misalnya "Yohanes 3:16-18") jika item bertipe <see cref="SetlistItemType.Bible"/>.
    /// </summary>
    public string? BibleReference { get; set; }

    /// <summary>
    /// Kode versi Alkitab (misalnya "TB") jika item bertipe <see cref="SetlistItemType.Bible"/>.
    /// </summary>
    public string? BibleVersionCode { get; set; }

    /// <summary>
    /// Path file media jika item bertipe <see cref="SetlistItemType.Media"/>.
    /// </summary>
    public string? MediaPath { get; set; }

    /// <summary>
    /// Tipe media (Gambar atau Video) jika item bertipe <see cref="SetlistItemType.Media"/>.
    /// </summary>
    public MediaType? MediaType { get; set; }
}
