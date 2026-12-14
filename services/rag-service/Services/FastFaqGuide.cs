using System.Text.RegularExpressions;
using RentalManagement.Services.Rag.Data;
using RentalManagement.Services.Rag.Models;

namespace RentalManagement.Services.Rag.Services;

/// <summary>Extract only unambiguous portal instructions from the current public guide.
/// Never cache tenant answers or use this shortcut for policy, prices or ambiguous follow-ups.</summary>
public static class FastFaqGuide
{
    private static readonly string[] HowTo = ["o dau","cho nao","lam sao","cach","huong dan","the nao","xem","tra cuu","huy","sua toi dau","da sua chua"];
    private static readonly string[] PolicyTopics = ["noi quy","nuoi","thu cung","dong cong","mo cong","gio yen","ngu qua dem","tra phong","dat coc","tien dien","wifi"];
    private static readonly Dictionary<string,string[]> Topics = new()
    {
        ["FAQ-01"]=["bao hong","voi nuoc","ong nuoc","thiet bi hong"],
        ["FAQ-02"]=["phieu","sua toi dau","da sua chua"],
        ["FAQ-03"]=["phieu","bao hong","yeu cau sua chua"],
        ["FAQ-04"]=["dat nuoc","dat tien ich","mua nuoc"],
        ["FAQ-07"]=["hoa don"], ["FAQ-08"]=["qr","vietqr","chuyen khoan"],
        ["FAQ-09"]=["xem hop dong","tra cuu hop dong"],
        ["FAQ-10"]=["xem phong"], ["FAQ-11"]=["ho so","tai khoan"],
        ["FAQ-12"]=["tim phong","phong trong"]
    };

    public static (KnowledgeChunk Chunk,string Answer)? TryFind(RagVectorStore store,string question)
    {
        var normalized=QueryRouter.NormalizeColloquial(TextChunker.NormalizeVietnamese(question));
        if (AnswerVerifier.RequiresFinancialEvidence(question,"") || question.Any(char.IsDigit) || PolicyTopics.Any(p=>Phrase(normalized,p))
            || (!HowTo.Any(p=>Phrase(normalized,p)) && normalized!="bao hong")) return null;
        // Public guide only, loaded fresh so archive/version changes take effect immediately.
        var chunks=store.GetAccessibleChunks(null,null)
            .Where(c=>c.LandlordId==0 && c.Category=="HUONG_DAN_HE_THONG" && c.ArticleNumber is not null && Topics.ContainsKey(c.ArticleNumber))
            .GroupBy(c=>c.ArticleNumber!).Where(g=>g.Count()==1).Select(g=>g.Single()).ToList();
        if(chunks.Count==0) return null;
        var entries=chunks.Select(c=>new {
            Chunk=c,Title=c.ArticleNumber+" "+Regex.Replace(c.HeadingPath.Split('>').Last().Trim(), @"^FAQ-\d+\s*", ""),
            Body=c.Content.StartsWith(c.HeadingPath+"\n",StringComparison.Ordinal)
                ? c.Content[(c.HeadingPath.Length+1)..].Trim():c.Content.Trim()
        }).ToList();
        var markdown=string.Join("\n\n",entries.Select(e=>$"## {e.Title}\n{e.Body}"));
        var match=new FaqRetriever(markdown).Find(question);
        if(match is null || !Topics.TryGetValue(match.Id,out var topics) || !topics.Any(t=>Phrase(normalized,t))) return null;
        var selected=entries.Single(e=>e.Chunk.ArticleNumber==match.Id);
        return (selected.Chunk,selected.Body.Replace("**", ""));
    }

    private static bool Phrase(string value,string phrase)=>(" "+value+" ").Contains(" "+phrase+" ",StringComparison.Ordinal);
}
