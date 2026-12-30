#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using ChurchStage.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ChurchStage.ViewModels;

/// <summary>
/// ViewModel untuk jendela Pengaturan aplikasi (pemilihan monitor Output/Stage, logo gereja, dan batas pemecahan slide).
/// </summary>
public partial class SettingsViewModel : ObservableObject
{
    private readonly AppSettings _currentSettings;

    /// <summary>
    /// Daftar seluruh monitor yang terdeteksi pada sistem.
    /// </summary>
    public ObservableCollection<MonitorInfo> Monitors { get; }

    [ObservableProperty]
    private MonitorInfo? selectedOutputMonitor;

    [ObservableProperty]
    private MonitorInfo? selectedStageMonitor;

    [ObservableProperty]
    private string logoPath = string.Empty;

    [ObservableProperty]
    private string churchName = "Gereja Lokal";

    [ObservableProperty]
    private int maxLinesPerSlide = 4;

    [ObservableProperty]
    private int maxCharsPerBibleSlide = 180;

    public SettingsViewModel(AppSettings currentSettings, List<MonitorInfo> monitors)
    {
        _currentSettings = currentSettings ?? new AppSettings();
        Monitors = new ObservableCollection<MonitorInfo>(monitors ?? new List<MonitorInfo>());

        LogoPath = _currentSettings.LogoPath ?? string.Empty;
        ChurchName = string.IsNullOrWhiteSpace(_currentSettings.ChurchName)
            ? "Gereja Lokal"
            : _currentSettings.ChurchName;
        MaxLinesPerSlide = _currentSettings.MaxLinesPerSlide > 0 ? _currentSettings.MaxLinesPerSlide : 4;
        MaxCharsPerBibleSlide = _currentSettings.MaxCharsPerBibleSlide >= 40
            ? _currentSettings.MaxCharsPerBibleSlide
            : 180;

        SelectedOutputMonitor = FindMonitorByDeviceName(_currentSettings.OutputMonitorDeviceName)
                                ?? Monitors.FirstOrDefault(m => !m.IsPrimary)
                                ?? Monitors.FirstOrDefault();

        SelectedStageMonitor = FindMonitorByDeviceName(_currentSettings.StageMonitorDeviceName)
                               ?? Monitors.Where(m => !m.IsPrimary).Skip(1).FirstOrDefault();
    }

    private MonitorInfo? FindMonitorByDeviceName(string? deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
        {
            return null;
        }

        return Monitors.FirstOrDefault(m =>
            string.Equals(m.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Membangun objek <see cref="AppSettings"/> terbaru sambil mempertahankan pengaturan tampilan lainnya.
    /// </summary>
    public AppSettings BuildUpdatedSettings()
    {
        return new AppSettings
        {
            OutputMonitorDeviceName = SelectedOutputMonitor?.DeviceName ?? string.Empty,
            StageMonitorDeviceName = SelectedStageMonitor?.DeviceName ?? string.Empty,
            LogoPath = LogoPath?.Trim() ?? string.Empty,
            ChurchName = string.IsNullOrWhiteSpace(ChurchName) ? "Gereja Lokal" : ChurchName.Trim(),
            MaxLinesPerSlide = Math.Clamp(MaxLinesPerSlide, 1, 12),
            MaxCharsPerBibleSlide = Math.Clamp(MaxCharsPerBibleSlide, 60, 600),

            // Pertahankan pengaturan tampilan proyeksi dari panel kanan
            DimmerOpacity = _currentSettings.DimmerOpacity,
            FontFamilyName = _currentSettings.FontFamilyName,
            MaxFontSize = _currentSettings.MaxFontSize,
            StrokeThickness = _currentSettings.StrokeThickness,
            DropShadowEnabled = _currentSettings.DropShadowEnabled,
            AlertSpeed = _currentSettings.AlertSpeed,
            TextAnimation = _currentSettings.TextAnimation,
            TextAnimationDurationMs = _currentSettings.TextAnimationDurationMs,
            BackgroundMotionEnabled = _currentSettings.BackgroundMotionEnabled,
            DefaultLyricMotionStyle = _currentSettings.DefaultLyricMotionStyle,
            FollowSlideMotionPreset = _currentSettings.FollowSlideMotionPreset,
            BackgroundCrossfadeDurationMs = _currentSettings.BackgroundCrossfadeDurationMs
        };
    }
}
