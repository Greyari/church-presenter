#nullable enable

using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ChurchStage.Models;
using ChurchStage.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ChurchStage.ViewModels;

/// <summary>
/// ViewModel bersama untuk layar proyektor (OutputOverlayWindow) dan Pratinjau Langsung Operator (Live Preview).
/// Mengelola teks aktif, mode layar (Normal, Layar Hitam, Layar Logo), pengumuman darurat (Alert),
/// serta tampilan latar belakang tanpa menghilangkan teks saat latar belakang diganti.
/// </summary>
public partial class OutputViewModel : ObservableObject
{
    [ObservableProperty]
    private string currentText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReference))]
    private string currentReference = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReference))]
    [NotifyPropertyChangedFor(nameof(ShowContentLayer))]
    private bool isTextVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNormalMode))]
    [NotifyPropertyChangedFor(nameof(HasReference))]
    [NotifyPropertyChangedFor(nameof(ShowContentLayer))]
    private bool isBlackScreen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNormalMode))]
    [NotifyPropertyChangedFor(nameof(HasReference))]
    [NotifyPropertyChangedFor(nameof(ShowContentLayer))]
    private bool isLogoScreen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLogoImage))]
    private string logoPath = string.Empty;

    [ObservableProperty]
    private string churchName = "Gereja Lokal";

    [ObservableProperty]
    private double dimmerOpacity = 0.35;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedFontFamily))]
    private string fontFamilyName = "Segoe UI";

    [ObservableProperty]
    private double maxFontSize = 72.0;

    [ObservableProperty]
    private double strokeThickness = 3.0;

    [ObservableProperty]
    private bool dropShadowEnabled = true;

    [ObservableProperty]
    private bool isAlertVisible;

    [ObservableProperty]
    private string alertText = string.Empty;

    [ObservableProperty]
    private double alertSpeed = 120.0;

    [ObservableProperty]
    private string? backgroundImagePath;

    [ObservableProperty]
    private bool isVideoBackground;

    [ObservableProperty]
    private BitmapSource? previewFrame;

    [ObservableProperty]
    private int slideTransitionVersion;

    [ObservableProperty]
    private TextAnimationType textAnimation = TextAnimationType.SlideUp;

    [ObservableProperty]
    private int textAnimationDurationMs = 450;

    [ObservableProperty]
    private bool backgroundMotionEnabled = true;

    [ObservableProperty]
    private BitmapSource? backgroundLayerAFrame;

    [ObservableProperty]
    private BitmapSource? backgroundLayerBFrame;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveBackground))]
    private int activeBackgroundLayer = -1;

    [ObservableProperty]
    private int backgroundTransitionVersion;

    [ObservableProperty]
    private int backgroundCrossfadeDurationMs = 1000;

    [ObservableProperty]
    private LyricMotionStyle activeLyricMotionStyle = LyricMotionStyle.KineticZoomDrift;

    [ObservableProperty]
    private LyricMotionStyle defaultLyricMotionStyle = LyricMotionStyle.KineticZoomDrift;

    [ObservableProperty]
    private bool followSlideMotionPreset = true;

    [ObservableProperty]
    private BitmapSource? standaloneVideoFrame;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowContentLayer))]
    private bool isStandaloneVideoActive;

    [ObservableProperty]
    private BitmapSource? overlayVideoFrame;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowContentLayer))]
    private bool isOverlayVideoVisible;

    [ObservableProperty]
    private KineticMotionPreset activeMotionPreset = KineticMotionPreset.EditorialKinetic;

    [ObservableProperty]
    private double activeFontScale = 1.0;

    [ObservableProperty]
    private double activeAnimationSpeed = 1.0;

    [ObservableProperty]
    private System.Windows.TextAlignment activeTextAlignment = System.Windows.TextAlignment.Center;

    [ObservableProperty]
    private bool activeAccentWordHighlight = true;

    [ObservableProperty]
    private int kineticRenderVersion;

    /// <summary>
    /// Bernilai true apabila terdapat latar belakang aktif (Layer A atau Layer B).
    /// </summary>
    public bool HasActiveBackground => ActiveBackgroundLayer >= 0;

    /// <summary>
    /// Bernilai true apabila layar tidak dalam mode Layar Hitam maupun Layar Logo.
    /// </summary>
    public bool IsNormalMode => !IsBlackScreen && !IsLogoScreen;

    /// <summary>
    /// Bernilai true apabila file gambar logo gereja tersedia di disk.
    /// </summary>
    public bool HasLogoImage => !string.IsNullOrWhiteSpace(LogoPath) && File.Exists(LogoPath);

    /// <summary>
    /// Bernilai true apabila referensi ayat/lagu harus ditampilkan.
    /// </summary>
    public bool HasReference => !string.IsNullOrWhiteSpace(CurrentReference) && IsTextVisible && IsNormalMode;

    /// <summary>
    /// Bernilai true apabila lapisan konten teks harus ditampilkan pada layar Output.
    /// </summary>
    public bool ShowContentLayer => IsNormalMode && IsTextVisible && !IsStandaloneVideoActive && !IsOverlayVideoVisible;

    /// <summary>
    /// Objek FontFamily WPF berdasarkan <see cref="FontFamilyName"/> yang dipilih.
    /// </summary>
    public System.Windows.Media.FontFamily SelectedFontFamily =>
        new(string.IsNullOrWhiteSpace(FontFamilyName) ? "Segoe UI" : FontFamilyName);

    partial void OnDimmerOpacityChanged(double value)
    {
        double clamped = Math.Clamp(value, 0.0, 0.8);
        if (Math.Abs(clamped - value) > double.Epsilon)
        {
            DimmerOpacity = clamped;
        }
    }

    partial void OnTextAnimationDurationMsChanged(int value)
    {
        int clamped = Math.Clamp(value, 150, 1000);
        if (clamped != value)
        {
            TextAnimationDurationMs = clamped;
        }
    }

    partial void OnBackgroundCrossfadeDurationMsChanged(int value)
    {
        int clamped = Math.Clamp(value, 300, 2500);
        if (clamped != value)
        {
            BackgroundCrossfadeDurationMs = clamped;
        }
    }

    /// <summary>
    /// Menampilkan slide lagu atau ayat Alkitab ke layar Output dan memicu transisi serta animasi kinetik.
    /// </summary>
    public void ShowSlide(SongSlide slide)
    {
        if (slide is null)
        {
            return;
        }

        string nextText = slide.Text ?? string.Empty;
        string nextRef = slide.Reference ?? string.Empty;
        LyricMotionStyle nextMotion = (FollowSlideMotionPreset && slide.MotionStyle.HasValue)
            ? slide.MotionStyle.Value
            : DefaultLyricMotionStyle;

        CurrentText = nextText;
        CurrentReference = nextRef;
        ActiveLyricMotionStyle = nextMotion;
        ActiveMotionPreset = slide.MotionPreset;
        ActiveFontScale = Math.Clamp(slide.FontScale, 0.5, 2.0);
        ActiveAnimationSpeed = Math.Clamp(slide.AnimationSpeed, 0.5, 2.0);
        ActiveTextAlignment = slide.TextAlignment;
        ActiveAccentWordHighlight = slide.AccentWordHighlight;
        IsTextVisible = true;

        KineticRenderVersion++;
        SlideTransitionVersion++;
    }

    /// <summary>
    /// Menerapkan perubahan teks dan pengaturan animasi secara langsung dari editor live tanpa memutus tampilan.
    /// </summary>
    public void ApplyLiveSlideEdit(SongSlide slide)
    {
        if (slide is null)
        {
            return;
        }

        CurrentText = slide.Text ?? string.Empty;
        ActiveMotionPreset = slide.MotionPreset;
        ActiveFontScale = Math.Clamp(slide.FontScale, 0.5, 2.0);
        ActiveAnimationSpeed = Math.Clamp(slide.AnimationSpeed, 0.5, 2.0);
        ActiveTextAlignment = slide.TextAlignment;
        ActiveAccentWordHighlight = slide.AccentWordHighlight;
        KineticRenderVersion++;
    }

    /// <summary>
    /// Mengatur frame video mandiri (Standalone Video Player) atau membersihkannya jika null.
    /// </summary>
    public void SetStandaloneVideoFrame(BitmapSource? frame)
    {
        StandaloneVideoFrame = frame;
        IsStandaloneVideoActive = frame != null;
    }

    /// <summary>
    /// Mengatur frame video overlay transparan (.mov/.webm) atau menyembunyikannya jika null.
    /// </summary>
    public void SetOverlayVideoFrame(BitmapSource? frame)
    {
        OverlayVideoFrame = frame;
        IsOverlayVideoVisible = frame != null;
    }

    /// <summary>
    /// Menerapkan ulang gaya animasi kinetik secara langsung pada teks yang sedang tampil.
    /// </summary>
    public void ForceReapplyKineticStyle(LyricMotionStyle style)
    {
        ActiveLyricMotionStyle = style;
        if (IsTextVisible)
        {
            SlideTransitionVersion++;
        }
    }

    /// <summary>
    /// Menyembunyikan teks dari layar Output tanpa menghapus latar belakang media.
    /// </summary>
    public void ClearText()
    {
        bool changed = IsTextVisible
                       || !string.IsNullOrEmpty(CurrentText)
                       || !string.IsNullOrEmpty(CurrentReference);

        IsTextVisible = false;
        CurrentText = string.Empty;
        CurrentReference = string.Empty;

        if (changed)
        {
            SlideTransitionVersion++;
        }
    }

    /// <summary>
    /// Mengaktifkan atau menonaktifkan mode Layar Hitam (F2).
    /// </summary>
    public void ToggleBlackScreen()
    {
        IsBlackScreen = !IsBlackScreen;
        if (IsBlackScreen)
        {
            IsLogoScreen = false;
        }
    }

    /// <summary>
    /// Mengaktifkan atau menonaktifkan mode Layar Logo Gereja (F3).
    /// </summary>
    public void ToggleLogoScreen()
    {
        IsLogoScreen = !IsLogoScreen;
        if (IsLogoScreen)
        {
            IsBlackScreen = false;
        }
    }

    /// <summary>
    /// Menampilkan teks pengumuman darurat (ticker berjalan) di bagian bawah layar Output.
    /// </summary>
    public void ShowAlert(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        AlertText = text.Trim();
        IsAlertVisible = true;
    }

    /// <summary>
    /// Menutup teks pengumuman darurat yang sedang tampil.
    /// </summary>
    public void CloseAlert()
    {
        IsAlertVisible = false;
    }

    /// <summary>
    /// Menerapkan seluruh pengaturan tampilan dari <see cref="AppSettings"/> ke layar Output.
    /// </summary>
    public void ApplySettings(AppSettings settings)
    {
        if (settings is null)
        {
            return;
        }

        LogoPath = settings.LogoPath ?? string.Empty;
        ChurchName = string.IsNullOrWhiteSpace(settings.ChurchName) ? "Gereja Lokal" : settings.ChurchName;
        DimmerOpacity = Math.Clamp(settings.DimmerOpacity, 0.0, 0.8);
        FontFamilyName = string.IsNullOrWhiteSpace(settings.FontFamilyName) ? "Segoe UI" : settings.FontFamilyName;
        MaxFontSize = settings.MaxFontSize > 0 ? settings.MaxFontSize : 72.0;
        StrokeThickness = Math.Max(0.0, settings.StrokeThickness);
        DropShadowEnabled = settings.DropShadowEnabled;
        AlertSpeed = settings.AlertSpeed > 0 ? settings.AlertSpeed : 120.0;
        TextAnimation = settings.TextAnimation;
        TextAnimationDurationMs = Math.Clamp(settings.TextAnimationDurationMs, 150, 1000);
        BackgroundMotionEnabled = settings.BackgroundMotionEnabled;
        DefaultLyricMotionStyle = settings.DefaultLyricMotionStyle;
        FollowSlideMotionPreset = settings.FollowSlideMotionPreset;
        BackgroundCrossfadeDurationMs = Math.Clamp(settings.BackgroundCrossfadeDurationMs, 300, 2500);

        // Pastikan status keberadaan file logo diperbarui jika file baru saja ditambahkan/diganti
        OnPropertyChanged(nameof(HasLogoImage));
    }

    /// <summary>
    /// Menerapkan frame latar belakang baru ke slot Dual-Layer (0 = Layer A, 1 = Layer B) dan memicu crossfade halus.
    /// Tidak pernah menghapus atau mengedipkan teks yang sedang tampil.
    /// </summary>
    public void ApplyBackgroundLayerTransition(int slotIndex, BitmapSource frame, bool isVideo)
    {
        if (slotIndex == 0)
        {
            BackgroundLayerAFrame = frame;
        }
        else
        {
            BackgroundLayerBFrame = frame;
        }

        IsVideoBackground = isVideo;
        PreviewFrame = frame;
        ActiveBackgroundLayer = slotIndex;
        BackgroundTransitionVersion++;
    }

    /// <summary>
    /// Mengaktifkan gambar statis sebagai latar belakang tanpa menghapus atau mengedipkan teks aktif.
    /// </summary>
    public void SetImageBackground(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath))
        {
            return;
        }

        IsVideoBackground = false;
        BackgroundImagePath = fullPath;
        PreviewFrame = LoadPreviewBitmap(fullPath);
    }

    /// <summary>
    /// Mengaktifkan mode latar belakang video tanpa menghapus atau mengedipkan teks aktif.
    /// </summary>
    public void SetVideoBackground()
    {
        BackgroundImagePath = null;
        IsVideoBackground = true;
    }

    /// <summary>
    /// Menghapus latar belakang media tanpa menghapus teks yang sedang tampil.
    /// </summary>
    public void ClearBackground()
    {
        ActiveBackgroundLayer = -1;
        BackgroundLayerAFrame = null;
        BackgroundLayerBFrame = null;
        IsVideoBackground = false;
        BackgroundImagePath = null;
        PreviewFrame = null;
        BackgroundTransitionVersion++;
    }

    private static BitmapSource? LoadPreviewBitmap(string fullPath)
    {
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(fullPath, UriKind.Absolute);
            bitmap.DecodePixelWidth = 480;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Gagal memuat pratinjau gambar latar '{fullPath}'.", ex);
            return null;
        }
    }
}
