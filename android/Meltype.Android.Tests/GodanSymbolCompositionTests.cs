// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Composition;

internal static class GodanSymbolCompositionTests
{
    public static void Run()
    {
        var r = GodanKeyboard.Rows.SelectMany(row => row).Single(k => k?.Label == "R")!;
        foreach (var direction in new[] { GodanDirection.Right, GodanDirection.Up })
        {
            var commits = new List<string>();
            var session = new AndroidInputSession(new Plain(), _ => [], (op, text, _) => { if (op == 1) commits.Add(text); },
                learningAllowed: false, enableTypoCorrection: false, godanInput: true);
            foreach (var c in "kana") session.Character(c);
            session.GodanInput(r, direction);
            var expected = direction == GodanDirection.Right ? "かな！" : "かな？";
            if (commits.Count != 0 || session.View?.Text != expected)
                throw new Exception("GODAN symbol committed the composition: " + string.Join("/", commits));
            session.Key(0x08);
            if (commits.Count != 0 || session.View?.Text != "かな") throw new Exception("Cannot delete only the GODAN symbol");
            if (session.GodanState?.Edits.All(edit => edit.Stroke == null) != false) throw new Exception("Lost physical operation record");
            session.Commit();
            if (!commits.SequenceEqual(new[] { "かな" })) throw new Exception("Explicit confirmation changed composition");
        }
        Console.WriteLine("PASS: GODAN exclamation/question retain preedit and deletion until explicit commit");
    }
    private sealed class Plain : IKanjiConverter
    {
        public string? Convert(string reading) => reading;
        public IReadOnlyList<ConversionClause>? ConvertClauses(string reading, string? context = null) => [new(reading, reading)];
    }
}
