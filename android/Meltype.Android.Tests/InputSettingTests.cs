// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Config;

static class InputSettingTests
{
    public static void Run()
    {
        foreach (var comma in new[] { "、", "，", "," })
        foreach (var period in new[] { "。", "．", "." })
        {
            var preferences = new InputPreferences { Comma = comma, Period = period };
            using var fixture = new SessionFixture();
            var session = fixture.Session;
            session.SetPreferences(preferences with { LearningEnabled = false });
            foreach (var c in "nihongo,nihongo.") session.Character(c);
            session.Commit();
            if (fixture.Text != "にほんご" + comma + "にほんご" + period)
                throw new Exception("Japanese punctuation setting was not applied: " + fixture.Text);
            fixture.Clear();
            session.SetEnglish(true);
            foreach (var c in "hello,.")
                if (session.Character(c)) throw new Exception("Alphanumeric input was intercepted: " + c);
            if (fixture.Text != "") throw new Exception("Alphanumeric passthrough generated an edit: " + fixture.Text);
        }
        var calls = 0;
        var mozc = new AndroidMozcConverter(_ => { calls++; throw new Exception("must not learn"); }, true) { LearningEnabled = () => false };
        mozc.Learn(null, [new("こうせい", "校正")]);
        if (calls != 0) throw new Exception("Stopped learner contacted Mozc");
        Console.WriteLine("PASS: all Japanese punctuation pairs through live session, English mode, stopped Mozc learning");
    }
}
