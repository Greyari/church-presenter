namespace ChurchStage.Models;

/// <summary>
/// Merepresentasikan satu lagu pujian dalam perpustakaan lagu.
/// </summary>
public class Song
{
    /// <summary>
    /// ID unik lagu di database.
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// Judul lagu.
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Nama pencipta atau pengarang lagu.
    /// </summary>
    public string Author { get; set; } = string.Empty;

    /// <summary>
    /// Lirik lengkap lagu beserta penanda bagian (misalnya [Verse 1], [Chorus]).
    /// </summary>
    public string Lyrics { get; set; } = string.Empty;

    /// <summary>
    /// Waktu pembuatan data lagu.
    /// </summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Waktu pembaruan terakhir data lagu.
    /// </summary>
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
