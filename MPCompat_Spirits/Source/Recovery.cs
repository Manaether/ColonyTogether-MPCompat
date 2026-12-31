using System;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MPCompat_Spirits;

// A missing reference has no identity. Only a specific, independently verified
// death can be recovered from a save made before the hooks were installed.
internal readonly record struct Death(int PawnId, int FactionId, int Despawned, int ConditionId, int GeneId)
{
    internal static Death? Identify(Pawn pawn)
    {
        if (pawn == null || pawn.Discarded || !pawn.Dead || pawn.Spawned ||
            pawn.Faction?.def?.isPlayer != true || pawn.Faction.deactivated ||
            pawn.RaceProps?.Humanlike != true || pawn.genes == null) return null;
        var spirit = pawn.health.hediffSet.hediffs.FirstOrDefault(h => h.def.defName == "REDS_Spirit");
        var gene = pawn.genes.GenesListForReading.FirstOrDefault(g => g.def.defName == "REDS_Ectoplasm_Gene" && g.Active);
        if (spirit == null || gene == null) return null;
        return new(pawn.thingIDNumber,pawn.Faction.loadID,pawn.TickDeSpawned,spirit.loadID,gene.loadID);
    }
}

internal sealed record Recovery(int World, int Site, Death Expected)
{
    internal bool Matches(int world, int site, Death actual) =>
        World != 0 && Site > 0 && World == world && Site == site && Expected == actual;

    internal static bool CanProcess(bool session, bool host, bool playing) => session && host && playing;

    internal static Recovery Parse(string xml)
    {
        using var reader = XmlReader.Create(new StringReader(xml),
            new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit, MaxCharactersInDocument=2048, XmlResolver=null });
        var root = XElement.Load(reader);
        if (root.Name != "SpiritRecovery" || root.HasElements || root.Attributes().Count()!=7) return null;
        int Read(string key) => (int?)root.Attribute(key) ?? 0;
        var key = new Death(Read("pawn"),Read("faction"),Read("despawned"),Read("condition"),Read("gene"));
        int world = Read("world"), site = Read("site");
        if (world == 0 || site <= 0 || key.PawnId <= 0 || key.FactionId <= 0 || key.Despawned <= 0 ||
            key.ConditionId <= 0 || key.GeneId <= 0) return null;
        return new(world,site,key);
    }

    internal static Recovery Local()
    {
        // Outside Config and the mod directory, so the server ticket never
        // enters the shared settings profile or the workshop package.
        var root = (string)AccessTools.PropertyGetter(typeof(GenFilePaths),"SaveDataFolderPath").Invoke(null,null);
        var path = Path.Combine(root,"MPCompat_Spirits","Recovery.xml");
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > 2048) throw new InvalidDataException("Oversized recovery request");
        return Parse(File.ReadAllText(path)) ?? throw new InvalidDataException("Invalid recovery request");
    }
}
