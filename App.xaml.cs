#nullable enable

using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using ChurchStage.Data;
using ChurchStage.Models;
using ChurchStage.Services;
using ChurchStage.ViewModels;
using ChurchStage.Views;

namespace ChurchStage;

/// <summary>
/// Titik masuk utama aplikasi ChurchStage.
/// Mengelola inisialisasi layanan, ViewModel, jendela Operator, Output proyektor,
/// Stage Display, penanganan kesalahan global, serta pembersihan sumber daya saat keluar.
/// </summary>
public partial class App : Application
{
    private DatabaseContext? _db;
    private BibleXmlImporter? _bibleImporter;
    private SongParserService? _songParser;
    private BibleSearchService? _bibleSearch;
    private SetlistService? _setlistService;
    private DisplayManagerService? _displayManager;
    private VideoPlayerService? _videoPlayer;
    private HotkeyService? _hotkeyService;

    private OutputViewModel? _outputViewModel;
    private StageViewModel? _stageViewModel;
    private MainViewModel? _mainViewModel;

    private MainWindow? _mainWindow;
    private OutputWindow? _outputWindow;
    private StageWindow? _stageWindow;

    private bool _isShuttingDown;
    private bool _syncingStageToggle;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Pasang penangan pengecualian global agar aplikasi mencatat galat dengan aman
        RegisterGlobalExceptionHandlers();

