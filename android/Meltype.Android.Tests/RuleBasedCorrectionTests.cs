// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Composition;
using Meltype.Detection;

internal static class RuleBasedCorrectionTests
{
    public static void Run()
    {
        var engine = RomajiTypoCorrector.Load(new RomajiDetector());
        if (!engine.IsKnownReading("ちなみに") || engine.Fix("github", true) is not null)
            throw new Exception("Shared correction dictionary lost Japanese or changed English");
    }
}
