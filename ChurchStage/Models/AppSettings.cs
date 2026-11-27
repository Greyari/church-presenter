namespace ChurchStage.Models;

/// <summary>
/// Jenis animasi transisi teks saat berpindah slide pada layar proyeksi.
/// </summary>
public enum TextAnimationType
{
    /// <summary>
    /// Transisi pudar masuk-keluar halus.
    /// </summary>
    Crossfade,

    /// <summary>
    /// Teks meluncur naik ke posisi tengah.
    /// </summary>
    SlideUp,

    /// <summary>
    /// Teks meluncur turun ke posisi tengah.
    /// </summary>
    SlideDown,

    /// <summary>
    /// Teks meluncur dari kanan ke kiri.
    /// </summary>
    SlideLeft,

    /// <summary>
    /// Teks membesar lembut dari skala kecil.
    /// </summary>
    ZoomIn,

    /// <summary>
    /// Teks muncul dari efek buram menjadi tajam.
    /// </summary>
    BlurReveal
}

/// <summary>
/// Gaya animasi kinetik berkelanjutan untuk tipografi lirik lagu pada layar proyeksi.
/// </summary>
public enum LyricMotionStyle
{
    /// <summary>
    /// Tanpa animasi kinetik tambahan (statis setelah transisi masuk).
    /// </summary>
    None,

    /// <summary>
    /// Zoom perlahan disertai pergeseran halus (kinetic zoom drift).
    /// </summary>
    KineticZoomDrift,

    /// <summary>
    /// Pelebaran jarak antar huruf secara dinamis (dynamic tracking expand).
    /// </summary>
    DynamicTrackingExpand,

    /// <summary>
    /// Penekanan kata kunci ibadah dengan kontras ukuran dan ketebalan huruf.
    /// </summary>
    WordEmphasisSplit,

    /// <summary>
    /// Gerakan mengambang dan denyut ritmis lembut mengikuti irama pujian.
    /// </summary>
    BeatPulseFloat
}

/// <summary>
/// Preset gaya animasi kinetik modern per slide untuk kontrol KineticLyricPresenter.
/// </summary>
public enum KineticMotionPreset
{
    /// <summary>
    /// Gaya editorial sinematik dengan pop kata bertahap, dorongan kamera halus, dan kontras tipografi.
    /// </summary>
    EditorialKinetic,

    /// <summary>
    /// Pop kata energik dengan pantulan BackEase dan denyut ritmis lembut.
    /// </summary>
    BeatPunch,

    /// <summary>
    /// Transisi luncuran lembut dan drift minimal untuk suasana penyembahan tenang.
    /// </summary>
    CleanWorship,

    /// <summary>
    /// Fade bersih tanpa gerakan lanjutan (gaya klasik statis).
    /// </summary>
    StaticClassic
}

/// <summary>
/// Mode pemutaran untuk video overlay transparan pada slide.
/// </summary>
public enum OverlayPlaybackMode
{
    /// <summary>
    /// Berhenti saat video overlay selesai diputar.
    /// </summary>
    StopAtEnd,

    /// <summary>
    /// Memutar video overlay secara berulang terus-menerus.
    /// </summary>
    Loop
}

/// <summary>
/// Perilaku tampilan setelah video overlay transparan mencapai frame terakhir (saat mode StopAtEnd).
/// </summary>
public enum OverlayEndBehavior
{
    /// <summary>
    /// Menahan tampilan frame terakhir video overlay di layar.
    /// </summary>
    HoldLastFrame,

    /// <summary>
    /// Menghapus lapisan video overlay setelah frame terakhir selesai.
    /// </summary>
    ClearAfterLastFrame
}

/// <summary>
/// Pengaturan global aplikasi presentasi ibadah ChurchStage.
/// </summary>
public class AppSettings
{
    /// <summary>
    /// Nama perangkat monitor tujuan untuk layar proyektor jemaat (Output).
    /// </summary>
    public string OutputMonitorDeviceName { get; set; } = string.Empty;

    /// <summary>
    /// Nama perangkat monitor tujuan untuk layar panggung (Stage Display).
    /// </summary>
    public string StageMonitorDeviceName { get; set; } = string.Empty;

    /// <summary>
    /// Path menuju file gambar logo gereja.
    /// </summary>
    public string LogoPath { get; set; } = string.Empty;

    /// <summary>
    /// Nama gereja yang ditampilkan sebagai identitas atau mode logo default.
    /// </summary>
    public string ChurchName { get; set; } = "Gereja Lokal";

    /// <summary>
    /// Jumlah baris maksimal per slide lirik lagu.
    /// </summary>
    public int MaxLinesPerSlide { get; set; } = 4;

    /// <summary>
    /// Jumlah karakter maksimal per slide ayat Alkitab.
    /// </summary>
    public int MaxCharsPerBibleSlide { get; set; } = 180;

    /// <summary>
    /// Tingkat kegelapan lapisan dimmer di atas background media (0.0 sampai 1.0).
    /// </summary>
    public double DimmerOpacity { get; set; } = 0.35;

    /// <summary>
    /// Nama keluarga font utama untuk teks proyeksi.
    /// </summary>
    public string FontFamilyName { get; set; } = "Segoe UI";

    /// <summary>
    /// Ukuran font maksimal untuk teks proyeksi.
    /// </summary>
    public double MaxFontSize { get; set; } = 72;

    /// <summary>
    /// Ketebalan garis tepi (outline) teks proyeksi.
    /// </summary>
    public double StrokeThickness { get; set; } = 3.0;

    /// <summary>
    /// Menentukan apakah bayangan jatuh (drop shadow) aktif pada teks proyeksi.
    /// </summary>
    public bool DropShadowEnabled { get; set; } = true;

    /// <summary>
    /// Kecepatan teks berjalan (alert/ticker) dalam piksel per detik.
    /// </summary>
    public double AlertSpeed { get; set; } = 120.0;

    /// <summary>
    /// Jenis animasi transisi teks antar slide pada layar proyeksi.
    /// </summary>
    public TextAnimationType TextAnimation { get; set; } = TextAnimationType.SlideUp;

    /// <summary>
    /// Durasi animasi transisi teks dalam milidetik.
    /// </summary>
    public int TextAnimationDurationMs { get; set; } = 450;

    /// <summary>
    /// Menentukan apakah efek gerakan lembut (Ken Burns / motion) pada gambar latar diaktifkan.
    /// </summary>
    public bool BackgroundMotionEnabled { get; set; } = true;

    /// <summary>
    /// Gaya animasi kinetik lirik default saat slide tidak memiliki preset khusus.
    /// </summary>
    public LyricMotionStyle DefaultLyricMotionStyle { get; set; } = LyricMotionStyle.KineticZoomDrift;

    /// <summary>
    /// Menentukan apakah layar proyeksi mengikuti tag preset animasi per bagian slide lagu.
    /// </summary>
    public bool FollowSlideMotionPreset { get; set; } = true;

    /// <summary>
    /// Durasi transisi crossfade latar belakang (video/gambar) dalam milidetik.
    /// </summary>
    public int BackgroundCrossfadeDurationMs { get; set; } = 1000;
}
