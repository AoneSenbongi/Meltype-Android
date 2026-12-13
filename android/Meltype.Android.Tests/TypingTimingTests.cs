// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Config;

internal static class TypingTimingTests
{
    public static void Run()
    {
        // The old numeric-event recorder is still available for historical diagnostics,
        // but the release assembly must not load it or create a timing log.
        if (typeof(AndroidInputSession).Assembly.GetType("Meltype.AndroidCore.TypingTimingLog") is not null)
            throw new Exception("Release assembly includes the optional timing recorder");
        if (InputFeatureSettings.All.Any(feature => feature.Key == "LogKeyIntervals"))
            throw new Exception("Release settings expose the optional timing recorder");

        foreach (var traits in new Meltype.Ime.ImeTrait[][] { [], [Meltype.Ime.ImeTrait.Private] })
        {
            using var fixture = new SessionFixture(field: () => new() { Traits = traits });
            foreach (var c in "hashi") fixture.Session.Character(c);
            fixture.Session.Commit();
            if (Directory.EnumerateFiles(fixture.DirectoryPath, "events.jsonl", SearchOption.AllDirectories).Any())
                throw new Exception("Release input wrote a timing log");
        }
        Console.WriteLine("PASS: release typing records no timing log in normal or private fields");
    }
}
