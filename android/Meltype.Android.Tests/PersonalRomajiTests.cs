// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;

internal static class PersonalRomajiTests
{
    public static void Run()
    {
        using var fixture = new SessionFixture();
        foreach (var raw in new[] { "github", "a7f1s" })
        {
            fixture.Session.RecreateHost();
            fixture.Clear();
            foreach (var key in raw) fixture.Session.Character(key);
            fixture.Session.Commit();
            if (!fixture.Text.Equals(raw, StringComparison.OrdinalIgnoreCase))
                throw new Exception("Shared romaji path changed a protected token: " + raw);
        }
    }
}
