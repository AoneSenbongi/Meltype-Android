// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Composition;

internal static class GodanSymbolTests
{
    public static void Run()
    {
        var rows = GodanKeyboard.SymbolRows;
        if (rows.Length != 4 || rows.Any(r => r.Length != 3) ||
            string.Concat(rows.SelectMany(r => r).Select(k => k.Label)) != "123456789.0,")
            throw new Exception("Symbol view must be a 3-column telephone number pad");
        foreach (var key in rows.SelectMany(r => r))
        foreach (var direction in Enum.GetValues<GodanDirection>())
        {
            var action = key.Action(direction) ?? throw new Exception("Missing symbol flick");
            if (action.Input.Length == 1 && "()（）「」｢｣『』【】[]{}〈〉《》".Contains(action.Input))
                throw new Exception("Symbol pad must not input a single bracket");
            var output = "";
            var committedPair = "";
            var session = new AndroidInputSession(new Plain(), _ => [], (op, value, _) => { if (op == 1) output += value; if (op == 7) committedPair = value; },
                learningAllowed: false, enableTypoCorrection: false, godanInput: true);
            session.GodanInput(key, direction);
            if (action.Kind == GodanActionKind.Brackets)
            {
                if (!session.ChoosingBrackets || session.View?.Text != (action.Input == "()" ? "（）" : action.Input))
                    throw new Exception("Symbol pad brackets lost pair conversion");
                var expected = session.View.Text;
                session.Key(0x0D);
                // CursorIntoBrackets defaults to true; confirmation must use the pair operation.
                if (session.ChoosingBrackets || committedPair != expected) throw new Exception("Pair did not confirm with inner cursor");
            }
            else
            {
                foreach (var english in new[] { false, true })
                foreach (var prefix in new[] { "", "kana", "abc" })
                {
                    (string Output, string? View, string? AfterDelete) Run(bool godan)
                    {
                        var committed = "";
                        var input = new AndroidInputSession(new Plain(), _ => [], (op, text, _) => { if (op == 1) committed += text; },
                            learningAllowed: false, enableTypoCorrection: false, godanInput: godan);
                        input.SetEnglish(english);
                        foreach (var c in prefix) input.Character(c);
                        if (godan) input.GodanInput(key, direction);
                        else foreach (var c in action.Input) input.Character(c);
                        var view = input.View?.Text;
                        input.Key(0x08);
                        return (committed, view, input.View?.Text);
                    }
                    if (Run(true) != Run(false))
                        throw new Exception($"GODAN symbol differs from shared input: {key.Label}/{direction}/{prefix}/{english}");
                }
            }
        }
        Console.WriteLine("PASS: number pad taps/all 48 flicks share normal input, modes, deletion and bracket conversion");
    }
    private sealed class Plain : IKanjiConverter
    {
        public string? Convert(string reading) => reading;
        public IReadOnlyList<ConversionClause>? ConvertClauses(string reading, string? context = null) => [new(reading, reading)];
    }
}
