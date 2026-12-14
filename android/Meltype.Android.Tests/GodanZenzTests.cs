// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Composition;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Text.Json;

internal static class GodanZenzTests
{
    public static void Run()
    {
        using var fixture = new SessionFixture(MozcCandidateTests.SingleClause("かみ", "紙", "神"));
        var session = fixture.Session;
        session.SetQwerty(false);
        session.SetPreferences(new() { LocalZenz = false, LearningEnabled = false });
        session.GodanShortcut("kami");
        session.Space(false);
        if (!fixture.WaitFor(() => session.View?.Candidates.Contains("神") == true) || session.LastAiCorrection is not null)
            throw new Exception("AI-off GODAN did not use ordinary conversion");
    }

    public static void RunNative(string modelPath,string runtimePath,string reportPath)
    {
        NativeLibrary.SetDllImportResolver(typeof(NativeZenzEvaluator).Assembly,(name,_,_) =>
            name=="meltype_zenz"? NativeLibrary.Load(Path.GetFullPath(runtimePath)):IntPtr.Zero);
        using var evaluator=new NativeZenzEvaluator(Path.GetFullPath(modelPath));
        var clock=Stopwatch.StartNew();
        if(!evaluator.WarmUpAsync().GetAwaiter().GetResult())throw new Exception("GODAN native zenz preparation failed");
        var warmUpMs=clock.ElapsedMilliseconds;
        var rows=new List<object>();
        foreach(var (reading,left,right,expected,candidates) in new[] {
            ("かみ","印刷用の","", "紙",new[]{"神","髪","紙","亀"}),
            ("かみ","池で飼っている","に餌をあげた", "亀",new[]{"神","髪","紙","亀"}),
            ("かき","玄関のドアを開けるための","", "鍵",new[]{"柿","牡蠣","鍵","下記"}),
            ("はん","朝ごはんに","を焼いて食べた", "パン",new[]{"半","班","版","パン"}) })
        {
            clock.Restart();
            var pairs=candidates.Select(c=>new ReadingCandidate(c switch {"亀"=>"かめ","鍵"=>"かぎ","パン"=>"ぱん",_=>reading},c,
                c is "亀" or "鍵" or "パン"?1.5:0)).ToArray();
            var request=new ContextRequest(reading,left,right,candidates,GodanRanking:true,ReadingCandidates:pairs);
            var result=evaluator.EvaluateAsync(request,CancellationToken.None).GetAwaiter().GetResult();
            var reversed=evaluator.EvaluateAsync(request with{Candidates=candidates.Reverse().ToArray(),ReadingCandidates=pairs.Reverse().ToArray()},CancellationToken.None).GetAwaiter().GetResult();
            if(result!=reversed)throw new Exception("Native candidate order changed winner");
            rows.Add(new {reading,left,right,expected,result,ms=clock.ElapsedMilliseconds,match=result==expected});
            Console.WriteLine(JsonSerializer.Serialize(rows[^1]));
        }
        File.WriteAllText(reportPath,JsonSerializer.Serialize(new{status="COMPLETED",warmUpMs,cases=rows},new JsonSerializerOptions{WriteIndented=true}));
    }
}
