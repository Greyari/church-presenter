#nullable enable

using System;
using System.Windows;
using ChurchStage.ViewModels;
using Microsoft.Win32;

namespace ChurchStage.Views;

/// <summary>
/// Jendela dialog Pengaturan untuk memilih monitor Output/Stage, logo gereja, nama gereja,
/// serta batas baris/karakter pemecahan slide.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _viewModel;

    public SettingsWindow(SettingsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = _viewModel;
    }

    private void BrowseLogo_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Pilih Gambar Logo Gereja",
            Filter = "File Gambar (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg|Semua File (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) == true)
        {
            _viewModel.LogoPath = dialog.FileName;
        }
    }

    private void ClearStageMonitor_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.SelectedStageMonitor = null;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
