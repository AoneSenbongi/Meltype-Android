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
            using var fixture = new SessionFixture();
            var session = fixture.Session;
            session.SetQwerty(false);
            foreach (var c in "kana") session.Character(c);
            session.GodanInput(r, direction);
            var expected = direction == GodanDirection.Right ? "かな！" : "かな？";
            if (fixture.Edits.Count != 0 || session.View?.Text != expected)
                throw new Exception("GODAN symbol committed the composition: " + string.Join("/", fixture.Edits.Select(edit => edit.Text)));
            session.Key(0x08);
            if (fixture.Edits.Count != 0 || session.View?.Text != "かな") throw new Exception("Cannot delete only the GODAN symbol");
            session.Commit();
            if (!fixture.Edits.Select(edit => edit.Text).SequenceEqual(new[] { "かな" })) throw new Exception("Explicit confirmation changed composition");
        }
        Console.WriteLine("PASS: GODAN exclamation/question retain preedit and deletion until explicit commit");
    }
}
