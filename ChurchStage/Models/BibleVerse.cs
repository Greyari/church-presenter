namespace ChurchStage.Models;

/// <summary>
/// Merepresentasikan satu versi/terjemahan Alkitab (misalnya TB, NIV, KJV).
/// </summary>
public class BibleVersion
{
    /// <summary>
    /// ID unik versi Alkitab di database.
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// Kode singkat versi Alkitab (misalnya "TB").
    /// </summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>
    /// Nama lengkap terjemahan Alkitab.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Kode atau nama bahasa terjemahan.
    /// </summary>
    public string Language { get; set; } = string.Empty;
}

/// <summary>
/// Merepresentasikan satu kitab dalam versi Alkitab tertentu.
/// </summary>
public class BibleBook
{
    /// <summary>
    /// ID unik kitab di database.
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// ID versi Alkitab pemilik kitab ini.
    /// </summary>
    public int VersionId { get; set; }

    /// <summary>
    /// Nomor urut kitab kanonik (1 sampai 66).
    /// </summary>
    public int BookNumber { get; set; }

    /// <summary>
    /// Nama lengkap kitab (misalnya "Kejadian", "Yohanes").
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Singkatan kitab (misalnya "Kej", "Yoh").
    /// </summary>
    public string Abbreviation { get; set; } = string.Empty;
}

/// <summary>
/// Merepresentasikan satu ayat Alkitab.
/// </summary>
public class BibleVerse
{
    /// <summary>
    /// ID unik ayat di database.
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// ID versi Alkitab.
    /// </summary>
    public int VersionId { get; set; }

    /// <summary>
    /// Nomor urut kitab (1 sampai 66).
    /// </summary>
    public int BookNumber { get; set; }

    /// <summary>
    /// Nomor pasal.
    /// </summary>
    public int Chapter { get; set; }

    /// <summary>
    /// Nomor ayat.
    /// </summary>
    public int Verse { get; set; }

    /// <summary>
    /// Isi teks ayat Alkitab.
    /// </summary>
    public string Text { get; set; } = string.Empty;
}
