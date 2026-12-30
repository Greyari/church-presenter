#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ChurchStage.Models;
using LibVLCSharp.Shared;
using MediaPlayer = LibVLCSharp.Shared.MediaPlayer;
using MediaType = ChurchStage.Models.MediaType;

namespace ChurchStage.Services;

/// <summary>
/// Layanan pemutaran media terpadu menggunakan LibVLC RV32 software rendering ke WriteableBitmap (1280x720 ~30 FPS):
/// 1. Dual-Layer Background Crossfade (Slot 0 = BgPlayerA, Slot 1 = BgPlayerB) dengan preload frame pertama.
/// 2. Standalone Video Player (pengumuman, bumper, klip khotbah) lengkap dengan audio, seek, pause, loop.
/// 3. Foreground Transparent Overlay Video Player (.mov / .webm berkanal alpha) di atas latar belakang.
/// </summary>
public class VideoPlayerService : IDisposable
{
    private const int VideoWidth = 1280;
    private const int VideoHeight = 720;
    private const int VideoPitch = VideoWidth * 4;
    private const long FrameIntervalMs = 33; // ~30 FPS untuk animasi video yang halus
    private const long StandaloneTimeThrottleMs = 250; // ~4 Hz untuk pembaruan slider durasi UI
    private const int FirstFrameTimeoutMs = 2500;

