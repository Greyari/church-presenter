#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ChurchStage.Data;
using ChurchStage.Models;

namespace ChurchStage.Services;

/// <summary>
/// Hasil pencarian ayat Alkitab beserta daftar slide siap tayang.
/// </summary>
public record BibleSearchResult(
    bool Success,
    string? ErrorMessage,
    string NormalizedReference,
    List<SongSlide> Slides);

/// <summary>
/// Layanan pencarian dan pemecahan ayat Alkitab untuk 66 kitab
/// dengan dukungan nama dan singkatan Bahasa Indonesia serta Bahasa Inggris.
/// </summary>
public class BibleSearchService
{
    private static readonly Regex ReferenceRegex = new(
        @"^\s*(?<book>(?:[1-3]\s*)?[a-zA-Z][a-zA-Z\s\.\-]*?)\s+(?<chapter>\d+)(?:\s*[:\.]\s*(?<start>\d+)(?:\s*[-–]\s*(?<end>\d+))?)?\s*$",
        RegexOptions.Compiled);

    private static readonly Dictionary<int, string> CanonicalIndonesianNames = new();
    private static readonly Dictionary<string, int> BookAliasLookup = new(StringComparer.OrdinalIgnoreCase);

    static BibleSearchService()
    {
        InitializeBookLookupTable();
    }

    /// <summary>
    /// Mencari ayat Alkitab berdasarkan referensi teks (mis. "Yoh 3:16", "Kej 1:1-5", "Mzm 23", "John 3:16")
    /// dan memecahnya secara otomatis ke dalam beberapa slide sesuai batas karakter.
    /// </summary>
    public async Task<BibleSearchResult> SearchAsync(
        DatabaseContext db,
        string query,
        string? versionCode = null,
        int maxCharsPerSlide = 180)
    {
        try
        {
            if (db == null)
            {
                return Failure("Koneksi database Alkitab tidak tersedia.");
            }

            if (string.IsNullOrWhiteSpace(query))
            {
                return Failure("Masukkan referensi ayat Alkitab (contoh: Yoh 3:16 atau Kej 1:1-5).");
            }

            if (maxCharsPerSlide < 40)
            {
                maxCharsPerSlide = 180;
            }

            Match match = ReferenceRegex.Match(query.Trim());
            if (!match.Success)
            {
                return Failure("Format referensi tidak dikenali. Gunakan format seperti \"Yoh 3:16\", \"Kej 1:1-5\", atau \"Mzm 23\".");
            }

            string rawBook = match.Groups["book"].Value.Trim();
            if (!TryResolveBook(rawBook, out int bookNumber, out string canonicalBookName))
            {
                return Failure($"Kitab \"{rawBook}\" tidak ditemukan. Periksa kembali nama atau singkatan kitab.");
            }

            if (!int.TryParse(match.Groups["chapter"].Value, out int chapter) || chapter < 1)
            {
                return Failure("Nomor pasal harus berupa angka positif.");
            }

            int? startVerse = null;
            int? endVerse = null;

            if (match.Groups["start"].Success)
            {
                if (!int.TryParse(match.Groups["start"].Value, out int parsedStart) || parsedStart < 1)
                {
                    return Failure("Nomor ayat awal harus berupa angka positif.");
                }

                startVerse = parsedStart;

                if (match.Groups["end"].Success)
                {
                    if (!int.TryParse(match.Groups["end"].Value, out int parsedEnd) || parsedEnd < 1)
                    {
                        return Failure("Nomor ayat akhir harus berupa angka positif.");
                    }

                    if (parsedEnd < parsedStart)
                    {
                        return Failure("Rentang ayat tidak valid: ayat akhir lebih kecil dari ayat awal.");
                    }

                    endVerse = parsedEnd;
                }
                else
                {
                    // Pencarian satu ayat tunggal
                    endVerse = parsedStart;
                }
            }

            // Tentukan versi Alkitab yang digunakan
            BibleVersion? version = null;
            if (!string.IsNullOrWhiteSpace(versionCode))
            {
                version = await db.GetBibleVersionByCodeAsync(versionCode.Trim());
            }

            if (version == null)
            {
                List<BibleVersion> versions = await db.GetBibleVersionsAsync();
                version = versions.FirstOrDefault();
            }

            if (version == null)
            {
                return Failure("Tidak ada versi Alkitab yang tersedia di database.");
            }

            string normalizedRef = FormatReference(canonicalBookName, chapter, startVerse, endVerse);

            List<BibleVerse> verses = await db.GetBibleVersesAsync(version.Id, bookNumber, chapter, startVerse, endVerse);
            if (verses == null || verses.Count == 0)
            {
                return Failure($"Ayat tidak ditemukan untuk {normalizedRef} ({version.Code}).");
            }

            List<SongSlide> slides = BuildSlides(verses, canonicalBookName, chapter, version.Code, maxCharsPerSlide);
            return new BibleSearchResult(true, null, normalizedRef, slides);
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Gagal mencari ayat Alkitab untuk kueri '{query}'.", ex);
            return Failure("Terjadi kesalahan saat mencari ayat Alkitab.");
        }
    }

