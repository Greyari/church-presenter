#nullable enable

using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ChurchStage.Models;
using ChurchStage.Services;
using ChurchStage.ViewModels;

namespace ChurchStage.Views;

/// <summary>
/// Jendela utama layar proyektor (Audience Output) berarsitektur Dual-Layer Pure-WPF
/// (<see cref="BackgroundLayerA"/> dan <see cref="BackgroundLayerB"/>) yang mendukung crossfade halus
/// Image↔Image, Image↔Video, dan Video↔Video tanpa konflik airspace HwndHost, dilengkapi efek Ken Burns
/// untuk gambar statis serta sinkronisasi presisi <see cref="OutputOverlayWindow"/> pada DPI PerMonitorV2.
/// </summary>
public partial class OutputWindow : Window
{
    private const double WindowedDefaultWidth = 960.0;
    private const double WindowedDefaultHeight = 540.0;
    private static readonly TimeSpan KenBurnsDuration = TimeSpan.FromSeconds(22);

    private readonly OutputViewModel _viewModel;
    private readonly DisplayManagerService _displayManager;
    private readonly OutputOverlayWindow _overlayWindow;

    private int _kenBurnsActiveSlot = -1;
    private bool _isClosing;

    public OutputWindow(
        OutputViewModel viewModel,
        VideoPlayerService videoPlayer,
        DisplayManagerService displayManager)
    {
        ArgumentNullException.ThrowIfNull(videoPlayer);
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _displayManager = displayManager ?? throw new ArgumentNullException(nameof(displayManager));

        InitializeComponent();
        DataContext = _viewModel;

        _overlayWindow = new OutputOverlayWindow(_viewModel);

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        Loaded += OnLoaded;
        LocationChanged += OnBoundsTriggerChanged;
        SizeChanged += OnBoundsTriggerChanged;
        StateChanged += OnStateChanged;
        IsVisibleChanged += OnIsVisibleChanged;
        DpiChanged += OnDpiChanged;
        ContentHost.SizeChanged += OnBoundsTriggerChanged;
        Closing += OnWindowClosing;
    }

