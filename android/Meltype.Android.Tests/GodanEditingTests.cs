// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;

internal static class GodanEditingTests
{
    public static void Run()
    {
        using var fixture = new SessionFixture();
        var session = fixture.Session;
        session.SetQwerty(false);
        foreach (var (prefix, gesture, expected) in new[] { ("k", "xa", "きゃ"), ("y", "xu", "ゅ"), ("xt", "xu", "っ") })
        {
            session.RecreateHost();
            fixture.Clear();
            session.GodanShortcut(prefix);
            session.GodanShortcut(gesture);
            if (session.View?.Text != expected) throw new Exception("GODAN shortcut changed: " + prefix + gesture);
            session.Commit();
            if (fixture.Text != expected || session.View is not null) throw new Exception("GODAN commit lost shortcut");
        }
    }
}
