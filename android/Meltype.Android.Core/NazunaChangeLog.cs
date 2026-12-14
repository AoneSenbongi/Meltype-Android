// SPDX-License-Identifier: GPL-3.0-or-later
namespace Meltype.AndroidCore;

public static class NazunaChangeLog
{
    private const int Capacity = 20;
    private static readonly Queue<string> Entries = new();
    private static string? _rankingStatus;

    internal static void RankingStatus(string status)
    {
        lock (Entries) _rankingStatus = $"{DateTime.Now:HH:mm:ss}  {status}";
    }

    public static string? LatestRankingStatus()
    {
        lock (Entries) return _rankingStatus;
    }

    internal static void Record(string[] candidates, int[] order) =>
        Append("候補順", string.Join(" / ", candidates), string.Join(" / ", order.Select(i => candidates[i])));

    internal static void RecordCorrection(string before, string after) => Append("誤字補正", before, after);

    private static void Append(string kind, string before, string after)
    {
        lock (Entries)
        {
            if (Entries.Count >= Capacity) Entries.Dequeue();
            Entries.Enqueue($"{DateTime.Now:HH:mm:ss}  {kind}\n変更前  {before}\n変更後  {after}");
        }
    }

    public static string[] Recent()
    {
        lock (Entries) return Entries.Reverse().ToArray();
    }
}
