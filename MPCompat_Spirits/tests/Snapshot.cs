using System.Collections;
using System.Reflection;
using System.Xml.Linq;
using MPCompat_Spirits;

// Optional read-only check. Never load a save in the game or serialize it back.
static class Snapshot
{
    internal static void Check(string path,Recovery request,Assembly core,Action<bool,string> check)
    {
        var game=XDocument.Load(path).Root.Element("game");
        var world=game.Element("world");
        int seed=(int)world.Element("info").Element("persistentRandomValue");
        var components=game.Element("components").Elements("li");
        var sites=components.Single(c=>(string)c.Attribute("Class")=="ColonyTogether.MultiplayerGameComponent")
            .Element("ctSettlements").Element("sites").Elements("li");
        var type=core.GetType("ColonyTogether.SettlementData",true);
        var registry=Activator.CreateInstance(type);
        var rows=(IList)type.GetField("Sites").GetValue(registry);
        var rowType=core.GetType("ColonyTogether.SettlementRecord",true);
        var retired=new List<int>();
        foreach(var site in sites)
        {
            var row=Activator.CreateInstance(rowType);
            foreach(var (key,field) in new[]{("id","Id"),("map","MapId"),("faction","FactionId")})
                rowType.GetField(field).SetValue(row,(int?)site.Element(key)??-1);
            foreach(var key in new[]{"Founded","Pending","Retired"})
                rowType.GetField(key).SetValue(row,bool.TryParse((string)site.Element(key.ToLowerInvariant()),out var flag) && flag);
            if((bool)rowType.GetField("Retired").GetValue(row)) retired.Add((int)rowType.GetField("FactionId").GetValue(row));
            rows.Add(row);
        }
        check(ColonyHomes.TryFindSite(registry,request.Expected.FactionId,out int id,out int map) &&
            game.Element("maps").Elements("li").Any(m=>(int?)m.Element("uniqueID")==map),"snapshot has one active site with a loaded map");
        check(retired.All(f=>!ColonyHomes.TryFindSite(registry,f,out _,out _)),
            $"all {retired.Count} retired snapshot sites rejected");
        var identity=request.Expected;
        var pawn=world.Element("worldPawns").Element("pawnsDead").Elements("li")
            .Single(p=>(string)p.Element("id")=="Human"+identity.PawnId);
        var health=pawn.Element("healthTracker");
        var condition=health.Element("hediffSet").Element("hediffs").Elements("li").Single(e=>(string)e.Element("def")=="REDS_Spirit");
        var gene=pawn.Element("genes").Descendants("li").Single(e=>(string)e.Element("def")=="REDS_Ectoplasm_Gene");
        var actual=new Death(identity.PawnId,int.Parse(pawn.Element("faction").Value.Split('_')[1]),
            (int)pawn.Element("despawnedTick"),(int)condition.Element("loadID"),(int)gene.Element("loadID"));
        check(request.Matches(seed,id,actual) && (string)health.Element("healthState")=="Dead" &&
            (int)pawn.Element("map")==-2 && (string)gene.Element("overriddenByGene")=="null",
            "snapshot matches private death identity, faction, world and gene");
        var spirits=components.Single(c=>(string)c.Attribute("Class")=="REDSpirit.GameComponent_SpiritPawns");
        check(!spirits.Element("innerContainer").Descendants("id").Any(x=>x.Value=="Human"+identity.PawnId),
            "pawn missing from snapshot return queue");
    }
}
