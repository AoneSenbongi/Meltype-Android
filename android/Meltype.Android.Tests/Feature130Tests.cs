// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Config;
using Meltype.Composition;
internal static class Feature130Tests
{
    static void Require(bool value, string message) { if (!value) throw new Exception(message); }
    static void Type(AndroidInputSession s, string raw) { foreach (var c in raw) s.Character(c); }
    public static void Run()
    {
        Require(!InputFeatureSettings.All.Any(f => f.Key == "LogKeyIntervals"), "Unrequested key timing setting remains visible");
        Require(typeof(InputPreferences).GetProperty("LogKeyIntervals") == null, "Removed key timing preference remains");
        Require(!System.Text.Json.JsonSerializer.Deserialize<InputPreferences>("{\"LogKeyIntervals\":true,\"LearningEnabled\":false}")!.LearningEnabled, "Legacy timing flag broke unrelated preferences");
        Require(!InputFeatureSettings.All.Any(f => f.Key.StartsWith("Esc")), "Removed cancel settings remain visible");
        var legacy = System.Text.Json.JsonSerializer.Deserialize<InputPreferences>("{\"EscStepsBack\":true,\"EscRevertsSelectedClause\":true,\"LearningEnabled\":false,\"ShowTypedKeys\":true}")!;
        Require(!legacy.LearningEnabled && legacy.ShowTypedKeys, "Old cancel fields broke remaining settings");
        Require(!System.Text.Json.JsonSerializer.Serialize(legacy).Contains("Esc"), "Removed cancel fields remain serialized");
        var defaults = new InputPreferences();
        Require(defaults.LocalZenz, "Selected release profile must enable the model by default");
        Require(System.Text.Json.JsonSerializer.Deserialize<InputPreferences>("{}")!.LocalZenz, "Default record must match the release profile");
        foreach (var feature in InputFeatureSettings.All)
        {
            var changed = feature.Write(defaults, !feature.Read(defaults));
            Require(feature.Read(changed) != feature.Read(defaults), "Setting is not connected: " + feature.Key);
            Require(changed.Comma == defaults.Comma && changed.LearningEnabled == defaults.LearningEnabled, "Setting overwrote other preferences");
        }
        using (var fixture = new SessionFixture())
        {
            var session = fixture.Session;
            Type(session, "1+2*3");
            session.Space(false);
            Require(session.View?.Candidates.Contains("7") == true, "Calculator setting does not produce a result");
            session.RecreateHost();
            session.SetPreferences(new() { LearningEnabled = false, ShowCandidatesWhileTyping = false, ShowTypedKeys = true });
            Type(session, "nihongo");
            Require(session.View?.HasTypingConversionCandidates == false, "Typing candidates ignored the switch");
            Require(session.View?.Typed == "nihongo", "Typed-key display switch was ignored");
        }

        var reads = 0;
        using (var fixture = new SessionFixture(clipboard: () => { reads++; return "copied-value"; }))
        {
            var session = fixture.Session;
            session.SetPreferences(new() { ClipboardCandidates = true, LearningEnabled = false });
            Type(session, "pe-suto");
            Require(reads == 0, "Clipboard read before explicit conversion");
            session.Space(false);
            Require(reads > 0 && session.View?.Candidates.Contains("copied-value") == true,
                "Clipboard candidate did not read on conversion");
        }

        using (var fixture = new SessionFixture())
        {
            var store = new InputPreferenceStore(Path.Combine(fixture.DirectoryPath, "input-preferences.json"));
            foreach (var feature in InputFeatureSettings.All)
                store.Save(feature.Write(store.Current, true));
            Require(InputFeatureSettings.All.All(feature => feature.Read(store.Current)), "Feature settings did not round trip");
            store.Save(store.Current with { LocalZenz = true, LocalNazuna = true });
            Require(store.Current.LocalNazuna && !store.Current.ZenzEnabled, "Nazuna and Zenz were both active");
        }
        Console.WriteLine("PASS: legacy preference fields, candidate settings, clipboard, persistence, and exclusive AI modes");
    }
}