    /// <summary>
    /// Mencoba mencocokkan nama atau singkatan kitab (Indonesia/Inggris) ke nomor kitab 1..66.
    /// </summary>
    public static bool TryResolveBook(string input, out int bookNumber, out string canonicalName)
    {
        bookNumber = 0;
        canonicalName = string.Empty;

        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        string key = NormalizeKey(input);
        if (BookAliasLookup.TryGetValue(key, out bookNumber) &&
            CanonicalIndonesianNames.TryGetValue(bookNumber, out string? foundName))
        {
            canonicalName = foundName;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Membangun daftar slide dari kumpulan ayat dengan pemotongan rapi di batas kata/tanda baca.
    /// </summary>
    private static List<SongSlide> BuildSlides(
        List<BibleVerse> verses,
        string bookName,
        int chapter,
        string versionCode,
        int maxCharsPerSlide)
    {
        var slides = new List<SongSlide>();
        bool isSingleVerseQuery = verses.Count == 1;
        int slideIndex = 0;

        if (isSingleVerseQuery)
        {
            BibleVerse single = verses[0];
            string cleanText = NormalizeWhitespace(single.Text);
            List<string> chunks = SplitTextAtBoundaries(cleanText, maxCharsPerSlide);
            string baseRef = $"{bookName} {chapter}:{single.Verse}";
            string fullRef = $"{baseRef} ({versionCode})";

            for (int i = 0; i < chunks.Count; i++)
            {
                string label = chunks.Count > 1 ? $"{baseRef} ({i + 1}/{chunks.Count})" : baseRef;
                slides.Add(new SongSlide
                {
                    Index = slideIndex++,
                    Label = label,
                    Text = chunks[i],
                    Reference = fullRef
                });
            }

            return slides;
        }

        // Untuk pencarian beberapa ayat / satu pasal penuh: gabungkan ayat selama masih muat di maxCharsPerSlide
        var buffer = new StringBuilder();
        int? groupStartVerse = null;
        int? groupEndVerse = null;

        void FlushBuffer()
        {
            if (buffer.Length == 0 || !groupStartVerse.HasValue || !groupEndVerse.HasValue)
            {
                return;
            }

            string versePart = groupStartVerse.Value == groupEndVerse.Value
                ? $"{groupStartVerse.Value}"
                : $"{groupStartVerse.Value}-{groupEndVerse.Value}";
            string baseRef = $"{bookName} {chapter}:{versePart}";

            slides.Add(new SongSlide
            {
                Index = slideIndex++,
                Label = baseRef,
                Text = buffer.ToString().Trim(),
                Reference = $"{baseRef} ({versionCode})"
            });

            buffer.Clear();
            groupStartVerse = null;
            groupEndVerse = null;
        }

        foreach (BibleVerse verse in verses)
        {
            string formattedVerse = $"{verse.Verse} {NormalizeWhitespace(verse.Text)}";

            // Jika satu ayat sendiri sudah melebihi batas karakter, pecah ke beberapa slide
            if (formattedVerse.Length > maxCharsPerSlide)
            {
                FlushBuffer();

                List<string> chunks = SplitTextAtBoundaries(formattedVerse, maxCharsPerSlide);
                string baseRef = $"{bookName} {chapter}:{verse.Verse}";
                string fullRef = $"{baseRef} ({versionCode})";

                for (int i = 0; i < chunks.Count; i++)
                {
                    string label = chunks.Count > 1 ? $"{baseRef} ({i + 1}/{chunks.Count})" : baseRef;
                    slides.Add(new SongSlide
                    {
                        Index = slideIndex++,
                        Label = label,
                        Text = chunks[i],
                        Reference = fullRef
                    });
                }

                continue;
            }

            int projectedLength = buffer.Length == 0
                ? formattedVerse.Length
                : buffer.Length + 1 + formattedVerse.Length;

            if (projectedLength > maxCharsPerSlide && buffer.Length > 0)
            {
                FlushBuffer();
            }

            if (buffer.Length > 0)
            {
                buffer.Append('\n');
            }

            buffer.Append(formattedVerse);
            groupStartVerse ??= verse.Verse;
            groupEndVerse = verse.Verse;
        }

        FlushBuffer();
        return slides;
    }

    /// <summary>
    /// Memecah teks panjang menjadi potongan-potongan sesuai batas karakter pada batas tanda baca atau spasi
    /// tanpa pernah memotong kata di tengah.
    /// </summary>
    private static List<string> SplitTextAtBoundaries(string text, int maxChars)
    {
        var chunks = new List<string>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return chunks;
        }

        string remaining = text.Trim();
        while (remaining.Length > maxChars)
        {
            int splitPos = FindBestSplitPosition(remaining, maxChars);
            string piece = remaining[..splitPos].Trim();
            if (!string.IsNullOrEmpty(piece))
            {
                chunks.Add(piece);
            }

            remaining = remaining[splitPos..].TrimStart();
        }

        if (!string.IsNullOrEmpty(remaining))
        {
            chunks.Add(remaining);
        }

        return chunks;
    }

    /// <summary>
    /// Mencari posisi pemotongan terbaik: memprioritaskan tanda baca akhir kalimat/klausa, lalu spasi kata.
    /// </summary>
    private static int FindBestSplitPosition(string text, int maxChars)
    {
        int minPreferred = Math.Max(1, maxChars / 2);

        // Prioritas 1: tanda baca yang diikuti spasi di paruh kedua batas karakter
        for (int i = maxChars; i >= minPreferred; i--)
        {
            if (i < text.Length && char.IsWhiteSpace(text[i]))
            {
                char prev = text[i - 1];
                if (prev == '.' || prev == '!' || prev == '?' || prev == ';' || prev == ':' || prev == ',')
                {
                    return i;
                }
            }
        }

        // Prioritas 2: spasi kata terdekat di bawah atau sama dengan maxChars
        for (int i = maxChars; i >= 1; i--)
        {
            if (i < text.Length && char.IsWhiteSpace(text[i]))
            {
                return i;
            }
        }

        // Prioritas 3: jika ada satu kata super panjang tanpa spasi sebelum maxChars, cari spasi berikutnya
        int nextSpace = text.IndexOf(' ', maxChars);
        return nextSpace > 0 ? nextSpace : text.Length;
    }

    private static string FormatReference(string bookName, int chapter, int? startVerse, int? endVerse)
    {
        if (!startVerse.HasValue)
        {
            return $"{bookName} {chapter}";
        }

        if (!endVerse.HasValue || endVerse.Value == startVerse.Value)
        {
            return $"{bookName} {chapter}:{startVerse.Value}";
        }

        return $"{bookName} {chapter}:{startVerse.Value}-{endVerse.Value}";
    }

    private static string NormalizeWhitespace(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        return Regex.Replace(input.Trim(), @"\s+", " ");
    }

    private static string NormalizeKey(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw)
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(char.ToLowerInvariant(c));
            }
        }

        return sb.ToString();
    }

    private static BibleSearchResult Failure(string message) =>
        new(false, message, string.Empty, new List<SongSlide>());

    /// <summary>
    /// Mendaftarkan seluruh 66 kitab Alkitab beserta alias Bahasa Indonesia dan Bahasa Inggris.
    /// </summary>
    private static void InitializeBookLookupTable()
    {
        void Register(int number, string canonicalIndonesian, params string[] aliases)
        {
            CanonicalIndonesianNames[number] = canonicalIndonesian;
            BookAliasLookup[NormalizeKey(canonicalIndonesian)] = number;

            foreach (string alias in aliases)
            {
                if (!string.IsNullOrWhiteSpace(alias))
                {
                    BookAliasLookup[NormalizeKey(alias)] = number;
                }
            }
        }

        // Perjanjian Lama (1 - 39)
        Register(1, "Kejadian", "kej", "genesis", "gen", "ge", "gn");
        Register(2, "Keluaran", "kel", "exodus", "exod", "ex", "exo");
        Register(3, "Imamat", "im", "ima", "leviticus", "lev", "le", "lv");
        Register(4, "Bilangan", "bil", "numbers", "num", "nu", "nm", "nb");
        Register(5, "Ulangan", "ul", "ula", "deuteronomy", "deut", "dt", "deu");
        Register(6, "Yosua", "yos", "joshua", "josh", "jos", "jsh");
        Register(7, "Hakim-hakim", "hak", "hakim", "judges", "judg", "jdg", "jg", "jdgs");
        Register(8, "Rut", "rt", "ruth", "ru", "rth");
        Register(9, "1 Samuel", "1 sam", "1sam", "1 sa", "1sa", "i sam", "i samuel", "1 sm");
        Register(10, "2 Samuel", "2 sam", "2sam", "2 sa", "2sa", "ii sam", "ii samuel", "2 sm");
        Register(11, "1 Raja-raja", "1 raj", "1raj", "1 raja", "1raja", "1 kings", "1kings", "1 kgs", "1kgs", "1 ki", "1ki", "i kings");
        Register(12, "2 Raja-raja", "2 raj", "2raj", "2 raja", "2raja", "2 kings", "2kings", "2 kgs", "2kgs", "2 ki", "2ki", "ii kings");
        Register(13, "1 Tawarikh", "1 taw", "1taw", "1 chronicles", "1chronicles", "1 chr", "1chr", "1 ch", "1ch", "i chr");
        Register(14, "2 Tawarikh", "2 taw", "2taw", "2 chronicles", "2chronicles", "2 chr", "2chr", "2 ch", "2ch", "ii chr");
        Register(15, "Ezra", "ezr", "ez");
        Register(16, "Nehemia", "neh", "ne", "nehemiah");
        Register(17, "Ester", "est", "es", "esther", "esth");
        Register(18, "Ayub", "ayb", "ay", "job", "jb");
        Register(19, "Mazmur", "mzm", "maz", "psalms", "psalm", "ps", "psa", "psm", "pss");
        Register(20, "Amsal", "ams", "proverbs", "prov", "pr", "prv", "pro");
        Register(21, "Pengkhotbah", "pkh", "peng", "ecclesiastes", "eccl", "ecc", "ec", "qoh");
        Register(22, "Kidung Agung", "kid", "kidung", "song of solomon", "song of songs", "song", "sos", "sng", "so", "cant", "canticles");
        Register(23, "Yesaya", "yes", "isaiah", "isa", "is");
        Register(24, "Yeremia", "yer", "jeremiah", "jer", "je", "jr");
        Register(25, "Ratapan", "rat", "lamentations", "lam", "la");
        Register(26, "Yehezkiel", "yeh", "ezekiel", "ezek", "eze", "ezk");
        Register(27, "Daniel", "dan", "da", "dn");
        Register(28, "Hosea", "hos", "ho");
        Register(29, "Yoel", "yl", "yoe", "joel", "joe", "jl");
        Register(30, "Amos", "am", "amo");
        Register(31, "Obaja", "ob", "oba", "obadiah", "obad");
        Register(32, "Yunus", "yun", "jonah", "jon", "jnh");
        Register(33, "Mikha", "mi", "mik", "micah", "mic", "mc");
        Register(34, "Nahum", "nah", "na", "nam");
        Register(35, "Habakuk", "hab", "hb", "habakkuk");
        Register(36, "Zefanya", "zef", "zephaniah", "zeph", "zep", "zp");
        Register(37, "Hagai", "hag", "hg", "haggai");
        Register(38, "Zakharia", "za", "zak", "zechariah", "zech", "zec", "zc");
        Register(39, "Maleakhi", "mal", "ml", "malachi");

        // Perjanjian Baru (40 - 66)
        Register(40, "Matius", "mat", "mt", "matthew", "matt");
        Register(41, "Markus", "mrk", "mar", "mk", "mark", "mr");
        Register(42, "Lukas", "luk", "lk", "lu", "luke");
        Register(43, "Yohanes", "yoh", "john", "jn", "jhn", "joh");
        Register(44, "Kisah Para Rasul", "kis", "kisah", "kpr", "acts", "act", "ac");
        Register(45, "Roma", "rm", "rom", "ro", "romans");
        Register(46, "1 Korintus", "1 kor", "1kor", "1 corinthians", "1corinthians", "1 cor", "1cor", "1 co", "1co", "i cor");
        Register(47, "2 Korintus", "2 kor", "2kor", "2 corinthians", "2corinthians", "2 cor", "2cor", "2 co", "2co", "ii cor");
        Register(48, "Galatia", "gal", "ga", "galatians");
        Register(49, "Efesus", "ef", "efe", "ephesians", "eph", "ep");
        Register(50, "Filipi", "flp", "fil", "philippians", "phil", "php", "pp");
        Register(51, "Kolose", "kol", "colossians", "col", "co");
        Register(52, "1 Tesalonika", "1 tes", "1tes", "1 thessalonians", "1thessalonians", "1 thess", "1thess", "1 th", "1th", "i thess");
        Register(53, "2 Tesalonika", "2 tes", "2tes", "2 thessalonians", "2thessalonians", "2 thess", "2thess", "2 th", "2th", "ii thess");
        Register(54, "1 Timotius", "1 tim", "1tim", "1 timothy", "1timothy", "1 ti", "1ti", "i tim");
        Register(55, "2 Timotius", "2 tim", "2tim", "2 timothy", "2timothy", "2 ti", "2ti", "ii tim");
        Register(56, "Titus", "tit", "ti");
        Register(57, "Filemon", "flm", "philemon", "phlm", "phm", "pm");
        Register(58, "Ibrani", "ibr", "hebrews", "heb", "he");
        Register(59, "Yakobus", "yak", "james", "jas", "jam", "jm");
        Register(60, "1 Petrus", "1 ptr", "1ptr", "1 pet", "1pet", "1 peter", "1peter", "1 pe", "1pe", "1 pt", "i pet");
        Register(61, "2 Petrus", "2 ptr", "2ptr", "2 pet", "2pet", "2 peter", "2peter", "2 pe", "2pe", "2 pt", "ii pet");
        Register(62, "1 Yohanes", "1 yoh", "1yoh", "1 john", "1john", "1 jn", "1jn", "1 jo", "1jo", "1 jhn", "i john");
        Register(63, "2 Yohanes", "2 yoh", "2yoh", "2 john", "2john", "2 jn", "2jn", "2 jo", "2jo", "2 jhn", "ii john");
        Register(64, "3 Yohanes", "3 yoh", "3yoh", "3 john", "3john", "3 jn", "3jn", "3 jo", "3jo", "3 jhn", "iii john");
        Register(65, "Yudas", "yud", "jude", "jud", "jd");
        Register(66, "Wahyu", "why", "wah", "revelation", "rev", "re", "rv", "revelations");
    }
}
