// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Ime;

internal static class TransferTests
{
    public static void Run()
    {
        using var source = new SessionFixture();
        using var target = new SessionFixture();
        var from = source.DirectoryPath;
        var to = target.DirectoryPath;
        const string dict = "user-dictionary.json";
        new AndroidUserDictionary(Path.Combine(from, dict)).Add("てすと", "試験用");
        new AndroidUserDictionary(Path.Combine(to, dict)).Add("もと", "元");
        var data = new LearningData(from);
        data.History.Remember("はし", "橋", true);
        data.Corrections.Remember("chinamoni", "chinamini", true);
        data.Corrections.Feedback("chinamoni", "chinamini", true);
        data.Boundaries.Remember("にほんごがく", "にほんご がく", true);
        File.WriteAllText(Path.Combine(from, "config.json"), "excluded");
        var bytes = AndroidTransfer.Export(from);
        var original = File.ReadAllBytes(Path.Combine(to, dict));
        void Reject(byte[] invalid)
        {
            try { AndroidTransfer.Import(to, invalid); throw new Exception("Accepted broken backup"); }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException) { }
            if (!original.SequenceEqual(File.ReadAllBytes(Path.Combine(to, dict)))) throw new Exception("Dictionary lost");
        }
        Reject(bytes[..^4]);
        var damaged = System.Text.Json.Nodes.JsonNode.Parse(bytes)!;
        damaged["files"]!["conversions.json"] = Convert.ToBase64String("[]"u8);
        Reject(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(damaged));
        var traversal = System.Text.Json.Nodes.JsonNode.Parse(bytes)!;
        traversal["files"]!["../escape"] = "eA==";
        Reject(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(traversal));
        Directory.CreateDirectory(Path.Combine(to, "conversions.json"));
        Reject(bytes);
        Directory.Delete(Path.Combine(to, "conversions.json"));
        AndroidTransfer.Import(to, bytes);
        var loaded = new LearningData(to);
        if (new AndroidUserDictionary(Path.Combine(to, dict)).Lookup("てすと").Single() != "試験用" ||
            loaded.History.Get("はし") != "橋" || loaded.Boundaries.Get("にほんごがく") != "にほんご がく" ||
            loaded.Corrections.Correction("chinamoni")?.Index != 1 || File.Exists(Path.Combine(to, "config.json")))
            throw new Exception("Transfer mismatch");
    }
}
