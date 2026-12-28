#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using ChurchStage.Data;
using ChurchStage.Models;
using ChurchStage.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ChurchStage.ViewModels;

/// <summary>
/// Pembungkus satu slide pada kisi slide (Slide Grid) untuk menandai slide yang sedang tayang (Live).
/// </summary>
public partial class SlideItemViewModel : ObservableObject
{
    /// <summary>
    /// Data slide asli (lagu atau ayat Alkitab).
    /// </summary>
    public SongSlide Slide { get; }

    [ObservableProperty]
    private bool isActive;

    public SlideItemViewModel(SongSlide slide)
    {
        Slide = slide ?? throw new ArgumentNullException(nameof(slide));
    }

    public int Index => Slide.Index;
    public int DisplayNumber => Slide.Index + 1;
    public string Label => Slide.Label;
    public string Text => Slide.Text;
    public string Reference => Slide.Reference;
    public string MotionBadge => Slide.MotionBadge;

    /// <summary>
    /// Memicu pembaruan binding UI setelah properti slide diubah dari editor live.
    /// </summary>
    public void RefreshDisplay()
    {
        OnPropertyChanged(nameof(Slide));
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(Reference));
        OnPropertyChanged(nameof(MotionBadge));
    }
}

/// <summary>
/// Opsi pilihan animasi transisi teks beserta label tampilan Bahasa Indonesia.
/// </summary>
public record TextAnimationOption(TextAnimationType Value, string DisplayName);

/// <summary>
/// Opsi pilihan gaya tipografi kinetik (otomatis mengikuti preset slide atau paksa gaya tertentu).
/// </summary>
public record LyricMotionOption(LyricMotionStyle? OverrideStyle, string DisplayName);

