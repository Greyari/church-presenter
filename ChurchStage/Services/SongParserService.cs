#nullable enable

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using ChurchStage.Models;

namespace ChurchStage.Services;

/// <summary>
/// Layanan untuk mengurai teks lirik lagu menjadi daftar slide yang siap ditampilkan.
/// Mendukung pemisahan berdasarkan tag bagian ([Verse 1], [Chorus | EditorialKinetic], [Bridge | DynamicTrackingExpand], dll.) dan baris kosong.
/// </summary>
public class SongParserService
{
    private static readonly Regex SectionTagRegex = new(@"^\[(.+)\]$", RegexOptions.Compiled);

    /// <summary>
    /// Mengurai lirik lagu menjadi daftar <see cref="SongSlide"/> dengan batas baris per slide.
    /// Mendukung sintaks opsional [Label | Preset] untuk <see cref="KineticMotionPreset"/> maupun <see cref="LyricMotionStyle"/>.
    /// </summary>
    /// <param name="lyrics">Teks lirik mentah lagu.</param>
    /// <param name="maxLinesPerSlide">Jumlah maksimal baris per slide (default 4).</param>
    /// <returns>Daftar slide lagu yang telah terurut.</returns>
    public List<SongSlide> ParseLyrics(string lyrics, int maxLinesPerSlide = 4)
    {
        var result = new List<SongSlide>();

        if (string.IsNullOrWhiteSpace(lyrics))
        {
            return result;
        }

        if (maxLinesPerSlide < 1)
        {
            maxLinesPerSlide = 4;
        }

        // Normalisasi pemisah baris agar konsisten di semua sistem operasi
        string normalized = lyrics.Replace("\r\n", "\n").Replace('\r', '\n');
        string[] rawLines = normalized.Split('\n');

        // Kumpulkan bagian-bagian lagu beserta preset kinetik, gaya gerak opsional, dan paragraf barisnya
        var sections = new List<(string Label, KineticMotionPreset? MotionPreset, LyricMotionStyle? MotionStyle, List<List<string>> Blocks)>();
        string currentLabel = string.Empty;
        KineticMotionPreset? currentMotionPreset = null;
        LyricMotionStyle? currentMotionStyle = null;
        List<List<string>> currentBlocks = new();
        List<string> currentLines = new();

        void FlushCurrentLines()
        {
            if (currentLines.Count > 0)
            {
                currentBlocks.Add(new List<string>(currentLines));
                currentLines.Clear();
            }
        }

        void FlushCurrentSection()
        {
            FlushCurrentLines();
            if (currentBlocks.Count > 0)
            {
                sections.Add((currentLabel, currentMotionPreset, currentMotionStyle, new List<List<string>>(currentBlocks)));
                currentBlocks.Clear();
            }
        }

        foreach (string rawLine in rawLines)
        {
            string trimmed = rawLine.Trim();

            // Baris kosong memisahkan blok/paragraf menjadi slide terpisah
            if (string.IsNullOrEmpty(trimmed))
            {
                FlushCurrentLines();
                continue;
            }

            // Periksa apakah baris merupakan tag bagian, misalnya [Verse 1] atau [Chorus | EditorialKinetic]
            Match tagMatch = SectionTagRegex.Match(trimmed);
            if (tagMatch.Success)
            {
                FlushCurrentSection();
                string rawTag = tagMatch.Groups[1].Value.Trim();
                ParseSectionTag(rawTag, out currentLabel, out currentMotionPreset, out currentMotionStyle);
                continue;
            }

            currentLines.Add(trimmed);
        }

        FlushCurrentSection();

        // Ubah setiap bagian dan blok menjadi slide dengan memperhatikan batas maxLinesPerSlide
        int slideIndex = 0;
        foreach (var (sectionLabel, sectionMotionPreset, sectionMotionStyle, blocks) in sections)
        {
            var sectionChunks = new List<List<string>>();

            foreach (List<string> block in blocks)
            {
                for (int i = 0; i < block.Count; i += maxLinesPerSlide)
                {
                    int count = Math.Min(maxLinesPerSlide, block.Count - i);
                    sectionChunks.Add(block.GetRange(i, count));
                }
            }

            int totalParts = sectionChunks.Count;
            for (int partIndex = 0; partIndex < totalParts; partIndex++)
            {
                string label;
                if (string.IsNullOrWhiteSpace(sectionLabel))
                {
                    label = $"Slide {slideIndex + 1}";
                }
                else if (totalParts > 1)
                {
                    label = $"{sectionLabel} ({partIndex + 1}/{totalParts})";
                }
                else
                {
                    label = sectionLabel;
                }

                var slide = new SongSlide
                {
                    Index = slideIndex,
                    Label = label,
                    Text = string.Join("\n", sectionChunks[partIndex]),
                    Reference = string.Empty,
                    MotionStyle = sectionMotionStyle
                };

                if (sectionMotionPreset.HasValue)
                {
                    slide.MotionPreset = sectionMotionPreset.Value;
                }

                result.Add(slide);
                slideIndex++;
            }
        }

        return result;
    }

    /// <summary>
    /// Memisahkan label bagian bersih dan preset/gaya gerak opsional dari isi tag [Label | Preset].
    /// Mengenali <see cref="KineticMotionPreset"/> sekaligus menjaga kompatibilitas dengan <see cref="LyricMotionStyle"/>.
    /// </summary>
    private static void ParseSectionTag(
        string rawTag,
        out string cleanLabel,
        out KineticMotionPreset? motionPreset,
        out LyricMotionStyle? motionStyle)
    {
        motionPreset = null;
        motionStyle = null;

        int pipeIndex = rawTag.IndexOf('|');
        if (pipeIndex < 0)
        {
            cleanLabel = rawTag.Trim();
            return;
        }

        cleanLabel = rawTag[..pipeIndex].Trim();
        string styleToken = rawTag[(pipeIndex + 1)..].Trim();

        if (string.IsNullOrEmpty(styleToken))
        {
            return;
        }

        if (Enum.TryParse<KineticMotionPreset>(styleToken, ignoreCase: true, out KineticMotionPreset parsedPreset))
        {
            motionPreset = parsedPreset;
        }
        else if (Enum.TryParse<LyricMotionStyle>(styleToken, ignoreCase: true, out LyricMotionStyle parsedStyle))
        {
            motionStyle = parsedStyle;
        }
    }
}
