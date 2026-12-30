namespace ChurchStage.Models;

/// <summary>
/// Jenis file media yang didukung oleh ChurchStage.
/// </summary>
public enum MediaType
{
    /// <summary>
    /// File gambar statis (JPG, PNG, BMP, dll.).
    /// </summary>
    Image,

    /// <summary>
    /// File video bergerak (MP4, MOV, MKV, dll.).
    /// </summary>
    Video
}

/// <summary>
/// Merepresentasikan satu item media latar atau presentasi di perpustakaan media.
/// </summary>
public class MediaItem
{
    /// <summary>
    /// ID unik item media di database.
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// Nama tampilan file media.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Path lengkap menuju file media.
    /// </summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>
    /// Jenis media (Gambar atau Video).
    /// </summary>
    public MediaType Type { get; set; }

    /// <summary>
    /// Path lengkap menuju gambar pratinjau (thumbnail).
    /// </summary>
    public string ThumbnailPath { get; set; } = string.Empty;

    /// <summary>
    /// Waktu media ditambahkan ke perpustakaan.
    /// </summary>
    public DateTime AddedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Merepresentasikan satu item video pada daftar putar pemutar video mandiri (Standalone Video Player).
/// </summary>
public class VideoPlaylistItem
{
    /// <summary>
    /// ID unik item playlist video.
    /// </summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>
    /// Nama tampilan video pada playlist.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Path lengkap menuju file video.
    /// </summary>
    public string FilePath { get; set; } = string.Empty;
}
