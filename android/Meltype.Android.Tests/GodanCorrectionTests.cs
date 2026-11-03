// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Composition;

internal static class GodanCorrectionTests
{
    private sealed class Plain : IKanjiConverter
    {
        public string? Convert(string reading) => reading;
        public IReadOnlyList<ConversionClause>? ConvertClauses(string reading, string? context = null) => [new(reading, reading)];
    }
    private sealed class Split : IKanjiConverter
    {
        public string? Convert(string reading)=>reading;
        public IReadOnlyList<ConversionClause>? ConvertClauses(string reading,string? context=null)=>reading=="かみかき"
            ? [new("かみ","紙"),new("かき","柿")]:[new(reading,reading)];
    }
    public static void Run()
    {
        var variantsExpected=new[]{"kami","KAMI","Kami","ｋａｍｉ","ＫＡＭＩ","Ｋａｍｉ"};
        var asciiCommits=new List<string>();
        var asciiSession=new AndroidInputSession(new Plain(),r=>r=="かみ"?["紙","kami","通常末尾"]:[],
            (op,text,_)=>{if(op==1)asciiCommits.Add(text);},learningAllowed:false,enableTypoCorrection:false,godanInput:true);
        foreach(var c in "kami")asciiSession.Character(c);
        var asciiBefore=asciiSession.View!.Text;var rawBefore=asciiSession.GodanState!.Current.Raw;
        asciiSession.Key(0x20);
        if(!asciiSession.View!.Candidates.TakeLast(variantsExpected.Length).SequenceEqual(variantsExpected))
            throw new Exception("GODAN English-only variants are missing or not at the end of conversion candidates");
        if(asciiSession.View.Candidates.Count(c=>c=="kami")!=1 || asciiSession.View.Text!=asciiBefore || asciiSession.GodanState.Current.Raw!=rawBefore || asciiCommits.Count!=0)
            throw new Exception("English-only variants duplicated a candidate or changed input before selection");
        asciiSession.Select(asciiSession.View.Candidates.ToList().IndexOf("KAMI"));
        if(!asciiCommits.SequenceEqual(new[]{"KAMI"}))throw new Exception("English-only candidate did not use normal selection/commit");
        foreach(var variant in variantsExpected)
        {
            var committed="";
            var session=new AndroidInputSession(new Plain(),_=>[],(op,text,_)=>{if(op==1)committed+=text;},
                learningAllowed:false,enableTypoCorrection:false,godanInput:true);
            foreach(var c in "kami")session.Character(c);
            session.Key(0x20);session.Select(session.View!.Candidates.ToList().IndexOf(variant));
            if(committed!=variant)throw new Exception("Cannot commit English variant: "+variant);
        }
        var normal=new AndroidInputSession(new Plain(),_=>[],(_,_,_)=>{},learningAllowed:false,enableTypoCorrection:false);
        foreach(var c in "kami")normal.Character(c);normal.Key(0x20);
        if(normal.View!.Candidates.Contains("KAMI"))throw new Exception("GODAN English variants changed QWERTY candidates");
        var splitCommits="";
        var split=new AndroidInputSession(new Split(),_=>[],(op,text,_)=>{if(op==1)splitCommits+=text;},
            learningAllowed:false,enableTypoCorrection:false,godanInput:true);
        foreach(var c in "kamikaki")split.Character(c);split.Key(0x20);
        if(split.View!.Clauses?.Count!=2)throw new Exception("English candidate fixture lost its two clauses");
        while(split.View.SelectedClause>0)split.Key(0x25);
        if(!split.View.Candidates.TakeLast(6).SequenceEqual(variantsExpected))throw new Exception("First clause raw mapping is wrong");
        var firstClause=split.View.Clauses![0];split.Key(0x27);
        if(!split.View!.Candidates.TakeLast(6).SequenceEqual(new[]{"kaki","KAKI","Kaki","ｋａｋｉ","ＫＡＫＩ","Ｋａｋｉ"}))
            throw new Exception("Second clause raw mapping is wrong");
        split.Select(split.View.Candidates.ToList().IndexOf("KAKI"));
        if(splitCommits!=firstClause+"KAKI")throw new Exception("English variant changed another clause");
        var variants = GodanReadingCorrections.Alternatives("きみ");
        foreach (var v in new[] { "かみ", "くみ", "けみ", "こみ", "ぎみ" })
            if (!variants.Contains(v)) throw new Exception("Lost vowel/voicing alternative: " + v);
        if (variants.Contains("さみ") || variants.Contains("かま")) throw new Exception("Changed consonant or two locations");
        variants = GodanReadingCorrections.Alternatives("きゃく");
        if (!variants.Contains("きゅく") || !variants.Contains("きょく") || !variants.Contains("ぎゃく") || variants.Contains("かゃく"))
            throw new Exception("Invalid contracted sound alternatives");
        foreach (var invalid in new[] { "", "か", "a7", "かな!", "カナ", new string('か',33) })
            if (GodanReadingCorrections.Alternatives(invalid).Count != 0) throw new Exception("Unprotected correction: " + invalid);
        if (GodanReadingCorrections.Alternatives("ばん").Contains("はん") || GodanReadingCorrections.Alternatives("ぱん").Contains("ばん"))
            throw new Exception("Removed an explicitly entered voicing mark");
        var dictionary = CandidateDictionary.Load(null);
        foreach (var (wrong, right, word) in new[] { ("たへました", "たべました", "食べました"), ("かみを", "かめを", "亀を") })
            if (!GodanReadingCorrections.Candidates(wrong, r => r == right ? [word] : [], dictionary).Contains(word))
                throw new Exception("Missing inflected/particle correction: " + wrong);
        var words = new Dictionary<string, string[]> {
            ["かみ"] = ["紙"], ["かめ"] = ["亀"], ["かも"] = ["鴨"],
            ["かき"] = ["柿"], ["かぎ"] = ["鍵"], ["はん"] = ["班"], ["ばん"] = ["番"], ["ぱん"] = ["パン"]
        };
        foreach (var (roman, alternatives) in new[] {
            ("kami", new[] { "亀", "鴨" }), ("kaki", new[] { "鍵" }), ("han", new[] { "番", "パン" }) })
        {
            var commits = new List<string>();
            var s = new AndroidInputSession(new Plain(), r => words.GetValueOrDefault(r) ?? [],
                (op,t,_) => { if(op == 1) commits.Add(t); }, learningAllowed:false, enableTypoCorrection:false, godanInput:true);
            foreach (var c in roman) s.Character(c);
            var reading = s.GodanState!.Current.Reading;
            var finalReading = roman == "han" ? "はん" : reading;
            if (s.View!.Candidates.Intersect(alternatives).Any()) throw new Exception("Correction ran during live input");
            s.Key(0x20);
            if (s.View is null) throw new Exception($"Explicit conversion ended input: {roman}; commits={string.Join('/',commits)}; reading={reading}");
            foreach (var candidate in alternatives)
                if (!s.View!.Candidates.Contains(candidate)) throw new Exception($"Missing GODAN correction {reading} -> {candidate}");
            if (s.View!.Text != finalReading && !words[finalReading].Contains(s.View.Text) || s.GodanState.Current.Reading != reading || commits.Count != 0)
                throw new Exception($"Correction silently replaced {reading}: {s.View.Text} / {s.GodanState.Current.Reading}");
            if (s.View.Candidates.ToList().IndexOf(finalReading) > s.View.Candidates.ToList().IndexOf(alternatives[0]))
                throw new Exception("Correction displaced the original reading candidate");
            var index = s.View.Candidates.ToList().IndexOf(alternatives[0]);
            s.Select(index); s.Commit();
            if (!commits.SequenceEqual(new[] { alternatives[0] })) throw new Exception("Correction selection did not commit selected candidate");
            if (s.GodanState.Edits.Count != 0) throw new Exception("Committed correction retained operations");
        }
        foreach (var godan in new[] { false, true })
        {
            var s = new AndroidInputSession(new Plain(), r => words.GetValueOrDefault(r) ?? [], (_,_,_) => {},
                learningAllowed:false, enableTypoCorrection:false, godanInput:godan);
            foreach (var c in "kami") s.Character(c);
            s.Key(0x20);
            if (s.View!.Candidates.Contains("亀") != godan) throw new Exception("Correction leaked into QWERTY or missing in GODAN");
            s.Key(0x08); s.Key(0x08); s.Character('m'); s.Character('e');
            if (godan && s.GodanState!.Current.Reading != "かめ") throw new Exception("Correction affected deletion or retyping: " + s.GodanState!.Current.Reading);
            s.Reset(); s.SetEnglish(true);
            foreach (var c in "kami") s.Character(c);
            if (s.View?.Candidates.Contains("亀") == true) throw new Exception("Correction leaked into English mode");
        }
        var many = new AndroidInputSession(new Plain(), r => r == "かみ" ? Enumerable.Range(0,35).Select(i => "通常"+i).ToArray()
            : r == "かめ" ? ["亀"] : [], (_,_,_) => {}, learningAllowed:false, enableTypoCorrection:false, godanInput:true);
        foreach (var c in "kami") many.Character(c);
        many.Key(0x20);
        if (many.View!.Candidates.ToList().IndexOf("亀") is < 1 or > 9 || !many.View.Candidates.Contains("通常34"))
            throw new Exception("Correction is buried behind all native candidates or native candidates were discarded");
        Console.WriteLine("PASS: GODAN vowel and missing voicing candidates preserve input until selection");
    }
}
