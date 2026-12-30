namespace ChurchStage.Models;

/// <summary>
/// Menyimpan informasi dimensi dan posisi satu monitor tampilan pada sistem.
/// </summary>
public class MonitorInfo
{
    /// <summary>
    /// Nama perangkat sistem (misalnya "\\.\DISPLAY1").
    /// </summary>
    public string DeviceName { get; set; } = string.Empty;

    /// <summary>
    /// Nama tampilan ramah pengguna untuk ditampilkan di UI.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Menunjukkan apakah monitor ini adalah monitor utama Windows.
    /// </summary>
    public bool IsPrimary { get; set; }

    /// <summary>
    /// Koordinat horizontal kiri (piksel) pada desktop virtual.
    /// </summary>
    public int X { get; set; }

    /// <summary>
    /// Koordinat vertikal atas (piksel) pada desktop virtual.
    /// </summary>
    public int Y { get; set; }

    /// <summary>
    /// Lebar resolusi monitor dalam piksel.
    /// </summary>
    public int Width { get; set; }

    /// <summary>
    /// Tinggi resolusi monitor dalam piksel.
    /// </summary>
    public int Height { get; set; }
}
