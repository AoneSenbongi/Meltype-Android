// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;

internal static class SemanticLearningTests
{
    public static void Run()
    {
        using var fixture = new SessionFixture();
        var legacy = Path.Combine(fixture.DirectoryPath, "phrase-history.tsv");
        File.WriteAllText(legacy, "にほんごのぶん\t日本語の文\t1\t1\n");
        AndroidLearningMigration.ImportLegacy(fixture.DirectoryPath);
        var migrated = Path.Combine(fixture.DirectoryPath, "phrases.txt");
        if (File.ReadAllLines(migrated).Length != 1)
            throw new Exception("Legacy phrase data was not migrated");
        AndroidLearningMigration.ImportLegacy(fixture.DirectoryPath);
        if (File.ReadAllLines(migrated).Length != 1 || !File.Exists(legacy))
            throw new Exception("Migration duplicated or removed the original data");
    }
}
