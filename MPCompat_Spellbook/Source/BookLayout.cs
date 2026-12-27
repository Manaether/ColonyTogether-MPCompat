using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Verse;
using MRK.Spellbook;

namespace MPCompat_Spellbook;

public sealed class PawnBookStore : GameComponent
{
    private Dictionary<int,string> books = new();
    private List<int> keys; private List<string> data;
    private readonly object gate=new();
    public PawnBookStore(Game game) { }
    public override void ExposeData(){lock(gate){Scribe_Collections.Look(ref books,"spellbookPawnLayoutsV1",LookMode.Value,LookMode.Value,ref keys,ref data);if(Scribe.mode==LoadSaveMode.PostLoadInit)books??=new();}}
    public string Read(int id){lock(gate)return books.GetValueOrDefault(id);}
    public string Write(int id,int revision,BookLayout book){lock(gate){var old=BookCodec.DecodeRecord(books.GetValueOrDefault(id));if(old.Revision!=revision)return BookCodec.EncodeRecord(old);var next=new BookRecord{Revision=checked(revision+1),Layout=BookCodec.Validate(book)};string text=BookCodec.EncodeRecord(next);books[id]=text;return text;}}
}
public sealed class BookRecord {public int Revision{get;set;} public BookLayout Layout{get;set;}=new();}
public sealed class BookLayout {
    public List<string> Groups{get;set;}=new();public List<string> GroupOrder{get;set;}=new();public List<string> Collapsed{get;set;}=new();
    public List<RuleData> Rules{get;set;}=new();public List<RuleData> EntryOrder{get;set;}=new();public List<SortData> Sort{get;set;}=new();
    public List<string> Included{get;set;}=new();public List<string> Excluded{get;set;}=new();
}
public sealed class RuleData {public string Signature{get;set;}public string Group{get;set;}}
public sealed class SortData {public string Group{get;set;}public int Mode{get;set;}}
public static class BookCodec {
    public const string Prefix="save:ctspellbook:thing:";public const string SigPrefix="ctspellbook:";
    public const int Limit=22000;
    public static string Scope(int id)=>Prefix+id;
    public static bool Id(string s,out int id){id=0;return s!=null&&s.StartsWith(Prefix,StringComparison.Ordinal)&&int.TryParse(s.AsSpan(Prefix.Length),out id)&&id>0&&Scope(id)==s;}
    public static string Sign(int id,string raw)=>SigPrefix+id+":"+Convert.ToBase64String(Encoding.UTF8.GetBytes(raw));
    public static bool Unsign(string s,out int id,out string raw){id=0;raw=null;if(s==null||!s.StartsWith(SigPrefix,StringComparison.Ordinal))return false;int i=s.IndexOf(':',SigPrefix.Length);if(i<0||!int.TryParse(s.AsSpan(SigPrefix.Length,i-SigPrefix.Length),out id)||id<=0)return false;try{raw=Encoding.UTF8.GetString(Convert.FromBase64String(s[(i+1)..]));return Sign(id,raw)==s;}catch(FormatException){return false;}}
    public static string Key(params string[] parts)=>"v2|"+string.Join("|",parts.Select(p=>Convert.ToBase64String(Encoding.UTF8.GetBytes(p??""))));
    public static string[] Parts(string value){if(value==null||!value.StartsWith("v2|",StringComparison.Ordinal))return Array.Empty<string>();try{return value[3..].Split('|').Select(p=>Encoding.UTF8.GetString(Convert.FromBase64String(p))).ToArray();}catch(FormatException){return Array.Empty<string>();}}
    private static bool ValidString(string s,int max,bool empty=true)=>s!=null&&s.Length<=max&&(empty||s.Length>0)&&!s.Contains('\0');
    private static void ListCheck(List<string> list,int max,int size,bool empty=true){if(list==null||list.Count>max||list.Any(x=>!ValidString(x,size,empty))||list.Distinct(StringComparer.Ordinal).Count()!=list.Count)throw new InvalidOperationException("Invalid Spellbook list.");}
    public static BookLayout Validate(BookLayout b){if(b==null)throw new InvalidOperationException("Missing layout.");ListCheck(b.Groups,128,64,false);ListCheck(b.GroupOrder,128,64);ListCheck(b.Collapsed,128,64);ListCheck(b.Included,256,512,false);ListCheck(b.Excluded,256,512,false);if(b.Included.Intersect(b.Excluded,StringComparer.Ordinal).Any())throw new InvalidOperationException("Conflicting storage rules."); CheckRules(b.Rules,false);CheckRules(b.EntryOrder,true);if(b.Sort==null||b.Sort.Count>128||b.Sort.Any(x=>x==null||!ValidString(x.Group,64)||x.Mode<0||x.Mode>1)||b.Sort.Select(x=>x.Group).Distinct(StringComparer.Ordinal).Count()!=b.Sort.Count)throw new InvalidOperationException("Invalid sort modes.");b.Included.Sort(StringComparer.Ordinal);b.Excluded.Sort(StringComparer.Ordinal);b.Rules=b.Rules.OrderBy(x=>x.Signature,StringComparer.Ordinal).ToList();b.Sort=b.Sort.OrderBy(x=>x.Group,StringComparer.Ordinal).ToList();b.Collapsed.Sort(StringComparer.Ordinal);return b;}
    private static void CheckRules(List<RuleData> x,bool allowDuplicateSignature){if(x==null||x.Count>256||x.Any(v=>v==null||!ValidString(v.Signature,512,false)||!ValidString(v.Group,64))||x.Select(v=>(v.Signature,allowDuplicateSignature?v.Group:"")).Distinct().Count()!=x.Count)throw new InvalidOperationException("Invalid Spellbook rules.");}
    public static string Encode(BookLayout b){var text=JsonSerializer.Serialize(Validate(b));if(text.Length>Limit)throw new InvalidOperationException("Spellbook layout too large.");return text;}
    public static BookLayout Decode(string text){if(string.IsNullOrEmpty(text)||text.Length>Limit)throw new InvalidOperationException("Invalid layout size.");return Validate(JsonSerializer.Deserialize<BookLayout>(text));}
    public static BookRecord DecodeRecord(string s){if(s==null)return new();if(s.Length>Limit+128)throw new InvalidOperationException("Invalid book record.");var x=JsonSerializer.Deserialize<BookRecord>(s);if(x==null||x.Revision<0)throw new InvalidOperationException("Invalid revision.");Validate(x.Layout);return x;}
    public static string EncodeRecord(BookRecord r){if(r.Revision<0)throw new InvalidOperationException("Invalid revision.");Encode(r.Layout);return JsonSerializer.Serialize(r);}
    public static string[] Pack(string text){if(text.Length>Limit+128)throw new InvalidOperationException("Invalid payload.");return Enumerable.Range(0,(text.Length+6999)/7000).Select(i=>text.Substring(i*7000,Math.Min(7000,text.Length-i*7000))).ToArray();}
    public static string Unpack(string[] parts){if(parts==null||parts.Length<1||parts.Length>4||parts.Any(x=>x==null||x.Length>7000))throw new InvalidOperationException("Malformed chunks.");var text=string.Concat(parts);if(text.Length>Limit+128)throw new InvalidOperationException("Invalid payload.");return text;}
    public static BookLayout Capture(MagicBookSettings s,int id,string legacyScope=null){string scope=legacyScope??Scope(id);bool legacy=legacyScope!=null;
        string Sig(string x)=>legacy?x:Unsign(x,out int owner,out string raw)&&owner==id?raw:null;
        bool IsScope(string x,int count)=>Parts(x) is var p&&p.Length==count&&p[0]==scope;
        List<string> Groups(List<string> list)=>list.Where(x=>IsScope(x,2)).Select(x=>Parts(x)[1]).ToList();
        List<RuleData> Rules(IEnumerable<(string key,string group)> list)=>list.Where(x=>IsScope(x.key,2)).Select(x=>new RuleData{Signature=Sig(Parts(x.key)[1]),Group=x.group}).Where(x=>x.Signature!=null).ToList();
        var b=new BookLayout{Groups=Groups(s.knownGroups),GroupOrder=Groups(s.groupOrder),Collapsed=Groups(s.collapsedGroups),Rules=Rules(s.entryRules.Where(x=>x!=null).Select(x=>(x.signature,x.groupName))),EntryOrder=s.entryOrder.Where(x=>IsScope(x,3)).Select(x=>Parts(x)).Select(p=>new RuleData{Group=p[1],Signature=Sig(p[2])}).Where(x=>x.Signature!=null).ToList(),Sort=s.sortModeGroupNames.Zip(s.sortModeValues).Where(x=>IsScope(x.First,2)).Select(x=>new SortData{Group=Parts(x.First)[1],Mode=x.Second==1||x.Second==3?1:0}).ToList()};
        if(!legacy){b.Included=s.includedSignatures.Select(Sig).Where(x=>x!=null).ToList();b.Excluded=s.excludedSignatures.Select(Sig).Where(x=>x!=null).ToList();}return Validate(b);
    }
    public static void Apply(MagicBookSettings s,int id,BookLayout b){Validate(b);string scope=Scope(id);bool Scoped(string x)=>Parts(x) is var p&&p.Length>1&&p[0]==scope;bool Signed(string x)=>Unsign(x,out int owner,out _)&&id==owner;
        void ReplaceGroups(List<string> list,IEnumerable<string> groups){list.RemoveAll(x=>Scoped(x));list.AddRange(groups.Select(x=>Key(scope,x)));}
        ReplaceGroups(s.knownGroups,b.Groups);ReplaceGroups(s.groupOrder,b.GroupOrder);ReplaceGroups(s.collapsedGroups,b.Collapsed);
        s.entryRules.RemoveAll(x=>x!=null&&Scoped(x.signature));s.entryRules.AddRange(b.Rules.Select(x=>new MagicBookEntryRule{signature=Key(scope,Sign(id,x.Signature)),groupName=x.Group}));
        s.entryOrder.RemoveAll(x=>Scoped(x));s.entryOrder.AddRange(b.EntryOrder.Select(x=>Key(scope,x.Group,Sign(id,x.Signature))));
        for(int i=s.sortModeGroupNames.Count-1;i>=0;i--)if(Scoped(s.sortModeGroupNames[i])){s.sortModeGroupNames.RemoveAt(i);if(i<s.sortModeValues.Count)s.sortModeValues.RemoveAt(i);}
        foreach(var x in b.Sort){s.sortModeGroupNames.Add(Key(scope,x.Group));s.sortModeValues.Add(x.Mode);}
        s.includedSignatures.RemoveAll(x=>Signed(x));s.includedSignatures.AddRange(b.Included.Select(x=>Sign(id,x)));s.excludedSignatures.RemoveAll(x=>Signed(x));s.excludedSignatures.AddRange(b.Excluded.Select(x=>Sign(id,x)));s.NotifyChanged();
    }
    public static IEnumerable<int> CachedIds(MagicBookSettings s){var keys=s.knownGroups.Concat(s.groupOrder).Concat(s.collapsedGroups).Concat(s.entryOrder).Concat(s.sortModeGroupNames).Concat(s.entryRules.Where(x=>x!=null).Select(x=>x.signature));foreach(var k in keys){var p=Parts(k);if(p.Length>1&&Id(p[0],out int id))yield return id;}foreach(var k in s.includedSignatures.Concat(s.excludedSignatures))if(Unsign(k,out int id,out _))yield return id;}
}
