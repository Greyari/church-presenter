using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using ChurchStage.Models;
using ChurchStage.Services;
using Microsoft.Data.Sqlite;

namespace ChurchStage.Data
{
    /// <summary>
    /// Pengelola koneksi dan operasi CRUD SQLite (ADO.NET murni) untuk ChurchStage.
    /// Menggunakan mode WAL agar pembacaan dan penulisan bersifat aman dan responsif.
    /// </summary>
    public class DatabaseContext
    {
        private const string AppSettingsKey = "AppSettings";

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        private readonly string _databasePath;
        private readonly string _connectionString;

        /// <summary>
        /// Membuat instance DatabaseContext dengan lokasi file database default dari AppLogger.
        /// </summary>
        public DatabaseContext(string? databasePath = null)
        {
            _databasePath = string.IsNullOrWhiteSpace(databasePath)
                ? AppLogger.DatabasePath
                : databasePath;

            var directory = Path.GetDirectoryName(_databasePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = _databasePath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Shared
            };

            _connectionString = builder.ToString();
        }

        /// <summary>
        /// Membuka koneksi SQLite baru dengan PRAGMA WAL dan foreign_keys aktif.
        /// Digunakan oleh transaksi bulk maupun importer XML Alkitab.
        /// </summary>
        public SqliteConnection GetConnection()
        {
            var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var pragmaCmd = connection.CreateCommand();
            pragmaCmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;";
            pragmaCmd.ExecuteNonQuery();

            return connection;
        }

        /// <summary>
        /// Membuka koneksi SQLite secara asinkron dengan PRAGMA WAL dan foreign_keys aktif.
        /// </summary>
        private async Task<SqliteConnection> GetConnectionAsync()
        {
            var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync().ConfigureAwait(false);

            await using var pragmaCmd = connection.CreateCommand();
            pragmaCmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;";
            await pragmaCmd.ExecuteNonQueryAsync().ConfigureAwait(false);

            return connection;
        }