        try
        {
            AppLogger.EnsureDirectories();
            AppLogger.Info("Memulai aplikasi ChurchStage...");

            // 1. Instansiasi seluruh layanan inti dan ViewModel
            _db = new DatabaseContext();
            _bibleImporter = new BibleXmlImporter(_db);
            _songParser = new SongParserService();
            _bibleSearch = new BibleSearchService();
            _setlistService = new SetlistService();
            _displayManager = new DisplayManagerService();
            _videoPlayer = new VideoPlayerService();
            _hotkeyService = new HotkeyService();

            _outputViewModel = new OutputViewModel();
            _stageViewModel = new StageViewModel();
            _mainViewModel = new MainViewModel(
                _db,
                _bibleImporter,
                _songParser,
                _bibleSearch,
                _setlistService,
                _displayManager,
                _videoPlayer,
                _hotkeyService,
                _outputViewModel,
                _stageViewModel);

            // 2. Langganan event koordinasi antar jendela dan perubahan monitor
            _mainViewModel.RequestExitOutputFullscreen += OnRequestExitOutputFullscreen;
            _mainViewModel.SettingsChanged += OnSettingsChanged;
            _mainViewModel.RequestToggleStageWindow += OnRequestToggleStageWindow;
            _displayManager.DisplaysChanged += OnDisplaysChanged;

            // 3. Inisialisasi database, mesin video LibVLC, dan data awal ViewModel
            await _db.InitializeAsync();
            _videoPlayer.Initialize();
            await _mainViewModel.InitializeAsync();

            // 4. Tampilkan jendela Operator (MainWindow) pada monitor utama
            _mainWindow = new MainWindow(_mainViewModel, _hotkeyService, _displayManager, _songParser);
            MainWindow = _mainWindow;
            PositionMainWindowOnPrimaryMonitor(_mainWindow);
            _mainWindow.Show();

            // 5. Buat dan tampilkan jendela Output proyektor sesuai konfigurasi monitor
            _outputWindow = new OutputWindow(_outputViewModel, _videoPlayer, _displayManager);
            MonitorInfo? outputMonitor = _displayManager.ResolveOutputMonitor(
                _mainViewModel.CurrentSettings.OutputMonitorDeviceName);
            _outputWindow.Show();
            _outputWindow.ApplyMonitorLayout(outputMonitor, _displayManager.IsSingleMonitor);

            // 6. Jika multi-monitor dan monitor Stage tersedia, buka StageWindow otomatis.
            //    Pada mode 1 monitor, JANGAN membuka StageWindow secara otomatis.
            if (!_displayManager.IsSingleMonitor)
            {
                MonitorInfo? stageMonitor = _displayManager.ResolveStageMonitor(
                    _mainViewModel.CurrentSettings.StageMonitorDeviceName);
                if (stageMonitor is not null)
                {
                    OpenStageWindow(stageMonitor);
                }
            }

            // Pastikan jendela Operator tetap menjadi jendela aktif bagi pengguna
            _mainWindow.Activate();
            AppLogger.Info("ChurchStage berhasil dimulai.");
        }
        catch (Exception ex)
        {
            AppLogger.Error("Gagal memulai aplikasi ChurchStage.", ex);
            MessageBox.Show(
                $"Terjadi kesalahan fatal saat memulai ChurchStage:\n\n{ex.Message}\n\nLihat log di:\n{AppLogger.LogFilePath}",
                "ChurchStage — Kesalahan Startup",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    private void PositionMainWindowOnPrimaryMonitor(Window window)
    {
        window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (SystemParameters.WorkArea.Width >= 1280 && SystemParameters.WorkArea.Height >= 760)
        {
            window.WindowState = WindowState.Maximized;
        }
    }

    private void OnRequestExitOutputFullscreen()
    {
        Dispatcher.BeginInvoke(() =>
        {
            _outputWindow?.ExitFullscreen();
        });
    }

    private void OnSettingsChanged(AppSettings updatedSettings)
    {
        Dispatcher.BeginInvoke(() =>
        {
            RepositionDisplayWindows(updatedSettings);
        });
    }

    private void OnDisplaysChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_mainViewModel is not null)
            {
                RepositionDisplayWindows(_mainViewModel.CurrentSettings);
            }
        });
    }

    private void RepositionDisplayWindows(AppSettings settings)
    {
        if (_isShuttingDown || _displayManager is null)
        {
            return;
        }

        try
        {
            if (_outputWindow is not null)
            {
                MonitorInfo? outputMonitor = _displayManager.ResolveOutputMonitor(settings.OutputMonitorDeviceName);
                _outputWindow.ApplyMonitorLayout(outputMonitor, _displayManager.IsSingleMonitor);
            }

            if (_stageWindow is not null)
            {
                MonitorInfo? stageMonitor = _displayManager.ResolveStageMonitor(settings.StageMonitorDeviceName);
                _stageWindow.ApplyMonitorLayout(stageMonitor);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("Gagal memposisikan ulang jendela Output/Stage.", ex);
        }
    }

    private void OnRequestToggleStageWindow(bool shouldOpen)
    {
        if (_syncingStageToggle || _isShuttingDown)
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (shouldOpen)
            {
                MonitorInfo? stageMonitor = _displayManager?.ResolveStageMonitor(
                    _mainViewModel?.CurrentSettings.StageMonitorDeviceName);
                OpenStageWindow(stageMonitor);
            }
            else
            {
                CloseStageWindow();
            }
        });
    }

    private void OpenStageWindow(MonitorInfo? targetMonitor)
    {
        if (_stageViewModel is null || _displayManager is null)
        {
            return;
        }

        if (_stageWindow is null)
        {
            _stageWindow = new StageWindow(_stageViewModel, _displayManager);
            _stageWindow.Closed += OnStageWindowClosed;
            _stageWindow.Show();
        }

        _stageWindow.ApplyMonitorLayout(targetMonitor);

        if (_mainViewModel is not null && !_mainViewModel.IsStageWindowOpen)
        {
            _syncingStageToggle = true;
            try
            {
                _mainViewModel.IsStageWindowOpen = true;
            }
            finally
            {
                _syncingStageToggle = false;
            }
        }
    }

    private void CloseStageWindow()
    {
        if (_stageWindow is null)
        {
            return;
        }

        StageWindow stage = _stageWindow;
        _stageWindow = null;
        stage.Closed -= OnStageWindowClosed;

        try
        {
            stage.Close();
        }
        catch (Exception ex)
        {
            AppLogger.Error("Gagal menutup StageWindow.", ex);
        }
    }

    private void OnStageWindowClosed(object? sender, EventArgs e)
    {
        _stageWindow = null;

        if (!_isShuttingDown && _mainViewModel is not null && _mainViewModel.IsStageWindowOpen)
        {
            _syncingStageToggle = true;
            try
            {
                _mainViewModel.IsStageWindowOpen = false;
            }
            finally
            {
                _syncingStageToggle = false;
            }
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _isShuttingDown = true;

        try
        {
            if (_mainViewModel is not null)
            {
                _mainViewModel.RequestExitOutputFullscreen -= OnRequestExitOutputFullscreen;
                _mainViewModel.SettingsChanged -= OnSettingsChanged;
                _mainViewModel.RequestToggleStageWindow -= OnRequestToggleStageWindow;
            }

            if (_displayManager is not null)
            {
                _displayManager.DisplaysChanged -= OnDisplaysChanged;
            }

            CloseStageWindow();

            if (_outputWindow is not null)
            {
                try
                {
                    _outputWindow.Close();
                }
                catch (Exception ex)
                {
                    AppLogger.Error("Gagal menutup OutputWindow saat keluar.", ex);
                }

                _outputWindow = null;
            }

            _mainViewModel?.Dispose();
            _stageViewModel?.Dispose();
            _videoPlayer?.Dispose();
            _displayManager?.Dispose();

            AppLogger.Info("Aplikasi ChurchStage ditutup dengan bersih.");
        }
        catch (Exception ex)
        {
            AppLogger.Error("Terjadi kesalahan saat menutup sumber daya ChurchStage.", ex);
        }

        base.OnExit(e);
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLogger.Error("Pengecualian UI tidak tertangani (DispatcherUnhandledException).", e.Exception);
        e.Handled = true;

        MessageBox.Show(
            $"Terjadi kesalahan pada antarmuka:\n{e.Exception.Message}\n\nAplikasi tetap berjalan dan galat telah dicatat ke log.",
            "ChurchStage — Peringatan",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }

    private static void OnAppDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        var ex = e.ExceptionObject as Exception;
        AppLogger.Error("Pengecualian domain aplikasi tidak tertangani (AppDomain.UnhandledException).", ex);
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        AppLogger.Error("Pengecualian tugas asinkron tidak teramati (UnobservedTaskException).", e.Exception);
        e.SetObserved();
    }
}
