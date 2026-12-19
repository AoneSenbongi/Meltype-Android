// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;

internal static class PunctuationSyncTests
{
    public static void Run()
    {
        using var f = new SessionFixture();
        var s = f.Session;
        s.SetPreferences(new() { LearningEnabled = false, Comma = "、", Period = "。" });
        foreach (var c in "des") s.Character(c);
        var displayed = s.PunctuationCharacter();
        s.Character('u');
        if (displayed != ',' || s.PunctuationCharacter() != '.') throw new Exception("Missing sentence ending: " + f.Text);
        if (s.QueuedPunctuation('.', true) != ',') throw new Exception("Alternate punctuation");
        s.Character(s.QueuedPunctuation(displayed, false));
        if (f.Text != "です。") throw new Exception("Queued punctuation: " + f.Text);
        s.SetInputEvent(null, "です、", s.RawInput);
        s.Key(13);
        if (f.Text != "です。") throw new Exception("Committed old punctuation: " + f.Text);
    }
}