/// <summary>
/// ViewModel utama untuk jendela kontrol operator (MainWindow).
/// Mengkoordinasikan perpustakaan Lagu, Alkitab, Media, Setlist, kisi slide, pratinjau langsung,
/// kontrol tampilan proyektor, serta pintasan papan ketik.
/// </summary>
public partial class MainViewModel : ObservableObject, IDisposable
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp"
    };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mov", ".avi", ".mkv", ".wmv", ".webm"
    };

    private readonly DatabaseContext _db;
    private readonly BibleXmlImporter _bibleImporter;
    private readonly SongParserService _songParser;
    private readonly BibleSearchService _bibleSearch;
    private readonly SetlistService _setlistService;
    private readonly DisplayManagerService _displayManager;
    private readonly VideoPlayerService _videoPlayer;
    private readonly HotkeyService _hotkeyService;

    private CancellationTokenSource? _songSearchCts;
    private CancellationTokenSource? _saveSettingsCts;
    private bool _isLoadingSettings;
    private bool _suppressSetlistSelectionLoad;
    private bool _isUpdatingTimeFromPlayer;
    private bool _isSyncingEditor;
    private string? _lastRequestedImagePath;
    private bool _disposed;

    /// <summary>
    /// ViewModel layar Output proyektor (digunakan juga untuk Live Preview).
    /// </summary>
    public OutputViewModel Output { get; }

    /// <summary>
    /// ViewModel layar panggung (Stage Display).
    /// </summary>
    public StageViewModel Stage { get; }

    /// <summary>
    /// Pengaturan aplikasi aktif saat ini.
    /// </summary>
    public AppSettings CurrentSettings { get; private set; } = new();

    /// <summary>
    /// Daftar font sistem umum yang tersedia untuk teks proyeksi.
    /// </summary>
    public List<string> AvailableFonts { get; } = new()
    {
        "Segoe UI",
        "Arial",
        "Calibri",
        "Verdana",
        "Tahoma",
        "Trebuchet MS",
        "Georgia",
        "Cambria",
        "Bahnschrift",
        "Franklin Gothic Medium",
        "Impact",
        "Consolas"
    };

    /// <summary>
    /// Daftar gaya animasi transisi teks yang tersedia untuk layar proyeksi.
    /// </summary>
    public List<TextAnimationOption> AvailableTextAnimations { get; } = new()
    {
        new(TextAnimationType.SlideUp, "Slide Naik + Fade (Populer)"),
        new(TextAnimationType.Crossfade, "Crossfade (Halus)"),
        new(TextAnimationType.ZoomIn, "Zoom Masuk (Sinematik)"),
        new(TextAnimationType.BlurReveal, "Blur ke Tajam (Elegan)"),
        new(TextAnimationType.SlideDown, "Slide Turun + Fade"),
        new(TextAnimationType.SlideLeft, "Geser Kiri + Fade")
    };

    /// <summary>
    /// Daftar opsi gaya tipografi kinetik untuk teks lirik pada layar proyeksi.
    /// </summary>
    public List<LyricMotionOption> AvailableLyricMotions { get; } = new()
    {
        new(null, "Otomatis (Ikuti Preset Slide)"),
        new(LyricMotionStyle.KineticZoomDrift, "Kinetic Zoom Drift"),
        new(LyricMotionStyle.DynamicTrackingExpand, "Dynamic Tracking Expand"),
        new(LyricMotionStyle.WordEmphasisSplit, "Word Emphasis Split"),
        new(LyricMotionStyle.BeatPulseFloat, "Beat Pulse Float"),
        new(LyricMotionStyle.None, "Klasik / Statis")
    };

    /// <summary>
    /// Daftar preset animasi kinetik untuk editor lirik live per slide.
    /// </summary>
    public List<KineticMotionPreset> AvailableKineticPresets { get; } = new()
    {
        KineticMotionPreset.EditorialKinetic,
        KineticMotionPreset.BeatPunch,
        KineticMotionPreset.CleanWorship,
        KineticMotionPreset.StaticClassic
    };

    /// <summary>
    /// Daftar opsi perataan teks horizontal untuk editor lirik live per slide.
    /// </summary>
    public List<System.Windows.TextAlignment> AvailableTextAlignments { get; } = new()
    {
        System.Windows.TextAlignment.Left,
        System.Windows.TextAlignment.Center,
        System.Windows.TextAlignment.Right
    };

    /// <summary>
    /// Daftar mode pemutaran video overlay transparan.
    /// </summary>
    public List<OverlayPlaybackMode> AvailableOverlayPlaybackModes { get; } = new()
    {
        OverlayPlaybackMode.StopAtEnd,
        OverlayPlaybackMode.Loop
    };

    /// <summary>
    /// Daftar perilaku akhir frame untuk video overlay transparan.
    /// </summary>
    public List<OverlayEndBehavior> AvailableOverlayEndBehaviors { get; } = new()
    {
        OverlayEndBehavior.HoldLastFrame,
        OverlayEndBehavior.ClearAfterLastFrame
    };

    /// <summary>
    /// Dipicu ketika pengguna menekan Escape saat tidak ada Alert/Black/Logo agar OutputWindow keluar dari mode layar penuh.
    /// </summary>
    public event Action? RequestExitOutputFullscreen;

    /// <summary>
    /// Dipicu ketika pengaturan aplikasi disimpan agar jendela Output/Stage dapat memposisikan ulang monitor.
    /// </summary>
    public event Action<AppSettings>? SettingsChanged;

    /// <summary>
    /// Dipicu ketika operator mengaktifkan atau menonaktifkan jendela Stage Display.
    /// </summary>
    public event Action<bool>? RequestToggleStageWindow;

    // --- Tab & Perpustakaan Lagu ---

    [ObservableProperty]
    private int selectedLibraryTabIndex;

    [ObservableProperty]
    private string songSearchQuery = string.Empty;

    public ObservableCollection<Song> FilteredSongs { get; } = new();

    [ObservableProperty]
    private Song? selectedSong;

    // --- Perpustakaan Alkitab ---

    [ObservableProperty]
    private string bibleSearchQuery = string.Empty;

    public ObservableCollection<BibleVersion> BibleVersions { get; } = new();

    [ObservableProperty]
    private BibleVersion? selectedBibleVersion;

    [ObservableProperty]
    private string bibleErrorMessage = string.Empty;

    [ObservableProperty]
    private string lastBibleReference = string.Empty;

    [ObservableProperty]
    private bool isImportingBible;

    [ObservableProperty]
    private string bibleImportProgressText = string.Empty;

    // --- Perpustakaan Media ---

    public ObservableCollection<MediaItem> MediaItems { get; } = new();

    [ObservableProperty]
    private MediaItem? selectedMediaItem;

    // --- Daftar Ibadah (Setlist) ---

    public ObservableCollection<SetlistItem> SetlistItems { get; } = new();

    [ObservableProperty]
    private SetlistItem? selectedSetlistItem;

    // --- Kisi Slide (Slide Grid) ---

    public ObservableCollection<SlideItemViewModel> CurrentSlides { get; } = new();

    [ObservableProperty]
    private int activeSlideIndex = -1;

    [ObservableProperty]
    private string currentContentTitle = string.Empty;

    // --- Panel Kontrol Kanan (Alert & Tampilan) ---

    [ObservableProperty]
    private string alertInputText = string.Empty;

    [ObservableProperty]
    private double alertSpeed = 120.0;

    [ObservableProperty]
    private double dimmerOpacity = 0.35;

    [ObservableProperty]
    private string selectedFontFamily = "Segoe UI";

    [ObservableProperty]
    private double maxFontSize = 72.0;

    [ObservableProperty]
    private double strokeThickness = 3.0;

    [ObservableProperty]
    private bool dropShadowEnabled = true;

    [ObservableProperty]
    private TextAnimationOption? selectedTextAnimation;

    [ObservableProperty]
    private int textAnimationDurationMs = 450;

    [ObservableProperty]
    private bool backgroundMotionEnabled = true;

    [ObservableProperty]
    private LyricMotionOption? selectedLyricMotion;

    [ObservableProperty]
    private int backgroundCrossfadeDurationMs = 1000;

    // --- Pemutar Video Mandiri (Standalone Video Player) ---

    public ObservableCollection<VideoPlaylistItem> VideoPlaylist { get; } = new();

    [ObservableProperty]
    private VideoPlaylistItem? selectedPlaylistVideo;

    [ObservableProperty]
    private bool isStandaloneVideoActive;

    [ObservableProperty]
    private bool isStandalonePlaying;

    [ObservableProperty]
    private double standalonePosition;

    [ObservableProperty]
    private string standaloneTimeDisplay = "00:00 / 00:00";

    [ObservableProperty]
    private string standaloneRemainingDisplay = "-00:00";

    [ObservableProperty]
    private int standaloneVolume = 85;

    [ObservableProperty]
    private bool isStandaloneMuted;

    [ObservableProperty]
    private bool isStandaloneLooping;

    [ObservableProperty]
    private string standalonePlayPauseLabel = "▶ Putar";

    // --- Video Lirik Transparan Langsung (Overlay Videos) ---

    public ObservableCollection<VideoPlaylistItem> OverlayVideos { get; } = new();

    [ObservableProperty]
    private VideoPlaylistItem? selectedOverlayVideo;

    // --- Editor Lirik & Motion Live (Per Slide) ---

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEditingSlide))]
    private SlideItemViewModel? editingSlide;

    /// <summary>
    /// Bernilai true apabila terdapat slide aktif yang sedang diedit di editor live.
    /// </summary>
    public bool HasEditingSlide => EditingSlide != null;

    [ObservableProperty]
    private string liveSlideText = string.Empty;

    [ObservableProperty]
    private KineticMotionPreset liveMotionPreset = KineticMotionPreset.EditorialKinetic;

    [ObservableProperty]
    private double liveFontScale = 1.0;

    [ObservableProperty]
    private double liveAnimationSpeed = 1.0;

    [ObservableProperty]
    private System.Windows.TextAlignment liveTextAlignment = System.Windows.TextAlignment.Center;

    [ObservableProperty]
    private bool liveAccentWordHighlight = true;

    [ObservableProperty]
    private string liveOverlayVideoName = "Belum ada video transparan";

    [ObservableProperty]
    private OverlayPlaybackMode liveOverlayPlaybackMode = OverlayPlaybackMode.StopAtEnd;

    [ObservableProperty]
    private OverlayEndBehavior liveOverlayEndBehavior = OverlayEndBehavior.HoldLastFrame;

    [ObservableProperty]
    private double liveOverlayPlaybackSpeed = 1.0;

    [ObservableProperty]
    private bool liveOverlayMuteAudio = true;

    // --- Status & Stage ---

    [ObservableProperty]
    private string statusMessage = "Memuat data aplikasi...";

    [ObservableProperty]
    private bool isStageWindowOpen;

    public MainViewModel(
        DatabaseContext db,
        BibleXmlImporter bibleImporter,
        SongParserService songParser,
        BibleSearchService bibleSearch,
        SetlistService setlistService,
        DisplayManagerService displayManager,
        VideoPlayerService videoPlayer,
        HotkeyService hotkeyService,
        OutputViewModel outputViewModel,
        StageViewModel stageViewModel)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _bibleImporter = bibleImporter ?? throw new ArgumentNullException(nameof(bibleImporter));
        _songParser = songParser ?? throw new ArgumentNullException(nameof(songParser));
        _bibleSearch = bibleSearch ?? throw new ArgumentNullException(nameof(bibleSearch));
        _setlistService = setlistService ?? throw new ArgumentNullException(nameof(setlistService));
        _displayManager = displayManager ?? throw new ArgumentNullException(nameof(displayManager));
        _videoPlayer = videoPlayer ?? throw new ArgumentNullException(nameof(videoPlayer));
        _hotkeyService = hotkeyService ?? throw new ArgumentNullException(nameof(hotkeyService));
        Output = outputViewModel ?? throw new ArgumentNullException(nameof(outputViewModel));
        Stage = stageViewModel ?? throw new ArgumentNullException(nameof(stageViewModel));

        _videoPlayer.BackgroundLayerReady += OnBackgroundLayerReady;
        _videoPlayer.StandaloneFrameReady += OnStandaloneFrameReady;
        _videoPlayer.StandaloneTimeChanged += OnStandaloneTimeChanged;
        _videoPlayer.StandaloneEnded += OnStandaloneEnded;
        _videoPlayer.OverlayVideoFrameReady += OnOverlayVideoFrameReady;
        _videoPlayer.ErrorOccurred += OnVideoErrorOccurred;
        _displayManager.DisplaysChanged += OnDisplaysChanged;

        _isLoadingSettings = true;
        SelectedTextAnimation = AvailableTextAnimations[0];
        SelectedLyricMotion = AvailableLyricMotions[0];
        _isLoadingSettings = false;
    }

    /// <summary>
    /// Memuat pengaturan, perpustakaan lagu, versi Alkitab, media beserta thumbnail,
    /// serta memulai pemantauan folder media secara asinkron.
    /// </summary>
    public async Task InitializeAsync()
    {
        try
        {
            // 1. Muat pengaturan aplikasi dan terapkan ke panel kontrol serta OutputViewModel
            CurrentSettings = await _db.LoadSettingsAsync();
            SyncControlsFromSettings(CurrentSettings);
            Output.ApplySettings(CurrentSettings);

            // 2. Muat perpustakaan lagu dan versi Alkitab
            await ReloadSongsAsync(SongSearchQuery);
            await ReloadBibleVersionsAsync();

            // 3. Salin background bawaan (Assets/Media) lalu muat media & video lirik transparan
            _videoPlayer.SeedBundledMedia();
            LoadOverlayVideos();
            await LoadAndScanMediaLibraryAsync();

            // 4. Mulai pemantauan perubahan folder Media secara otomatis
            _videoPlayer.StartWatchingMediaFolder(OnMediaFileAdded, OnMediaFileRemoved);

            // 5. Periksa jumlah monitor yang tersedia
            UpdateMonitorStatusMessage();
        }
        catch (Exception ex)
        {
            AppLogger.Error("Gagal menginisialisasi MainViewModel.", ex);
            StatusMessage = $"Terjadi kesalahan saat memuat data: {ex.Message}";
        }
    }

    private void UpdateMonitorStatusMessage()
    {
        if (_displayManager.IsSingleMonitor)
        {
            StatusMessage = "Mode 1 Monitor terdeteksi — jendela Output ditampilkan dalam mode jendela biasa. Hubungkan proyektor untuk tampilan layar penuh otomatis.";
        }
        else
        {
            StatusMessage = "Siap digunakan. Klik slide untuk menayangkan langsung ke proyektor.";
        }
    }

    private void SyncControlsFromSettings(AppSettings settings)
    {
        _isLoadingSettings = true;
        try
        {
            DimmerOpacity = Math.Clamp(settings.DimmerOpacity, 0.0, 0.8);
            SelectedFontFamily = string.IsNullOrWhiteSpace(settings.FontFamilyName) ? "Segoe UI" : settings.FontFamilyName;
            if (!AvailableFonts.Contains(SelectedFontFamily, StringComparer.OrdinalIgnoreCase))
            {
                AvailableFonts.Insert(0, SelectedFontFamily);
            }

            MaxFontSize = settings.MaxFontSize > 0 ? settings.MaxFontSize : 72.0;
            StrokeThickness = Math.Max(0.0, settings.StrokeThickness);
            DropShadowEnabled = settings.DropShadowEnabled;
            AlertSpeed = settings.AlertSpeed > 0 ? settings.AlertSpeed : 120.0;
            SelectedTextAnimation = AvailableTextAnimations.FirstOrDefault(a => a.Value == settings.TextAnimation)
                                    ?? AvailableTextAnimations[0];
            TextAnimationDurationMs = Math.Clamp(settings.TextAnimationDurationMs, 150, 1000);
            BackgroundMotionEnabled = settings.BackgroundMotionEnabled;
            BackgroundCrossfadeDurationMs = Math.Clamp(settings.BackgroundCrossfadeDurationMs, 300, 2500);
            SelectedLyricMotion = settings.FollowSlideMotionPreset
                ? AvailableLyricMotions[0]
                : (AvailableLyricMotions.FirstOrDefault(m => m.OverrideStyle == settings.DefaultLyricMotionStyle)
                   ?? AvailableLyricMotions[0]);
        }
        finally
        {
            _isLoadingSettings = false;
        }
    }

    // --- Perubahan Properti Tampilan & Debounce Penyimpanan ---

    partial void OnDimmerOpacityChanged(double value)
    {
        double clamped = Math.Clamp(value, 0.0, 0.8);
        Output.DimmerOpacity = clamped;
        CurrentSettings.DimmerOpacity = clamped;
        ScheduleSettingsSave();
    }

    partial void OnSelectedFontFamilyChanged(string value)
    {
        string font = string.IsNullOrWhiteSpace(value) ? "Segoe UI" : value;
        Output.FontFamilyName = font;
        CurrentSettings.FontFamilyName = font;
        ScheduleSettingsSave();
    }

    partial void OnMaxFontSizeChanged(double value)
    {
        double size = Math.Clamp(value, 24.0, 140.0);
        Output.MaxFontSize = size;
        CurrentSettings.MaxFontSize = size;
        ScheduleSettingsSave();
    }

    partial void OnStrokeThicknessChanged(double value)
    {
        double thickness = Math.Clamp(value, 0.0, 10.0);
        Output.StrokeThickness = thickness;
        CurrentSettings.StrokeThickness = thickness;
        ScheduleSettingsSave();
    }

    partial void OnDropShadowEnabledChanged(bool value)
    {
        Output.DropShadowEnabled = value;
        CurrentSettings.DropShadowEnabled = value;
        ScheduleSettingsSave();
    }

    partial void OnAlertSpeedChanged(double value)
    {
        double speed = Math.Clamp(value, 30.0, 400.0);
        Output.AlertSpeed = speed;
        CurrentSettings.AlertSpeed = speed;
        ScheduleSettingsSave();
    }

    partial void OnSelectedTextAnimationChanged(TextAnimationOption? value)
    {
        if (value is null)
        {
            return;
        }

        Output.TextAnimation = value.Value;
        CurrentSettings.TextAnimation = value.Value;
        ScheduleSettingsSave();
    }

    partial void OnTextAnimationDurationMsChanged(int value)
    {
        int clamped = Math.Clamp(value, 150, 1000);
        Output.TextAnimationDurationMs = clamped;
        CurrentSettings.TextAnimationDurationMs = clamped;
        ScheduleSettingsSave();
    }

    partial void OnBackgroundMotionEnabledChanged(bool value)
    {
        Output.BackgroundMotionEnabled = value;
        CurrentSettings.BackgroundMotionEnabled = value;
        ScheduleSettingsSave();
    }

    partial void OnSelectedLyricMotionChanged(LyricMotionOption? value)
    {
        if (value is null)
        {
            return;
        }

        if (value.OverrideStyle is null)
        {
            Output.FollowSlideMotionPreset = true;
            CurrentSettings.FollowSlideMotionPreset = true;

            if (!_isLoadingSettings)
            {
                LyricMotionStyle effectiveStyle =
                    (ActiveSlideIndex >= 0 && ActiveSlideIndex < CurrentSlides.Count && CurrentSlides[ActiveSlideIndex].Slide.MotionStyle.HasValue)
                        ? CurrentSlides[ActiveSlideIndex].Slide.MotionStyle!.Value
                        : CurrentSettings.DefaultLyricMotionStyle;

                Output.ForceReapplyKineticStyle(effectiveStyle);
            }
        }
        else
        {
            LyricMotionStyle chosen = value.OverrideStyle.Value;
            Output.FollowSlideMotionPreset = false;
            Output.DefaultLyricMotionStyle = chosen;
            CurrentSettings.FollowSlideMotionPreset = false;
            CurrentSettings.DefaultLyricMotionStyle = chosen;

            if (!_isLoadingSettings)
            {
                Output.ForceReapplyKineticStyle(chosen);
            }
        }

        ScheduleSettingsSave();
    }

    partial void OnBackgroundCrossfadeDurationMsChanged(int value)
    {
        int clamped = Math.Clamp(value, 300, 2500);
        Output.BackgroundCrossfadeDurationMs = clamped;
        CurrentSettings.BackgroundCrossfadeDurationMs = clamped;
        ScheduleSettingsSave();
    }

    partial void OnIsStageWindowOpenChanged(bool value)
    {
        RequestToggleStageWindow?.Invoke(value);
    }

    private void ScheduleSettingsSave()
    {
        if (_isLoadingSettings || _disposed)
        {
            return;
        }

        _saveSettingsCts?.Cancel();
        _saveSettingsCts?.Dispose();
        var cts = new CancellationTokenSource();
        _saveSettingsCts = cts;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(350, cts.Token);
                await _db.SaveSettingsAsync(CurrentSettings);
            }
            catch (OperationCanceledException)
            {
                // Dibatalkan karena ada perubahan baru dalam rentang debounce
            }
            catch (Exception ex)
            {
                AppLogger.Error("Gagal menyimpan pengaturan tampilan secara otomatis.", ex);
            }
        });
    }

    /// <summary>
    /// Menerapkan dan menyimpan pengaturan dari jendela Settings, lalu memberi tahu jendela layar untuk reposisi.
    /// </summary>
    public async Task ApplyAndSaveSettingsAsync(AppSettings updated)
    {
        if (updated is null)
        {
            return;
        }

        CurrentSettings = updated;
        SyncControlsFromSettings(updated);
        Output.ApplySettings(updated);

        try
        {
            await _db.SaveSettingsAsync(updated);
            SettingsChanged?.Invoke(updated);
            StatusMessage = "Pengaturan berhasil disimpan.";
        }
        catch (Exception ex)
        {
            AppLogger.Error("Gagal menyimpan pengaturan aplikasi.", ex);
            StatusMessage = $"Gagal menyimpan pengaturan: {ex.Message}";
        }
    }

    // --- Pencarian & CRUD Lagu ---

    partial void OnSongSearchQueryChanged(string value)
    {
        _songSearchCts?.Cancel();
        _songSearchCts?.Dispose();
        var cts = new CancellationTokenSource();
        _songSearchCts = cts;

        _ = DebouncedSearchSongsAsync(value, cts.Token);
    }

    private async Task DebouncedSearchSongsAsync(string query, CancellationToken token)
    {
        try
        {
            await Task.Delay(150, token);
            if (token.IsCancellationRequested)
            {
                return;
            }

            await ReloadSongsAsync(query);
        }
        catch (OperationCanceledException)
        {
            // Pencarian sebelumnya dibatalkan saat pengguna masih mengetik
        }
        catch (Exception ex)
        {
            AppLogger.Error("Gagal melakukan pencarian lagu.", ex);
        }
    }

    private async Task ReloadSongsAsync(string query)
    {
        List<Song> songs = string.IsNullOrWhiteSpace(query)
            ? await _db.GetAllSongsAsync()
            : await _db.SearchSongsAsync(query.Trim());

        RunOnUiThread(() =>
        {
            FilteredSongs.Clear();
            foreach (Song song in songs)
            {
                FilteredSongs.Add(song);
            }
        });
    }

    /// <summary>
    /// Memuat daftar slide dari sebuah lagu ke dalam Slide Grid tanpa langsung menayangkannya.
    /// </summary>
    public void SelectSong(Song song)
    {
        if (song is null)
        {
            return;
        }

        SelectedSong = song;
        List<SongSlide> slides = _songParser.ParseLyrics(song.Lyrics, CurrentSettings.MaxLinesPerSlide);
        foreach (SongSlide slide in slides)
        {
            slide.Reference = song.Title;
        }

        LoadSlidesIntoGrid(slides, song.Title);
        StatusMessage = $"Lagu dimuat: {song.Title} ({slides.Count} slide).";
    }

    /// <summary>
    /// Menyimpan lagu baru atau memperbarui lagu yang sudah ada di database.
    /// </summary>
    public async Task SaveSongAsync(Song song)
    {
        if (song is null)
        {
            return;
        }

        try
        {
            if (song.Id <= 0)
            {
                song.Id = await _db.AddSongAsync(song);
                StatusMessage = $"Lagu baru \"{song.Title}\" berhasil ditambahkan.";
            }
            else
            {
                await _db.UpdateSongAsync(song);
                StatusMessage = $"Lagu \"{song.Title}\" berhasil diperbarui.";
            }

            await ReloadSongsAsync(SongSearchQuery);
            SelectSong(song);
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Gagal menyimpan lagu '{song.Title}'.", ex);
            StatusMessage = $"Gagal menyimpan lagu: {ex.Message}";
        }
    }

    /// <summary>
    /// Menghapus lagu dari database dan memperbarui daftar perpustakaan lagu.
    /// </summary>
    public async Task DeleteSongAsync(Song song)
    {
        if (song is null || song.Id <= 0)
        {
            return;
        }

        try
        {
            await _db.DeleteSongAsync(song.Id);
            if (SelectedSong?.Id == song.Id)
            {
                SelectedSong = null;
            }

            await ReloadSongsAsync(SongSearchQuery);
            StatusMessage = $"Lagu \"{song.Title}\" berhasil dihapus.";
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Gagal menghapus lagu '{song.Title}'.", ex);
            StatusMessage = $"Gagal menghapus lagu: {ex.Message}";
        }
    }

    // --- Pencarian & Impor Alkitab ---

    private async Task ReloadBibleVersionsAsync()
    {
        List<BibleVersion> versions = await _db.GetBibleVersionsAsync();
        string? previousCode = SelectedBibleVersion?.Code;

        RunOnUiThread(() =>
        {
            BibleVersions.Clear();
            foreach (BibleVersion version in versions)
            {
                BibleVersions.Add(version);
            }

            SelectedBibleVersion = versions.FirstOrDefault(v =>
                                       string.Equals(v.Code, previousCode, StringComparison.OrdinalIgnoreCase))
                                   ?? versions.FirstOrDefault();
        });
    }

    [RelayCommand]
    private async Task SearchBibleAsync()
    {
        BibleErrorMessage = string.Empty;

        string? versionCode = SelectedBibleVersion?.Code;
        BibleSearchResult result = await _bibleSearch.SearchAsync(
            _db,
            BibleSearchQuery,
            versionCode,
            CurrentSettings.MaxCharsPerBibleSlide);

        if (!result.Success)
        {
            BibleErrorMessage = result.ErrorMessage ?? "Ayat Alkitab tidak ditemukan.";
            StatusMessage = BibleErrorMessage;
            return;
        }

        LastBibleReference = result.NormalizedReference;
        LoadSlidesIntoGrid(result.Slides, result.NormalizedReference);
        StatusMessage = $"Alkitab dimuat: {result.NormalizedReference} ({result.Slides.Count} slide).";
    }

    /// <summary>
    /// Mengimpor file XML Alkitab (Zefania atau OSIS) secara asinkron dengan laporan progres.
    /// </summary>
    public async Task ImportBibleXmlAsync(string xmlPath, string? code, string? name)
    {
        if (string.IsNullOrWhiteSpace(xmlPath) || !File.Exists(xmlPath))
        {
            StatusMessage = "File XML Alkitab tidak ditemukan.";
            return;
        }

        IsImportingBible = true;
        BibleImportProgressText = "Memulai impor Alkitab XML...";
        BibleErrorMessage = string.Empty;

        try
        {
            var progress = new Progress<BibleImportProgress>(p =>
            {
                BibleImportProgressText = $"{p.StatusMessage} ({p.VersesImported:N0} ayat)";
            });

            BibleImportResult result = await _bibleImporter.ImportAsync(xmlPath, code, name, progress);
            if (result.Success)
            {
                await ReloadBibleVersionsAsync();
                BibleVersion? importedVersion = BibleVersions.FirstOrDefault(v => v.Id == result.VersionId);
                if (importedVersion is not null)
                {
                    SelectedBibleVersion = importedVersion;
                }

                BibleImportProgressText = result.Message;
                StatusMessage = $"Impor Alkitab selesai: {result.BooksImported} kitab, {result.VersesImported:N0} ayat.";
            }
            else
            {
                BibleErrorMessage = result.Message;
                BibleImportProgressText = result.Message;
                StatusMessage = $"Impor Alkitab gagal: {result.Message}";
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Gagal mengimpor XML Alkitab dari '{xmlPath}'.", ex);
            BibleErrorMessage = $"Gagal mengimpor XML Alkitab: {ex.Message}";
            StatusMessage = BibleErrorMessage;
        }
        finally
        {
            IsImportingBible = false;
        }
    }

    // --- Perpustakaan Media & Latar Belakang ---

    private async Task LoadAndScanMediaLibraryAsync()
    {
        AppLogger.EnsureDirectories();

        // Muat item media yang sudah tercatat di DB
        List<MediaItem> dbItems = await _db.GetAllMediaItemsAsync();
        var knownPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var validItems = new List<MediaItem>();

        foreach (MediaItem item in dbItems)
        {
            string fullPath = _videoPlayer.ResolveMediaPath(item.Path);
            if (!string.IsNullOrWhiteSpace(fullPath))
            {
                knownPaths.Add(fullPath);
            }

            validItems.Add(item);
        }

        // Pindai folder Media lokal untuk file baru yang belum tercatat di DB (lewati folder Overlays)
        if (Directory.Exists(AppLogger.MediaDirectory))
        {
            string overlayDir = Path.GetFullPath(_videoPlayer.OverlayMediaDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;

            IEnumerable<string> files = Directory.EnumerateFiles(AppLogger.MediaDirectory, "*.*", SearchOption.AllDirectories);
            foreach (string filePath in files)
            {
                if (!TryGetMediaType(filePath, out MediaType mediaType))
                {
                    continue;
                }

                string normalized = Path.GetFullPath(filePath);
                if (normalized.StartsWith(overlayDir, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (knownPaths.Contains(normalized))
                {
                    continue;
                }

                var newItem = new MediaItem
                {
                    Name = Path.GetFileNameWithoutExtension(normalized),
                    Path = _videoPlayer.ToStoredMediaPath(normalized),
                    Type = mediaType,
                    ThumbnailPath = string.Empty,
                    AddedAt = DateTime.UtcNow
                };

                newItem.Id = await _db.UpsertMediaItemAsync(newItem);
                knownPaths.Add(normalized);
                validItems.Add(newItem);
            }
        }

        RunOnUiThread(() =>
        {
            MediaItems.Clear();
            foreach (MediaItem item in validItems)
            {
                MediaItems.Add(item);
            }
        });

        // Buat thumbnail secara asinkron di latar belakang untuk item yang belum memiliki thumbnail
        _ = GenerateMissingThumbnailsAsync(validItems);
    }

    private async Task GenerateMissingThumbnailsAsync(List<MediaItem> items)
    {
        foreach (MediaItem item in items)
        {
            if (_disposed)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(item.ThumbnailPath) && File.Exists(item.ThumbnailPath))
            {
                continue;
            }

            string fullPath = _videoPlayer.ResolveMediaPath(item.Path);
            if (!File.Exists(fullPath))
            {
                continue;
            }

            string thumbPath = await _videoPlayer.GenerateThumbnailAsync(fullPath, item.Type);
            if (string.IsNullOrWhiteSpace(thumbPath))
            {
                continue;
            }

            item.ThumbnailPath = thumbPath;
            await _db.UpsertMediaItemAsync(item);

            RunOnUiThread(() =>
            {
                int index = MediaItems.IndexOf(item);
                if (index >= 0)
                {
                    // Segarkan binding item pada daftar media agar thumbnail langsung tampil
                    MediaItems[index] = new MediaItem
                    {
                        Id = item.Id,
                        Name = item.Name,
                        Path = item.Path,
                        Type = item.Type,
                        ThumbnailPath = thumbPath,
                        AddedAt = item.AddedAt
                    };
                }
            });
        }
    }

    /// <summary>
    /// Mengimpor satu atau beberapa file gambar/video ke perpustakaan media.
    /// File disalin ke folder Media aplikasi, dibuatkan thumbnail, dan disimpan ke database.
    /// </summary>
    public async Task ImportMediaFilesAsync(string[] filePaths)
    {
        if (filePaths is null || filePaths.Length == 0)
        {
            return;
        }

        AppLogger.EnsureDirectories();
        int importedCount = 0;

        foreach (string sourcePath in filePaths)
        {
            if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            {
                continue;
            }

            if (!TryGetMediaType(sourcePath, out MediaType mediaType))
            {
                continue;
            }

            try
            {
                string targetFullPath = CopyToMediaDirectoryIfNeeded(sourcePath);
                string storedPath = _videoPlayer.ToStoredMediaPath(targetFullPath);
                string thumbPath = await _videoPlayer.GenerateThumbnailAsync(targetFullPath, mediaType);

                var item = new MediaItem
                {
                    Name = Path.GetFileNameWithoutExtension(targetFullPath),
                    Path = storedPath,
                    Type = mediaType,
                    ThumbnailPath = thumbPath,
                    AddedAt = DateTime.UtcNow
                };

                item.Id = await _db.UpsertMediaItemAsync(item);
                UpsertMediaItemInCollection(item);
                importedCount++;
            }
            catch (Exception ex)
            {
                AppLogger.Error($"Gagal mengimpor file media '{sourcePath}'.", ex);
            }
        }

        StatusMessage = importedCount > 0
            ? $"{importedCount} file media berhasil ditambahkan ke perpustakaan."
            : "Tidak ada file media valid yang diimpor.";
    }

    private static string CopyToMediaDirectoryIfNeeded(string sourcePath)
    {
        string normalizedSource = Path.GetFullPath(sourcePath);
        string mediaDir = Path.GetFullPath(AppLogger.MediaDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        if (normalizedSource.StartsWith(mediaDir, StringComparison.OrdinalIgnoreCase))
        {
            return normalizedSource;
        }

        string fileName = Path.GetFileName(normalizedSource);
        string destPath = Path.Combine(AppLogger.MediaDirectory, fileName);

        if (File.Exists(destPath))
        {
            string baseName = Path.GetFileNameWithoutExtension(fileName);
            string ext = Path.GetExtension(fileName);
            int counter = 1;
            while (File.Exists(destPath))
            {
                destPath = Path.Combine(AppLogger.MediaDirectory, $"{baseName}_{counter}{ext}");
                counter++;
            }
        }

        File.Copy(normalizedSource, destPath, overwrite: false);
        return destPath;
    }

    private void OnMediaFileAdded(string fullPath)
    {
        if (_disposed || !TryGetMediaType(fullPath, out MediaType mediaType))
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                // Beri jeda singkat agar proses penyalinan file selesai sebelum dibaca
                await Task.Delay(350);
                if (!File.Exists(fullPath))
                {
                    return;
                }

                string storedPath = _videoPlayer.ToStoredMediaPath(fullPath);
                string thumbPath = await _videoPlayer.GenerateThumbnailAsync(fullPath, mediaType);

                var item = new MediaItem
                {
                    Name = Path.GetFileNameWithoutExtension(fullPath),
                    Path = storedPath,
                    Type = mediaType,
                    ThumbnailPath = thumbPath,
                    AddedAt = DateTime.UtcNow
                };

                item.Id = await _db.UpsertMediaItemAsync(item);
                UpsertMediaItemInCollection(item);
            }
            catch (Exception ex)
            {
                AppLogger.Error($"Gagal memproses file media baru '{fullPath}'.", ex);
            }
        });
    }

    private void OnMediaFileRemoved(string fullPath)
    {
        if (_disposed)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                string storedPath = _videoPlayer.ToStoredMediaPath(fullPath);
                await _db.DeleteMediaItemByPathAsync(storedPath);
                await _db.DeleteMediaItemByPathAsync(fullPath);

                RunOnUiThread(() =>
                {
                    MediaItem? match = MediaItems.FirstOrDefault(m =>
                        string.Equals(_videoPlayer.ResolveMediaPath(m.Path), fullPath, StringComparison.OrdinalIgnoreCase));
                    if (match is not null)
                    {
                        MediaItems.Remove(match);
                    }
                });
            }
            catch (Exception ex)
            {
                AppLogger.Error($"Gagal menghapus catatan media '{fullPath}'.", ex);
            }
        });
    }

    private void UpsertMediaItemInCollection(MediaItem item)
    {
        RunOnUiThread(() =>
        {
            string resolvedNew = _videoPlayer.ResolveMediaPath(item.Path);
            int existingIndex = -1;
            for (int i = 0; i < MediaItems.Count; i++)
            {
                if (string.Equals(_videoPlayer.ResolveMediaPath(MediaItems[i].Path), resolvedNew, StringComparison.OrdinalIgnoreCase))
                {
                    existingIndex = i;
                    break;
                }
            }

            if (existingIndex >= 0)
            {
                MediaItems[existingIndex] = item;
            }
            else
            {
                MediaItems.Insert(0, item);
            }
        });
    }

    [RelayCommand]
    private async Task SelectMediaBackgroundAsync(MediaItem? item)
    {
        if (item is null)
        {
            return;
        }

        SelectedMediaItem = item;
        await ActivateMediaBackgroundAsync(item.Path, item.Type, item.Name);
    }

    private async Task ActivateMediaBackgroundAsync(string? storedOrFullPath, MediaType mediaType, string displayName)
    {
        if (string.IsNullOrWhiteSpace(storedOrFullPath))
        {
            StatusMessage = "Path file media kosong. Layar Output tetap stabil.";
            return;
        }

        string fullPath = _videoPlayer.ResolveMediaPath(storedOrFullPath);
        if (!File.Exists(fullPath))
        {
            AppLogger.Warn($"File media latar belakang tidak ditemukan: '{fullPath}'.");
            StatusMessage = $"File media tidak ditemukan: \"{displayName}\". Layar Output tetap stabil.";
            return;
        }

        // Ganti latar belakang melalui Dual-Layer crossfade TANPA menghapus atau mengedipkan teks aktif
        if (mediaType == MediaType.Video)
        {
            _lastRequestedImagePath = null;
            StatusMessage = $"Memuat latar video: {displayName}...";
            await _videoPlayer.TransitionToVideoAsync(fullPath, BackgroundCrossfadeDurationMs);
            StatusMessage = $"Latar belakang video aktif: {displayName}";
        }
        else
        {
            _lastRequestedImagePath = fullPath;
            await _videoPlayer.TransitionToImageAsync(fullPath, BackgroundCrossfadeDurationMs);
            StatusMessage = $"Latar belakang gambar aktif: {displayName}";
        }
    }

    [RelayCommand]
    private void ClearBackground()
    {
        _lastRequestedImagePath = null;
        _videoPlayer.ClearBackground();
        Output.ClearBackground();
        StatusMessage = "Latar belakang dihapus (teks tetap dipertahankan).";
    }

    private static bool TryGetMediaType(string filePath, out MediaType mediaType)
    {
        string ext = Path.GetExtension(filePath);
        if (ImageExtensions.Contains(ext))
        {
            mediaType = MediaType.Image;
            return true;
        }

        if (VideoExtensions.Contains(ext))
        {
            mediaType = MediaType.Video;
            return true;
        }

        mediaType = MediaType.Image;
        return false;
    }

    // --- Setlist (Jadwal Ibadah) ---

    partial void OnSelectedSetlistItemChanged(SetlistItem? value)
    {
        if (_suppressSetlistSelectionLoad || value is null)
        {
            return;
        }

        _ = LoadSetlistItemAsync(value, goLiveOnFirstSlide: false);
    }

    private async Task<bool> LoadSetlistItemAsync(SetlistItem item, bool goLiveOnFirstSlide)
    {
        try
        {
            switch (item.Type)
            {
                case SetlistItemType.Song:
                    if (!item.SongId.HasValue)
                    {
                        StatusMessage = $"Item setlist \"{item.Title}\" tidak memiliki ID lagu.";
                        return false;
                    }

                    Song? song = await _db.GetSongByIdAsync(item.SongId.Value);
                    if (song is null)
                    {
                        StatusMessage = $"Lagu \"{item.Title}\" tidak ditemukan di database.";
                        return false;
                    }

                    List<SongSlide> songSlides = _songParser.ParseLyrics(song.Lyrics, CurrentSettings.MaxLinesPerSlide);
                    foreach (SongSlide slide in songSlides)
                    {
                        slide.Reference = song.Title;
                    }

                    LoadSlidesIntoGrid(songSlides, song.Title);
                    if (goLiveOnFirstSlide && CurrentSlides.Count > 0)
                    {
                        ActivateSlideAt(0);
                    }
                    else
                    {
                        StatusMessage = $"Setlist dimuat: {song.Title} ({songSlides.Count} slide).";
                    }

                    return true;

                case SetlistItemType.Bible:
                    if (string.IsNullOrWhiteSpace(item.BibleReference))
                    {
                        StatusMessage = $"Referensi Alkitab pada item setlist \"{item.Title}\" kosong.";
                        return false;
                    }

                    BibleSearchResult bibleResult = await _bibleSearch.SearchAsync(
                        _db,
                        item.BibleReference,
                        item.BibleVersionCode ?? SelectedBibleVersion?.Code,
                        CurrentSettings.MaxCharsPerBibleSlide);

                    if (!bibleResult.Success)
                    {
                        StatusMessage = bibleResult.ErrorMessage ?? $"Gagal memuat ayat \"{item.BibleReference}\".";
                        return false;
                    }

                    LoadSlidesIntoGrid(bibleResult.Slides, bibleResult.NormalizedReference);
                    if (goLiveOnFirstSlide && CurrentSlides.Count > 0)
                    {
                        ActivateSlideAt(0);
                    }
                    else
                    {
                        StatusMessage = $"Setlist Alkitab dimuat: {bibleResult.NormalizedReference} ({bibleResult.Slides.Count} slide).";
                    }

                    return true;

                case SetlistItemType.Media:
                    await ActivateMediaBackgroundAsync(item.MediaPath, item.MediaType ?? MediaType.Image, item.Title);
                    return true;

                default:
                    return false;
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Gagal memuat item setlist '{item.Title}'.", ex);
            StatusMessage = $"Gagal memuat item setlist: {ex.Message}";
            return false;
        }
    }

    [RelayCommand]
    private void AddSongToSetlist(Song? song)
    {
        Song? target = song ?? SelectedSong;
        if (target is null)
        {
            return;
        }

        var item = new SetlistItem
        {
            Type = SetlistItemType.Song,
            Title = target.Title,
            Subtitle = string.IsNullOrWhiteSpace(target.Author) ? "Lagu" : target.Author,
            SongId = target.Id
        };

        SetlistItems.Add(item);
        StatusMessage = $"Lagu \"{target.Title}\" ditambahkan ke Setlist.";
    }

    [RelayCommand]
    private void AddBibleToSetlist()
    {
        string reference = !string.IsNullOrWhiteSpace(LastBibleReference)
            ? LastBibleReference
            : BibleSearchQuery.Trim();

        if (string.IsNullOrWhiteSpace(reference))
        {
            StatusMessage = "Cari ayat Alkitab terlebih dahulu sebelum menambahkannya ke Setlist.";
            return;
        }

        string versionCode = SelectedBibleVersion?.Code ?? string.Empty;
        var item = new SetlistItem
        {
            Type = SetlistItemType.Bible,
            Title = reference,
            Subtitle = string.IsNullOrWhiteSpace(versionCode) ? "Alkitab" : $"Alkitab ({versionCode})",
            BibleReference = reference,
            BibleVersionCode = versionCode
        };

        SetlistItems.Add(item);
        StatusMessage = $"Ayat \"{reference}\" ditambahkan ke Setlist.";
    }

    [RelayCommand]
    private void AddMediaToSetlist(MediaItem? media)
    {
        MediaItem? target = media ?? SelectedMediaItem;
        if (target is null)
        {
            return;
        }

        var item = new SetlistItem
        {
            Type = SetlistItemType.Media,
            Title = target.Name,
            Subtitle = target.Type == MediaType.Video ? "Video Latar" : "Gambar Latar",
            MediaPath = target.Path,
            MediaType = target.Type
        };

        SetlistItems.Add(item);
        StatusMessage = $"Media \"{target.Name}\" ditambahkan ke Setlist.";
    }

    [RelayCommand]
    private void MoveSetlistItemUp(SetlistItem? item)
    {
        SetlistItem? target = item ?? SelectedSetlistItem;
        if (target is null)
        {
            return;
        }

        int index = SetlistItems.IndexOf(target);
        if (index > 0)
        {
            ReorderSetlistItem(index, index - 1);
        }
    }

    [RelayCommand]
    private void MoveSetlistItemDown(SetlistItem? item)
    {
        SetlistItem? target = item ?? SelectedSetlistItem;
        if (target is null)
        {
            return;
        }

        int index = SetlistItems.IndexOf(target);
        if (index >= 0 && index < SetlistItems.Count - 1)
        {
            ReorderSetlistItem(index, index + 1);
        }
    }

    [RelayCommand]
    private void RemoveSetlistItem(SetlistItem? item)
    {
        SetlistItem? target = item ?? SelectedSetlistItem;
        if (target is null)
        {
            return;
        }

        int index = SetlistItems.IndexOf(target);
        if (index >= 0)
        {
            SetlistItems.RemoveAt(index);
            StatusMessage = $"Item \"{target.Title}\" dihapus dari Setlist.";
        }
    }

    /// <summary>
    /// Memindahkan urutan item setlist (mendukung drag-and-drop maupun tombol naik/turun).
    /// </summary>
    public void ReorderSetlistItem(int oldIndex, int newIndex)
    {
        if (oldIndex < 0 || oldIndex >= SetlistItems.Count
            || newIndex < 0 || newIndex >= SetlistItems.Count
            || oldIndex == newIndex)
        {
            return;
        }

        _suppressSetlistSelectionLoad = true;
        try
        {
            SetlistItem moved = SetlistItems[oldIndex];
            SetlistItems.Move(oldIndex, newIndex);
            SelectedSetlistItem = moved;
        }
        finally
        {
            _suppressSetlistSelectionLoad = false;
        }
    }

    /// <summary>
    /// Menyimpan daftar Setlist saat ini ke berkas JSON.
    /// </summary>
    public async Task SaveSetlistAsync(string path)
    {
        try
        {
            await _setlistService.SaveSetlistAsync(path, SetlistItems);
            StatusMessage = $"Setlist berhasil disimpan ({SetlistItems.Count} item).";
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Gagal menyimpan setlist ke '{path}'.", ex);
            StatusMessage = $"Gagal menyimpan setlist: {ex.Message}";
        }
    }

    /// <summary>
    /// Memuat daftar Setlist dari berkas JSON.
    /// </summary>
    public async Task LoadSetlistAsync(string path)
    {
        try
        {
            List<SetlistItem> loaded = await _setlistService.LoadSetlistAsync(path);
            RunOnUiThread(() =>
            {
                SetlistItems.Clear();
                foreach (SetlistItem item in loaded)
                {
                    SetlistItems.Add(item);
                }

                SelectedSetlistItem = SetlistItems.FirstOrDefault();
            });

            StatusMessage = loaded.Count > 0
                ? $"Setlist dimuat ({loaded.Count} item)."
                : "Berkas setlist kosong atau tidak valid.";
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Gagal memuat setlist dari '{path}'.", ex);
            StatusMessage = $"Gagal memuat setlist: {ex.Message}";
        }
    }

    // --- Kisi Slide (Slide Grid) & Navigasi Live ---

    private void LoadSlidesIntoGrid(List<SongSlide> slides, string title)
    {
        RunOnUiThread(() =>
        {
            CurrentSlides.Clear();
            for (int i = 0; i < slides.Count; i++)
            {
                slides[i].Index = i;
                CurrentSlides.Add(new SlideItemViewModel(slides[i]));
            }

            ActiveSlideIndex = -1;
            CurrentContentTitle = title;
        });
    }

    [RelayCommand]
    private void SelectSlide(SlideItemViewModel? slideItem)
    {
        if (slideItem is null)
        {
            return;
        }

        int index = CurrentSlides.IndexOf(slideItem);
        if (index >= 0)
        {
            ActivateSlideAt(index);
        }
    }

    private void ActivateSlideAt(int index)
    {
        if (index < 0 || index >= CurrentSlides.Count)
        {
            return;
        }

        for (int i = 0; i < CurrentSlides.Count; i++)
        {
            CurrentSlides[i].IsActive = i == index;
        }

        ActiveSlideIndex = index;
        SlideItemViewModel slideItem = CurrentSlides[index];
        SongSlide current = slideItem.Slide;
        SongSlide? next = index + 1 < CurrentSlides.Count
            ? CurrentSlides[index + 1].Slide
            : null;

        SyncEditorFromSlide(slideItem);

        Output.ShowSlide(current);
        Stage.UpdateSlides(current, next);

        if (!string.IsNullOrWhiteSpace(current.OverlayVideoPath) && File.Exists(current.OverlayVideoPath))
        {
            _ = _videoPlayer.PlayOverlayVideoAsync(
                current.OverlayVideoPath,
                current.OverlayPlaybackMode,
                current.OverlayEndBehavior,
                current.OverlayPlaybackSpeed,
                current.OverlayMuteAudio);
        }
        else
        {
            _videoPlayer.StopOverlayVideo();
        }
    }

    [RelayCommand]
    private async Task NextSlideAsync()
    {
        if (CurrentSlides.Count > 0 && ActiveSlideIndex < CurrentSlides.Count - 1)
        {
            ActivateSlideAt(ActiveSlideIndex + 1);
            return;
        }

        // Di akhir slide saat ini: otomatis lanjut ke item Lagu/Alkitab berikutnya pada Setlist dan langsung tayang di slide 0
        if (SetlistItems.Count == 0)
        {
            return;
        }

        int currentSetlistIndex = SelectedSetlistItem is not null
            ? SetlistItems.IndexOf(SelectedSetlistItem)
            : -1;

        for (int i = currentSetlistIndex + 1; i < SetlistItems.Count; i++)
        {
            SetlistItem candidate = SetlistItems[i];
            if (candidate.Type is SetlistItemType.Song or SetlistItemType.Bible)
            {
                _suppressSetlistSelectionLoad = true;
                try
                {
                    SelectedSetlistItem = candidate;
                }
                finally
                {
                    _suppressSetlistSelectionLoad = false;
                }

                await LoadSetlistItemAsync(candidate, goLiveOnFirstSlide: true);
                return;
            }
        }
    }

    [RelayCommand]
    private void PreviousSlide()
    {
        if (CurrentSlides.Count == 0)
        {
            return;
        }

        if (ActiveSlideIndex > 0)
        {
            ActivateSlideAt(ActiveSlideIndex - 1);
        }
        else if (ActiveSlideIndex < 0)
        {
            ActivateSlideAt(0);
        }
    }

    // --- Kontrol Layar Kanan & Alert ---

    [RelayCommand]
    private void ClearText()
    {
        Output.ClearText();
        _videoPlayer.StopOverlayVideo();
        Stage.UpdateSlides(null, null);

        foreach (SlideItemViewModel item in CurrentSlides)
        {
            item.IsActive = false;
        }

        ActiveSlideIndex = -1;
        StatusMessage = "Teks dibersihkan dari layar Output (F1).";
    }

    [RelayCommand]
    private void ToggleBlackScreen()
    {
        Output.ToggleBlackScreen();
        StatusMessage = Output.IsBlackScreen
            ? "Mode Layar Hitam aktif (F2)."
            : "Mode Layar Hitam dinonaktifkan.";
    }

    [RelayCommand]
    private void ToggleLogoScreen()
    {
        Output.ToggleLogoScreen();
        StatusMessage = Output.IsLogoScreen
            ? "Mode Layar Logo Gereja aktif (F3)."
            : "Mode Layar Logo Gereja dinonaktifkan.";
    }

    [RelayCommand]
    private void ShowAlert()
    {
        if (string.IsNullOrWhiteSpace(AlertInputText))
        {
            StatusMessage = "Masukkan teks pengumuman terlebih dahulu.";
            return;
        }

        Output.AlertSpeed = AlertSpeed;
        Output.ShowAlert(AlertInputText);
        StatusMessage = "Pengumuman darurat sedang ditayangkan.";
    }

    [RelayCommand]
    private void CloseAlert()
    {
        Output.CloseAlert();
        StatusMessage = "Pengumuman darurat ditutup.";
    }

    // --- Penanganan Pintasan Papan Ketik (Hotkey) ---

    /// <summary>
    /// Menjalankan aksi presentasi berdasarkan tombol pintasan yang diterima dari <see cref="HotkeyService"/>.
    /// </summary>
    public void HandleHotkeyAction(HotkeyAction action)
    {
        switch (action)
        {
            case HotkeyAction.NextSlide:
                _ = NextSlideAsync();
                break;

            case HotkeyAction.PreviousSlide:
                PreviousSlide();
                break;

            case HotkeyAction.ClearText:
                ClearText();
                break;

            case HotkeyAction.BlackScreen:
                ToggleBlackScreen();
                break;

            case HotkeyAction.LogoScreen:
                ToggleLogoScreen();
                break;

            case HotkeyAction.Escape:
                HandleEscapePriority();
                break;
        }
    }

    private void HandleEscapePriority()
    {
        // Prioritas 1: Tutup Alert jika sedang tampil
        if (Output.IsAlertVisible)
        {
            CloseAlert();
            return;
        }

        // Prioritas 2: Kembalikan ke mode Normal jika Layar Hitam atau Layar Logo aktif
        if (Output.IsBlackScreen || Output.IsLogoScreen)
        {
            Output.IsBlackScreen = false;
            Output.IsLogoScreen = false;
            StatusMessage = "Kembali ke tampilan normal.";
            return;
        }

        // Prioritas 3: Keluar dari mode layar penuh pada jendela Output
        RequestExitOutputFullscreen?.Invoke();
        StatusMessage = "Jendela Output keluar dari mode layar penuh.";
    }

    // --- Pemutar Video Mandiri (Standalone Video Player) ---

    partial void OnStandaloneVolumeChanged(int value)
    {
        int clamped = Math.Clamp(value, 0, 100);
        _videoPlayer.SetStandaloneVolume(clamped);
    }

    partial void OnIsStandaloneMutedChanged(bool value)
    {
        _videoPlayer.SetStandaloneMute(value);
    }

    partial void OnIsStandaloneLoopingChanged(bool value)
    {
        _videoPlayer.SetStandaloneLoop(value);
    }

    /// <summary>
    /// Mengimpor satu atau beberapa file video ke daftar putar Standalone Video Player.
    /// </summary>
    public void ImportPlaylistVideos(string[] filePaths)
    {
        if (filePaths is null || filePaths.Length == 0)
        {
            return;
        }

        int addedCount = 0;
        foreach (string path in filePaths)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                continue;
            }

            bool exists = VideoPlaylist.Any(v =>
                string.Equals(v.FilePath, path, StringComparison.OrdinalIgnoreCase));
            if (exists)
            {
                continue;
            }

            VideoPlaylist.Add(new VideoPlaylistItem
            {
                Name = Path.GetFileNameWithoutExtension(path),
                FilePath = path
            });
            addedCount++;
        }

        if (SelectedPlaylistVideo is null && VideoPlaylist.Count > 0)
        {
            SelectedPlaylistVideo = VideoPlaylist[0];
        }

        StatusMessage = addedCount > 0
            ? $"{addedCount} video ditambahkan ke daftar putar Video Player."
            : "Tidak ada video baru yang ditambahkan ke daftar putar.";
    }

    [RelayCommand]
    private async Task PlayPlaylistVideoAsync(VideoPlaylistItem? item)
    {
        VideoPlaylistItem? target = item ?? SelectedPlaylistVideo;
        if (target is null)
        {
            StatusMessage = "Pilih video dari daftar putar terlebih dahulu.";
            return;
        }

        if (!File.Exists(target.FilePath))
        {
            StatusMessage = $"File video tidak ditemukan: \"{target.Name}\".";
            return;
        }

        SelectedPlaylistVideo = target;
        IsStandaloneVideoActive = true;
        IsStandalonePlaying = true;
        StandalonePlayPauseLabel = "⏸ Jeda";
        StatusMessage = $"Memutar video mandiri: {target.Name}...";

        await _videoPlayer.LoadAndPlayStandaloneVideoAsync(
            target.FilePath,
            IsStandaloneLooping,
            StandaloneVolume,
            IsStandaloneMuted);
    }

    [RelayCommand]
    private void ToggleStandalonePlayPause()
    {
        if (!IsStandaloneVideoActive && SelectedPlaylistVideo is not null)
        {
            _ = PlayPlaylistVideoAsync(SelectedPlaylistVideo);
            return;
        }

        _videoPlayer.ToggleStandalonePlayPause();
    }

    [RelayCommand]
    private void StopStandaloneVideo()
    {
        _videoPlayer.StopStandalone();
        IsStandalonePlaying = false;
        IsStandaloneVideoActive = false;
        StandalonePlayPauseLabel = "▶ Putar";
        Output.SetStandaloneVideoFrame(null);
        StatusMessage = "Pemutaran video mandiri dihentikan.";
    }

    [RelayCommand]
    private void ClearStandaloneToBackground()
    {
        _videoPlayer.StopStandalone();
        IsStandalonePlaying = false;
        IsStandaloneVideoActive = false;
        StandalonePlayPauseLabel = "▶ Putar";
        Output.SetStandaloneVideoFrame(null);
        StatusMessage = "Kembali ke latar belakang dan lirik aktif.";
    }

    [RelayCommand]
    private void RemovePlaylistVideo()
    {
        if (SelectedPlaylistVideo is null)
        {
            return;
        }

        string name = SelectedPlaylistVideo.Name;
        VideoPlaylist.Remove(SelectedPlaylistVideo);
        SelectedPlaylistVideo = VideoPlaylist.FirstOrDefault();
        StatusMessage = $"Video \"{name}\" dihapus dari daftar putar.";
    }

    // --- Video Lirik Transparan Langsung (Tab Lirik Video) ---

    private static readonly HashSet<string> OverlayVideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mov", ".webm", ".mp4"
    };

    private void LoadOverlayVideos()
    {
        try
        {
            string overlayDir = _videoPlayer.OverlayMediaDirectory;
            Directory.CreateDirectory(overlayDir);

            List<VideoPlaylistItem> items = Directory
                .EnumerateFiles(overlayDir, "*.*", SearchOption.TopDirectoryOnly)
                .Where(f => OverlayVideoExtensions.Contains(Path.GetExtension(f)))
                .OrderBy(f => Path.GetFileNameWithoutExtension(f), StringComparer.OrdinalIgnoreCase)
                .Select(f => new VideoPlaylistItem
                {
                    Name = Path.GetFileNameWithoutExtension(f),
                    FilePath = Path.GetFullPath(f)
                })
                .ToList();

            RunOnUiThread(() =>
            {
                OverlayVideos.Clear();
                foreach (VideoPlaylistItem item in items)
                {
                    OverlayVideos.Add(item);
                }
            });
        }
        catch (Exception ex)
        {
            AppLogger.Error("Gagal memindai folder video lirik transparan.", ex);
        }
    }

    /// <summary>
    /// Mengimpor satu atau beberapa file video lirik transparan (.mov/.webm/.mp4) ke daftar OverlayVideos.
    /// </summary>
    public void ImportOverlayVideos(string[] filePaths)
    {
        if (filePaths is null || filePaths.Length == 0)
        {
            return;
        }

        string overlayDir = _videoPlayer.OverlayMediaDirectory;
        try
        {
            Directory.CreateDirectory(overlayDir);
        }
        catch
        {
            // Tetap lanjutkan menggunakan path asli jika pembuatan folder gagal
        }

        VideoPlaylistItem? firstImported = null;
        int addedCount = 0;

        foreach (string sourcePath in filePaths)
        {
            if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            {
                continue;
            }

            if (!OverlayVideoExtensions.Contains(Path.GetExtension(sourcePath)))
            {
                continue;
            }

            string targetPath = Path.GetFullPath(sourcePath);
            try
            {
                string normalizedOverlayDir = Path.GetFullPath(overlayDir)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;

                if (!targetPath.StartsWith(normalizedOverlayDir, StringComparison.OrdinalIgnoreCase))
                {
                    string fileName = Path.GetFileName(targetPath);
                    string destPath = Path.Combine(overlayDir, fileName);
                    if (!File.Exists(destPath))
                    {
                        File.Copy(targetPath, destPath, overwrite: false);
                    }

                    targetPath = Path.GetFullPath(destPath);
                }
            }
            catch (Exception ex)
            {
                AppLogger.Warn($"Gagal menyalin video lirik '{sourcePath}' ke folder Overlays, menggunakan path asli: {ex.Message}");
            }

            VideoPlaylistItem? existing = OverlayVideos.FirstOrDefault(v =>
                string.Equals(v.FilePath, targetPath, StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
            {
                firstImported ??= existing;
                continue;
            }

            var newItem = new VideoPlaylistItem
            {
                Name = Path.GetFileNameWithoutExtension(targetPath),
                FilePath = targetPath
            };

            OverlayVideos.Add(newItem);
            firstImported ??= newItem;
            addedCount++;
        }

        if (firstImported is not null)
        {
            SelectedOverlayVideo = firstImported;
        }

        StatusMessage = addedCount > 0
            ? $"{addedCount} video lirik transparan berhasil diimpor."
            : "Tidak ada video lirik transparan baru yang ditambahkan.";
    }

    [RelayCommand]
    private async Task PlayDirectOverlayVideoAsync(VideoPlaylistItem? item)
    {
        VideoPlaylistItem? target = item ?? SelectedOverlayVideo;
        if (target is null)
        {
            StatusMessage = "Pilih video lirik transparan terlebih dahulu.";
            return;
        }

        if (!File.Exists(target.FilePath))
        {
            StatusMessage = $"File video lirik transparan tidak ditemukan: \"{target.Name}\".";
            return;
        }

        SelectedOverlayVideo = target;
        StatusMessage = $"Menayangkan video lirik transparan: {target.Name}";

        await _videoPlayer.PlayOverlayVideoAsync(
            target.FilePath,
            LiveOverlayPlaybackMode,
            LiveOverlayEndBehavior,
            LiveOverlayPlaybackSpeed,
            LiveOverlayMuteAudio);
    }

    [RelayCommand]
    private void StopDirectOverlayVideo()
    {
        _videoPlayer.StopOverlayVideo();
        StatusMessage = "Video lirik transparan dihentikan.";
    }

    /// <summary>
    /// Melompat ke posisi tertentu (0.0..1.0) pada video standalone saat operator menggeser slider.
    /// </summary>
    public void SeekStandalone(double normalizedPosition)
    {
        if (_isUpdatingTimeFromPlayer)
        {
            return;
        }

        _videoPlayer.SeekStandalone(Math.Clamp(normalizedPosition, 0.0, 1.0));
    }

    private static string FormatDurationMs(long ms)
    {
        if (ms <= 0)
        {
            return "00:00";
        }

        TimeSpan ts = TimeSpan.FromMilliseconds(ms);
        return ts.TotalHours >= 1.0
            ? ts.ToString(@"hh\:mm\:ss")
            : ts.ToString(@"mm\:ss");
    }

    // --- Editor Lirik & Motion Live (Per Slide) ---

    private void SyncEditorFromSlide(SlideItemViewModel? slideItem)
    {
        _isSyncingEditor = true;
        try
        {
            EditingSlide = slideItem;
            if (slideItem is null)
            {
                LiveSlideText = string.Empty;
                LiveOverlayVideoName = "Belum ada video transparan";
                return;
            }

            SongSlide s = slideItem.Slide;
            LiveSlideText = s.Text;
            LiveMotionPreset = s.MotionPreset;
            LiveFontScale = Math.Clamp(s.FontScale, 0.6, 1.6);
            LiveAnimationSpeed = Math.Clamp(s.AnimationSpeed, 0.5, 2.0);
            LiveTextAlignment = s.TextAlignment;
            LiveAccentWordHighlight = s.AccentWordHighlight;
            LiveOverlayVideoName = string.IsNullOrWhiteSpace(s.OverlayVideoPath)
                ? "Belum ada video transparan"
                : Path.GetFileName(s.OverlayVideoPath);
            LiveOverlayPlaybackMode = s.OverlayPlaybackMode;
            LiveOverlayEndBehavior = s.OverlayEndBehavior;
            LiveOverlayPlaybackSpeed = Math.Clamp(s.OverlayPlaybackSpeed, 0.75, 1.25);
            LiveOverlayMuteAudio = s.OverlayMuteAudio;
        }
        finally
        {
            _isSyncingEditor = false;
        }
    }

    private void ApplyLiveEditorChangesToActiveSlide(bool replayOverlayIfAttached = false)
    {
        if (_isSyncingEditor || EditingSlide is null)
        {
            return;
        }

        SongSlide slide = EditingSlide.Slide;
        slide.Text = LiveSlideText;
        slide.MotionPreset = LiveMotionPreset;
        slide.FontScale = Math.Clamp(LiveFontScale, 0.6, 1.6);
        slide.AnimationSpeed = Math.Clamp(LiveAnimationSpeed, 0.5, 2.0);
        slide.TextAlignment = LiveTextAlignment;
        slide.AccentWordHighlight = LiveAccentWordHighlight;
        slide.OverlayPlaybackMode = LiveOverlayPlaybackMode;
        slide.OverlayEndBehavior = LiveOverlayEndBehavior;
        slide.OverlayPlaybackSpeed = Math.Clamp(LiveOverlayPlaybackSpeed, 0.75, 1.25);
        slide.OverlayMuteAudio = LiveOverlayMuteAudio;

        EditingSlide.RefreshDisplay();

        if (EditingSlide.IsActive)
        {
            Output.ApplyLiveSlideEdit(slide);
            SongSlide? next = (ActiveSlideIndex >= 0 && ActiveSlideIndex + 1 < CurrentSlides.Count)
                ? CurrentSlides[ActiveSlideIndex + 1].Slide
                : null;
            Stage.UpdateSlides(slide, next);

            if (replayOverlayIfAttached
                && !string.IsNullOrWhiteSpace(slide.OverlayVideoPath)
                && File.Exists(slide.OverlayVideoPath))
            {
                _ = _videoPlayer.PlayOverlayVideoAsync(
                    slide.OverlayVideoPath,
                    slide.OverlayPlaybackMode,
                    slide.OverlayEndBehavior,
                    slide.OverlayPlaybackSpeed,
                    slide.OverlayMuteAudio);
            }
        }
    }

    partial void OnLiveSlideTextChanged(string value) => ApplyLiveEditorChangesToActiveSlide();
    partial void OnLiveMotionPresetChanged(KineticMotionPreset value) => ApplyLiveEditorChangesToActiveSlide();
    partial void OnLiveFontScaleChanged(double value) => ApplyLiveEditorChangesToActiveSlide();
    partial void OnLiveAnimationSpeedChanged(double value) => ApplyLiveEditorChangesToActiveSlide();
    partial void OnLiveTextAlignmentChanged(System.Windows.TextAlignment value) => ApplyLiveEditorChangesToActiveSlide();
    partial void OnLiveAccentWordHighlightChanged(bool value) => ApplyLiveEditorChangesToActiveSlide();
    partial void OnLiveOverlayPlaybackModeChanged(OverlayPlaybackMode value) => ApplyLiveEditorChangesToActiveSlide(replayOverlayIfAttached: true);
    partial void OnLiveOverlayEndBehaviorChanged(OverlayEndBehavior value) => ApplyLiveEditorChangesToActiveSlide(replayOverlayIfAttached: true);
    partial void OnLiveOverlayPlaybackSpeedChanged(double value) => ApplyLiveEditorChangesToActiveSlide(replayOverlayIfAttached: true);
    partial void OnLiveOverlayMuteAudioChanged(bool value) => ApplyLiveEditorChangesToActiveSlide(replayOverlayIfAttached: true);

    /// <summary>
    /// Menempelkan file video transparan (.mov/.webm) ke slide yang sedang diedit dan memutarnya langsung jika slide sedang live.
    /// </summary>
    public void AttachOverlayVideoToSlide(string filePath)
    {
        if (EditingSlide is null || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return;
        }

        SongSlide slide = EditingSlide.Slide;
        slide.OverlayVideoPath = filePath;
        LiveOverlayVideoName = Path.GetFileName(filePath);
        EditingSlide.RefreshDisplay();

        if (EditingSlide.IsActive)
        {
            _ = _videoPlayer.PlayOverlayVideoAsync(
                filePath,
                slide.OverlayPlaybackMode,
                slide.OverlayEndBehavior,
                slide.OverlayPlaybackSpeed,
                slide.OverlayMuteAudio);
        }

        StatusMessage = $"Video transparan \"{LiveOverlayVideoName}\" dipasang ke slide aktif.";
    }

    [RelayCommand]
    private void ClearSlideOverlayVideo()
    {
        if (EditingSlide is null)
        {
            return;
        }

        EditingSlide.Slide.OverlayVideoPath = null;
        LiveOverlayVideoName = "Belum ada video transparan";
        EditingSlide.RefreshDisplay();
        _videoPlayer.StopOverlayVideo();
        StatusMessage = "Video transparan dihapus dari slide.";
    }

    [RelayCommand]
    private void ReplayCurrentSlideMotion()
    {
        if (EditingSlide is null)
        {
            return;
        }

        Output.ApplyLiveSlideEdit(EditingSlide.Slide);

        if (!string.IsNullOrWhiteSpace(EditingSlide.Slide.OverlayVideoPath)
            && File.Exists(EditingSlide.Slide.OverlayVideoPath))
        {
            _ = _videoPlayer.PlayOverlayVideoAsync(
                EditingSlide.Slide.OverlayVideoPath,
                EditingSlide.Slide.OverlayPlaybackMode,
                EditingSlide.Slide.OverlayEndBehavior,
                EditingSlide.Slide.OverlayPlaybackSpeed,
                EditingSlide.Slide.OverlayMuteAudio);
        }
    }

    // --- Event Handler Layanan ---

    private void OnBackgroundLayerReady(int slotIndex, BitmapSource frame, bool isVideo)
    {
        if (_disposed)
        {
            return;
        }

        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            Output.BackgroundImagePath = isVideo ? null : _lastRequestedImagePath;
            Output.ApplyBackgroundLayerTransition(slotIndex, frame, isVideo);
        });
    }

    private void OnStandaloneFrameReady(BitmapSource? frame)
    {
        if (_disposed)
        {
            return;
        }

        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            Output.SetStandaloneVideoFrame(frame);
            IsStandaloneVideoActive = frame != null;
            if (frame is null)
            {
                IsStandalonePlaying = false;
                StandalonePlayPauseLabel = "▶ Putar";
            }
        });
    }

    private void OnStandaloneTimeChanged(long currentMs, long lengthMs, bool isPlaying)
    {
        if (_disposed)
        {
            return;
        }

        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            _isUpdatingTimeFromPlayer = true;
            try
            {
                IsStandalonePlaying = isPlaying;
                StandalonePlayPauseLabel = isPlaying ? "⏸ Jeda" : "▶ Putar";

                double normalized = lengthMs > 0
                    ? Math.Clamp((double)currentMs / lengthMs, 0.0, 1.0)
                    : 0.0;
                StandalonePosition = normalized;

                long remainingMs = Math.Max(0, lengthMs - currentMs);
                StandaloneTimeDisplay = $"{FormatDurationMs(currentMs)} / {FormatDurationMs(lengthMs)}";
                StandaloneRemainingDisplay = $"-{FormatDurationMs(remainingMs)}";
            }
            finally
            {
                _isUpdatingTimeFromPlayer = false;
            }
        });
    }

    private void OnStandaloneEnded()
    {
        if (_disposed)
        {
            return;
        }

        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            IsStandalonePlaying = false;
            StandalonePlayPauseLabel = "▶ Putar";
            StatusMessage = "Video mandiri selesai diputar.";
        });
    }

    private void OnOverlayVideoFrameReady(BitmapSource? frame)
    {
        if (_disposed)
        {
            return;
        }

        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            Output.SetOverlayVideoFrame(frame);
        });
    }

    private void OnVideoErrorOccurred(string message)
    {
        RunOnUiThread(() =>
        {
            StatusMessage = message;
        });
    }

    private void OnDisplaysChanged(object? sender, EventArgs e)
    {
        RunOnUiThread(UpdateMonitorStatusMessage);
    }

    private static void RunOnUiThread(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.Invoke(action);
        }
    }

    /// <summary>
    /// Melepaskan seluruh langganan event dan token pembatalan saat aplikasi ditutup.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        _songSearchCts?.Cancel();
        _songSearchCts?.Dispose();
        _saveSettingsCts?.Cancel();
        _saveSettingsCts?.Dispose();

        _videoPlayer.BackgroundLayerReady -= OnBackgroundLayerReady;
        _videoPlayer.StandaloneFrameReady -= OnStandaloneFrameReady;
        _videoPlayer.StandaloneTimeChanged -= OnStandaloneTimeChanged;
        _videoPlayer.StandaloneEnded -= OnStandaloneEnded;
        _videoPlayer.OverlayVideoFrameReady -= OnOverlayVideoFrameReady;
        _videoPlayer.ErrorOccurred -= OnVideoErrorOccurred;
        _displayManager.DisplaysChanged -= OnDisplaysChanged;
    }
}