    /// <summary>
    /// Mengatur tata letak layar Output sebagai layar penuh tanpa bingkai pada monitor target,
    /// atau sebagai jendela berbingkai 16:9 yang dapat diubah ukurannya pada mode monitor tunggal.
    /// </summary>
    public void ApplyMonitorLayout(MonitorInfo? targetMonitor, bool isSingleMonitor)
    {
        if (!isSingleMonitor && targetMonitor is not null)
        {
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;

            Rect bounds = _displayManager.GetMonitorBoundsInDips(targetMonitor, this);
            if (!bounds.IsEmpty)
            {
                Left = bounds.Left;
                Top = bounds.Top;
                Width = bounds.Width;
                Height = bounds.Height;

                // Hitung ulang setelah berpindah monitor agar akurat pada DPI berbeda (PerMonitorV2)
                Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
                {
                    if (_isClosing)
                    {
                        return;
                    }

                    Rect refinedBounds = _displayManager.GetMonitorBoundsInDips(targetMonitor, this);
                    if (!refinedBounds.IsEmpty)
                    {
                        Left = refinedBounds.Left;
                        Top = refinedBounds.Top;
                        Width = refinedBounds.Width;
                        Height = refinedBounds.Height;
                    }

                    SyncOverlayBounds();
                }));
            }
        }
        else
        {
            ApplyWindowedLayout();
        }

        SyncOverlayBounds();
        Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(SyncOverlayBounds));
    }

    /// <summary>
    /// Keluar dari mode layar penuh dan mengembalikan jendela Output menjadi jendela berbingkai 16:9.
    /// </summary>
    public void ExitFullscreen()
    {
        ApplyWindowedLayout();
        SyncOverlayBounds();
        Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(SyncOverlayBounds));
    }

    private void ApplyWindowedLayout()
    {
        WindowState = WindowState.Normal;
        WindowStyle = WindowStyle.SingleBorderWindow;
        ResizeMode = ResizeMode.CanResize;
        Topmost = false;
        Title = "ChurchStage - Layar Output";
        Width = WindowedDefaultWidth;
        Height = WindowedDefaultHeight;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        InitializeBackgroundLayers();
        UpdateBackgroundMotion();
        EnsureOverlayShownAndSynced();
    }

    private void OnBoundsTriggerChanged(object? sender, EventArgs e)
    {
        SyncOverlayBounds();
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (_isClosing)
        {
            return;
        }

        if (WindowState == WindowState.Minimized)
        {
            if (_overlayWindow.IsVisible)
            {
                _overlayWindow.Hide();
            }
        }
        else
        {
            EnsureOverlayShownAndSynced();
        }
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_isClosing)
        {
            return;
        }

        if (IsVisible && WindowState != WindowState.Minimized)
        {
            EnsureOverlayShownAndSynced();
        }
        else if (_overlayWindow.IsVisible)
        {
            _overlayWindow.Hide();
        }
    }

    private void OnDpiChanged(object sender, DpiChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(SyncOverlayBounds));
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => HandleViewModelPropertyChanged(e.PropertyName));
            return;
        }

        HandleViewModelPropertyChanged(e.PropertyName);
    }

    private void HandleViewModelPropertyChanged(string? propertyName)
    {
        switch (propertyName)
        {
            case nameof(OutputViewModel.BackgroundTransitionVersion):
                RunBackgroundCrossfade();
                break;

            case nameof(OutputViewModel.BackgroundMotionEnabled):
            case nameof(OutputViewModel.IsNormalMode):
            case nameof(OutputViewModel.IsBlackScreen):
            case nameof(OutputViewModel.IsLogoScreen):
            case nameof(OutputViewModel.IsVideoBackground):
            case nameof(OutputViewModel.ActiveBackgroundLayer):
            case nameof(OutputViewModel.IsStandaloneVideoActive):
                UpdateBackgroundMotion();
                break;
        }
    }

    /// <summary>
    /// Menyelaraskan opasitas awal lapisan A dan B tanpa animasi saat jendela pertama kali dimuat.
    /// </summary>
    private void InitializeBackgroundLayers()
    {
        BackgroundLayerA.BeginAnimation(OpacityProperty, null);
        BackgroundLayerB.BeginAnimation(OpacityProperty, null);

        BackgroundLayerA.Opacity = _viewModel.ActiveBackgroundLayer == 0 ? 1.0 : 0.0;
        BackgroundLayerB.Opacity = _viewModel.ActiveBackgroundLayer == 1 ? 1.0 : 0.0;
    }

    /// <summary>
    /// Menjalankan animasi crossfade halus 60 FPS antar lapisan latar belakang A dan B.
    /// </summary>
    private void RunBackgroundCrossfade()
    {
        if (_isClosing)
        {
            return;
        }

        TimeSpan duration = TimeSpan.FromMilliseconds(Math.Clamp(_viewModel.BackgroundCrossfadeDurationMs, 300, 2500));
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        int activeSlot = _viewModel.ActiveBackgroundLayer;

        double targetOpacityA = activeSlot == 0 ? 1.0 : 0.0;
        double targetOpacityB = activeSlot == 1 ? 1.0 : 0.0;

        var animA = new DoubleAnimation
        {
            To = targetOpacityA,
            Duration = duration,
            EasingFunction = ease,
            FillBehavior = FillBehavior.HoldEnd
        };
        Timeline.SetDesiredFrameRate(animA, 60);

        var animB = new DoubleAnimation
        {
            To = targetOpacityB,
            Duration = duration,
            EasingFunction = ease,
            FillBehavior = FillBehavior.HoldEnd
        };
        Timeline.SetDesiredFrameRate(animB, 60);

        BackgroundLayerA.BeginAnimation(OpacityProperty, animA);
        BackgroundLayerB.BeginAnimation(OpacityProperty, animB);

        UpdateBackgroundMotion();
    }

    /// <summary>
    /// Menjalankan efek gerakan lembut Ken Burns pada lapisan gambar aktif dan mereset transformasi
    /// secara bersih pada lapisan video atau saat efek gerakan dinonaktifkan.
    /// </summary>
    private void UpdateBackgroundMotion()
    {
        if (_isClosing)
        {
            return;
        }

        int activeSlot = _viewModel.ActiveBackgroundLayer;
        if (activeSlot < 0
            || !_viewModel.IsNormalMode
            || !_viewModel.BackgroundMotionEnabled
            || _viewModel.IsStandaloneVideoActive)
        {
            StopAllBackgroundMotion();
            return;
        }

        if (_viewModel.IsVideoBackground)
        {
            // Pastikan lapisan video selalu 1:1 tanpa zoom/geser
            if (activeSlot == 0)
            {
                StopLayerMotion(ScaleLayerA, TranslateLayerA);
            }
            else if (activeSlot == 1)
            {
                StopLayerMotion(ScaleLayerB, TranslateLayerB);
            }

            if (_kenBurnsActiveSlot == activeSlot)
            {
                _kenBurnsActiveSlot = -1;
            }
            return;
        }

        // Mode gambar statis dengan BackgroundMotionEnabled aktif
        if (_kenBurnsActiveSlot == activeSlot)
        {
            return;
        }

        if (activeSlot == 0)
        {
            StartLayerKenBurns(ScaleLayerA, TranslateLayerA);
            _kenBurnsActiveSlot = 0;
        }
        else if (activeSlot == 1)
        {
            StartLayerKenBurns(ScaleLayerB, TranslateLayerB);
            _kenBurnsActiveSlot = 1;
        }
    }

    private static void StartLayerKenBurns(ScaleTransform scale, TranslateTransform translate)
    {
        StopLayerMotion(scale, translate);

        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };

        var scaleXAnim = new DoubleAnimation
        {
            From = 1.04,
            To = 1.14,
            Duration = KenBurnsDuration,
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = ease
        };
        Timeline.SetDesiredFrameRate(scaleXAnim, 60);

        var scaleYAnim = new DoubleAnimation
        {
            From = 1.04,
            To = 1.14,
            Duration = KenBurnsDuration,
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = ease
        };
        Timeline.SetDesiredFrameRate(scaleYAnim, 60);

        var translateXAnim = new DoubleAnimation
        {
            From = -24.0,
            To = 24.0,
            Duration = KenBurnsDuration,
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = ease
        };
        Timeline.SetDesiredFrameRate(translateXAnim, 60);

        var translateYAnim = new DoubleAnimation
        {
            From = -14.0,
            To = 14.0,
            Duration = KenBurnsDuration,
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = ease
        };
        Timeline.SetDesiredFrameRate(translateYAnim, 60);

        scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleXAnim);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleYAnim);
        translate.BeginAnimation(TranslateTransform.XProperty, translateXAnim);
        translate.BeginAnimation(TranslateTransform.YProperty, translateYAnim);
    }

    private static void StopLayerMotion(ScaleTransform scale, TranslateTransform translate)
    {
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        scale.ScaleX = 1.0;
        scale.ScaleY = 1.0;

        translate.BeginAnimation(TranslateTransform.XProperty, null);
        translate.BeginAnimation(TranslateTransform.YProperty, null);
        translate.X = 0.0;
        translate.Y = 0.0;
    }

    private void StopAllBackgroundMotion()
    {
        StopLayerMotion(ScaleLayerA, TranslateLayerA);
        StopLayerMotion(ScaleLayerB, TranslateLayerB);
        _kenBurnsActiveSlot = -1;
    }

    private void EnsureOverlayShownAndSynced()
    {
        if (_isClosing || !IsLoaded || !IsVisible || WindowState == WindowState.Minimized)
        {
            return;
        }

        try
        {
            if (_overlayWindow.Owner != this)
            {
                _overlayWindow.Owner = this;
            }

            if (!_overlayWindow.IsVisible)
            {
                _overlayWindow.Show();
            }

            SyncOverlayBounds();
        }
        catch (Exception ex)
        {
            AppLogger.Error("Gagal menampilkan OutputOverlayWindow.", ex);
        }
    }

    /// <summary>
    /// Menyelaraskan koordinat dan dimensi <see cref="OutputOverlayWindow"/> dengan area klien
    /// <see cref="OutputWindow"/> dalam satuan DIP WPF yang akurat terhadap DPI PerMonitorV2.
    /// </summary>
    private void SyncOverlayBounds()
    {
        if (_isClosing || !IsLoaded || !IsVisible || WindowState == WindowState.Minimized)
        {
            return;
        }

        PresentationSource? source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is null)
        {
            return;
        }

        double hostWidth = ContentHost.ActualWidth;
        double hostHeight = ContentHost.ActualHeight;
        if (hostWidth <= 0 || hostHeight <= 0)
        {
            return;
        }

        try
        {
            Point topLeftDevice = ContentHost.PointToScreen(new Point(0, 0));
            Point bottomRightDevice = ContentHost.PointToScreen(new Point(hostWidth, hostHeight));

            Matrix transformFromDevice = source.CompositionTarget.TransformFromDevice;
            Point topLeftDips = transformFromDevice.Transform(topLeftDevice);
            Point bottomRightDips = transformFromDevice.Transform(bottomRightDevice);

            double widthDips = Math.Max(1.0, bottomRightDips.X - topLeftDips.X);
            double heightDips = Math.Max(1.0, bottomRightDips.Y - topLeftDips.Y);

            _overlayWindow.Left = topLeftDips.X;
            _overlayWindow.Top = topLeftDips.Y;
            _overlayWindow.Width = widthDips;
            _overlayWindow.Height = heightDips;
        }
        catch (InvalidOperationException)
        {
            // Dapat terjadi sementara saat visual belum terhubung penuh ke PresentationSource
        }
        catch (Exception ex)
        {
            AppLogger.Error("Gagal menyinkronkan posisi OutputOverlayWindow.", ex);
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        _isClosing = true;
        StopAllBackgroundMotion();

        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        Loaded -= OnLoaded;
        LocationChanged -= OnBoundsTriggerChanged;
        SizeChanged -= OnBoundsTriggerChanged;
        StateChanged -= OnStateChanged;
        IsVisibleChanged -= OnIsVisibleChanged;
        DpiChanged -= OnDpiChanged;
        ContentHost.SizeChanged -= OnBoundsTriggerChanged;

        try
        {
            _overlayWindow.Close();
        }
        catch (Exception ex)
        {
            AppLogger.Error("Gagal menutup OutputOverlayWindow.", ex);
        }
    }
}
