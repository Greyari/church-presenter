namespace ChurchStage.Models;

/// <summary>
/// Merepresentasikan satu slide tampilan dari lirik lagu atau ayat Alkitab.
/// </summary>
public class SongSlide
{
    /// <summary>
    /// Urutan indeks slide (dimulai dari 0).
    /// </summary>
    public int Index { get; set; }

    /// <summary>
    /// Label bagian slide (misalnya Verse 1, Chorus, atau pasal/ayat).
    /// </summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>
    /// Teks utama yang ditampilkan pada slide.
    /// </summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>
    /// Referensi tambahan seperti judul lagu atau referensi ayat Alkitab.
    /// </summary>
    public string Reference { get; set; } = string.Empty;

    /// <summary>
    /// Preset gaya animasi kinetik opsional untuk bagian slide ini (dari tag [Bagian | MotionStyle]).
    /// </summary>
    public LyricMotionStyle? MotionStyle { get; set; }

    /// <summary>
    /// Preset animasi kinetik per slide untuk KineticLyricPresenter.
    /// </summary>
    public KineticMotionPreset MotionPreset { get; set; } = KineticMotionPreset.EditorialKinetic;

    /// <summary>
    /// Pengali ukuran font khusus untuk slide ini (default: 1.0).
    /// </summary>
    public double FontScale { get; set; } = 1.0;

    /// <summary>
    /// Pengali kecepatan animasi kinetik khusus untuk slide ini (0.5 sampai 2.0, default: 1.0).
    /// </summary>
    public double AnimationSpeed { get; set; } = 1.0;

    /// <summary>
    /// Perataan horizontal teks pada slide ini.
    /// </summary>
    public System.Windows.TextAlignment TextAlignment { get; set; } = System.Windows.TextAlignment.Center;

    /// <summary>
    /// Menentukan apakah kata kunci utama ditonjolkan dengan tipografi hero.
    /// </summary>
    public bool AccentWordHighlight { get; set; } = true;

    /// <summary>
    /// Path opsional menuju video overlay transparan (.mov/.webm) untuk slide ini.
    /// </summary>
    public string? OverlayVideoPath { get; set; }

    /// <summary>
    /// Mode pemutaran video overlay transparan (StopAtEnd atau Loop).
    /// </summary>
    public OverlayPlaybackMode OverlayPlaybackMode { get; set; } = OverlayPlaybackMode.StopAtEnd;

    /// <summary>
    /// Perilaku video overlay setelah frame terakhir tercapai.
    /// </summary>
    public OverlayEndBehavior OverlayEndBehavior { get; set; } = OverlayEndBehavior.HoldLastFrame;

    /// <summary>
    /// Kecepatan pemutaran video overlay transparan (default: 1.0).
    /// </summary>
    public double OverlayPlaybackSpeed { get; set; } = 1.0;

    /// <summary>
    /// Menentukan apakah audio dari video overlay transparan dibisukan (default: true).
    /// </summary>
    public bool OverlayMuteAudio { get; set; } = true;

    /// <summary>
    /// Label ringkas preset animasi untuk ditampilkan sebagai lencana pada kartu slide.
    /// </summary>
    public string MotionBadge =>
        string.IsNullOrWhiteSpace(OverlayVideoPath)
            ? MotionPreset.ToString()
            : $"{MotionPreset} • Video";
}