        /// <summary>
        /// Menginisialisasi skema tabel database beserta indeks, lalu mengisi data awal jika kosong.
        /// </summary>
        public async Task InitializeAsync()
        {
            try
            {
                await using var connection = await GetConnectionAsync().ConfigureAwait(false);

                const string schemaSql = @"
CREATE TABLE IF NOT EXISTS Songs (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Title TEXT NOT NULL,
    Author TEXT NOT NULL,
    Lyrics TEXT NOT NULL,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_Songs_Title ON Songs(Title);

CREATE TABLE IF NOT EXISTS BibleVersions (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Code TEXT NOT NULL UNIQUE,
    Name TEXT NOT NULL,
    Language TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS BibleBooks (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    VersionId INTEGER NOT NULL,
    BookNumber INTEGER NOT NULL,
    Name TEXT NOT NULL,
    Abbreviation TEXT NOT NULL,
    FOREIGN KEY (VersionId) REFERENCES BibleVersions(Id) ON DELETE CASCADE
);
CREATE INDEX IF NOT EXISTS IX_BibleBooks_Version ON BibleBooks(VersionId, BookNumber);

CREATE TABLE IF NOT EXISTS BibleVerses (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    VersionId INTEGER NOT NULL,
    BookNumber INTEGER NOT NULL,
    Chapter INTEGER NOT NULL,
    Verse INTEGER NOT NULL,
    Text TEXT NOT NULL,
    FOREIGN KEY (VersionId) REFERENCES BibleVersions(Id) ON DELETE CASCADE
);
CREATE INDEX IF NOT EXISTS IX_BibleVerses_Lookup ON BibleVerses(VersionId, BookNumber, Chapter, Verse);

CREATE TABLE IF NOT EXISTS MediaItems (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL,
    Path TEXT NOT NULL UNIQUE,
    Type TEXT NOT NULL,
    ThumbnailPath TEXT NOT NULL,
    AddedAt TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS Settings (
    Key TEXT PRIMARY KEY,
    Value TEXT NOT NULL
);
";

                await using (var cmd = connection.CreateCommand())
                {
                    cmd.CommandText = schemaSql;
                    await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
                }

                // Cek apakah tabel lagu atau versi Alkitab masih kosong sebelum melakukan seeding.
                var songCount = await ExecuteCountAsync(connection, "SELECT COUNT(*) FROM Songs").ConfigureAwait(false);
                var bibleCount = await ExecuteCountAsync(connection, "SELECT COUNT(*) FROM BibleVersions").ConfigureAwait(false);

                if (songCount == 0 || bibleCount == 0)
                {
                    await SeedData.SeedIfEmptyAsync(this).ConfigureAwait(false);
                }

                // Pastikan data lagu dan pasal Alkitab tambahan juga tersedia pada database yang sudah ada.
                await SeedData.SeedAdditionalDataIfMissingAsync(this).ConfigureAwait(false);

                AppLogger.Info($"Database berhasil diinisialisasi di: {_databasePath}");
            }
            catch (Exception ex)
            {
                AppLogger.Error("Gagal menginisialisasi database SQLite.", ex);
                throw;
            }
        }

        // ====================================================================
        // OPERASI CRUD LAGU (SONGS)
        // ====================================================================

        /// <summary>
        /// Mengambil seluruh daftar lagu yang tersimpan, diurutkan berdasarkan judul.
        /// </summary>
        public async Task<List<Song>> GetAllSongsAsync()
        {
            var songs = new List<Song>();

            await using var connection = await GetConnectionAsync().ConfigureAwait(false);
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
SELECT Id, Title, Author, Lyrics, CreatedAt, UpdatedAt
FROM Songs
ORDER BY Title COLLATE NOCASE ASC;";

            await using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            while (await reader.ReadAsync().ConfigureAwait(false))
            {
                songs.Add(MapSong(reader));
            }

            return songs;
        }

        /// <summary>
        /// Mencari lagu berdasarkan kata kunci pada judul, pengarang, atau isi lirik.
        /// </summary>
        public async Task<List<Song>> SearchSongsAsync(string query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return await GetAllSongsAsync().ConfigureAwait(false);
            }

            var songs = new List<Song>();
            var pattern = $"%{query.Trim()}%";

            await using var connection = await GetConnectionAsync().ConfigureAwait(false);
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
SELECT Id, Title, Author, Lyrics, CreatedAt, UpdatedAt
FROM Songs
WHERE Title LIKE @pattern COLLATE NOCASE
   OR Lyrics LIKE @pattern COLLATE NOCASE
   OR Author LIKE @pattern COLLATE NOCASE
ORDER BY
    CASE WHEN Title LIKE @pattern COLLATE NOCASE THEN 0 ELSE 1 END,
    Title COLLATE NOCASE ASC;";
            cmd.Parameters.AddWithValue("@pattern", pattern);

            await using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            while (await reader.ReadAsync().ConfigureAwait(false))
            {
                songs.Add(MapSong(reader));
            }

            return songs;
        }

        /// <summary>
        /// Mengambil satu lagu berdasarkan ID. Mengembalikan null jika tidak ditemukan.
        /// </summary>
        public async Task<Song?> GetSongByIdAsync(int id)
        {
            await using var connection = await GetConnectionAsync().ConfigureAwait(false);
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
SELECT Id, Title, Author, Lyrics, CreatedAt, UpdatedAt
FROM Songs
WHERE Id = @id;";
            cmd.Parameters.AddWithValue("@id", id);

            await using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            if (await reader.ReadAsync().ConfigureAwait(false))
            {
                return MapSong(reader);
            }

            return null;
        }

        /// <summary>
        /// Menambahkan lagu baru ke database dan mengembalikan ID yang baru dibuat.
        /// </summary>
        public async Task<int> AddSongAsync(Song song)
        {
            ArgumentNullException.ThrowIfNull(song);

            var now = DateTime.UtcNow;
            if (song.CreatedAt == default)
            {
                song.CreatedAt = now;
            }
            song.UpdatedAt = now;

            await using var connection = await GetConnectionAsync().ConfigureAwait(false);
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
INSERT INTO Songs (Title, Author, Lyrics, CreatedAt, UpdatedAt)
VALUES (@title, @author, @lyrics, @createdAt, @updatedAt);
SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("@title", song.Title ?? string.Empty);
            cmd.Parameters.AddWithValue("@author", song.Author ?? string.Empty);
            cmd.Parameters.AddWithValue("@lyrics", song.Lyrics ?? string.Empty);
            cmd.Parameters.AddWithValue("@createdAt", FormatDateTime(song.CreatedAt));
            cmd.Parameters.AddWithValue("@updatedAt", FormatDateTime(song.UpdatedAt));

            var result = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
            var newId = Convert.ToInt32(result, CultureInfo.InvariantCulture);
            song.Id = newId;
            return newId;
        }

        /// <summary>
        /// Memperbarui data lagu yang sudah ada di database.
        /// </summary>
        public async Task UpdateSongAsync(Song song)
        {
            ArgumentNullException.ThrowIfNull(song);

            song.UpdatedAt = DateTime.UtcNow;

            await using var connection = await GetConnectionAsync().ConfigureAwait(false);
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
UPDATE Songs
SET Title = @title,
    Author = @author,
    Lyrics = @lyrics,
    UpdatedAt = @updatedAt
WHERE Id = @id;";
            cmd.Parameters.AddWithValue("@id", song.Id);
            cmd.Parameters.AddWithValue("@title", song.Title ?? string.Empty);
            cmd.Parameters.AddWithValue("@author", song.Author ?? string.Empty);
            cmd.Parameters.AddWithValue("@lyrics", song.Lyrics ?? string.Empty);
            cmd.Parameters.AddWithValue("@updatedAt", FormatDateTime(song.UpdatedAt));

            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// Menghapus lagu dari database berdasarkan ID.
        /// </summary>
        public async Task DeleteSongAsync(int id)
        {
            await using var connection = await GetConnectionAsync().ConfigureAwait(false);
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM Songs WHERE Id = @id;";
            cmd.Parameters.AddWithValue("@id", id);

            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        // ====================================================================
        // OPERASI ALKITAB (BIBLE)
        // ====================================================================

        /// <summary>
        /// Mengambil seluruh versi Alkitab yang tersedia di database.
        /// </summary>
        public async Task<List<BibleVersion>> GetBibleVersionsAsync()
        {
            var versions = new List<BibleVersion>();

            await using var connection = await GetConnectionAsync().ConfigureAwait(false);
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
SELECT Id, Code, Name, Language
FROM BibleVersions
ORDER BY Id ASC;";

            await using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            while (await reader.ReadAsync().ConfigureAwait(false))
            {
                versions.Add(new BibleVersion
                {
                    Id = reader.GetInt32(0),
                    Code = reader.GetString(1),
                    Name = reader.GetString(2),
                    Language = reader.GetString(3)
                });
            }

            return versions;
        }

        /// <summary>
        /// Mencari versi Alkitab berdasarkan kode (tidak peka huruf besar/kecil).
        /// </summary>
        public async Task<BibleVersion?> GetBibleVersionByCodeAsync(string code)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                return null;
            }

            await using var connection = await GetConnectionAsync().ConfigureAwait(false);
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
SELECT Id, Code, Name, Language
FROM BibleVersions
WHERE Code = @code COLLATE NOCASE
LIMIT 1;";
            cmd.Parameters.AddWithValue("@code", code.Trim());

            await using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            if (await reader.ReadAsync().ConfigureAwait(false))
            {
                return new BibleVersion
                {
                    Id = reader.GetInt32(0),
                    Code = reader.GetString(1),
                    Name = reader.GetString(2),
                    Language = reader.GetString(3)
                };
            }

            return null;
        }

        /// <summary>
        /// Mengambil daftar kitab dalam versi Alkitab tertentu, diurutkan sesuai nomor kitab.
        /// </summary>
        public async Task<List<BibleBook>> GetBibleBooksAsync(int versionId)
        {
            var books = new List<BibleBook>();

            await using var connection = await GetConnectionAsync().ConfigureAwait(false);
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
SELECT Id, VersionId, BookNumber, Name, Abbreviation
FROM BibleBooks
WHERE VersionId = @versionId
ORDER BY BookNumber ASC;";
            cmd.Parameters.AddWithValue("@versionId", versionId);

            await using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            while (await reader.ReadAsync().ConfigureAwait(false))
            {
                books.Add(new BibleBook
                {
                    Id = reader.GetInt32(0),
                    VersionId = reader.GetInt32(1),
                    BookNumber = reader.GetInt32(2),
                    Name = reader.GetString(3),
                    Abbreviation = reader.GetString(4)
                });
            }

            return books;
        }

        /// <summary>
        /// Mengambil daftar ayat Alkitab berdasarkan versi, nomor kitab, pasal, dan rentang ayat opsional.
        /// </summary>
        public async Task<List<BibleVerse>> GetBibleVersesAsync(
            int versionId,
            int bookNumber,
            int chapter,
            int? startVerse = null,
            int? endVerse = null)
        {
            var verses = new List<BibleVerse>();

            await using var connection = await GetConnectionAsync().ConfigureAwait(false);
            await using var cmd = connection.CreateCommand();

            var sql = @"
SELECT Id, VersionId, BookNumber, Chapter, Verse, Text
FROM BibleVerses
WHERE VersionId = @versionId
  AND BookNumber = @bookNumber
  AND Chapter = @chapter";

            cmd.Parameters.AddWithValue("@versionId", versionId);
            cmd.Parameters.AddWithValue("@bookNumber", bookNumber);
            cmd.Parameters.AddWithValue("@chapter", chapter);

            if (startVerse.HasValue && endVerse.HasValue)
            {
                var minVerse = Math.Min(startVerse.Value, endVerse.Value);
                var maxVerse = Math.Max(startVerse.Value, endVerse.Value);
                sql += " AND Verse >= @startVerse AND Verse <= @endVerse";
                cmd.Parameters.AddWithValue("@startVerse", minVerse);
                cmd.Parameters.AddWithValue("@endVerse", maxVerse);
            }
            else if (startVerse.HasValue)
            {
                sql += " AND Verse = @startVerse";
                cmd.Parameters.AddWithValue("@startVerse", startVerse.Value);
            }
            else if (endVerse.HasValue)
            {
                sql += " AND Verse <= @endVerse";
                cmd.Parameters.AddWithValue("@endVerse", endVerse.Value);
            }

            sql += " ORDER BY Verse ASC;";
            cmd.CommandText = sql;

            await using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            while (await reader.ReadAsync().ConfigureAwait(false))
            {
                verses.Add(new BibleVerse
                {
                    Id = reader.GetInt32(0),
                    VersionId = reader.GetInt32(1),
                    BookNumber = reader.GetInt32(2),
                    Chapter = reader.GetInt32(3),
                    Verse = reader.GetInt32(4),
                    Text = reader.GetString(5)
                });
            }

            return verses;
        }

        // ====================================================================
        // OPERASI MEDIA (MEDIA ITEMS)
        // ====================================================================

        /// <summary>
        /// Mengambil seluruh daftar media (gambar dan video) yang tersimpan di database.
        /// </summary>
        public async Task<List<MediaItem>> GetAllMediaItemsAsync()
        {
            var items = new List<MediaItem>();

            await using var connection = await GetConnectionAsync().ConfigureAwait(false);
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
SELECT Id, Name, Path, Type, ThumbnailPath, AddedAt
FROM MediaItems
ORDER BY AddedAt DESC, Name COLLATE NOCASE ASC;";

            await using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            while (await reader.ReadAsync().ConfigureAwait(false))
            {
                var typeString = reader.GetString(3);
                var parsedType = Enum.TryParse<MediaType>(typeString, ignoreCase: true, out var mediaType)
                    ? mediaType
                    : MediaType.Image;

                items.Add(new MediaItem
                {
                    Id = reader.GetInt32(0),
                    Name = reader.GetString(1),
                    Path = reader.GetString(2),
                    Type = parsedType,
                    ThumbnailPath = reader.GetString(4),
                    AddedAt = ParseDateTime(reader.GetString(5))
                });
            }

            return items;
        }

        /// <summary>
        /// Menyimpan atau memperbarui item media berdasarkan Path uniknya.
        /// </summary>
        public async Task<int> UpsertMediaItemAsync(MediaItem item)
        {
            ArgumentNullException.ThrowIfNull(item);

            if (item.AddedAt == default)
            {
                item.AddedAt = DateTime.UtcNow;
            }

            await using var connection = await GetConnectionAsync().ConfigureAwait(false);
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
INSERT INTO MediaItems (Name, Path, Type, ThumbnailPath, AddedAt)
VALUES (@name, @path, @type, @thumbnailPath, @addedAt)
ON CONFLICT(Path) DO UPDATE SET
    Name = excluded.Name,
    Type = excluded.Type,
    ThumbnailPath = CASE
        WHEN excluded.ThumbnailPath <> '' THEN excluded.ThumbnailPath
        ELSE MediaItems.ThumbnailPath
    END;
SELECT Id FROM MediaItems WHERE Path = @path;";
            cmd.Parameters.AddWithValue("@name", item.Name ?? string.Empty);
            cmd.Parameters.AddWithValue("@path", item.Path ?? string.Empty);
            cmd.Parameters.AddWithValue("@type", item.Type.ToString());
            cmd.Parameters.AddWithValue("@thumbnailPath", item.ThumbnailPath ?? string.Empty);
            cmd.Parameters.AddWithValue("@addedAt", FormatDateTime(item.AddedAt));

            var result = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
            var id = Convert.ToInt32(result, CultureInfo.InvariantCulture);
            item.Id = id;
            return id;
        }

        /// <summary>
        /// Menghapus item media berdasarkan ID.
        /// </summary>
        public async Task DeleteMediaItemAsync(int id)
        {
            await using var connection = await GetConnectionAsync().ConfigureAwait(false);
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM MediaItems WHERE Id = @id;";
            cmd.Parameters.AddWithValue("@id", id);

            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// Menghapus item media berdasarkan Path file.
        /// </summary>
        public async Task DeleteMediaItemByPathAsync(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            await using var connection = await GetConnectionAsync().ConfigureAwait(false);
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM MediaItems WHERE Path = @path;";
            cmd.Parameters.AddWithValue("@path", path);

            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        // ====================================================================
        // OPERASI PENGATURAN APLIKASI (SETTINGS)
        // ====================================================================

        /// <summary>
        /// Memuat pengaturan aplikasi (AppSettings) dari tabel Settings dalam format JSON.
        /// Mengembalikan nilai default apabila belum tersimpan atau terjadi kerusakan JSON.
        /// </summary>
        public async Task<AppSettings> LoadSettingsAsync()
        {
            try
            {
                await using var connection = await GetConnectionAsync().ConfigureAwait(false);
                await using var cmd = connection.CreateCommand();
                cmd.CommandText = "SELECT Value FROM Settings WHERE Key = @key LIMIT 1;";
                cmd.Parameters.AddWithValue("@key", AppSettingsKey);

                var raw = await cmd.ExecuteScalarAsync().ConfigureAwait(false) as string;
                if (string.IsNullOrWhiteSpace(raw))
                {
                    return new AppSettings();
                }

                var settings = JsonSerializer.Deserialize<AppSettings>(raw, JsonOptions);
                return settings ?? new AppSettings();
            }
            catch (Exception ex)
            {
                AppLogger.Warn($"Gagal memuat AppSettings dari database, menggunakan nilai default. Detail: {ex.Message}");
                return new AppSettings();
            }
        }

        /// <summary>
        /// Menyimpan pengaturan aplikasi (AppSettings) ke tabel Settings dalam format JSON.
        /// </summary>
        public async Task SaveSettingsAsync(AppSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);

            var json = JsonSerializer.Serialize(settings, JsonOptions);

            await using var connection = await GetConnectionAsync().ConfigureAwait(false);
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
INSERT INTO Settings (Key, Value)
VALUES (@key, @value)
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;";
            cmd.Parameters.AddWithValue("@key", AppSettingsKey);
            cmd.Parameters.AddWithValue("@value", json);

            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        // ====================================================================
        // HELPER INTERNAL
        // ====================================================================

        private static async Task<long> ExecuteCountAsync(SqliteConnection connection, string sql)
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = sql;
            var result = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
            return result is null || result == DBNull.Value
                ? 0L
                : Convert.ToInt64(result, CultureInfo.InvariantCulture);
        }

        private static Song MapSong(SqliteDataReader reader)
        {
            return new Song
            {
                Id = reader.GetInt32(0),
                Title = reader.GetString(1),
                Author = reader.GetString(2),
                Lyrics = reader.GetString(3),
                CreatedAt = ParseDateTime(reader.GetString(4)),
                UpdatedAt = ParseDateTime(reader.GetString(5))
            };
        }

        private static string FormatDateTime(DateTime value)
        {
            return value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
        }

        private static DateTime ParseDateTime(string value)
        {
            return DateTime.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var parsed)
                ? parsed
                : DateTime.UtcNow;
        }
    }
}
