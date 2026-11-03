// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Composition;
internal static class UnifiedKeyboardTests
{
    private sealed class Plain : IKanjiConverter
    {
        public string? Convert(string reading)=>reading;
        public IReadOnlyList<ConversionClause>? ConvertClauses(string reading,string? context=null)=>[new(reading,reading)];
    }
    private sealed class Deferred : IContextEvaluator
    {
        public int Calls; public CancellationToken Token;
        public TaskCompletionSource<string?> Result=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<string?> EvaluateAsync(ContextRequest r,CancellationToken cancellation)
        {++Calls;Token=cancellation;return Result.Task;}
    }
    public static void Run()
    {
        foreach(var godan in new[]{true,false})
        foreach(var left in new[]{"","これは"})
        foreach(var showCandidates in new[]{false,true})
        foreach(var word in new[]{"wwwwww","WWWWWW","new","aww","wow","wa","wo","wawa","watashi","iwai","owari"})
        {
            var committed="";
            var session=new AndroidInputSession(new Plain(),_=>[],(op,text,_)=>{if(op==1)committed+=text;},
                ()=>new Meltype.Config.InputPreferences { ShowCandidatesWhileTyping=showCandidates, LaughterAfterKana=false },
                learningAllowed:false,enableTypoCorrection:false,godanInput:godan,surrounding:()=>(left,""));
            var position=0;
            foreach(var c in word)
            {
                if(godan)
                {
                    var key=GodanKeyboard.Rows.SelectMany(r=>r).Single(k=>k?.Label==char.ToUpperInvariant(c).ToString())!;
                    session.GodanInput(key,GodanDirection.Tap,char.IsUpper(c));
                }
                else session.Character(c);
                ++position;
                if(word.ToLowerInvariant()=="wwwwww" && session.View?.Text!=word[..position])
                    throw new Exception($"Laughter intermediate changed: GODAN={godan}, {word[..position]} -> {session.View?.Text}");
            }
            if(word.ToLowerInvariant()=="wwwwww" && session.View?.Text!=word)
                throw new Exception($"Laughter preview changed: GODAN={godan}, {word} -> {session.View?.Text}");
            session.Commit();
            if(word is "wwwwww" or "WWWWWW" or "new" or "aww" or "wow")
                if(committed!=word)throw new Exception($"Laughter/English commit changed: GODAN={godan}, {word} -> {committed}");
            var expectedKana=word switch {"wa"=>"わ","wo"=>"を","wawa"=>"わわ","watashi"=>"わたし","iwai"=>"いわい","owari"=>"おわり",_=>null};
            if(expectedKana is not null && committed!=expectedKana)throw new Exception("Normal w kana changed: "+word+" -> "+committed);
        }
        var folder=Path.Combine(Path.GetTempPath(),"meltype-unified-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var session=new AndroidInputSession(new Plain(),r=>r=="かみ"?["紙"]:[],(_,_,_)=>{},
                ()=>new Meltype.Config.InputPreferences {LearningEnabled=true},learningAllowed:true,godanInput:true,
                enableTypoCorrection:false,allowReadOnlyFeatures:true,stateDirectory:folder);
            foreach(var c in "kami")session.Character(c);session.Key(0x20);
            session.Select(session.View!.Candidates.ToList().IndexOf("紙"));
            session.PendingTypoLearning.GetAwaiter().GetResult();session.Reset();
            if(Directory.GetFiles(folder).Length!=0)throw new Exception("GODAN wrote shared learning files");
        }
        finally {if(Directory.GetFileSystemEntries(folder).Length==0)Directory.Delete(folder);}
        var model=new Deferred();var preferences=new Meltype.Config.InputPreferences {LocalZenz=false};
        var ai=new AndroidInputSession(new Plain(),r=>r=="かみ"?["紙","神"]:[],(_,_,_)=>{},()=>preferences,
            godanInput:true,godanEvaluator:model,surrounding:()=>("印刷用の",""));
        foreach(var c in "kami")ai.Character(c);ai.Key(0x20);ai.PollContextEvaluation(Environment.TickCount64);
        if(model.Calls!=0)throw new Exception("GODAN ignored the shared AI-off preference");
        ai.Reset();preferences=preferences with{LocalZenz=true};
        foreach(var c in "kami")ai.Character(c);ai.Key(0x20);ai.PollContextEvaluation(Environment.TickCount64);
        if(model.Calls!=1)throw new Exception("GODAN ignored the shared AI-on preference");
        preferences=preferences with{LocalZenz=false};ai.PollContextEvaluation(Environment.TickCount64);
        if(!model.Token.IsCancellationRequested || ai.ContextEvaluationPending)throw new Exception("GODAN AI-off did not cancel pending ranking");
        model.Result.TrySetResult("紙");ai.Reset();
        Console.WriteLine("PASS: both layouts preserve repeated w and normal w words/kana");
    }
}
