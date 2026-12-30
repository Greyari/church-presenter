using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using ChurchStage.Services;
using Microsoft.Data.Sqlite;

namespace ChurchStage.Data
{
    /// <summary>
    /// Informasi progres selama proses impor file XML Alkitab berlangsung.
    /// </summary>
    public record BibleImportProgress(int VersesImported, string StatusMessage);

    /// <summary>
    /// Hasil akhir dari proses impor file XML Alkitab.
    /// </summary>
    public record BibleImportResult(bool Success, string Message, int VersionId, int BooksImported, int VersesImported);

    /// <summary>
    /// Pengimpor file XML Alkitab berformat Zefania XML dan OSIS XML secara streaming (hemat memori)
    /// ke dalam database SQLite menggunakan satu transaksi batch.
    /// </summary>
    public class BibleXmlImporter
    {
        private const int ProgressReportInterval = 250;

        private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);

        // Pemetaan standar 66 kitab Alkitab (OSIS ID -> Nomor Kitab, Nama Standar, Singkatan).
        private static readonly Dictionary<string, (int Number, string Name, string Abbr)> OsisBookMap =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["Gen"] = (1, "Genesis", "Gen"),
                ["Exod"] = (2, "Exodus", "Exod"),
                ["Lev"] = (3, "Leviticus", "Lev"),
                ["Num"] = (4, "Numbers", "Num"),
                ["Deut"] = (5, "Deuteronomy", "Deut"),
                ["Josh"] = (6, "Joshua", "Josh"),
                ["Judg"] = (7, "Judges", "Judg"),
                ["Ruth"] = (8, "Ruth", "Ruth"),
                ["1Sam"] = (9, "1 Samuel", "1Sam"),
                ["2Sam"] = (10, "2 Samuel", "2Sam"),
                ["1Kgs"] = (11, "1 Kings", "1Kgs"),
                ["2Kgs"] = (12, "2 Kings", "2Kgs"),
                ["1Chr"] = (13, "1 Chronicles", "1Chr"),
                ["2Chr"] = (14, "2 Chronicles", "2Chr"),
                ["Ezra"] = (15, "Ezra", "Ezra"),
                ["Neh"] = (16, "Nehemiah", "Neh"),
                ["Esth"] = (17, "Esther", "Esth"),
                ["Job"] = (18, "Job", "Job"),
                ["Ps"] = (19, "Psalms", "Ps"),
                ["Prov"] = (20, "Proverbs", "Prov"),
                ["Eccl"] = (21, "Ecclesiastes", "Eccl"),
                ["Song"] = (22, "Song of Solomon", "Song"),
                ["Isa"] = (23, "Isaiah", "Isa"),
                ["Jer"] = (24, "Jeremiah", "Jer"),
                ["Lam"] = (25, "Lamentations", "Lam"),
                ["Ezek"] = (26, "Ezekiel", "Ezek"),
                ["Dan"] = (27, "Daniel", "Dan"),
                ["Hos"] = (28, "Hosea", "Hos"),
                ["Joel"] = (29, "Joel", "Joel"),
                ["Amos"] = (30, "Amos", "Amos"),
                ["Obad"] = (31, "Obadiah", "Obad"),
                ["Jonah"] = (32, "Jonah", "Jonah"),
                ["Mic"] = (33, "Micah", "Mic"),
                ["Nah"] = (34, "Nahum", "Nah"),
                ["Hab"] = (35, "Habakkuk", "Hab"),
                ["Zeph"] = (36, "Zephaniah", "Zeph"),
                ["Hag"] = (37, "Haggai", "Hag"),
                ["Zech"] = (38, "Zechariah", "Zech"),
                ["Mal"] = (39, "Malachi", "Mal"),
                ["Matt"] = (40, "Matthew", "Matt"),
                ["Mark"] = (41, "Mark", "Mark"),
                ["Luke"] = (42, "Luke", "Luke"),
                ["John"] = (43, "John", "John"),
                ["Acts"] = (44, "Acts", "Acts"),
                ["Rom"] = (45, "Romans", "Rom"),
                ["1Cor"] = (46, "1 Corinthians", "1Cor"),
                ["2Cor"] = (47, "2 Corinthians", "2Cor"),
                ["Gal"] = (48, "Galatians", "Gal"),
                ["Eph"] = (49, "Ephesians", "Eph"),
                ["Phil"] = (50, "Philippians", "Phil"),
                ["Col"] = (51, "Colossians", "Col"),
                ["1Thess"] = (52, "1 Thessalonians", "1Thess"),
                ["2Thess"] = (53, "2 Thessalonians", "2Thess"),
                ["1Tim"] = (54, "1 Timothy", "1Tim"),
                ["2Tim"] = (55, "2 Timothy", "2Tim"),
                ["Titus"] = (56, "Titus", "Titus"),
                ["Phlm"] = (57, "Philemon", "Phlm"),
                ["Heb"] = (58, "Hebrews", "Heb"),
                ["Jas"] = (59, "James", "Jas"),
                ["1Pet"] = (60, "1 Peter", "1Pet"),
                ["2Pet"] = (61, "2 Peter", "2Pet"),
                ["1John"] = (62, "1 John", "1John"),
                ["2John"] = (63, "2 John", "2John"),
                ["3John"] = (64, "3 John", "3John"),
                ["Jude"] = (65, "Jude", "Jude"),
                ["Rev"] = (66, "Revelation", "Rev")
            };

        private static readonly Dictionary<int, (string Name, string Abbr)> BookNumberMap = BuildBookNumberMap();

        private readonly DatabaseContext _database;

        public BibleXmlImporter(DatabaseContext database)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
        }

        /// <summary>
        /// Mengimpor file XML Alkitab (Zefania atau OSIS) secara otomatis di thread latar belakang.
        /// Jika versi dengan kode yang sama sudah ada, data lama akan diganti secara bersih.
        /// </summary>
        public Task<BibleImportResult> ImportAsync(
            string xmlFilePath,
            string? customVersionCode = null,
            string? customVersionName = null,
            IProgress<BibleImportProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                if (string.IsNullOrWhiteSpace(xmlFilePath) || !File.Exists(xmlFilePath))
                {
                    return new BibleImportResult(false, "File XML Alkitab tidak ditemukan.", 0, 0, 0);
                }

                try
                {
                    progress?.Report(new BibleImportProgress(0, "Mendeteksi format XML Alkitab..."));
                    var metadata = DetectFormatAndMetadata(xmlFilePath, cancellationToken);

                    if (metadata.Format == XmlBibleFormat.Unknown)
                    {
                        return new BibleImportResult(
                            false,
                            "Format XML tidak dikenali. Gunakan format Zefania XML (<XMLBIBLE>) atau OSIS XML (<osis>).",
                            0,
                            0,
                            0);
                    }

                    var fallbackCode = Path.GetFileNameWithoutExtension(xmlFilePath);
                    var finalCode = !string.IsNullOrWhiteSpace(customVersionCode)
                        ? customVersionCode.Trim().ToUpperInvariant()
                        : (!string.IsNullOrWhiteSpace(metadata.Code)
                            ? metadata.Code.Trim().ToUpperInvariant()
                            : SanitizeVersionCode(fallbackCode));

                    var finalName = !string.IsNullOrWhiteSpace(customVersionName)
                        ? customVersionName.Trim()
                        : (!string.IsNullOrWhiteSpace(metadata.Name)
                            ? metadata.Name.Trim()
                            : finalCode);

                    var finalLanguage = string.IsNullOrWhiteSpace(metadata.Language)
                        ? "id"
                        : metadata.Language.Trim();

                    progress?.Report(new BibleImportProgress(0, $"Menyiapkan impor versi {finalCode} ({metadata.Format})..."));

                    using var connection = _database.GetConnection();
                    using var transaction = connection.BeginTransaction();

                    try
                    {
                        // Hapus versi lama jika kode yang sama sudah pernah diimpor.
                        DeleteExistingVersion(connection, transaction, finalCode);

                        var versionId = InsertVersion(connection, transaction, finalCode, finalName, finalLanguage);

                        using var bookCmd = CreateInsertBookCommand(connection, transaction);
                        using var verseCmd = CreateInsertVerseCommand(connection, transaction);

                        var importedBooks = new HashSet<int>();
                        int versesImported;

                        if (metadata.Format == XmlBibleFormat.Zefania)
                        {
                            versesImported = ImportZefania(
                                xmlFilePath,
                                versionId,
                                bookCmd,
                                verseCmd,
                                importedBooks,
                                progress,
                                cancellationToken);
                        }
                        else
                        {
                            versesImported = ImportOsis(
                                xmlFilePath,
                                versionId,
                                bookCmd,
                                verseCmd,
                                importedBooks,
                                progress,
                                cancellationToken);
                        }

                        if (versesImported == 0)
                        {
                            transaction.Rollback();
                            return new BibleImportResult(
                                false,
                                "Tidak ada ayat yang ditemukan di dalam file XML tersebut.",
                                0,
                                0,
                                0);
                        }

                        transaction.Commit();

                        var summary = $"Berhasil mengimpor {finalName} ({finalCode}): {importedBooks.Count} kitab, {versesImported:N0} ayat.";
                        progress?.Report(new BibleImportProgress(versesImported, summary));
                        AppLogger.Info($"BibleXmlImporter: {summary}");

                        return new BibleImportResult(true, summary, versionId, importedBooks.Count, versesImported);
                    }
                    catch (OperationCanceledException)
                    {
                        transaction.Rollback();
                        AppLogger.Warn("BibleXmlImporter: Proses impor Alkitab dibatalkan oleh pengguna.");
                        return new BibleImportResult(false, "Proses impor Alkitab dibatalkan.", 0, 0, 0);
                    }
                    catch (Exception ex)
                    {
                        transaction.Rollback();
                        AppLogger.Error("BibleXmlImporter: Gagal mengimpor file XML Alkitab.", ex);
                        return new BibleImportResult(false, $"Gagal mengimpor Alkitab: {ex.Message}", 0, 0, 0);
                    }
                }
                catch (OperationCanceledException)
                {
                    return new BibleImportResult(false, "Proses impor Alkitab dibatalkan.", 0, 0, 0);
                }
                catch (Exception ex)
                {
                    AppLogger.Error("BibleXmlImporter: Kesalahan membaca file XML Alkitab.", ex);
                    return new BibleImportResult(false, $"File XML tidak valid: {ex.Message}", 0, 0, 0);
                }
            }, cancellationToken);
        }

        // ====================================================================
        // DETEKSI FORMAT & METADATA XML
        // ====================================================================

        private enum XmlBibleFormat
        {
            Unknown,
            Zefania,
            Osis
        }

        private sealed class BibleMetadata
        {
            public XmlBibleFormat Format { get; set; } = XmlBibleFormat.Unknown;
            public string? Code { get; set; }
            public string? Name { get; set; }
            public string? Language { get; set; }
        }

        private static BibleMetadata DetectFormatAndMetadata(string xmlFilePath, CancellationToken cancellationToken)
        {
            var metadata = new BibleMetadata();
            var settings = CreateXmlReaderSettings();

            using var reader = XmlReader.Create(xmlFilePath, settings);

            while (reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (reader.NodeType != XmlNodeType.Element)
                {
                    continue;
                }

                var localName = reader.LocalName;

                if (metadata.Format == XmlBibleFormat.Unknown)
                {
                    if (localName.Equals("XMLBIBLE", StringComparison.OrdinalIgnoreCase))
                    {
                        metadata.Format = XmlBibleFormat.Zefania;
                        metadata.Name = reader.GetAttribute("biblename");
                        metadata.Code = reader.GetAttribute("version") ?? reader.GetAttribute("identifier");
                        metadata.Language = reader.GetAttribute("language");
                        continue;
                    }

                    if (localName.Equals("osis", StringComparison.OrdinalIgnoreCase) ||
                        localName.Equals("osisText", StringComparison.OrdinalIgnoreCase))
                    {
                        metadata.Format = XmlBibleFormat.Osis;
                        if (localName.Equals("osisText", StringComparison.OrdinalIgnoreCase))
                        {
                            metadata.Code = reader.GetAttribute("osisIDWork");
                            metadata.Language = reader.GetAttribute("xml:lang") ?? reader.GetAttribute("lang");
                        }
                        continue;
                    }

                    // Elemen root bukan Zefania maupun OSIS.
                    return metadata;
                }

                // Hentikan pemindaian metadata segera setelah masuk ke isi kitab.
                if (metadata.Format == XmlBibleFormat.Zefania)
                {
                    if (localName.Equals("BIBLEBOOK", StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }

                    if (localName.Equals("title", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(metadata.Name))
                    {
                        metadata.Name = ReadElementTextSafe(reader);
                    }
                    else if (localName.Equals("identifier", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(metadata.Code))
                    {
                        metadata.Code = ReadElementTextSafe(reader);
                    }
                    else if (localName.Equals("language", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(metadata.Language))
                    {
                        metadata.Language = ReadElementTextSafe(reader);
                    }
                }
                else if (metadata.Format == XmlBibleFormat.Osis)
                {
                    if (localName.Equals("div", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(reader.GetAttribute("type"), "book", StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }

                    if (localName.Equals("osisText", StringComparison.OrdinalIgnoreCase))
                    {
                        metadata.Code ??= reader.GetAttribute("osisIDWork");
                        metadata.Language ??= reader.GetAttribute("xml:lang") ?? reader.GetAttribute("lang");
                    }
                    else if (localName.Equals("work", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(metadata.Code))
                    {
                        metadata.Code = reader.GetAttribute("osisWork");
                    }
                    else if (localName.Equals("title", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(metadata.Name))
                    {
                        metadata.Name = ReadElementTextSafe(reader);
                    }
                    else if (localName.Equals("language", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(metadata.Language))
                    {
                        metadata.Language = ReadElementTextSafe(reader);
                    }
                }
            }

            return metadata;
        }

        // ====================================================================
        // PARSER STREAMING ZEFANIA XML
        // ====================================================================

        private static int ImportZefania(
            string xmlFilePath,
            int versionId,
            SqliteCommand bookCmd,
            SqliteCommand verseCmd,
            HashSet<int> importedBooks,
            IProgress<BibleImportProgress>? progress,
            CancellationToken cancellationToken)
        {
            var settings = CreateXmlReaderSettings();
            using var reader = XmlReader.Create(xmlFilePath, settings);

            var currentBookNumber = 0;
            var currentBookName = string.Empty;
            var currentChapter = 0;
            var versesImported = 0;

            while (reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (reader.NodeType != XmlNodeType.Element)
                {
                    continue;
                }

                var localName = reader.LocalName;

                if (localName.Equals("BIBLEBOOK", StringComparison.OrdinalIgnoreCase))
                {
                    var bnumberStr = reader.GetAttribute("bnumber");
                    if (!int.TryParse(bnumberStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out currentBookNumber))
                    {
                        currentBookNumber = 0;
                        continue;
                    }

                    var bname = reader.GetAttribute("bname");
                    var bsname = reader.GetAttribute("bsname");
                    var fallback = GetFallbackBookInfo(currentBookNumber);

                    currentBookName = !string.IsNullOrWhiteSpace(bname) ? bname.Trim() : fallback.Name;
                    var abbr = !string.IsNullOrWhiteSpace(bsname) ? bsname.Trim() : fallback.Abbr;

                    EnsureBookInserted(versionId, currentBookNumber, currentBookName, abbr, bookCmd, importedBooks);
                    currentChapter = 0;
                }
                else if (localName.Equals("CHAPTER", StringComparison.OrdinalIgnoreCase))
                {
                    var cnumberStr = reader.GetAttribute("cnumber");
                    if (!int.TryParse(cnumberStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out currentChapter))
                    {
                        currentChapter = 0;
                    }
                }
                else if (localName.Equals("VERS", StringComparison.OrdinalIgnoreCase))
                {
                    if (currentBookNumber <= 0 || currentChapter <= 0)
                    {
                        continue;
                    }

                    var vnumberStr = reader.GetAttribute("vnumber");
                    if (!int.TryParse(vnumberStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var verseNumber))
                    {
                        continue;
                    }

                    var text = ReadVerseInnerText(reader, "VERS");
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        continue;
                    }

                    InsertVerse(verseCmd, versionId, currentBookNumber, currentChapter, verseNumber, text);
                    versesImported++;

                    if (versesImported % ProgressReportInterval == 0)
                    {
                        progress?.Report(new BibleImportProgress(
                            versesImported,
                            $"Mengimpor {currentBookName} {currentChapter}:{verseNumber} ({versesImported:N0} ayat)..."));
                    }
                }
            }

            return versesImported;
        }

        // ====================================================================
        // PARSER STREAMING OSIS XML (CONTAINER & MILESTONE sID/eID)
        // ====================================================================

        private static int ImportOsis(
            string xmlFilePath,
            int versionId,
            SqliteCommand bookCmd,
            SqliteCommand verseCmd,
            HashSet<int> importedBooks,
            IProgress<BibleImportProgress>? progress,
            CancellationToken cancellationToken)
        {
            var settings = CreateXmlReaderSettings();
            using var reader = XmlReader.Create(xmlFilePath, settings);

            var currentBookNumber = 0;
            var currentBookName = string.Empty;
            var currentChapter = 0;
            var versesImported = 0;

            // Status untuk ayat berbentuk milestone (<verse sID="..." /> ... <verse eID="..." />).
            var inMilestoneVerse = false;
            var milestoneBookNumber = 0;
            var milestoneChapter = 0;
            var milestoneVerseNumber = 0;
            var milestoneBuffer = new StringBuilder(256);

            // Kedalaman elemen yang teksnya harus diabaikan (misal catatan kaki <note> atau judul <title>).
            var skipTextDepth = 0;

            while (reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (reader.NodeType == XmlNodeType.Element)
                {
                    var localName = reader.LocalName;

                    // Abaikan isi catatan kaki dan judul perikop agar tidak masuk ke teks ayat.
                    if (skipTextDepth > 0)
                    {
                        if (!reader.IsEmptyElement)
                        {
                            skipTextDepth++;
                        }
                        continue;
                    }

                    if (inMilestoneVerse &&
                        (localName.Equals("note", StringComparison.OrdinalIgnoreCase) ||
                         localName.Equals("title", StringComparison.OrdinalIgnoreCase)))
                    {
                        if (!reader.IsEmptyElement)
                        {
                            skipTextDepth = 1;
                        }
                        continue;
                    }

                    if (localName.Equals("div", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(reader.GetAttribute("type"), "book", StringComparison.OrdinalIgnoreCase))
                    {
                        var osisId = reader.GetAttribute("osisID");
                        if (TryResolveOsisBook(osisId, out var bookNum, out var bookName, out var bookAbbr))
                        {
                            currentBookNumber = bookNum;
                            currentBookName = bookName;
                            currentChapter = 0;
                            EnsureBookInserted(versionId, bookNum, bookName, bookAbbr, bookCmd, importedBooks);
                        }
                        continue;
                    }

                    if (localName.Equals("chapter", StringComparison.OrdinalIgnoreCase))
                    {
                        var osisId = reader.GetAttribute("osisID") ?? reader.GetAttribute("sID");
                        if (!string.IsNullOrWhiteSpace(osisId) && TryParseOsisChapter(osisId, out var bookNum, out var chapNum))
                        {
                            if (bookNum > 0 && bookNum != currentBookNumber)
                            {
                                var fallback = GetFallbackBookInfo(bookNum);
                                currentBookNumber = bookNum;
                                currentBookName = fallback.Name;
                                EnsureBookInserted(versionId, bookNum, fallback.Name, fallback.Abbr, bookCmd, importedBooks);
                            }
                            currentChapter = chapNum;
                        }
                        else if (int.TryParse(reader.GetAttribute("n"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var nChap))
                        {
                            currentChapter = nChap;
                        }
                        continue;
                    }

                    if (localName.Equals("verse", StringComparison.OrdinalIgnoreCase))
                    {
                        var eId = reader.GetAttribute("eID");
                        var sId = reader.GetAttribute("sID");
                        var osisId = reader.GetAttribute("osisID");

                        // Penutup ayat milestone.
                        if (!string.IsNullOrWhiteSpace(eId) && string.IsNullOrWhiteSpace(sId))
                        {
                            if (inMilestoneVerse)
                            {
                                var normalized = NormalizeWhitespace(milestoneBuffer.ToString());
                                if (!string.IsNullOrWhiteSpace(normalized) &&
                                    milestoneBookNumber > 0 &&
                                    milestoneChapter > 0 &&
                                    milestoneVerseNumber > 0)
                                {
                                    InsertVerse(verseCmd, versionId, milestoneBookNumber, milestoneChapter, milestoneVerseNumber, normalized);
                                    versesImported++;

                                    if (versesImported % ProgressReportInterval == 0)
                                    {
                                        progress?.Report(new BibleImportProgress(
                                            versesImported,
                                            $"Mengimpor {currentBookName} {milestoneChapter}:{milestoneVerseNumber} ({versesImported:N0} ayat)..."));
                                    }
                                }

                                inMilestoneVerse = false;
                                milestoneBuffer.Clear();
                            }
                            continue;
                        }

                        // Parse referensi ayat dari osisID atau sID.
                        var refToken = !string.IsNullOrWhiteSpace(osisId) ? osisId : sId;
                        if (!TryParseOsisVerse(refToken, currentBookNumber, currentChapter, out var vBook, out var vChap, out var vNum))
                        {
                            continue;
                        }

                        if (vBook > 0 && !importedBooks.Contains(vBook))
                        {
                            var fallback = GetFallbackBookInfo(vBook);
                            currentBookNumber = vBook;
                            currentBookName = fallback.Name;
                            EnsureBookInserted(versionId, vBook, fallback.Name, fallback.Abbr, bookCmd, importedBooks);
                        }

                        // Bentuk milestone (<verse osisID="Gen.1.1" sID="Gen.1.1" />).
                        if (reader.IsEmptyElement || !string.IsNullOrWhiteSpace(sId))
                        {
                            // Jika ada milestone sebelumnya yang belum tertutup, simpan terlebih dahulu.
                            if (inMilestoneVerse && milestoneBuffer.Length > 0)
                            {
                                var prevText = NormalizeWhitespace(milestoneBuffer.ToString());
                                if (!string.IsNullOrWhiteSpace(prevText))
                                {
                                    InsertVerse(verseCmd, versionId, milestoneBookNumber, milestoneChapter, milestoneVerseNumber, prevText);
                                    versesImported++;
                                }
                            }

                            inMilestoneVerse = true;
                            milestoneBookNumber = vBook;
                            milestoneChapter = vChap;
                            milestoneVerseNumber = vNum;
                            milestoneBuffer.Clear();
                        }
                        else
                        {
                            // Bentuk container (<verse osisID="Gen.1.1">teks ayat</verse>).
                            var text = ReadVerseInnerText(reader, "verse");
                            if (!string.IsNullOrWhiteSpace(text))
                            {
                                InsertVerse(verseCmd, versionId, vBook, vChap, vNum, text);
                                versesImported++;

                                if (versesImported % ProgressReportInterval == 0)
                                {
                                    progress?.Report(new BibleImportProgress(
                                        versesImported,
                                        $"Mengimpor {currentBookName} {vChap}:{vNum} ({versesImported:N0} ayat)..."));
                                }
                            }
                        }
                    }
                }
                else if (reader.NodeType == XmlNodeType.EndElement)
                {
                    if (skipTextDepth > 0)
                    {
                        skipTextDepth--;
                    }
                }
                else if ((reader.NodeType == XmlNodeType.Text ||
                          reader.NodeType == XmlNodeType.CDATA ||
                          reader.NodeType == XmlNodeType.SignificantWhitespace) &&
                         inMilestoneVerse &&
                         skipTextDepth == 0)
                {
                    milestoneBuffer.Append(reader.Value);
                }
            }

            // Flush jika masih ada ayat milestone terakhir yang tidak memiliki eID penutup.
            if (inMilestoneVerse && milestoneBuffer.Length > 0)
            {
                var trailingText = NormalizeWhitespace(milestoneBuffer.ToString());
                if (!string.IsNullOrWhiteSpace(trailingText) &&
                    milestoneBookNumber > 0 &&
                    milestoneChapter > 0 &&
                    milestoneVerseNumber > 0)
                {
                    InsertVerse(verseCmd, versionId, milestoneBookNumber, milestoneChapter, milestoneVerseNumber, trailingText);
                    versesImported++;
                }
            }

            return versesImported;
        }

        // ====================================================================
        // HELPER SQLITE & PARSING TEKS
        // ====================================================================

        private static void DeleteExistingVersion(SqliteConnection connection, SqliteTransaction transaction, string code)
        {
            using var findCmd = connection.CreateCommand();
            findCmd.Transaction = transaction;
            findCmd.CommandText = "SELECT Id FROM BibleVersions WHERE Code = @code COLLATE NOCASE;";
            findCmd.Parameters.AddWithValue("@code", code);

            var existingIds = new List<int>();
            using (var reader = findCmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    existingIds.Add(reader.GetInt32(0));
                }
            }

            foreach (var oldId in existingIds)
            {
                using var delVerses = connection.CreateCommand();
                delVerses.Transaction = transaction;
                delVerses.CommandText = "DELETE FROM BibleVerses WHERE VersionId = @id;";
                delVerses.Parameters.AddWithValue("@id", oldId);
                delVerses.ExecuteNonQuery();

                using var delBooks = connection.CreateCommand();
                delBooks.Transaction = transaction;
                delBooks.CommandText = "DELETE FROM BibleBooks WHERE VersionId = @id;";
                delBooks.Parameters.AddWithValue("@id", oldId);
                delBooks.ExecuteNonQuery();

                using var delVersion = connection.CreateCommand();
                delVersion.Transaction = transaction;
                delVersion.CommandText = "DELETE FROM BibleVersions WHERE Id = @id;";
                delVersion.Parameters.AddWithValue("@id", oldId);
                delVersion.ExecuteNonQuery();
            }
        }

        private static int InsertVersion(
            SqliteConnection connection,
            SqliteTransaction transaction,
            string code,
            string name,
            string language)
        {
            using var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = @"
INSERT INTO BibleVersions (Code, Name, Language)
VALUES (@code, @name, @language);
SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("@code", code);
            cmd.Parameters.AddWithValue("@name", name);
            cmd.Parameters.AddWithValue("@language", language);

            return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        private static SqliteCommand CreateInsertBookCommand(SqliteConnection connection, SqliteTransaction transaction)
        {
            var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = @"
INSERT INTO BibleBooks (VersionId, BookNumber, Name, Abbreviation)
VALUES (@versionId, @bookNumber, @name, @abbreviation);";

            cmd.Parameters.Add("@versionId", SqliteType.Integer);
            cmd.Parameters.Add("@bookNumber", SqliteType.Integer);
            cmd.Parameters.Add("@name", SqliteType.Text);
            cmd.Parameters.Add("@abbreviation", SqliteType.Text);
            cmd.Prepare();
            return cmd;
        }

        private static SqliteCommand CreateInsertVerseCommand(SqliteConnection connection, SqliteTransaction transaction)
        {
            var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = @"
INSERT INTO BibleVerses (VersionId, BookNumber, Chapter, Verse, Text)
VALUES (@versionId, @bookNumber, @chapter, @verse, @text);";

            cmd.Parameters.Add("@versionId", SqliteType.Integer);
            cmd.Parameters.Add("@bookNumber", SqliteType.Integer);
            cmd.Parameters.Add("@chapter", SqliteType.Integer);
            cmd.Parameters.Add("@verse", SqliteType.Integer);
            cmd.Parameters.Add("@text", SqliteType.Text);
            cmd.Prepare();
            return cmd;
        }

        private static void EnsureBookInserted(
            int versionId,
            int bookNumber,
            string name,
            string abbreviation,
            SqliteCommand bookCmd,
            HashSet<int> importedBooks)
        {
            if (!importedBooks.Add(bookNumber))
            {
                return;
            }

            bookCmd.Parameters["@versionId"].Value = versionId;
            bookCmd.Parameters["@bookNumber"].Value = bookNumber;
            bookCmd.Parameters["@name"].Value = name;
            bookCmd.Parameters["@abbreviation"].Value = abbreviation;
            bookCmd.ExecuteNonQuery();
        }

        private static void InsertVerse(
            SqliteCommand verseCmd,
            int versionId,
            int bookNumber,
            int chapter,
            int verse,
            string text)
        {
            verseCmd.Parameters["@versionId"].Value = versionId;
            verseCmd.Parameters["@bookNumber"].Value = bookNumber;
            verseCmd.Parameters["@chapter"].Value = chapter;
            verseCmd.Parameters["@verse"].Value = verse;
            verseCmd.Parameters["@text"].Value = text;
            verseCmd.ExecuteNonQuery();
        }

        /// <summary>
        /// Membaca seluruh teks di dalam elemen ayat (container), sambil melewati catatan kaki (&lt;NOTE&gt; / &lt;note&gt;).
        /// </summary>
        private static string ReadVerseInnerText(XmlReader reader, string endTagName)
        {
            if (reader.IsEmptyElement)
            {
                return string.Empty;
            }

            var sb = new StringBuilder(256);
            var skipDepth = 0;

            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element)
                {
                    if (skipDepth > 0)
                    {
                        if (!reader.IsEmptyElement)
                        {
                            skipDepth++;
                        }
                        continue;
                    }

                    if (reader.LocalName.Equals("note", StringComparison.OrdinalIgnoreCase) ||
                        reader.LocalName.Equals("title", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!reader.IsEmptyElement)
                        {
                            skipDepth = 1;
                        }
                    }
                }
                else if (reader.NodeType == XmlNodeType.EndElement)
                {
                    if (skipDepth > 0)
                    {
                        skipDepth--;
                        continue;
                    }

                    if (reader.LocalName.Equals(endTagName, StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }
                }
                else if ((reader.NodeType == XmlNodeType.Text ||
                          reader.NodeType == XmlNodeType.CDATA ||
                          reader.NodeType == XmlNodeType.SignificantWhitespace) &&
                         skipDepth == 0)
                {
                    sb.Append(reader.Value);
                }
            }

            return NormalizeWhitespace(sb.ToString());
        }

        private static string? ReadElementTextSafe(XmlReader reader)
        {
            if (reader.IsEmptyElement)
            {
                return null;
            }

            var text = reader.ReadElementContentAsString();
            return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        }

        private static bool TryResolveOsisBook(string? osisId, out int bookNumber, out string name, out string abbr)
        {
            bookNumber = 0;
            name = string.Empty;
            abbr = string.Empty;

            if (string.IsNullOrWhiteSpace(osisId))
            {
                return false;
            }

            var firstToken = osisId.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            var bookPart = firstToken.Split('.')[0];

            if (OsisBookMap.TryGetValue(bookPart, out var info))
            {
                bookNumber = info.Number;
                name = info.Name;
                abbr = info.Abbr;
                return true;
            }

            return false;
        }

        private static bool TryParseOsisChapter(string osisId, out int bookNumber, out int chapter)
        {
            bookNumber = 0;
            chapter = 0;

            var firstToken = osisId.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            var parts = firstToken.Split('.');
            if (parts.Length < 2)
            {
                return false;
            }

            if (OsisBookMap.TryGetValue(parts[0], out var info))
            {
                bookNumber = info.Number;
            }

            return int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out chapter);
        }

        private static bool TryParseOsisVerse(
            string? osisId,
            int fallbackBookNumber,
            int fallbackChapter,
            out int bookNumber,
            out int chapter,
            out int verse)
        {
            bookNumber = fallbackBookNumber;
            chapter = fallbackChapter;
            verse = 0;

            if (string.IsNullOrWhiteSpace(osisId))
            {
                return false;
            }

            // Ambil referensi pertama jika osisID berisi rentang (misal "Gen.1.1 Gen.1.2").
            var firstToken = osisId.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            var parts = firstToken.Split('.');

            if (parts.Length >= 3)
            {
                if (OsisBookMap.TryGetValue(parts[0], out var info))
                {
                    bookNumber = info.Number;
                }

                if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out chapter))
                {
                    chapter = fallbackChapter;
                }

                // Hapus akhiran huruf/milestone seperti "1a" atau "1!a".
                var verseDigits = ExtractLeadingDigits(parts[2]);
                return int.TryParse(verseDigits, NumberStyles.Integer, CultureInfo.InvariantCulture, out verse)
                    && bookNumber > 0
                    && chapter > 0;
            }

            return false;
        }

        private static string ExtractLeadingDigits(string input)
        {
            var i = 0;
            while (i < input.Length && char.IsDigit(input[i]))
            {
                i++;
            }
            return input[..i];
        }

        private static string NormalizeWhitespace(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }
            return WhitespaceRegex.Replace(text, " ").Trim();
        }

        private static string SanitizeVersionCode(string raw)
        {
            var sb = new StringBuilder();
            foreach (var c in raw)
            {
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                {
                    sb.Append(char.ToUpperInvariant(c));
                }
            }
            return sb.Length > 0 ? sb.ToString() : "BIBLE";
        }

        private static XmlReaderSettings CreateXmlReaderSettings()
        {
            return new XmlReaderSettings
            {
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
                IgnoreWhitespace = false,
                DtdProcessing = DtdProcessing.Ignore
            };
        }

        private static (string Name, string Abbr) GetFallbackBookInfo(int bookNumber)
        {
            if (BookNumberMap.TryGetValue(bookNumber, out var info))
            {
                return info;
            }
            return ($"Book {bookNumber}", $"B{bookNumber}");
        }

        private static Dictionary<int, (string Name, string Abbr)> BuildBookNumberMap()
        {
            var map = new Dictionary<int, (string Name, string Abbr)>();
            foreach (var entry in OsisBookMap.Values)
            {
                map[entry.Number] = (entry.Name, entry.Abbr);
            }
            return map;
        }
    }
}
