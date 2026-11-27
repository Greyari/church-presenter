#nullable enable

using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using ChurchStage.Services;
using ChurchStage.ViewModels;

namespace ChurchStage.Views;

/// <summary>
/// Jendela transparan yang berada tepat di atas <see cref="OutputWindow"/>.
/// Merender lapisan peredup (Dimmer), partikel cahaya ibadah melayang, video lirik transparan
/// (Overlay Video), Tipografi Kinetik Live (<see cref="ChurchStage.Controls.KineticLyricPresenter"/>),
/// pengumuman darurat berjalan (Marquee 60 FPS), serta mode Layar Hitam dan Layar Logo tanpa mencuri fokus.
/// </summary>
public partial class OutputOverlayWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int ParticleCount = 18;

    private readonly OutputViewModel _viewModel;
    private bool _isMarqueeQueued;
    private bool _isParticlesQueued;
    private Storyboard? _particlesStoryboard;
    private Size _lastParticlesSize;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    public OutputOverlayWindow(OutputViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));

        InitializeComponent();
        DataContext = _viewModel;

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        Loaded += OnLoaded;
        AlertTrackContainer.SizeChanged += OnAlertTrackSizeChanged;
        ParticlesCanvas.SizeChanged += OnParticlesCanvasSizeChanged;
    }

    /// <summary>
    /// Menerapkan gaya Win32 extended agar overlay tidak mengambil fokus keyboard dan meneruskan klik mouse.
    /// </summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        try
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
                exStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT;
                SetWindowLong(hwnd, GWL_EXSTYLE, exStyle);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("Gagal menerapkan gaya Win32 pada OutputOverlayWindow.", ex);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        Loaded -= OnLoaded;
        AlertTrackContainer.SizeChanged -= OnAlertTrackSizeChanged;
        ParticlesCanvas.SizeChanged -= OnParticlesCanvasSizeChanged;
        StopAlertMarquee();
        StopParticles();

        base.OnClosed(e);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateLogoVisual();
        QueueAlertMarqueeUpdate();
        QueueParticlesUpdate();
    }

    private void OnAlertTrackSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_viewModel.IsAlertVisible)
        {
            QueueAlertMarqueeUpdate();
        }
    }

    private void OnParticlesCanvasSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (ShouldShowParticles()
            && (Math.Abs(e.NewSize.Width - _lastParticlesSize.Width) > 20.0
                || Math.Abs(e.NewSize.Height - _lastParticlesSize.Height) > 20.0))
        {
            QueueParticlesUpdate();
        }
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
            case nameof(OutputViewModel.LogoPath):
            case nameof(OutputViewModel.HasLogoImage):
                UpdateLogoVisual();
                break;

            case nameof(OutputViewModel.IsAlertVisible):
            case nameof(OutputViewModel.AlertText):
            case nameof(OutputViewModel.AlertSpeed):
                QueueAlertMarqueeUpdate();
                break;

            case nameof(OutputViewModel.BackgroundMotionEnabled):
            case nameof(OutputViewModel.IsNormalMode):
            case nameof(OutputViewModel.IsBlackScreen):
            case nameof(OutputViewModel.IsLogoScreen):
            case nameof(OutputViewModel.IsVideoBackground):
            case nameof(OutputViewModel.BackgroundImagePath):
            case nameof(OutputViewModel.ActiveBackgroundLayer):
            case nameof(OutputViewModel.HasActiveBackground):
            case nameof(OutputViewModel.IsStandaloneVideoActive):
                QueueParticlesUpdate();
                break;
        }
    }

    /// <summary>
    /// Memuat gambar logo gereja untuk mode Layar Logo, atau menampilkan nama gereja jika gambar tidak tersedia.
    /// </summary>
    private void UpdateLogoVisual()
    {
        if (_viewModel.HasLogoImage && File.Exists(_viewModel.LogoPath))
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(_viewModel.LogoPath, UriKind.Absolute);
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                bitmap.EndInit();
                bitmap.Freeze();

                LogoImage.Source = bitmap;
                LogoImage.Visibility = Visibility.Visible;
                ChurchNameFallbackText.Visibility = Visibility.Collapsed;
                return;
            }
            catch (Exception ex)
            {
                AppLogger.Error($"Gagal memuat gambar logo gereja '{_viewModel.LogoPath}'.", ex);
            }
        }

        LogoImage.Source = null;
        LogoImage.Visibility = Visibility.Collapsed;
        ChurchNameFallbackText.Visibility = Visibility.Visible;
    }

    private bool ShouldShowParticles()
    {
        return _viewModel.BackgroundMotionEnabled
               && _viewModel.IsNormalMode
               && !_viewModel.IsVideoBackground
               && !_viewModel.IsStandaloneVideoActive
               && _viewModel.HasActiveBackground;
    }

    private void QueueParticlesUpdate()
    {
        if (!ShouldShowParticles())
        {
            StopParticles();
            return;
        }

        if (_isParticlesQueued)
        {
            return;
        }

        _isParticlesQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            _isParticlesQueued = false;
            RebuildParticles();
        }));
    }

    /// <summary>
    /// Membangun lapisan partikel cahaya ibadah melayang (orb gradien radial lembut) dengan animasi 60 FPS.
    /// </summary>
    private void RebuildParticles()
    {
        if (!ShouldShowParticles())
        {
            StopParticles();
            return;
        }

        double width = ParticlesCanvas.ActualWidth > 0 ? ParticlesCanvas.ActualWidth : ActualWidth;
        double height = ParticlesCanvas.ActualHeight > 0 ? ParticlesCanvas.ActualHeight : ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        StopParticles();

        _lastParticlesSize = new Size(width, height);
        ParticlesCanvas.Visibility = Visibility.Visible;

        var storyboard = new Storyboard();
        Timeline.SetDesiredFrameRate(storyboard, 60);

        // Gunakan seed tetap agar distribusi partikel selalu estetik dan merata di layar
        var rng = new Random(7741);
        var sineEase = new SineEase { EasingMode = EasingMode.EaseInOut };

        Color[] palette =
        {
            Color.FromRgb(255, 250, 235), // Putih hangat
            Color.FromRgb(255, 232, 176), // Emas lembut
            Color.FromRgb(210, 232, 255)  // Biru langit lembut
        };

        for (int i = 0; i < ParticleCount; i++)
        {
            double size = rng.NextDouble() * 24.0 + 10.0; // 10 - 34 px
            Color tint = palette[i % palette.Length];
            byte peakAlpha = (byte)rng.Next(95, 165);

            var brush = new RadialGradientBrush
            {
                GradientOrigin = new Point(0.5, 0.5),
                Center = new Point(0.5, 0.5),
                RadiusX = 0.5,
                RadiusY = 0.5
            };
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(peakAlpha, tint.R, tint.G, tint.B), 0.0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(peakAlpha / 3), tint.R, tint.G, tint.B), 0.55));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, tint.R, tint.G, tint.B), 1.0));
            brush.Freeze();

            var translate = new TranslateTransform();
            var orb = new Ellipse
            {
                Width = size,
                Height = size,
                Fill = brush,
                Opacity = 0.35,
                IsHitTestVisible = false,
                RenderTransform = translate
            };

            // Sebar posisi horizontal secara merata dengan variasi acak
            double laneWidth = width / ParticleCount;
            double baseX = (i * laneWidth) + (rng.NextDouble() * laneWidth * 0.75);
            Canvas.SetLeft(orb, Math.Clamp(baseX, 0.0, Math.Max(0.0, width - size)));
            Canvas.SetTop(orb, 0.0);

            ParticlesCanvas.Children.Add(orb);

            // Animasi melayang ke atas berulang dengan offset waktu awal negatif agar langsung tersebar
            double riseSeconds = rng.NextDouble() * 14.0 + 12.0; // 12 - 26 detik
            double phaseOffset = -rng.NextDouble() * riseSeconds;

            var riseAnim = new DoubleAnimation
            {
                From = height + size,
                To = -size * 2.0,
                Duration = TimeSpan.FromSeconds(riseSeconds),
                BeginTime = TimeSpan.FromSeconds(phaseOffset),
                RepeatBehavior = RepeatBehavior.Forever
            };
            Storyboard.SetTarget(riseAnim, orb);
            Storyboard.SetTargetProperty(riseAnim, new PropertyPath("(UIElement.RenderTransform).(TranslateTransform.Y)"));
            storyboard.Children.Add(riseAnim);

            // Animasi ayunan horizontal lembut
            double swayDistance = rng.NextDouble() * 26.0 + 12.0;
            double swaySeconds = rng.NextDouble() * 5.0 + 4.5;
            var swayAnim = new DoubleAnimation
            {
                From = -swayDistance,
                To = swayDistance,
                Duration = TimeSpan.FromSeconds(swaySeconds),
                BeginTime = TimeSpan.FromSeconds(-rng.NextDouble() * swaySeconds),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = sineEase
            };
            Storyboard.SetTarget(swayAnim, orb);
            Storyboard.SetTargetProperty(swayAnim, new PropertyPath("(UIElement.RenderTransform).(TranslateTransform.X)"));
            storyboard.Children.Add(swayAnim);

            // Animasi kilau opasitas lembut
            double pulseSeconds = rng.NextDouble() * 4.0 + 3.5;
            var opacityAnim = new DoubleAnimation
            {
                From = 0.14,
                To = 0.58,
                Duration = TimeSpan.FromSeconds(pulseSeconds),
                BeginTime = TimeSpan.FromSeconds(-rng.NextDouble() * pulseSeconds),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = sineEase
            };
            Storyboard.SetTarget(opacityAnim, orb);
            Storyboard.SetTargetProperty(opacityAnim, new PropertyPath(UIElement.OpacityProperty));
            storyboard.Children.Add(opacityAnim);
        }

        _particlesStoryboard = storyboard;
        _particlesStoryboard.Begin(ParticlesCanvas, true);
    }

    private void StopParticles()
    {
        if (_particlesStoryboard is not null)
        {
            try
            {
                _particlesStoryboard.Stop(ParticlesCanvas);
                _particlesStoryboard.Remove(ParticlesCanvas);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Gagal menghentikan animasi partikel cahaya.", ex);
            }

            _particlesStoryboard = null;
        }

        ParticlesCanvas.Children.Clear();
        ParticlesCanvas.Visibility = Visibility.Collapsed;
    }

    private void QueueAlertMarqueeUpdate()
    {
        if (!_viewModel.IsAlertVisible || string.IsNullOrWhiteSpace(_viewModel.AlertText))
        {
            StopAlertMarquee();
            return;
        }

        if (_isMarqueeQueued)
        {
            return;
        }

        _isMarqueeQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            _isMarqueeQueued = false;
            StartAlertMarquee();
        }));
    }

    /// <summary>
    /// Menjalankan animasi teks berjalan (marquee) 60 FPS dengan durasi proporsional terhadap kecepatan AlertSpeed.
    /// </summary>
    private void StartAlertMarquee()
    {
        if (!_viewModel.IsAlertVisible || string.IsNullOrWhiteSpace(_viewModel.AlertText))
        {
            StopAlertMarquee();
            return;
        }

        double containerWidth = AlertTrackContainer.ActualWidth;
        if (containerWidth <= 0)
        {
            containerWidth = ActualWidth;
        }

        AlertMarqueeText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double textWidth = AlertMarqueeText.DesiredSize.Width;

        if (containerWidth <= 0 || textWidth <= 0)
        {
            return;
        }

        double speed = Math.Max(20.0, _viewModel.AlertSpeed);
        double totalDistance = containerWidth + textWidth;
        double durationSeconds = Math.Max(1.0, totalDistance / speed);

        var animation = new DoubleAnimation
        {
            From = containerWidth,
            To = -textWidth,
            Duration = TimeSpan.FromSeconds(durationSeconds),
            RepeatBehavior = RepeatBehavior.Forever
        };
        Timeline.SetDesiredFrameRate(animation, 60);

        AlertTranslateTransform.BeginAnimation(TranslateTransform.XProperty, animation);
    }

    private void StopAlertMarquee()
    {
        AlertTranslateTransform.BeginAnimation(TranslateTransform.XProperty, null);
        AlertTranslateTransform.X = 0;
    }
}
