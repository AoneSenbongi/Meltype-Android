// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Composition;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Text.Json;

internal static class GodanZenzTests
{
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
    private sealed class Plain : IKanjiConverter
    {
        public string? Convert(string reading) => reading;
        public IReadOnlyList<ConversionClause>? ConvertClauses(string reading, string? context = null) => [new(reading,reading)];
    }
    private sealed class Model : IContextEvaluator
    {
        public List<ContextRequest> Requests = [];
        public TaskCompletionSource<string?> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken Token;
        public Task<string?> EvaluateAsync(ContextRequest request, CancellationToken cancellation)
        { Requests.Add(request); Token=cancellation; return Result.Task; }
    }
    public static void Run()
    {
        var scored = new ReadingCandidate[]{new("かみ","紙"),new("かめ","亀",1.5),new("かみ","神")};
        if (GodanCandidateScoring.Best(scored,[-5,-5,-8])!="紙" ||
            GodanCandidateScoring.Best(scored,[-5,-2,-8])!="亀" ||
            GodanCandidateScoring.Best(scored.Reverse().ToArray(),[-8,-2,-5])!="亀" ||
            GodanCandidateScoring.Best(scored,[-5,double.NaN,-8]) is not null)
            throw new Exception("Sequence scores lost edit costs, order independence or failure rejection");
        if (GodanCandidateScoring.Completion(scored[1]) != "カメ\uEE01亀")
            throw new Exception("Alternative surface lost its own reading");
        // A surface can be valid under both the original and an alternative reading.
        var collision=new Model();
        var collisionSession=new AndroidInputSession(new Plain(),r=>r switch{"かみ"=>["紙","亀"],"かめ"=>["亀"],_=>[]},(_,_,_)=>{},
            learningAllowed:false,enableTypoCorrection:false,godanInput:true,surrounding:()=>("池の", ""),godanEvaluator:collision);
        foreach(var c in "kami")collisionSession.Character(c);
        collisionSession.Key(0x20);collisionSession.PollContextEvaluation(Environment.TickCount64);
        var collisionPairs=collision.Requests.Single().ReadingCandidates!;
        if(!collisionPairs.Any(c=>c.Text=="亀" && c.Reading=="かみ" && c.EditCost==0) ||
            !collisionPairs.Any(c=>c.Text=="亀" && c.Reading=="かめ" && c.EditCost>0))
            throw new Exception("Same surface discarded a reading provenance");
        collisionSession.Reset();
        var operations = new List<int>();
        AndroidInputSession New(Model m, List<string> committed, string left="印刷には", string right="") =>
            new(new Plain(), r => r switch { "かみ" => ["紙","神","髪"], "かめ" => ["亀"], _ => [] },
                (op,t,_)=>{ operations.Add(op); if(op==1) committed.Add(t); }, learningAllowed:false, enableTypoCorrection:false,
                godanInput:true, surrounding:()=> (left,right), godanEvaluator:m);
        static void Type(AndroidInputSession s) { foreach(var c in "kami") s.Character(c); }
        static void Finish(AndroidInputSession s) { for(var i=0;i<200 && s.ContextEvaluationPending;i++){s.PollContextEvaluation(Environment.TickCount64);Thread.Sleep(1);} }
        var model=new Model(); var commits=new List<string>(); var s=New(model,commits);
        Type(s); s.PollContextEvaluation(Environment.TickCount64);
        if(model.Requests.Count!=0) throw new Exception("GODAN zenz ran during live input");
        var before=s.View!.Text; var raw=s.GodanState!.Current.Raw;
        s.Key(0x20); var selected=s.View!.Candidates[s.View.SelectedIndex];
        s.PollContextEvaluation(Environment.TickCount64);
        var request=model.Requests.Single();
        if(request.Left!="印刷には" || !request.Candidates.Contains("紙") || !request.Candidates.Contains("亀") || !request.GodanRanking)
            throw new Exception("Missing context or normal/corrected candidates in GODAN evaluation");
        if(request.Candidates.Contains("カミ") || request.Candidates.Any(c=>!c.Any(ch=>ch is >= 'ァ' and <= 'ヺ' or >= '㐀' and <= '䶿' or >= '一' and <= '鿿')))
            throw new Exception("GODAN surface comparison contains kana-only candidates");
        if(!ZenzCandidateRules.Prompt(request).Contains("カミ") || !ZenzCandidateRules.Prompt(request).Contains("印刷には"))
            throw new Exception("GODAN comparison lost the typed reading");
        if (!request.ReadingCandidates!.Any(c=>c.Text=="紙" && c.Reading=="かみ" && c.EditCost==0) ||
            !request.ReadingCandidates!.Any(c=>c.Text=="亀" && c.Reading=="かめ" && c.EditCost>0))
            throw new Exception("Missing ordinary/alternative reading provenance");
        var outputCount = operations.Count;
        model.Result.SetResult("紙"); Finish(s);
        if (!operations.Skip(outputCount).SequenceEqual(new[]{8}))
            throw new Exception("GODAN candidate ranking rewrites the editor instead of updating candidates only");
        if(s.View!.Candidates[0]!="紙" || s.View.Text!=before || s.View.Candidates[s.View.SelectedIndex]!=selected || s.GodanState.Current.Raw!=raw)
            throw new Exception("GODAN zenz changed preedit, selection or operations instead of candidate priority");
        if(!s.View.Candidates.TakeLast(6).SequenceEqual(new[]{"kami","KAMI","Kami","ｋａｍｉ","ＫＡＭＩ","Ｋａｍｉ"}))
            throw new Exception("zenz displaced the trailing English-only candidates");
        s.Commit(); if(!commits.SequenceEqual(new[]{before})) throw new Exception("zenz silently committed its recommendation");
        if(s.ContextEvaluationPending) throw new Exception("Committed GODAN ranking remains pending");
        model=new();commits=[];s=New(model,commits);Type(s);s.Key(0x20);s.PollContextEvaluation(Environment.TickCount64);
        var oldText=s.View!.Text;var oldClause=s.View.SelectedClause;
        model.Result.SetResult("亀");Finish(s);
        s.SelectCandidateText("紙",oldText,oldClause);
        if(!commits.SequenceEqual(new[]{"紙"}))throw new Exception("Candidate button used a stale index after ranking");
        foreach(var operation in new[]{"reset","delete","commit","select","english"})
        {
            model=new();commits=[];s=New(model,commits);Type(s);s.Key(0x20);s.PollContextEvaluation(Environment.TickCount64);
            switch(operation) {
                case "reset": s.Reset(); break;
                case "delete": s.Key(0x08); break;
                case "commit": s.Commit(); break;
                case "select": s.Select(s.View!.Candidates.ToList().IndexOf("神")); break;
                case "english": s.SetEnglish(true); break;
            }
            var view=s.View;model.Result.SetResult("亀");s.PollContextEvaluation(Environment.TickCount64);
            if(!model.Token.IsCancellationRequested || s.View!=view) throw new Exception("Stale GODAN rank applied after "+operation);
        }
        foreach(var outcome in new[]{"outside","timeout"})
        {
            model=new();s=New(model,[]);Type(s);s.Key(0x20);s.PollContextEvaluation(Environment.TickCount64);
            var view=s.View;
            if(outcome=="outside")model.Result.SetResult("生成した別の文章");
            s.PollContextEvaluation(Environment.TickCount64+(outcome=="timeout"?7000:0));
            if(s.View!=view)throw new Exception("Invalid or expired GODAN rank changed candidates");
        }
        model=new();s=New(model,[],"","");Type(s);s.Key(0x20);s.PollContextEvaluation(Environment.TickCount64);
        if(model.Requests.Count!=0)throw new Exception("Ranked without context");
        model=new();s=New(model,[],"","に印刷する");Type(s);s.Key(0x20);s.PollContextEvaluation(Environment.TickCount64);
        if(model.Requests.Single().Right!="に印刷する")throw new Exception("Lost right context");
        s.Reset();
        model=new();s=New(model,[],string.Concat(Enumerable.Repeat("会議で配布する資料を用意しています。",20))+"印刷用の",
            string.Concat(Enumerable.Repeat("を買いに行って明日の準備をします。",10)));
        Type(s);s.Key(0x20);s.PollContextEvaluation(Environment.TickCount64);
        var longRequest=model.Requests.Single();
        if(longRequest.Left.Length!=64 || longRequest.Right.Length!=32 || !longRequest.Left.EndsWith("印刷用の"))
            throw new Exception("Long context truncation lost the adjacent context");
        var longBefore=s.View!.Text;model.Result.SetResult("紙");Finish(s);
        if(s.View.Text!=longBefore)throw new Exception("Long context rank replaced input");
        s.Reset();
        Console.WriteLine("PASS: GODAN zenz prioritizes existing candidates with context; preserves selection, input, commit and stale-result cancellation");
    }
}
