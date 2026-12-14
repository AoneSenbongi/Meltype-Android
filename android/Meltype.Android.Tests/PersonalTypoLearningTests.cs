// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;

internal static class PersonalTypoLearningTests
{
    public static void Run()
    {
        using var fixture = new SessionFixture();
        foreach (var key in "chinamoni") fixture.Session.Character(key);
        fixture.Session.Reset();
        foreach (var key in "chinamini") fixture.Session.Character(key);
        fixture.Session.Commit();
        if (File.Exists(Path.Combine(fixture.DirectoryPath, "zenz-personal-typos.json")))
            throw new Exception("Retired personal typo acquisition wrote a file");
    }
}
