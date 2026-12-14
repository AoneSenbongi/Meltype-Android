// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;

internal static class UnifiedKeyboardTests
{
    public static void Run()
    {
        foreach (var godan in new[] { false, true })
        {
            using var fixture = new SessionFixture();
            fixture.Session.SetQwerty(!godan);
            fixture.Session.SetPreferences(new() { LearningEnabled = false, LaughterAfterKana = false });
            foreach (var (raw, expected) in new[] { ("wa", "わ"), ("wo", "を"), ("watashi", "わたし"), ("a7f1s", "a7f1s") })
            {
                fixture.Session.RecreateHost();
                fixture.Clear();
                foreach (var key in raw)
                    if (godan) fixture.Session.GodanShortcut(key.ToString()); else fixture.Session.Character(key);
                fixture.Session.Commit();
                if (fixture.Text != expected) throw new Exception($"Layout parity: {raw} became {fixture.Text}");
            }
        }
    }
}
