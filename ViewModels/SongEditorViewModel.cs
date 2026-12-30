#nullable enable

using System;
using ChurchStage.Models;
using ChurchStage.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ChurchStage.ViewModels;

/// <summary>
/// ViewModel untuk jendela dialog tambah atau edit lagu pujian.
/// Menghitung jumlah pratinjau slide secara langsung saat lirik diubah.
/// </summary>
public partial class SongEditorViewModel : ObservableObject
{
    private readonly Song? _existingSong;
    private readonly SongParserService _parser;
    private readonly int _maxLinesPerSlide;

    [ObservableProperty]
    private string title = string.Empty;

    [ObservableProperty]
    private string author = string.Empty;

    [ObservableProperty]
    private string lyrics = string.Empty;

    [ObservableProperty]
    private int slidePreviewCount;

    [ObservableProperty]
    private string validationError = string.Empty;

    [ObservableProperty]
    private string windowTitle = "Tambah Lagu Baru";

    public SongEditorViewModel(Song? existingSong, SongParserService parser, int maxLinesPerSlide)
    {
        _existingSong = existingSong;
        _parser = parser ?? throw new ArgumentNullException(nameof(parser));
        _maxLinesPerSlide = maxLinesPerSlide > 0 ? maxLinesPerSlide : 4;

        if (existingSong is not null)
        {
            WindowTitle = "Edit Lagu";
            Title = existingSong.Title;
            Author = existingSong.Author;
            Lyrics = existingSong.Lyrics;
        }
        else
        {
            WindowTitle = "Tambah Lagu Baru";
        }

        UpdateSlidePreviewCount();
    }

    partial void OnTitleChanged(string value)
    {
        if (!string.IsNullOrEmpty(ValidationError))
        {
            ValidationError = string.Empty;
        }
    }

    partial void OnLyricsChanged(string value)
    {
        UpdateSlidePreviewCount();
        if (!string.IsNullOrEmpty(ValidationError))
        {
            ValidationError = string.Empty;
        }
    }

    private void UpdateSlidePreviewCount()
    {
        SlidePreviewCount = _parser.ParseLyrics(Lyrics, _maxLinesPerSlide).Count;
    }

    /// <summary>
    /// Memvalidasi isian judul dan lirik lagu sebelum disimpan.
    /// </summary>
    public bool Validate()
    {
        if (string.IsNullOrWhiteSpace(Title))
        {
            ValidationError = "Judul lagu wajib diisi.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(Lyrics))
        {
            ValidationError = "Lirik lagu wajib diisi.";
            return false;
        }

        ValidationError = string.Empty;
        return true;
    }

    /// <summary>
    /// Membangun objek <see cref="Song"/> baru atau hasil pembaruan berdasarkan input pengguna.
    /// </summary>
    public Song BuildSong()
    {
        DateTime now = DateTime.UtcNow;

        return new Song
        {
            Id = _existingSong?.Id ?? 0,
            Title = Title.Trim(),
            Author = Author.Trim(),
            Lyrics = Lyrics.Trim(),
            CreatedAt = _existingSong?.CreatedAt ?? now,
            UpdatedAt = now
        };
    }
}