    private static readonly HashSet<string> SupportedMediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mov", ".avi", ".mkv", ".wmv", ".webm",
        ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp"
    };

    /// <summary>
    /// Menyimpan seluruh state dan buffer native satu slot pemutar media LibVLC.
    /// </summary>
    private sealed class MediaLayerSlot
    {
        public int SlotIndex { get; init; }
        public string Name { get; init; } = string.Empty;
        public bool UseRgbaAlpha { get; init; }
        public object FrameLock { get; } = new();
        public MediaPlayer? Player { get; set; }
        public Media? CurrentMedia { get; set; }
        public byte[]? PixelBuffer { get; set; }
        public byte[]? StagingBuffer { get; set; }
        public GCHandle BufferHandle { get; set; }
        public IntPtr BufferPtr { get; set; } = IntPtr.Zero;
        public WriteableBitmap? Bitmap { get; set; }
        public long LastFrameTick;
        public int DispatchPending;
        public long AssignedGeneration;
        public TaskCompletionSource<bool>? FirstFrameTcs;
        public Action<WriteableBitmap>? OnFirstFrameWritten;

        // Simpan referensi delegate agar tidak dikumpulkan oleh Garbage Collector selama native LibVLC aktif
        public MediaPlayer.LibVLCVideoLockCb? LockCallback { get; set; }
        public MediaPlayer.LibVLCVideoUnlockCb? UnlockCallback { get; set; }
        public MediaPlayer.LibVLCVideoDisplayCb? DisplayCallback { get; set; }
    }

    private readonly object _initLock = new();

    // Dual-Buffer Background Slots (0 = Layer A, 1 = Layer B)
    private readonly MediaLayerSlot[] _slots =
    {
        new() { SlotIndex = 0, Name = "BgPlayerA" },
        new() { SlotIndex = 1, Name = "BgPlayerB" }
    };

    // Standalone Video Player (klip pengumuman / bumper / khotbah)
    private readonly MediaLayerSlot _standaloneSlot = new() { SlotIndex = 2, Name = "StandalonePlayer" };
    private bool _standaloneLoop;
    private int _standaloneVolume = 85;
    private bool _standaloneMuted;
    private string? _standaloneCurrentPath;
    private long _lastStandaloneTimeNotifyTick;
    private long _standaloneGeneration;

    // Foreground Transparent Overlay Video Player (.mov / .webm alpha)
    private readonly MediaLayerSlot _overlaySlot = new() { SlotIndex = 3, Name = "OverlayVideoPlayer", UseRgbaAlpha = true };
    private OverlayPlaybackMode _overlayPlaybackMode = OverlayPlaybackMode.StopAtEnd;
    private OverlayEndBehavior _overlayEndBehavior = OverlayEndBehavior.HoldLastFrame;
    private double _overlayPlaybackSpeed = 1.0;
    private bool _overlayMuteAudio = true;
    private string? _overlayCurrentPath;
    private long _overlayGeneration;

    private LibVLC? _libVlc;
    private bool _isInitialized;
    private bool _disposed;
    private int _activeSlot = -1;
    private long _transitionGeneration;

    private FileSystemWatcher? _mediaWatcher;

    /// <summary>
    /// Dipicu pada thread UI ketika slot latar belakang (0 atau 1) telah siap dengan frame pertama
    /// (video atau gambar beku) sehingga OutputWindow dan Live Preview dapat memulai crossfade halus.
    /// Argumen: (slotIndex, frameBitmap, isVideo).
    /// </summary>
    public event Action<int, BitmapSource, bool>? BackgroundLayerReady;

    /// <summary>
    /// Dipicu pada thread UI ketika frame video Standalone siap ditampilkan atau dibersihkan (null).
    /// </summary>
    public event Action<BitmapSource?>? StandaloneFrameReady;

    /// <summary>
    /// Dipicu pada thread UI untuk memperbarui progres pemutaran video Standalone: (currentMs, lengthMs, isPlaying).
    /// </summary>
    public event Action<long, long, bool>? StandaloneTimeChanged;

    /// <summary>
    /// Dipicu pada thread UI ketika video Standalone selesai diputar (saat mode loop nonaktif).
    /// </summary>
    public event Action? StandaloneEnded;

    /// <summary>
    /// Dipicu pada thread UI ketika frame video Overlay transparan siap ditampilkan atau dibersihkan (null).
    /// </summary>
    public event Action<BitmapSource?>? OverlayVideoFrameReady;

    /// <summary>
    /// Dipicu ketika terjadi kegagalan inisialisasi atau pemutaran media.
    /// </summary>
    public event Action<string>? ErrorOccurred;

    /// <summary>
    /// Menginisialisasi LibVLC beserta seluruh slot MediaPlayer (BgA, BgB, Standalone, Overlay) secara aman dan malas (lazy).
    /// </summary>
    public void Initialize()
    {
        if (_disposed || _isInitialized)
        {
            return;
        }

        lock (_initLock)
        {
            if (_disposed || _isInitialized)
            {
                return;
            }

            try
            {
                Core.Initialize();

                _libVlc = new LibVLC(
                    "--avcodec-hw=any",
                    "--no-video-title-show",
                    "--quiet");

                for (int i = 0; i < _slots.Length; i++)
                {
                    InitializeSlot(_slots[i], _libVlc, defaultMuted: true);
                }

                InitializeSlot(_standaloneSlot, _libVlc, defaultMuted: false);
                WireStandalonePlayerEvents(_standaloneSlot);

                InitializeSlot(_overlaySlot, _libVlc, defaultMuted: true);
                WireOverlayPlayerEvents(_overlaySlot);

                _isInitialized = true;
                AppLogger.Info("VideoPlayerService (Dual-Layer + Standalone + Overlay 1280x720) berhasil diinisialisasi.");
            }
            catch (Exception ex)
            {
                AppLogger.Error("Gagal menginisialisasi LibVLC di VideoPlayerService.", ex);
                ErrorOccurred?.Invoke($"Gagal menginisialisasi pemutar video: {ex.Message}");
                CleanupLibVlcResources();
            }
        }
    }

    // ========================================================================
    // 1. DUAL-LAYER BACKGROUND CROSSFADE (BgPlayerA / BgPlayerB)
    // ========================================================================

    /// <summary>
    /// Memuat video ke slot cadangan, menunggu hingga frame video pertama selesai didekode (preload),
    /// lalu memicu <see cref="BackgroundLayerReady"/> untuk crossfade tanpa layar hitam,
    /// dan menghentikan slot lama secara aman setelah durasi crossfade selesai.
    /// </summary>
    public async Task TransitionToVideoAsync(string filePath, int crossfadeDurationMs = 1000)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            string resolvedPath = ResolveMediaPath(filePath);
            if (string.IsNullOrWhiteSpace(resolvedPath) || !File.Exists(resolvedPath))
            {
                string msg = $"Berkas video tidak ditemukan: '{filePath}'.";
                AppLogger.Warn(msg);
                ErrorOccurred?.Invoke(msg);
                return;
            }

            Initialize();
            if (!_isInitialized || _libVlc == null)
            {
                return;
            }

            long generation = Interlocked.Increment(ref _transitionGeneration);
            int oldSlotIndex = _activeSlot;
            int targetSlotIndex = oldSlotIndex == 0 ? 1 : 0;
            MediaLayerSlot targetSlot = _slots[targetSlotIndex];
            targetSlot.AssignedGeneration = generation;

            await EnsureSlotBitmapAsync(targetSlot).ConfigureAwait(false);
            if (_disposed || Interlocked.Read(ref _transitionGeneration) != generation)
            {
                return;
            }

            await Task.Run(() => StopSlotPlayback(targetSlot)).ConfigureAwait(false);
            if (_disposed || Interlocked.Read(ref _transitionGeneration) != generation)
            {
                return;
            }

            var firstFrameTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            targetSlot.FirstFrameTcs = firstFrameTcs;
            targetSlot.OnFirstFrameWritten = null;
            targetSlot.LastFrameTick = 0;

            // Catatan keterbatasan: opsi :input-repeat=65535 pada LibVLC dapat menimbulkan jeda singkat (<200ms)
            // saat mengulang kembali ke awal video tergantung codec dan ukuran berkas.
            var media = new Media(_libVlc, new Uri(resolvedPath));
            media.AddOption(":input-repeat=65535");

            targetSlot.CurrentMedia?.Dispose();
            targetSlot.CurrentMedia = media;

            if (targetSlot.Player != null)
            {
                targetSlot.Player.Mute = false;
                targetSlot.Player.Play(media);
            }

            // Tunggu frame pertama terdekode (maksimal 2500ms) agar transisi tidak pernah menampilkan layar hitam
            await Task.WhenAny(firstFrameTcs.Task, Task.Delay(FirstFrameTimeoutMs)).ConfigureAwait(false);

            if (_disposed || Interlocked.Read(ref _transitionGeneration) != generation)
            {
                if (_activeSlot != targetSlotIndex && targetSlot.AssignedGeneration == generation)
                {
                    _ = Task.Run(() => StopSlotPlayback(targetSlot));
                }
                return;
            }

            _activeSlot = targetSlotIndex;

            if (oldSlotIndex >= 0 && oldSlotIndex != targetSlotIndex && _slots[oldSlotIndex].Player != null)
            {
                try
                {
                    _slots[oldSlotIndex].Player!.Mute = true;
                }
                catch
                {
                    // Abaikan jika pemutar lama sudah berhenti
                }
            }

            WriteableBitmap? readyBitmap = targetSlot.Bitmap;
            if (readyBitmap != null)
            {
                await InvokeOnUiThreadAsync(() =>
                {
                    if (!_disposed && Interlocked.Read(ref _transitionGeneration) == generation)
                    {
                        BackgroundLayerReady?.Invoke(targetSlotIndex, readyBitmap, true);
                    }
                }).ConfigureAwait(false);
            }

            if (oldSlotIndex >= 0 && oldSlotIndex != targetSlotIndex)
            {
                ScheduleStopOldSlot(oldSlotIndex, generation, Math.Max(0, crossfadeDurationMs) + 150);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Gagal melakukan transisi ke video '{filePath}'.", ex);
            ErrorOccurred?.Invoke($"Gagal memutar video: {ex.Message}");
        }
    }

    /// <summary>
    /// Memuat gambar statis secara asinkron (dibekukan untuk lintas-thread), memicu <see cref="BackgroundLayerReady"/>
    /// pada slot cadangan untuk crossfade halus, lalu menghentikan video di slot lama setelah transisi selesai.
    /// </summary>
    public async Task TransitionToImageAsync(string filePath, int crossfadeDurationMs = 1000)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            string resolvedPath = ResolveMediaPath(filePath);
            if (string.IsNullOrWhiteSpace(resolvedPath) || !File.Exists(resolvedPath))
            {
                string msg = $"Berkas gambar tidak ditemukan: '{filePath}'.";
                AppLogger.Warn(msg);
                ErrorOccurred?.Invoke(msg);
                return;
            }

            long generation = Interlocked.Increment(ref _transitionGeneration);

            BitmapImage? frozenImage = await Task.Run(() =>
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(resolvedPath, UriKind.Absolute);
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }).ConfigureAwait(false);

            if (_disposed || frozenImage == null || Interlocked.Read(ref _transitionGeneration) != generation)
            {
                return;
            }

            int oldSlotIndex = _activeSlot;
            int targetSlotIndex = oldSlotIndex == 0 ? 1 : 0;
            MediaLayerSlot targetSlot = _slots[targetSlotIndex];
            targetSlot.AssignedGeneration = generation;

            await Task.Run(() => StopSlotPlayback(targetSlot)).ConfigureAwait(false);
            if (_disposed || Interlocked.Read(ref _transitionGeneration) != generation)
            {
                return;
            }

            _activeSlot = targetSlotIndex;

            if (oldSlotIndex >= 0 && oldSlotIndex != targetSlotIndex && _slots[oldSlotIndex].Player != null)
            {
                try
                {
                    _slots[oldSlotIndex].Player!.Mute = true;
                }
                catch
                {
                    // Abaikan jika pemutar lama sudah berhenti
                }
            }

            await InvokeOnUiThreadAsync(() =>
            {
                if (!_disposed && Interlocked.Read(ref _transitionGeneration) == generation)
                {
                    BackgroundLayerReady?.Invoke(targetSlotIndex, frozenImage, false);
                }
            }).ConfigureAwait(false);

            if (oldSlotIndex >= 0 && oldSlotIndex != targetSlotIndex)
            {
                ScheduleStopOldSlot(oldSlotIndex, generation, Math.Max(0, crossfadeDurationMs) + 150);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Gagal melakukan transisi ke gambar '{filePath}'.", ex);
            ErrorOccurred?.Invoke($"Gagal memuat gambar latar: {ex.Message}");
        }
    }

    /// <summary>
    /// Pembungkus kompatibilitas untuk memutar video latar belakang dengan durasi crossfade bawaan.
    /// </summary>
    public void PlayVideo(string filePath)
    {
        _ = TransitionToVideoAsync(filePath);
    }

    /// <summary>
    /// Menghentikan pemutaran video pada kedua slot latar belakang (Layer A dan Layer B) secara aman.
    /// </summary>
    public void StopVideo()
    {
        Interlocked.Increment(ref _transitionGeneration);
        _activeSlot = -1;

        foreach (MediaLayerSlot slot in _slots)
        {
            StopSlotPlayback(slot);
        }
    }

    /// <summary>
    /// Menghapus latar belakang video yang sedang diputar pada semua slot latar.
    /// </summary>
    public void ClearBackground()
    {
        StopVideo();
    }

    // ========================================================================
    // 2. STANDALONE VIDEO PLAYER (Pengumuman, Bumper, Klip Khotbah)
    // ========================================================================

    /// <summary>
    /// Memuat dan memutar video mandiri (standalone) lengkap dengan audio, kontrol transport, dan opsi loop.
    /// </summary>
    public async Task LoadAndPlayStandaloneVideoAsync(
        string filePath,
        bool loop = false,
        int volume = 85,
        bool muted = false)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            string resolvedPath = ResolveMediaPath(filePath);
            if (string.IsNullOrWhiteSpace(resolvedPath) || !File.Exists(resolvedPath))
            {
                string msg = $"Berkas video standalone tidak ditemukan: '{filePath}'.";
                AppLogger.Warn(msg);
                ErrorOccurred?.Invoke(msg);
                return;
            }

            Initialize();
            if (!_isInitialized || _libVlc == null)
            {
                return;
            }

            long generation = Interlocked.Increment(ref _standaloneGeneration);
            _standaloneSlot.AssignedGeneration = generation;
            _standaloneLoop = loop;
            _standaloneVolume = Math.Clamp(volume, 0, 100);
            _standaloneMuted = muted;
            _standaloneCurrentPath = resolvedPath;
            _lastStandaloneTimeNotifyTick = 0;

            await EnsureSlotBitmapAsync(_standaloneSlot).ConfigureAwait(false);
            if (_disposed || Interlocked.Read(ref _standaloneGeneration) != generation)
            {
                return;
            }

            await Task.Run(() => StopSlotPlayback(_standaloneSlot)).ConfigureAwait(false);
            if (_disposed || Interlocked.Read(ref _standaloneGeneration) != generation)
            {
                return;
            }

            var firstFrameTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _standaloneSlot.FirstFrameTcs = firstFrameTcs;
            _standaloneSlot.LastFrameTick = 0;
            _standaloneSlot.OnFirstFrameWritten = bitmap =>
            {
                if (!_disposed && Interlocked.Read(ref _standaloneGeneration) == generation)
                {
                    StandaloneFrameReady?.Invoke(bitmap);
                }
            };

            var media = new Media(_libVlc, new Uri(resolvedPath));
            _standaloneSlot.CurrentMedia?.Dispose();
            _standaloneSlot.CurrentMedia = media;

            if (_standaloneSlot.Player != null)
            {
                _standaloneSlot.Player.Volume = _standaloneVolume;
                _standaloneSlot.Player.Mute = _standaloneMuted;
                _standaloneSlot.Player.Play(media);
            }

            await Task.WhenAny(firstFrameTcs.Task, Task.Delay(FirstFrameTimeoutMs)).ConfigureAwait(false);

            if (!_disposed && Interlocked.Read(ref _standaloneGeneration) == generation && _standaloneSlot.Bitmap != null)
            {
                await InvokeOnUiThreadAsync(() =>
                {
                    if (!_disposed && Interlocked.Read(ref _standaloneGeneration) == generation)
                    {
                        StandaloneFrameReady?.Invoke(_standaloneSlot.Bitmap);
                    }
                }).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Gagal memuat video standalone '{filePath}'.", ex);
            ErrorOccurred?.Invoke($"Gagal memutar video: {ex.Message}");
        }
    }

    /// <summary>
    /// Melanjutkan atau memulai ulang pemutaran video standalone.
    /// </summary>
    public void PlayStandalone()
    {
        if (_disposed || _standaloneSlot.Player == null)
        {
            return;
        }

        try
        {
            if (_standaloneSlot.Player.State == VLCState.Ended && !string.IsNullOrWhiteSpace(_standaloneCurrentPath))
            {
                _ = LoadAndPlayStandaloneVideoAsync(_standaloneCurrentPath, _standaloneLoop, _standaloneVolume, _standaloneMuted);
                return;
            }

            _standaloneSlot.Player.Volume = _standaloneVolume;
            _standaloneSlot.Player.Mute = _standaloneMuted;
            _standaloneSlot.Player.Play();
        }
        catch (Exception ex)
        {
            AppLogger.Error("Gagal melanjutkan pemutaran video standalone.", ex);
        }
    }

    /// <summary>
    /// Menjeda pemutaran video standalone.
    /// </summary>
    public void PauseStandalone()
    {
        if (_disposed || _standaloneSlot.Player == null)
        {
            return;
        }

        try
        {
            _standaloneSlot.Player.SetPause(true);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Gagal menjeda video standalone.", ex);
        }
    }

    /// <summary>
    /// Mengubah status Putar/Jeda pada pemutar video standalone.
    /// </summary>
    public void ToggleStandalonePlayPause()
    {
        if (_disposed || _standaloneSlot.Player == null)
        {
            return;
        }

        if (_standaloneSlot.Player.IsPlaying)
        {
            PauseStandalone();
        }
        else
        {
            PlayStandalone();
        }
    }

    /// <summary>
    /// Menghentikan pemutaran video standalone dan membersihkan frame di layar.
    /// </summary>
    public void StopStandalone()
    {
        Interlocked.Increment(ref _standaloneGeneration);
        _standaloneSlot.OnFirstFrameWritten = null;

        long lengthMs = 0;
        try
        {
            lengthMs = Math.Max(0, _standaloneSlot.Player?.Length ?? 0);
        }
        catch
        {
            // Abaikan jika pemutar belum siap
        }

        _ = Task.Run(() => StopSlotPlayback(_standaloneSlot));

        _ = InvokeOnUiThreadAsync(() =>
        {
            if (!_disposed)
            {
                StandaloneTimeChanged?.Invoke(0, lengthMs, false);
                StandaloneFrameReady?.Invoke(null);
            }
        });
    }

    /// <summary>
    /// Melompat ke posisi tertentu pada video standalone dalam rentang 0.0 hingga 1.0.
    /// </summary>
    public void SeekStandalone(double normalizedPosition)
    {
        if (_disposed || _standaloneSlot.Player == null)
        {
            return;
        }

        try
        {
            float clamped = (float)Math.Clamp(normalizedPosition, 0.0, 1.0);
            _standaloneSlot.Player.Position = clamped;
            NotifyStandaloneTimeChanged(force: true);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Gagal melakukan seek pada video standalone.", ex);
        }
    }

    /// <summary>
    /// Mengatur volume pemutar video standalone (0..100).
    /// </summary>
    public void SetStandaloneVolume(int volume)
    {
        _standaloneVolume = Math.Clamp(volume, 0, 100);
        if (_disposed || _standaloneSlot.Player == null)
        {
            return;
        }

        try
        {
            _standaloneSlot.Player.Volume = _standaloneVolume;
        }
        catch (Exception ex)
        {
            AppLogger.Error("Gagal mengatur volume video standalone.", ex);
        }
    }

    /// <summary>
    /// Mengatur status bisu (mute) pada pemutar video standalone.
    /// </summary>
    public void SetStandaloneMute(bool muted)
    {
        _standaloneMuted = muted;
        if (_disposed || _standaloneSlot.Player == null)
        {
            return;
        }

        try
        {
            _standaloneSlot.Player.Mute = _standaloneMuted;
        }
        catch (Exception ex)
        {
            AppLogger.Error("Gagal mengatur mute video standalone.", ex);
        }
    }

    /// <summary>
    /// Mengatur mode pengulangan otomatis pada pemutar video standalone.
    /// </summary>
    public void SetStandaloneLoop(bool loop)
    {
        _standaloneLoop = loop;
    }

    // ========================================================================
    // 3. FOREGROUND TRANSPARENT OVERLAY VIDEO PLAYER (.mov / .webm Alpha)
    // ========================================================================

    /// <summary>
    /// Memutar video overlay transparan di lapisan depan dengan pengaturan mode loop, perilaku akhir frame,
    /// kecepatan pemutaran (0.75x..1.25x), dan status audio.
    /// </summary>
    public async Task PlayOverlayVideoAsync(
        string filePath,
        OverlayPlaybackMode playbackMode,
        OverlayEndBehavior endBehavior,
        double playbackSpeed = 1.0,
        bool muteAudio = true)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            string resolvedPath = ResolveMediaPath(filePath);
            if (string.IsNullOrWhiteSpace(resolvedPath) || !File.Exists(resolvedPath))
            {
                string msg = $"Berkas video overlay tidak ditemukan: '{filePath}'.";
                AppLogger.Warn(msg);
                ErrorOccurred?.Invoke(msg);
                return;
            }

            Initialize();
            if (!_isInitialized || _libVlc == null)
            {
                return;
            }

            long generation = Interlocked.Increment(ref _overlayGeneration);
            _overlaySlot.AssignedGeneration = generation;
            _overlayPlaybackMode = playbackMode;
            _overlayEndBehavior = endBehavior;
            _overlayPlaybackSpeed = Math.Clamp(playbackSpeed, 0.75, 1.25);
            _overlayMuteAudio = muteAudio;
            _overlayCurrentPath = resolvedPath;

            await EnsureSlotBitmapAsync(_overlaySlot).ConfigureAwait(false);
            if (_disposed || Interlocked.Read(ref _overlayGeneration) != generation)
            {
                return;
            }

            await Task.Run(() => StopSlotPlayback(_overlaySlot)).ConfigureAwait(false);
            if (_disposed || Interlocked.Read(ref _overlayGeneration) != generation)
            {
                return;
            }

            var firstFrameTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _overlaySlot.FirstFrameTcs = firstFrameTcs;
            _overlaySlot.LastFrameTick = 0;
            _overlaySlot.OnFirstFrameWritten = bitmap =>
            {
                if (!_disposed && Interlocked.Read(ref _overlayGeneration) == generation)
                {
                    OverlayVideoFrameReady?.Invoke(bitmap);
                }
            };

            var media = new Media(_libVlc, new Uri(resolvedPath));
            if (playbackMode == OverlayPlaybackMode.Loop)
            {
                media.AddOption(":input-repeat=65535");
            }
            if (muteAudio)
            {
                media.AddOption(":no-audio");
            }

            _overlaySlot.CurrentMedia?.Dispose();
            _overlaySlot.CurrentMedia = media;

            if (_overlaySlot.Player != null)
            {
                _overlaySlot.Player.Mute = muteAudio;
                _overlaySlot.Player.Play(media);
                _overlaySlot.Player.SetRate((float)_overlayPlaybackSpeed);
            }

            await Task.WhenAny(firstFrameTcs.Task, Task.Delay(FirstFrameTimeoutMs)).ConfigureAwait(false);

            if (!_disposed && Interlocked.Read(ref _overlayGeneration) == generation && _overlaySlot.Bitmap != null)
            {
                await InvokeOnUiThreadAsync(() =>
                {
                    if (!_disposed && Interlocked.Read(ref _overlayGeneration) == generation)
                    {
                        OverlayVideoFrameReady?.Invoke(_overlaySlot.Bitmap);
                    }
                }).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Gagal memutar video overlay '{filePath}'.", ex);
            ErrorOccurred?.Invoke($"Gagal memutar video overlay: {ex.Message}");
        }
    }

    /// <summary>
    /// Menghentikan pemutaran video overlay transparan dan menghapus lapisannya dari layar.
    /// </summary>
    public void StopOverlayVideo()
    {
        Interlocked.Increment(ref _overlayGeneration);
        _overlayCurrentPath = null;
        _overlaySlot.OnFirstFrameWritten = null;

        _ = Task.Run(() => StopSlotPlayback(_overlaySlot));

        _ = InvokeOnUiThreadAsync(() =>
        {
            if (!_disposed)
            {
                OverlayVideoFrameReady?.Invoke(null);
            }
        });
    }

    // ========================================================================
    // 4. UTILITAS PATH, SEEDING, THUMBNAIL, DAN PEMANTAUAN FOLDER MEDIA
    // ========================================================================

    /// <summary>
    /// Mengubah path media tersimpan (relatif atau absolut) menjadi path absolut lengkap.
    /// </summary>
    public string ResolveMediaPath(string storedPath)
    {
        if (string.IsNullOrWhiteSpace(storedPath))
        {
            return string.Empty;
        }

        if (Path.IsPathRooted(storedPath))
        {
            return storedPath;
        }

        return Path.GetFullPath(Path.Combine(AppLogger.MediaDirectory, storedPath));
    }

    /// <summary>
    /// Mengubah path lengkap menjadi path relatif terhadap direktori Media jika berada di dalamnya.
    /// </summary>
    public string ToStoredMediaPath(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
        {
            return string.Empty;
        }

        try
        {
            string normalizedFull = Path.GetFullPath(fullPath);
            string normalizedMediaDir = Path.GetFullPath(AppLogger.MediaDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;

            if (normalizedFull.StartsWith(normalizedMediaDir, StringComparison.OrdinalIgnoreCase))
            {
                return Path.GetRelativePath(AppLogger.MediaDirectory, normalizedFull);
            }

            return normalizedFull;
        }
        catch
        {
            return fullPath;
        }
    }

    /// <summary>
    /// Direktori penyimpanan video lirik overlay transparan (%AppData%\ChurchStage\Media\Overlays).
    /// </summary>
    public string OverlayMediaDirectory => Path.Combine(AppLogger.MediaDirectory, "Overlays");

    /// <summary>
    /// Menyalin berkas media bawaan dari folder Assets\Media (serta Assets\Media\Overlays) di direktori aplikasi
    /// ke folder Media pengguna jika berkas dengan nama yang sama belum ada.
    /// </summary>
    public void SeedBundledMedia()
    {
        try
        {
            string bundledMediaDir = Path.Combine(AppContext.BaseDirectory, "Assets", "Media");
            if (Directory.Exists(bundledMediaDir))
            {
                Directory.CreateDirectory(AppLogger.MediaDirectory);

                var allowedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    ".png", ".jpg", ".jpeg", ".mp4", ".mov", ".webm"
                };

                int copiedCount = CopyMissingFiles(bundledMediaDir, AppLogger.MediaDirectory, allowedExtensions);
                if (copiedCount > 0)
                {
                    AppLogger.Info($"Berhasil menyalin {copiedCount} berkas media bawaan ke '{AppLogger.MediaDirectory}'.");
                }
            }

            // Salin juga video lirik overlay bawaan dari Assets\Media\Overlays ke Media\Overlays
            Directory.CreateDirectory(OverlayMediaDirectory);
            string bundledOverlayDir = Path.Combine(AppContext.BaseDirectory, "Assets", "Media", "Overlays");
            if (Directory.Exists(bundledOverlayDir))
            {
                var overlayExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    ".mov", ".webm", ".mp4"
                };

                int copiedOverlays = CopyMissingFiles(bundledOverlayDir, OverlayMediaDirectory, overlayExtensions);
                if (copiedOverlays > 0)
                {
                    AppLogger.Info($"Berhasil menyalin {copiedOverlays} berkas video overlay bawaan ke '{OverlayMediaDirectory}'.");
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("Gagal menyalin media bawaan dari Assets\\Media.", ex);
        }
    }

    private static int CopyMissingFiles(string sourceDir, string destinationDir, HashSet<string> allowedExtensions)
    {
        int copiedCount = 0;
        foreach (string sourceFile in Directory.EnumerateFiles(sourceDir))
        {
            string ext = Path.GetExtension(sourceFile);
            if (string.IsNullOrEmpty(ext) || !allowedExtensions.Contains(ext))
            {
                continue;
            }

            string fileName = Path.GetFileName(sourceFile);
            string destinationFile = Path.Combine(destinationDir, fileName);

            if (File.Exists(destinationFile))
            {
                continue;
            }

            try
            {
                File.Copy(sourceFile, destinationFile, overwrite: false);
                copiedCount++;
            }
            catch (Exception fileEx)
            {
                AppLogger.Error($"Gagal menyalin media bawaan '{fileName}'.", fileEx);
            }
        }

        return copiedCount;
    }

    /// <summary>
    /// Membuat thumbnail PNG untuk gambar atau video dan menyimpannya ke direktori Thumbnail.
    /// Mengembalikan path thumbnail atau string kosong jika gagal.
    /// </summary>
    public async Task<string> GenerateThumbnailAsync(string mediaFullPath, MediaType type)
    {
        try
        {
            string resolvedPath = ResolveMediaPath(mediaFullPath);
            if (string.IsNullOrWhiteSpace(resolvedPath) || !File.Exists(resolvedPath))
            {
                return string.Empty;
            }

            Directory.CreateDirectory(AppLogger.ThumbnailDirectory);

            string thumbPath = BuildThumbnailFilePath(resolvedPath);
            if (File.Exists(thumbPath) && new FileInfo(thumbPath).Length > 0)
            {
                return thumbPath;
            }

            if (type == MediaType.Image)
            {
                return await Task.Run(() => GenerateImageThumbnail(resolvedPath, thumbPath));
            }

            return await Task.Run(() => GenerateVideoThumbnail(resolvedPath, thumbPath));
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Gagal membuat thumbnail untuk '{mediaFullPath}'.", ex);
            return string.Empty;
        }
    }

    /// <summary>
    /// Memantau folder media untuk mendeteksi penambahan atau penghapusan berkas media secara otomatis.
    /// </summary>
    public void StartWatchingMediaFolder(Action<string> onMediaAdded, Action<string> onMediaRemoved)
    {
        try
        {
            Directory.CreateDirectory(AppLogger.MediaDirectory);

            if (_mediaWatcher != null)
            {
                _mediaWatcher.EnableRaisingEvents = false;
                _mediaWatcher.Dispose();
                _mediaWatcher = null;
            }

            var watcher = new FileSystemWatcher(AppLogger.MediaDirectory)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite
            };

            watcher.Created += (_, e) =>
            {
                if (!IsSupportedMediaFile(e.FullPath))
                {
                    return;
                }

                try
                {
                    onMediaAdded?.Invoke(e.FullPath);
                }
                catch (Exception ex)
                {
                    AppLogger.Error($"Kesalahan callback onMediaAdded untuk '{e.FullPath}'.", ex);
                }
            };

            watcher.Deleted += (_, e) =>
            {
                if (!IsSupportedMediaFile(e.FullPath))
                {
                    return;
                }

                try
                {
                    onMediaRemoved?.Invoke(e.FullPath);
                }
                catch (Exception ex)
                {
                    AppLogger.Error($"Kesalahan callback onMediaRemoved untuk '{e.FullPath}'.", ex);
                }
            };

            watcher.Renamed += (_, e) =>
            {
                try
                {
                    if (IsSupportedMediaFile(e.OldFullPath))
                    {
                        onMediaRemoved?.Invoke(e.OldFullPath);
                    }

                    if (IsSupportedMediaFile(e.FullPath))
                    {
                        onMediaAdded?.Invoke(e.FullPath);
                    }
                }
                catch (Exception ex)
                {
                    AppLogger.Error($"Kesalahan callback perubahan nama media '{e.OldFullPath}' -> '{e.FullPath}'.", ex);
                }
            };

            watcher.EnableRaisingEvents = true;
            _mediaWatcher = watcher;
            AppLogger.Info($"Pemantauan folder media aktif di '{AppLogger.MediaDirectory}'.");
        }
        catch (Exception ex)
        {
            AppLogger.Error("Gagal memulai pemantauan folder media.", ex);
            ErrorOccurred?.Invoke($"Gagal memantau folder media: {ex.Message}");
        }
    }

    // ========================================================================
    // INTERNAL SLOT RENDERING, EVENT HANDLER, DAN PEMBERSIHAN RESOURCE
    // ========================================================================

    private void InitializeSlot(MediaLayerSlot slot, LibVLC libVlc, bool defaultMuted)
    {
        int bufferSize = VideoPitch * VideoHeight;
        slot.PixelBuffer = new byte[bufferSize];
        slot.StagingBuffer = new byte[bufferSize];
        slot.BufferHandle = GCHandle.Alloc(slot.PixelBuffer, GCHandleType.Pinned);
        slot.BufferPtr = slot.BufferHandle.AddrOfPinnedObject();

        slot.Player = new MediaPlayer(libVlc)
        {
            Mute = defaultMuted
        };

        slot.LockCallback = (opaque, planes) => OnSlotLock(slot, planes);
        slot.UnlockCallback = (opaque, picture, planes) => OnSlotUnlock(slot);
        slot.DisplayCallback = (opaque, picture) => OnSlotDisplay(slot);

        // Overlay transparan memakai RGBA agar kanal alpha 8-bit tetap utuh di LibVLC 3.x;
        // latar belakang dan video standalone tetap memakai RV32.
        string chroma = slot.UseRgbaAlpha ? "RGBA" : "RV32";
        slot.Player.SetVideoFormat(chroma, VideoWidth, VideoHeight, VideoPitch);
        slot.Player.SetVideoCallbacks(slot.LockCallback, slot.UnlockCallback, slot.DisplayCallback);
    }

    private void WireStandalonePlayerEvents(MediaLayerSlot slot)
    {
        if (slot.Player == null)
        {
            return;
        }

        slot.Player.TimeChanged += (_, _) => NotifyStandaloneTimeChanged(force: false);
        slot.Player.Playing += (_, _) => NotifyStandaloneTimeChanged(force: true);
        slot.Player.Paused += (_, _) => NotifyStandaloneTimeChanged(force: true);
        slot.Player.Stopped += (_, _) => NotifyStandaloneTimeChanged(force: true);
        slot.Player.EndReached += (_, _) =>
        {
            long gen = Interlocked.Read(ref _standaloneGeneration);

            // Jangan pernah memanggil API LibVLC langsung dari thread callback EndReached (mencegah deadlock)
            _ = Task.Run(async () =>
            {
                if (_disposed || Interlocked.Read(ref _standaloneGeneration) != gen)
                {
                    return;
                }

                if (_standaloneLoop && !string.IsNullOrWhiteSpace(_standaloneCurrentPath))
                {
                    await LoadAndPlayStandaloneVideoAsync(
                        _standaloneCurrentPath,
                        _standaloneLoop,
                        _standaloneVolume,
                        _standaloneMuted).ConfigureAwait(false);
                    return;
                }

                long lengthMs = Math.Max(0, _standaloneSlot.Player?.Length ?? 0);
                await InvokeOnUiThreadAsync(() =>
                {
                    if (!_disposed && Interlocked.Read(ref _standaloneGeneration) == gen)
                    {
                        StandaloneTimeChanged?.Invoke(lengthMs, lengthMs, false);
                        StandaloneEnded?.Invoke();
                    }
                }).ConfigureAwait(false);
            });
        };
    }

    private void WireOverlayPlayerEvents(MediaLayerSlot slot)
    {
        if (slot.Player == null)
        {
            return;
        }

        slot.Player.Playing += (_, _) =>
        {
            try
            {
                slot.Player?.SetRate((float)_overlayPlaybackSpeed);
            }
            catch
            {
                // Abaikan jika rate belum dapat diterapkan
            }
        };

        slot.Player.EndReached += (_, _) =>
        {
            long gen = Interlocked.Read(ref _overlayGeneration);

            // Jalankan di thread latar agar tidak terjadi deadlock pada callback native LibVLC
            _ = Task.Run(async () =>
            {
                if (_disposed || Interlocked.Read(ref _overlayGeneration) != gen)
                {
                    return;
                }

                if (_overlayPlaybackMode == OverlayPlaybackMode.Loop && !string.IsNullOrWhiteSpace(_overlayCurrentPath))
                {
                    await PlayOverlayVideoAsync(
                        _overlayCurrentPath,
                        _overlayPlaybackMode,
                        _overlayEndBehavior,
                        _overlayPlaybackSpeed,
                        _overlayMuteAudio).ConfigureAwait(false);
                    return;
                }

                if (_overlayEndBehavior == OverlayEndBehavior.ClearAfterLastFrame)
                {
                    await InvokeOnUiThreadAsync(() =>
                    {
                        if (!_disposed && Interlocked.Read(ref _overlayGeneration) == gen)
                        {
                            OverlayVideoFrameReady?.Invoke(null);
                        }
                    }).ConfigureAwait(false);
                }
                // Jika OverlayEndBehavior.HoldLastFrame, biarkan frame terakhir tetap tampil di WriteableBitmap
            });
        };
    }

    private void NotifyStandaloneTimeChanged(bool force)
    {
        if (_disposed || _standaloneSlot.Player == null)
        {
            return;
        }

        long now = Environment.TickCount64;
        if (!force && (now - _lastStandaloneTimeNotifyTick) < StandaloneTimeThrottleMs)
        {
            return;
        }

        _lastStandaloneTimeNotifyTick = now;

        try
        {
            long currentMs = Math.Max(0, _standaloneSlot.Player.Time);
            long lengthMs = Math.Max(0, _standaloneSlot.Player.Length);
            bool isPlaying = _standaloneSlot.Player.IsPlaying;

            Dispatcher? dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.HasShutdownStarted)
            {
                return;
            }

            dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (!_disposed)
                {
                    StandaloneTimeChanged?.Invoke(currentMs, lengthMs, isPlaying);
                }
            }));
        }
        catch
        {
            // Abaikan jika player sedang dilepas
        }
    }

    private static IntPtr OnSlotLock(MediaLayerSlot slot, IntPtr planes)
    {
        Marshal.WriteIntPtr(planes, slot.BufferPtr);
        return IntPtr.Zero;
    }

    private static void OnSlotUnlock(MediaLayerSlot slot)
    {
        // Tidak ada aksi tambahan saat membuka kunci buffer
    }

    private void OnSlotDisplay(MediaLayerSlot slot)
    {
        if (_disposed || slot.PixelBuffer == null || slot.StagingBuffer == null)
        {
            return;
        }

        bool awaitingFirstFrame = slot.FirstFrameTcs != null && !slot.FirstFrameTcs.Task.IsCompleted;

        // Batasi pembaruan frame hingga ~30 FPS (~33 ms), kecuali saat menunggu frame pertama preload
        long now = Environment.TickCount64;
        if (!awaitingFirstFrame && (now - slot.LastFrameTick) < FrameIntervalMs)
        {
            return;
        }

        slot.LastFrameTick = now;

        lock (slot.FrameLock)
        {
            if (_disposed || slot.PixelBuffer == null || slot.StagingBuffer == null)
            {
                return;
            }

            if (slot.UseRgbaAlpha)
            {
                // Konversi RGBA -> premultiplied BGRA (Pbgra32) agar transparansi alpha tampil tajam di WPF
                ConvertRgbaToPremultipliedBgra(slot.PixelBuffer, slot.StagingBuffer);
            }
            else
            {
                Buffer.BlockCopy(slot.PixelBuffer, 0, slot.StagingBuffer, 0, slot.PixelBuffer.Length);
            }
        }

        if (Interlocked.CompareExchange(ref slot.DispatchPending, 1, 0) != 0)
        {
            return;
        }

        Dispatcher? dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted)
        {
            Interlocked.Exchange(ref slot.DispatchPending, 0);
            slot.FirstFrameTcs?.TrySetResult(true);
            return;
        }

        dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
        {
            try
            {
                if (_disposed || slot.StagingBuffer == null)
                {
                    return;
                }

                slot.Bitmap ??= new WriteableBitmap(
                    VideoWidth,
                    VideoHeight,
                    96,
                    96,
                    slot.UseRgbaAlpha ? PixelFormats.Pbgra32 : PixelFormats.Bgra32,
                    null);

                lock (slot.FrameLock)
                {
                    if (_disposed || slot.StagingBuffer == null)
                    {
                        return;
                    }

                    slot.Bitmap.WritePixels(
                        new Int32Rect(0, 0, VideoWidth, VideoHeight),
                        slot.StagingBuffer,
                        VideoPitch,
                        0);
                }

                if (slot.FirstFrameTcs != null && !slot.FirstFrameTcs.Task.IsCompleted)
                {
                    slot.FirstFrameTcs.TrySetResult(true);
                    slot.OnFirstFrameWritten?.Invoke(slot.Bitmap);
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error($"Gagal memperbarui WriteableBitmap slot {slot.Name}.", ex);
                slot.FirstFrameTcs?.TrySetResult(false);
            }
            finally
            {
                Interlocked.Exchange(ref slot.DispatchPending, 0);
            }
        }));
    }

    private void ScheduleStopOldSlot(int oldSlotIndex, long triggerGeneration, int delayMs)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delayMs).ConfigureAwait(false);
                if (_disposed)
                {
                    return;
                }

                MediaLayerSlot oldSlot = _slots[oldSlotIndex];

                // Hentikan hanya jika slot lama belum dipakai lagi oleh transisi yang lebih baru
                if (_activeSlot != oldSlotIndex && oldSlot.AssignedGeneration < triggerGeneration)
                {
                    StopSlotPlayback(oldSlot);
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error($"Kesalahan saat menghentikan slot lama {oldSlotIndex} setelah crossfade.", ex);
            }
        });
    }

    private static void StopSlotPlayback(MediaLayerSlot slot)
    {
        try
        {
            slot.FirstFrameTcs?.TrySetResult(false);
            slot.FirstFrameTcs = null;

            if (slot.Player != null)
            {
                slot.Player.Mute = true;
                slot.Player.Stop();
            }

            slot.CurrentMedia?.Dispose();
            slot.CurrentMedia = null;
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Gagal menghentikan pemutaran pada slot {slot.Name}.", ex);
        }
    }

    private static void ConvertRgbaToPremultipliedBgra(byte[] src, byte[] dst)
    {
        int len = src.Length;

        // Periksa cepat apakah frame memiliki transparansi alpha asli (sampling setiap 16 piksel)
        bool hasRealAlpha = false;
        for (int i = 3; i < len; i += 64)
        {
            if (src[i] < 250)
            {
                hasRealAlpha = true;
                break;
            }
        }

        if (hasRealAlpha)
        {
            for (int i = 0; i < len; i += 4)
            {
                byte r = src[i];
                byte g = src[i + 1];
                byte b = src[i + 2];
                byte a = src[i + 3];

                if (a == 0)
                {
                    dst[i] = 0;
                    dst[i + 1] = 0;
                    dst[i + 2] = 0;
                    dst[i + 3] = 0;
                }
                else if (a == 255)
                {
                    dst[i] = b;
                    dst[i + 1] = g;
                    dst[i + 2] = r;
                    dst[i + 3] = 255;
                }
                else
                {
                    dst[i] = (byte)((b * a) / 255);
                    dst[i + 1] = (byte)((g * a) / 255);
                    dst[i + 2] = (byte)((r * a) / 255);
                    dst[i + 3] = a;
                }
            }

            return;
        }

        // Fallback Smooth Luma-Key otomatis jika LibVLC 3.x menghapus kanal alpha (a=255)
        // atau jika sumber berupa video lirik berlatar hitam dari CapCut/Canva/After Effects
        for (int i = 0; i < len; i += 4)
        {
            byte r = src[i];
            byte g = src[i + 1];
            byte b = src[i + 2];

            int maxC = Math.Max(r, Math.Max(g, b));
            if (maxC <= 14)
            {
                dst[i] = 0;
                dst[i + 1] = 0;
                dst[i + 2] = 0;
                dst[i + 3] = 0;
            }
            else if (maxC < 56)
            {
                int a = (maxC - 14) * 255 / 42;
                dst[i] = (byte)((b * a) / 255);
                dst[i + 1] = (byte)((g * a) / 255);
                dst[i + 2] = (byte)((r * a) / 255);
                dst[i + 3] = (byte)a;
            }
            else
            {
                dst[i] = b;
                dst[i + 1] = g;
                dst[i + 2] = r;
                dst[i + 3] = 255;
            }
        }
    }

    private static Task EnsureSlotBitmapAsync(MediaLayerSlot slot)
    {
        if (slot.Bitmap != null)
        {
            return Task.CompletedTask;
        }

        return InvokeOnUiThreadAsync(() =>
        {
            slot.Bitmap ??= new WriteableBitmap(
                VideoWidth,
                VideoHeight,
                96,
                96,
                slot.UseRgbaAlpha ? PixelFormats.Pbgra32 : PixelFormats.Bgra32,
                null);
        });
    }

    private static Task InvokeOnUiThreadAsync(Action action)
    {
        Dispatcher? dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted)
        {
            return Task.CompletedTask;
        }

        if (dispatcher.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }

        return dispatcher.InvokeAsync(action, DispatcherPriority.Render).Task;
    }

    private static string GenerateImageThumbnail(string imagePath, string thumbPath)
    {
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(imagePath, UriKind.Absolute);
            bitmap.DecodePixelWidth = 160;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
            bitmap.Freeze();

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));

            using FileStream fs = File.Create(thumbPath);
            encoder.Save(fs);
            return thumbPath;
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Gagal membuat thumbnail gambar '{imagePath}'.", ex);
            return string.Empty;
        }
    }

    private string GenerateVideoThumbnail(string videoPath, string thumbPath)
    {
        try
        {
            Initialize();
            if (!_isInitialized || _libVlc == null)
            {
                return string.Empty;
            }

            using var tempPlayer = new MediaPlayer(_libVlc) { Mute = true };
            using var media = new Media(_libVlc, new Uri(videoPath));
            media.AddOption(":no-audio");

            using var playingEvent = new ManualResetEventSlim(false);
            tempPlayer.Playing += (_, _) => playingEvent.Set();

            if (!tempPlayer.Play(media))
            {
                return string.Empty;
            }

            if (!playingEvent.Wait(TimeSpan.FromSeconds(3)))
            {
                tempPlayer.Stop();
                return string.Empty;
            }

            tempPlayer.Position = 0.1f;
            Thread.Sleep(350);

            bool snapshotTaken = tempPlayer.TakeSnapshot(0, thumbPath, 160, 0);
            if (snapshotTaken)
            {
                for (int i = 0; i < 15; i++)
                {
                    if (File.Exists(thumbPath) && new FileInfo(thumbPath).Length > 0)
                    {
                        break;
                    }

                    Thread.Sleep(50);
                }
            }

            tempPlayer.Stop();

            return File.Exists(thumbPath) && new FileInfo(thumbPath).Length > 0
                ? thumbPath
                : string.Empty;
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Gagal membuat thumbnail video '{videoPath}'.", ex);
            return string.Empty;
        }
    }

    private static string BuildThumbnailFilePath(string resolvedPath)
    {
        long ticks = File.GetLastWriteTimeUtc(resolvedPath).Ticks;
        string signature = $"{resolvedPath.ToLowerInvariant()}|{ticks}";
        byte[] hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(signature));
        string hashHex = Convert.ToHexString(hashBytes)[..16].ToLowerInvariant();
        return Path.Combine(AppLogger.ThumbnailDirectory, $"thumb_{hashHex}.png");
    }

    private static bool IsSupportedMediaFile(string filePath)
    {
        string ext = Path.GetExtension(filePath);
        return !string.IsNullOrEmpty(ext) && SupportedMediaExtensions.Contains(ext);
    }

    private IEnumerable<MediaLayerSlot> GetAllSlots()
    {
        yield return _slots[0];
        yield return _slots[1];
        yield return _standaloneSlot;
        yield return _overlaySlot;
    }

    private void CleanupLibVlcResources()
    {
        foreach (MediaLayerSlot slot in GetAllSlots())
        {
            try
            {
                slot.FirstFrameTcs?.TrySetResult(false);
                slot.FirstFrameTcs = null;
                slot.OnFirstFrameWritten = null;

                if (slot.Player != null)
                {
                    slot.Player.Stop();
                    slot.Player.Dispose();
                    slot.Player = null;
                }

                slot.CurrentMedia?.Dispose();
                slot.CurrentMedia = null;
            }
            catch (Exception ex)
            {
                AppLogger.Error($"Kesalahan saat melepas MediaPlayer slot {slot.Name}.", ex);
            }

            lock (slot.FrameLock)
            {
                if (slot.BufferHandle.IsAllocated)
                {
                    slot.BufferHandle.Free();
                }

                slot.BufferPtr = IntPtr.Zero;
                slot.PixelBuffer = null;
                slot.StagingBuffer = null;
            }
        }

        try
        {
            _libVlc?.Dispose();
            _libVlc = null;
        }
        catch (Exception ex)
        {
            AppLogger.Error("Kesalahan saat melepas instance LibVLC.", ex);
        }

        _activeSlot = -1;
        _isInitialized = false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Interlocked.Increment(ref _transitionGeneration);
        Interlocked.Increment(ref _standaloneGeneration);
        Interlocked.Increment(ref _overlayGeneration);

        if (_mediaWatcher != null)
        {
            _mediaWatcher.EnableRaisingEvents = false;
            _mediaWatcher.Dispose();
            _mediaWatcher = null;
        }

        CleanupLibVlcResources();
        GC.SuppressFinalize(this);
    }
}
