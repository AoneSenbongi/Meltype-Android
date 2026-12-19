// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Text.Json;
using Meltype.Config;
using Meltype.Detection;
using Meltype.Learning;

namespace Meltype.AndroidCore;

public static class AndroidTransfer
{
    public const int Limit = 32 * 1024 * 1024;
    private const string Format = "Meltype Android transfer 1";
    private static readonly string[] Names = ["user-dictionary.json", "conversions.json", "boundaries.json",
        "corrections.json", "languages.json", "translations.json", "utility-formats.json", "fieldmodes.json", "phrases.txt"];

    public static byte[] Export(string directory)
    {
        var backup = Backup.Create(directory, Format, Names.Where(n => File.Exists(Path.Combine(directory, n))));
        if (backup.Files == 0) throw new InvalidDataException("書き出すデータがありません。");
        Read(backup.Content);
        return backup.Content;
    }

    private static BackupContents Read(byte[] bytes)
    {
        if (bytes.Length > Limit) throw new InvalidDataException("ファイルは32MBまでです。");
        var backup = Backup.Read(bytes, name => Names.Contains(name) ? true : throw new InvalidDataException());
        if (backup.App != Format || backup.Files.Count == 0 ||
            backup.Files.Select(f => f.Name).Distinct().Count() != backup.Files.Count) throw new InvalidDataException();
        foreach (var (name, content) in backup.Files)
        {
            if (name == "phrases.txt")
            {
                foreach (var line in new UTF8Encoding(false, true).GetString(content).TrimStart('\uFEFF').ReplaceLineEndings("\n").Split('\n'))
                    if (line.Length != 0 && (line.Split('\t') is not [var r, var w, var count, var used] ||
                        r.Length == 0 || w.Length == 0 || !int.TryParse(count, out _) || !long.TryParse(used, out _)))
                        throw new InvalidDataException();
                continue;
            }
            using var doc = JsonDocument.Parse(content);
            var root = doc.RootElement;
            if (name == "user-dictionary.json")
            {
                if (root.ValueKind != JsonValueKind.Array || AndroidUserDictionary.Parse(content).Words.Count != root.GetArrayLength())
                    throw new InvalidDataException();
                continue;
            }
            if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException();
            var valid = name switch
            {
                "fieldmodes.json" => root.Deserialize(LearningJsonContext.Default.FieldModes) != null,
                "translations.json" or "utility-formats.json" =>
                    root.Deserialize(LearningJsonContext.Default.Translations)!.Values.All(v => v != null),
                "languages.json" => root.Deserialize(LanguageJsonContext.Default.Languages)!.Values.All(v => v != null) &&
                    root.EnumerateObject().All(p => p.Value.TryGetProperty("English", out _)),
                _ => root.Deserialize(LearningJsonContext.Default.Conversions)!.Values.All(v =>
                    !string.IsNullOrEmpty(v?.Text) && v.Used != default)
            };
            if (!valid) throw new InvalidDataException();
        }
        return backup;
    }

    public static int Import(string directory, byte[] bytes)
    {
        var backup = Read(bytes);
        LearningSaves.FlushAll();
        var stage = Directory.CreateDirectory(Path.Combine(directory, ".transfer-" + Guid.NewGuid().ToString("N")));
        var applied = new Stack<(string Path, string? Previous)>();
        bool cleanup = true;
        try
        {
            foreach (var (name, content) in backup.Files)
                File.WriteAllBytes(Path.Combine(stage.FullName, name), content);
            try
            {
                foreach (var (name, _) in backup.Files)
                {
                    var path = Path.Combine(directory, name);
                    string? previous = null;
                    if (File.Exists(path))
                    {
                        previous = Path.Combine(stage.FullName, name + ".old");
                        File.Copy(path, previous);
                    }
                    File.Move(Path.Combine(stage.FullName, name), path, true);
                    applied.Push((path, previous));
                }
            }
            catch
            {
                cleanup = false;
                foreach (var (path, previous) in applied)
                    if (previous == null) File.Delete(path); else File.Move(previous, path, true);
                cleanup = true;
                throw;
            }
            return applied.Count;
        }
        finally
        {
            if (cleanup)
            {
                try { stage.Delete(true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
