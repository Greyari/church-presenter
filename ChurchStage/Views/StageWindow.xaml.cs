#nullable enable

using System;
using System.Windows;
using System.Windows.Threading;
using ChurchStage.Models;
using ChurchStage.Services;
using ChurchStage.ViewModels;

namespace ChurchStage.Views;

/// <summary>
/// Jendela tampilan panggung (Stage Display / Confidence Monitor) berlatar hitam pekat
/// untuk pemusik dan pemimpin pujian, menampilkan jam digital, slide aktif, serta slide berikutnya.
/// </summary>
public partial class StageWindow : Window
{
    private const double WindowedDefaultWidth = 1024.0;
    private const double WindowedDefaultHeight = 600.0;

    private readonly StageViewModel _viewModel;
    private readonly DisplayManagerService _displayManager;

    public StageWindow(StageViewModel viewModel, DisplayManagerService displayManager)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _displayManager = displayManager ?? throw new ArgumentNullException(nameof(displayManager));

        InitializeComponent();
        DataContext = _viewModel;
    }

    /// <summary>
    /// Mengatur tata letak jendela Stage Display menjadi layar penuh tanpa bingkai pada monitor target,
    /// atau jendela normal 1024x600 yang dapat diubah ukurannya apabila monitor target tidak tersedia.
    /// </summary>
    public void ApplyMonitorLayout(MonitorInfo? targetMonitor)
    {
        if (targetMonitor is not null)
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

                // Hitung ulang setelah berpindah monitor untuk akurasi PerMonitorV2 DPI
                Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
                {
                    Rect refinedBounds = _displayManager.GetMonitorBoundsInDips(targetMonitor, this);
                    if (!refinedBounds.IsEmpty)
                    {
                        Left = refinedBounds.Left;
                        Top = refinedBounds.Top;
                        Width = refinedBounds.Width;
                        Height = refinedBounds.Height;
                    }
                }));
            }
        }
        else
        {
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            Topmost = false;
            Title = "ChurchStage - Stage Display";
            Width = WindowedDefaultWidth;
            Height = WindowedDefaultHeight;
        }
    }
}
