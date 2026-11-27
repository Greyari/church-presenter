using System.IO;
using System.Text;

namespace ChurchStage.Services;

/// <summary>
/// Layanan pencatatan log aplikasi dan pengelolaan direktori data di %AppData%\ChurchStage.
/// Seluruh operasi penulisan bersifat thread-safe dan tidak akan menghentikan aplikasi jika gagal.
/// </summary>
public static class AppLogger
{
    private static readonly object SyncLock = new();

    /// <summary>
    /// Direktori utama data aplikasi (%AppData%\ChurchStage).
    /// </summary>
    public static string AppDataDirectory { get; }

    /// <summary>
    /// Direktori penyimpanan file media lokal (%AppData%\ChurchStage\Media).
    /// </summary>
    public static string MediaDirectory { get; }

    /// <summary>
    /// Direktori penyimpanan thumbnail media (%AppData%\ChurchStage\Thumbnails).
    /// </summary>
    public static string ThumbnailDirectory { get; }

    /// <summary>
    /// Path file database SQLite utama (%AppData%\ChurchStage\data.db).
    /// </summary>
    public static string DatabasePath { get; }

    /// <summary>
    /// Path file log aplikasi (%AppData%\ChurchStage\log.txt).
    /// </summary>
    public static string LogFilePath { get; }

    static AppLogger()
    {
        var appDataRoot = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        AppDataDirectory = Path.Combine(appDataRoot, "ChurchStage");
        MediaDirectory = Path.Combine(AppDataDirectory, "Media");
        ThumbnailDirectory = Path.Combine(AppDataDirectory, "Thumbnails");
        DatabasePath = Path.Combine(AppDataDirectory, "data.db");
        LogFilePath = Path.Combine(AppDataDirectory, "log.txt");

        EnsureDirectories();
    }

    /// <summary>
    /// Memastikan semua direktori data aplikasi tersedia secara aman.
    /// </summary>
    public static void EnsureDirectories()
    {
        try
        {
            Directory.CreateDirectory(AppDataDirectory);
            Directory.CreateDirectory(MediaDirectory);
            Directory.CreateDirectory(ThumbnailDirectory);
        }
        catch
        {
            // Abaikan kegagalan pembuatan direktori agar aplikasi tidak crash saat startup.
        }
    }

    /// <summary>
    /// Mencatat pesan informasi ke file log.
    /// </summary>
    public static void Info(string message)
    {
        WriteEntry("INFO", message, null);
    }

    /// <summary>
    /// Mencatat pesan peringatan ke file log.
    /// </summary>
    public static void Warn(string message)
    {
        WriteEntry("WARN", message, null);
    }

    /// <summary>
    /// Mencatat pesan kesalahan beserta detail pengecualian (jika ada) ke file log.
    /// </summary>
    public static void Error(string message, Exception? ex = null)
    {
        WriteEntry("ERROR", message, ex);
    }

    private static void WriteEntry(string level, string message, Exception? ex)
    {
        try
        {
            var timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
            var builder = new StringBuilder();
            builder.Append('[').Append(timestamp).Append("] [").Append(level).Append("] ").AppendLine(message);

            if (ex is not null)
            {
                builder.Append("  Exception: ").Append(ex.GetType().FullName).Append(": ").AppendLine(ex.Message);
                if (!string.IsNullOrWhiteSpace(ex.StackTrace))
                {
                    builder.AppendLine(ex.StackTrace);
                }

                if (ex.InnerException is not null)
                {
                    builder.Append("  InnerException: ")
                        .Append(ex.InnerException.GetType().FullName)
                        .Append(": ")
                        .AppendLine(ex.InnerException.Message);
                }
            }

            lock (SyncLock)
            {
                EnsureDirectories();
                File.AppendAllText(LogFilePath, builder.ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // Kegagalan penulisan log tidak boleh mengganggu jalannya presentasi.
        }
    }
}
