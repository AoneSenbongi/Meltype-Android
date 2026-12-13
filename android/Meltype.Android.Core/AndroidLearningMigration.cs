// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Meltype.AndroidCore;

/// <summary>旧Androidから名前が変わった学習ファイルを、Coreへ一度だけ取り込む。</summary>
public static class AndroidLearningMigration
{
    private static readonly object Gate = new();

    public static void ImportLegacy(string directory)
    {
        lock (Gate)
        {
            Import(directory, "phrase-history.tsv", "phrases.txt", "phrase-history-imported", MergePhrases);
            Import(directory, "language-memory.json", "languages.json", "language-memory-imported", MergeLanguages);
        }
    }

    private static void Import(string directory, string legacyName, string currentName, string markerName,
        Action<string, string, string> merge)
    {
        var legacy = Path.Combine(directory, legacyName);
        var current = Path.Combine(directory, currentName);
        var marker = Path.Combine(directory, markerName);
        if (!File.Exists(legacy) || File.Exists(marker)) return;
        var temp = current + ".import-" + Guid.NewGuid().ToString("N");
        try
        {
            merge(legacy, current, temp);
            File.Move(temp, current, overwrite: true);
            File.WriteAllText(marker, "1");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or DecoderFallbackException or JsonException)
        {
            Trace.TraceWarning($"学習データ {legacyName} の取り込みを見送りました: {ex.GetType().Name}");
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void MergeLanguages(string legacy, string current, string temp)
    {
        var entries = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        Read(legacy);
        if (File.Exists(current)) Read(current);
        File.WriteAllText(temp, JsonSerializer.Serialize(entries), new UTF8Encoding(false));

        void Read(string path)
        {
            using var json = JsonDocument.Parse(File.ReadAllText(path, new UTF8Encoding(false, true)));
            if (json.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException("Expected language history object");
            foreach (var item in json.RootElement.EnumerateObject())
            {
                if (item.Name.Length == 0 || item.Value.ValueKind != JsonValueKind.Object ||
                    !item.Value.TryGetProperty("English", out var english) || english.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                    !item.Value.TryGetProperty("Used", out var used) || used.ValueKind != JsonValueKind.String || !used.TryGetDateTime(out _) ||
                    (item.Value.TryGetProperty("Count", out var count) && (count.ValueKind != JsonValueKind.Number || !count.TryGetInt32(out _))) ||
                    (item.Value.TryGetProperty("Explicit", out var explicitChoice) && explicitChoice.ValueKind is not (JsonValueKind.True or JsonValueKind.False)))
                    throw new JsonException("Invalid language history entry");
                entries[item.Name] = item.Value.Clone();
            }
        }
    }

    private static void MergePhrases(string legacy, string current, string temp)
    {
        var entries = new Dictionary<(string Reading, string Text), string>();
        ReadPhrases(legacy, entries);
        if (File.Exists(current)) ReadPhrases(current, entries);
        File.WriteAllLines(temp, entries.Values, new UTF8Encoding(false));
    }

    private static void ReadPhrases(string path, Dictionary<(string Reading, string Text), string> entries)
    {
        foreach (var line in File.ReadLines(path, new UTF8Encoding(false, true)))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var parts = line.Split('\t');
            if (parts.Length != 4 || parts[0].Length == 0 || parts[1].Length == 0 ||
                !int.TryParse(parts[2], out _) || !long.TryParse(parts[3], out _))
                throw new InvalidDataException("予測学習の形式が異なります。");
            entries[(parts[0], parts[1])] = line;
        }
    }
}
