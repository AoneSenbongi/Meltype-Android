// SPDX-License-Identifier: GPL-3.0-or-later
using Android.Content;
using Meltype.AndroidCore;
using Meltype.Composition;
using System.Diagnostics;
using System.Text.Json;

namespace Meltype.Mobile;

// Explicit diagnostic invocation only. Fixed fixtures; never reads the editor,
// clipboard, personal dictionary or user typing. No changes to the active IME.
internal static class GodanZenzSelfTest
{
    private sealed class Observer(IContextEvaluator inner) : IContextEvaluator
    {
        public ContextRequest? Request;
        public string? Result;
        public long Ms;
        public async Task<string?> EvaluateAsync(ContextRequest request,CancellationToken cancellation)
        {
            Request=request;var watch=Stopwatch.StartNew();
            Result=await inner.EvaluateAsync(request,cancellation);Ms=watch.ElapsedMilliseconds;return Result;
        }
    }
    public static void Start(Context context) => _=Task.Run(async () =>
    {
        var rows=new List<object>();
        var path=Path.Combine(context.FilesDir!.AbsolutePath,"godan-zenz-selftest.json");
        try
        {
            using var native=LocalZenz.Create(context);
            if(!await native.WarmUpAsync())throw new Exception("model unavailable");
            var converter=MozcJniBridge.Create(context,learning:false);
            foreach(var (id,roman,left,right,target) in new[]{
                ("paper","kami","印刷用の","","紙"),
                ("turtle","kami","池で飼っている","に餌をあげた","亀"),
                ("key","kaki","玄関のドアを開けるための","","鍵"),
                ("bread","han","朝ごはんに","を焼いて食べた","パン"),
                ("long-context-paper","kami",string.Concat(Enumerable.Repeat("今日は資料の準備をしています。会議では昨日の集計結果を説明する予定です。",8))+"プリンターに補充する印刷用の","を買いに行きます。","紙"),
                ("long-preedit","asitanokaigidesiryouwohaifusurutamenikyouhaheyanisetteisaretapurinnta-deinsatusuruyounokamiwokainiikimasu","","参加者全員に配ります。","紙"),
                ("long-preedit-typo","kyouhaasakaraikedesiikusiteirukaminiesawoagetejoutaiwokakuninsitekarasigotonimodoruyoteidesu","","健康状態も記録します。","亀") })
            {
                var observer=new Observer(native);var commits=new List<string>();
                var session=new AndroidInputSession(converter,converter.Candidates,(op,text,_)=>{if(op==1)commits.Add(text);},
                    learningAllowed:false,enableTypoCorrection:false,godanInput:true,surrounding:()=>(left,right),godanEvaluator:observer);
                foreach(var c in roman)session.Character(c);
                session.Key(0x20);
                // In a long preedit, move to the clause offering the target.
                for(var i=0;i<(session.View?.Clauses?.Count ?? 1) && session.View?.Candidates.Any(c=>c.Contains(target,StringComparison.Ordinal))!=true;i++)session.Key(0x27);
                var before=session.View?.Text;var raw=session.GodanState!.Current.Raw;
                var selected=session.View is {} view?view.Candidates[view.SelectedIndex]:null;
                var clock=Stopwatch.StartNew();
                while(session.ContextEvaluationPending && clock.ElapsedMilliseconds<7000)
                {session.PollContextEvaluation(Environment.TickCount64);await Task.Delay(8);}
                var retained=session.View?.Text==before && session.GodanState.Current.Raw==raw &&
                    session.View?.Candidates[session.View.SelectedIndex]==selected;
                var first=session.View?.Candidates.FirstOrDefault();
                session.Commit();
                rows.Add(new{id,roman,left,right,target,result=observer.Result,first,observer.Ms,
                    semanticMatch=observer.Result?.Contains(target,StringComparison.Ordinal)==true,retained,commitPreserved=string.Concat(commits)==before,
                    text=before,request=observer.Request});
                session.Reset();
            }
            File.WriteAllText(path,JsonSerializer.Serialize(new{status="COMPLETED",cases=rows},new JsonSerializerOptions{WriteIndented=true}));
        }
        catch(Exception error){File.WriteAllText(path,JsonSerializer.Serialize(new{status="ERROR",error=error.ToString(),cases=rows}));}
    });
}
