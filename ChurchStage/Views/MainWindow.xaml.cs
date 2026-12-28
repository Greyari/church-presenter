#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using ChurchStage.Models;
using ChurchStage.Services;
using ChurchStage.ViewModels;
using Microsoft.Win32;

namespace ChurchStage.Views;

/// <summary>
/// Jendela utama Kontrol Operator ChurchStage.
/// Menangani interaksi dialog (Editor Lagu, Pengaturan, Impor Media/Alkitab, Simpan/Muat Setlist),
/// pengurutan Setlist dengan drag-and-drop, serta pintasan papan ketik global.
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly HotkeyService _hotkeyService;
    private readonly DisplayManagerService _displayManager;
    private readonly SongParserService _songParser;

    private Point _setlistDragStartPoint;
    private bool _isDraggingSetlistItem;

    public MainWindow(
        MainViewModel viewModel,
        HotkeyService hotkeyService,
        DisplayManagerService displayManager,
        SongParserService songParser)
    {
        InitializeComponent();

        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _hotkeyService = hotkeyService ?? throw new ArgumentNullException(nameof(hotkeyService));
        _displayManager = displayManager ?? throw new ArgumentNullException(nameof(displayManager));
        _songParser = songParser ?? throw new ArgumentNullException(nameof(songParser));

        DataContext = _viewModel;

        _displayManager.DisplaysChanged += OnDisplaysChanged;
        _viewModel.Output.PropertyChanged += OnOutputPropertyChanged;
        Loaded += (_, _) =>
        {
            UpdateMonitorBadge();
            SyncInitialPreviewBackgroundLayers();
        };
        Closed += (_, _) =>
        {
            _displayManager.DisplaysChanged -= OnDisplaysChanged;
            _viewModel.Output.PropertyChanged -= OnOutputPropertyChanged;
        };
    }

    // --- Animasi Pratinjau Langsung (Dual-Layer Crossfade) ---

    private void OnOutputPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OutputViewModel.BackgroundTransitionVersion))
        {
            Dispatcher.BeginInvoke(PlayPreviewBackgroundCrossfade);
        }
    }

    private void SyncInitialPreviewBackgroundLayers()
    {
        int activeLayer = _viewModel.Output.ActiveBackgroundLayer;
        PreviewBgLayerA.Opacity = activeLayer == 0 ? 1.0 : 0.0;
        PreviewBgLayerB.Opacity = activeLayer == 1 ? 1.0 : 0.0;
    }

    private void PlayPreviewBackgroundCrossfade()
    {
        int activeLayer = _viewModel.Output.ActiveBackgroundLayer;
        int durationMs = Math.Clamp(_viewModel.Output.BackgroundCrossfadeDurationMs, 300, 2500);
        var duration = TimeSpan.FromMilliseconds(durationMs);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };

        double targetA = activeLayer == 0 ? 1.0 : 0.0;
        double targetB = activeLayer == 1 ? 1.0 : 0.0;

        PreviewBgLayerA.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(targetA, duration) { EasingFunction = ease });
        PreviewBgLayerB.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(targetB, duration) { EasingFunction = ease });
    }

    // --- Video Player Standalone & Video Lirik Transparan ---

    private void ImportPlaylistVideos_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Impor Video ke Daftar Putar",
            Filter = "File Video (*.mp4;*.mov;*.mkv;*.avi)|*.mp4;*.mov;*.mkv;*.avi|Semua File (*.*)|*.*",
            Multiselect = true,
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) == true && dialog.FileNames.Length > 0)
        {
            _viewModel.ImportPlaylistVideos(dialog.FileNames);
        }
    }

    private void VideoPlaylist_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel.SelectedPlaylistVideo is not null)
        {
            _viewModel.PlayPlaylistVideoCommand.Execute(_viewModel.SelectedPlaylistVideo);
        }
    }

    private void StandaloneTimelineSlider_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _viewModel.SeekStandalone(StandaloneTimelineSlider.Value);
    }

    private void StandaloneTimelineSlider_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        _viewModel.SeekStandalone(StandaloneTimelineSlider.Value);
    }

    private void BrowseOverlayVideo_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Pilih Video Lirik Transparan (.mov / .webm)",
            Filter = "Video Transparan (*.mov;*.webm;*.mp4)|*.mov;*.webm;*.mp4|Semua File (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) == true)
        {
            _viewModel.AttachOverlayVideoToSlide(dialog.FileName);
        }
    }

    private void ImportOverlayVideos_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Impor Video Lirik Transparan",
            Filter = "Video Lirik (*.mov;*.webm;*.mp4)|*.mov;*.webm;*.mp4|Semua File (*.*)|*.*",
            Multiselect = true,
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) == true && dialog.FileNames.Length > 0)
        {
            _viewModel.ImportOverlayVideos(dialog.FileNames);
        }
    }

    private void OverlayVideoList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count > 0 && e.AddedItems[0] is VideoPlaylistItem item)
        {
            _viewModel.PlayDirectOverlayVideoCommand.Execute(item);
        }
    }

    // --- Pintasan Papan Ketik (Hotkey) ---

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        _hotkeyService.HandlePreviewKeyDown(e, _viewModel.HandleHotkeyAction);
    }

    // --- Info Monitor pada Toolbar ---

    private void OnDisplaysChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(UpdateMonitorBadge);
    }

    private void UpdateMonitorBadge()
    {
        List<MonitorInfo> monitors = _displayManager.GetMonitors();
        if (monitors.Count <= 1)
        {
            MonitorInfoText.Text = "Mode 1 Monitor (Output Jendela)";
            MonitorStatusDot.Fill = (Brush)FindResource("WarningBrush");
        }
        else
        {
            MonitorInfoText.Text = $"{monitors.Count} Monitor Terdeteksi";
            MonitorStatusDot.Fill = (Brush)FindResource("LiveHighlightBrush");
        }
    }

    // --- Dialog Pengaturan ---

    private async void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        List<MonitorInfo> monitors = _displayManager.GetMonitors();
        var settingsVm = new SettingsViewModel(_viewModel.CurrentSettings, monitors);
        var dialog = new SettingsWindow(settingsVm)
        {
            Owner = this
        };

        if (dialog.ShowDialog() == true)
        {
            AppSettings updated = settingsVm.BuildUpdatedSettings();
            await _viewModel.ApplyAndSaveSettingsAsync(updated);
            UpdateMonitorBadge();
        }
    }

    // --- Interaksi Daftar Lagu & Dialog Editor Lagu ---

    private void SongList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count > 0 && e.AddedItems[0] is Song song)
        {
            _viewModel.SelectSong(song);
        }
    }

    private void SongList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel.SelectedSong is not null)
        {
            _viewModel.AddSongToSetlistCommand.Execute(_viewModel.SelectedSong);
        }
    }

    private async void AddSong_Click(object sender, RoutedEventArgs e)
    {
        var editorVm = new SongEditorViewModel(
            existingSong: null,
            parser: _songParser,
            maxLinesPerSlide: _viewModel.CurrentSettings.MaxLinesPerSlide);

        var dialog = new SongEditorWindow(editorVm)
        {
            Owner = this
        };

        if (dialog.ShowDialog() == true)
        {
            Song newSong = editorVm.BuildSong();
            await _viewModel.SaveSongAsync(newSong);
        }
    }

    private async void EditSong_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedSong is null)
        {
            _viewModel.StatusMessage = "Pilih lagu yang ingin disunting terlebih dahulu.";
            return;
        }

        var editorVm = new SongEditorViewModel(
            existingSong: _viewModel.SelectedSong,
            parser: _songParser,
            maxLinesPerSlide: _viewModel.CurrentSettings.MaxLinesPerSlide);

        var dialog = new SongEditorWindow(editorVm)
        {
            Owner = this
        };

        if (dialog.ShowDialog() == true)
        {
            Song updatedSong = editorVm.BuildSong();
            await _viewModel.SaveSongAsync(updatedSong);
        }
    }

    private async void DeleteSong_Click(object sender, RoutedEventArgs e)
    {
        Song? target = _viewModel.SelectedSong;
        if (target is null)
        {
            _viewModel.StatusMessage = "Pilih lagu yang ingin dihapus terlebih dahulu.";
            return;
        }

        MessageBoxResult confirm = MessageBox.Show(
            this,
            $"Hapus lagu \"{target.Title}\" dari perpustakaan?",
            "Konfirmasi Hapus Lagu",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm == MessageBoxResult.Yes)
        {
            await _viewModel.DeleteSongAsync(target);
        }
    }

    // --- Impor Alkitab XML ---

    private async void ImportBibleXml_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Pilih File Alkitab XML (Zefania / OSIS)",
            Filter = "File XML Alkitab (*.xml)|*.xml|Semua File (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) == true)
        {
            await _viewModel.ImportBibleXmlAsync(dialog.FileName, code: null, name: null);
        }
    }

    // --- Impor Media (Gambar & Video) ---

    private async void ImportMedia_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Impor Media Latar Belakang",
            Filter = "Media (*.mp4;*.mov;*.webm;*.jpg;*.jpeg;*.png)|*.mp4;*.mov;*.webm;*.jpg;*.jpeg;*.png|Video (*.mp4;*.mov;*.webm)|*.mp4;*.mov;*.webm|Gambar (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png|Semua File (*.*)|*.*",
            Multiselect = true,
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) == true && dialog.FileNames.Length > 0)
        {
            await _viewModel.ImportMediaFilesAsync(dialog.FileNames);
        }
    }

    // --- Simpan & Muat Setlist (JSON) ---

    private async void SaveSetlist_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Simpan Daftar Ibadah (Setlist)",
            Filter = "File Setlist JSON (*.json)|*.json",
            DefaultExt = ".json",
            FileName = $"Setlist_{DateTime.Now:yyyyMMdd}.json"
        };

        if (dialog.ShowDialog(this) == true)
        {
            await _viewModel.SaveSetlistAsync(dialog.FileName);
        }
    }

    private async void LoadSetlist_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Muat Daftar Ibadah (Setlist)",
            Filter = "File Setlist JSON (*.json)|*.json|Semua File (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) == true)
        {
            await _viewModel.LoadSetlistAsync(dialog.FileName);
        }
    }

    // --- Pengurutan Setlist dengan Drag-and-Drop ---

    private void SetlistListBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _setlistDragStartPoint = e.GetPosition(null);
        _isDraggingSetlistItem = false;
    }

    private void SetlistListBox_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _isDraggingSetlistItem)
        {
            return;
        }

        Point currentPos = e.GetPosition(null);
        Vector diff = _setlistDragStartPoint - currentPos;

        if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        ListBoxItem? listBoxItem = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (listBoxItem?.DataContext is not SetlistItem draggedItem)
        {
            return;
        }

        _isDraggingSetlistItem = true;
        try
        {
            var data = new DataObject(typeof(SetlistItem), draggedItem);
            DragDrop.DoDragDrop(listBoxItem, data, DragDropEffects.Move);
        }
        finally
        {
            _isDraggingSetlistItem = false;
        }
    }

    private void SetlistListBox_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(typeof(SetlistItem)))
        {
            e.Effects = DragDropEffects.Move;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }

        e.Handled = true;
    }

    private void SetlistListBox_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(typeof(SetlistItem)))
        {
            return;
        }

        if (e.Data.GetData(typeof(SetlistItem)) is not SetlistItem droppedItem)
        {
            return;
        }

        int oldIndex = _viewModel.SetlistItems.IndexOf(droppedItem);
        if (oldIndex < 0)
        {
            return;
        }

        ListBoxItem? targetContainer = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        int newIndex;

        if (targetContainer?.DataContext is SetlistItem targetItem)
        {
            newIndex = _viewModel.SetlistItems.IndexOf(targetItem);
        }
        else
        {
            newIndex = _viewModel.SetlistItems.Count - 1;
        }

        if (newIndex >= 0 && oldIndex != newIndex)
        {
            _viewModel.ReorderSetlistItem(oldIndex, newIndex);
        }
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }
}

/// <summary>
/// Konverter aman dari path berkas gambar ke <see cref="BitmapImage"/> dengan <see cref="BitmapCacheOption.OnLoad"/>
/// agar tidak mengunci berkas di disk dan mengembalikan null bila path kosong atau tidak ditemukan.
/// </summary>
public sealed class PathToImageSourceConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            bitmap.DecodePixelWidth = 320;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return Binding.DoNothing;
    }
}

/// <summary>
/// Konverter pembalik nilai boolean; bila parameter "Visibility" diberikan, mengembalikan Visibility terbalik.
/// </summary>
public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool flag = value is bool b && b;
        bool inverted = !flag;

        if (parameter is string mode && string.Equals(mode, "Visibility", StringComparison.OrdinalIgnoreCase))
        {
            return inverted ? Visibility.Visible : Visibility.Collapsed;
        }

        return inverted;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is bool b)
        {
            return !b;
        }

        return Binding.DoNothing;
    }
}
