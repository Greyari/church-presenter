#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using ChurchStage.Models;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace ChurchStage.Services;

/// <summary>
/// Layanan manajemen layar/monitor untuk mendeteksi tampilan proyektor (Output) dan layar panggung (Stage).
/// Mendukung konversi piksel fisik ke DIP WPF untuk skenario DPI PerMonitorV2.
/// </summary>
public class DisplayManagerService : IDisposable
{
    private bool _disposed;

    /// <summary>
    /// Dipicu ketika konfigurasi monitor sistem berubah (misalnya proyektor dipasang atau dicabut).
    /// </summary>
    public event EventHandler? DisplaysChanged;

    public DisplayManagerService()
    {
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    /// <summary>
    /// Bernilai true apabila komputer hanya memiliki satu monitor aktif.
    /// </summary>
    public bool IsSingleMonitor => WinForms.Screen.AllScreens.Length <= 1;

    /// <summary>
    /// Mengambil daftar seluruh monitor yang terhubung ke sistem.
    /// </summary>
    public List<MonitorInfo> GetMonitors()
    {
        WinForms.Screen[] screens = WinForms.Screen.AllScreens;
        var monitors = new List<MonitorInfo>(screens.Length);

        for (int i = 0; i < screens.Length; i++)
        {
            WinForms.Screen screen = screens[i];
            string primarySuffix = screen.Primary ? " - Utama" : string.Empty;

            monitors.Add(new MonitorInfo
            {
                DeviceName = screen.DeviceName,
                DisplayName = $"Monitor {i + 1} ({screen.Bounds.Width}x{screen.Bounds.Height}){primarySuffix}",
                IsPrimary = screen.Primary,
                X = screen.Bounds.X,
                Y = screen.Bounds.Y,
                Width = screen.Bounds.Width,
                Height = screen.Bounds.Height
            });
        }

        return monitors;
    }

    /// <summary>
    /// Mendapatkan monitor Output bawaan (monitor non-utama pertama, atau null jika hanya 1 monitor).
    /// </summary>
    public MonitorInfo? GetDefaultOutputMonitor()
    {
        List<MonitorInfo> monitors = GetMonitors();
        if (monitors.Count <= 1)
        {
            return null;
        }

        return monitors.FirstOrDefault(m => !m.IsPrimary);
    }

    /// <summary>
    /// Mendapatkan monitor Stage bawaan (monitor non-utama kedua, atau null jika kurang dari 3 monitor).
    /// </summary>
    public MonitorInfo? GetDefaultStageMonitor()
    {
        List<MonitorInfo> monitors = GetMonitors();
        if (monitors.Count < 3)
        {
            return null;
        }

        return monitors.Where(m => !m.IsPrimary).Skip(1).FirstOrDefault();
    }

    /// <summary>
    /// Menentukan monitor Output berdasarkan nama perangkat tersimpan, dengan fallback ke bawaan.
    /// </summary>
    public MonitorInfo? ResolveOutputMonitor(string? savedDeviceName)
    {
        if (!string.IsNullOrWhiteSpace(savedDeviceName))
        {
            MonitorInfo? match = GetMonitors()
                .FirstOrDefault(m => string.Equals(m.DeviceName, savedDeviceName, StringComparison.OrdinalIgnoreCase));
            if (match != null)
            {
                return match;
            }
        }

        return GetDefaultOutputMonitor();
    }

    /// <summary>
    /// Menentukan monitor Stage berdasarkan nama perangkat tersimpan, dengan fallback ke bawaan.
    /// </summary>
    public MonitorInfo? ResolveStageMonitor(string? savedDeviceName)
    {
        if (!string.IsNullOrWhiteSpace(savedDeviceName))
        {
            MonitorInfo? match = GetMonitors()
                .FirstOrDefault(m => string.Equals(m.DeviceName, savedDeviceName, StringComparison.OrdinalIgnoreCase));
            if (match != null)
            {
                return match;
            }
        }

        return GetDefaultStageMonitor();
    }

    /// <summary>
    /// Mengonversi batas koordinat monitor dari piksel fisik (WinForms) ke satuan DIP WPF
    /// agar penempatan jendela akurat pada konfigurasi DPI PerMonitorV2.
    /// </summary>
    public Rect GetMonitorBoundsInDips(MonitorInfo monitor, Visual visual)
    {
        if (monitor == null)
        {
            return Rect.Empty;
        }

        // Gunakan matriks TransformFromDevice dari PresentationSource jika visual sudah memiliki HWND
        if (visual != null)
        {
            PresentationSource? source = PresentationSource.FromVisual(visual);
            if (source?.CompositionTarget != null)
            {
                Matrix transform = source.CompositionTarget.TransformFromDevice;
                Point topLeft = transform.Transform(new Point(monitor.X, monitor.Y));
                Point bottomRight = transform.Transform(new Point(monitor.X + monitor.Width, monitor.Y + monitor.Height));
                return new Rect(topLeft, bottomRight);
            }

            // Fallback menggunakan DpiScale dari VisualTreeHelper bila jendela belum ditampilkan
            DpiScale dpi = VisualTreeHelper.GetDpi(visual);
            double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
            double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

            return new Rect(
                monitor.X / scaleX,
                monitor.Y / scaleY,
                monitor.Width / scaleX,
                monitor.Height / scaleY);
        }

        return new Rect(monitor.X, monitor.Y, monitor.Width, monitor.Height);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        AppLogger.Info("Konfigurasi monitor sistem berubah.");
        DisplaysChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        GC.SuppressFinalize(this);
    }
}
