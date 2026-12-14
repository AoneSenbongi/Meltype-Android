// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;

internal static class TouchCorrectionTests
{
    public static void Run()
    {
        var history = new TouchInputHistory();
        var keys = new[] { new TouchKey('o', 0, 0, 40, 54), new TouchKey('i', 40, 0, 40, 54) };
        var edge = AdaptiveKeyTarget.Capture(keys, 39, 25, _ => 0)!;
        history.Append("chinam", 'o', edge);
        history.Append("chinamo", 'n', null);
        history.Append("chinamon", 'i', null);
        if (!history.Alternatives("chinamoni").Contains("chinamini"))
            throw new Exception("Touch evidence did not reach the correction boundary");
        if (history.Alternatives("chinamox").Count != 0)
            throw new Exception("Touch evidence survived edited input");
        history.Clear();
        if (history.Alternatives("chinamoni").Count != 0) throw new Exception("Reset retained touch evidence");
    }
}
