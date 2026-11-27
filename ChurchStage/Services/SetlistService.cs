#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using ChurchStage.Models;

namespace ChurchStage.Services;

/// <summary>
/// Layanan untuk menyimpan dan memuat daftar ibadah (setlist) dalam format JSON.
/// </summary>
public class SetlistService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>
    /// Menyimpan daftar item setlist ke berkas JSON secara asinkron.
    /// </summary>
    public async Task SaveSetlistAsync(string filePath, IEnumerable<SetlistItem> items)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Path berkas setlist tidak boleh kosong.", nameof(filePath));
        }

        string? directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(directory) && !Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }

        List<SetlistItem> itemList = items?.ToList() ?? new List<SetlistItem>();

        await using FileStream stream = File.Create(filePath);
        await JsonSerializer.SerializeAsync(stream, itemList, JsonOptions);

        AppLogger.Info($"Setlist berhasil disimpan ke '{filePath}' ({itemList.Count} item).");
    }

    /// <summary>
    /// Memuat daftar item setlist dari berkas JSON secara asinkron.
    /// </summary>
    public async Task<List<SetlistItem>> LoadSetlistAsync(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            AppLogger.Warn($"Berkas setlist tidak ditemukan: '{filePath}'.");
            return new List<SetlistItem>();
        }

        try
        {
            await using FileStream stream = File.OpenRead(filePath);
            List<SetlistItem>? items = await JsonSerializer.DeserializeAsync<List<SetlistItem>>(stream, JsonOptions);
            List<SetlistItem> result = items ?? new List<SetlistItem>();

            AppLogger.Info($"Setlist berhasil dimuat dari '{filePath}' ({result.Count} item).");
            return result;
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Gagal memuat setlist dari '{filePath}'.", ex);
            return new List<SetlistItem>();
        }
    }
}
