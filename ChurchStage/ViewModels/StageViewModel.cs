#nullable enable

using System;
using System.Windows.Threading;
using ChurchStage.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ChurchStage.ViewModels;

/// <summary>
/// ViewModel untuk layar panggung (Stage Display / Confidence Monitor) bagi pemusik dan pemimpin pujian.
/// Menampilkan jam digital waktu nyata, teks slide saat ini, serta pratinjau slide berikutnya.
/// </summary>
public partial class StageViewModel : ObservableObject, IDisposable
{
    private const string EndOfSlidesText = "— Akhir —";

    private readonly DispatcherTimer _clockTimer;
    private bool _disposed;

    [ObservableProperty]
    private string currentTime = DateTime.Now.ToString("HH:mm:ss");

    [ObservableProperty]
    private string currentSlideLabel = string.Empty;

    [ObservableProperty]
    private string currentSlideText = string.Empty;

    [ObservableProperty]
    private string nextSlideLabel = string.Empty;

    [ObservableProperty]
    private string nextSlideText = EndOfSlidesText;

    public StageViewModel()
    {
        _clockTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _clockTimer.Tick += OnClockTimerTick;
        _clockTimer.Start();
    }

    private void OnClockTimerTick(object? sender, EventArgs e)
    {
        CurrentTime = DateTime.Now.ToString("HH:mm:ss");
    }

    /// <summary>
    /// Memperbarui tampilan slide aktif dan slide berikutnya pada layar panggung.
    /// </summary>
    public void UpdateSlides(SongSlide? current, SongSlide? next)
    {
        if (current is null)
        {
            CurrentSlideLabel = string.Empty;
            CurrentSlideText = string.Empty;
        }
        else
        {
            CurrentSlideLabel = string.IsNullOrWhiteSpace(current.Label)
                ? current.Reference
                : current.Label;
            CurrentSlideText = current.Text ?? string.Empty;
        }

        if (next is null)
        {
            NextSlideLabel = string.Empty;
            NextSlideText = EndOfSlidesText;
        }
        else
        {
            NextSlideLabel = string.IsNullOrWhiteSpace(next.Label)
                ? next.Reference
                : next.Label;
            NextSlideText = next.Text ?? string.Empty;
        }
    }

    /// <summary>
    /// Menghentikan timer jam digital saat aplikasi atau jendela panggung ditutup.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _clockTimer.Stop();
        _clockTimer.Tick -= OnClockTimerTick;
    }
}
