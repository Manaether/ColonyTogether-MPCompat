using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace MPCompat_Spirits;

internal static class QuestView
{
    internal static readonly Dictionary<int,VeilQuest> Cards=new();
    private static MethodInfo selected,dirty,deletable;
    private static FieldInfo quest;

    internal static void Install(Harmony h,Assembly core)
    {
        HarmonyMethod Hook(string name)=>new(typeof(QuestView),name);
        var vanilla=typeof(MainTabWindow_Quests);
        h.Patch(AccessTools.Method(core.GetType("ColonyTogether.ColonyQuestOverview",true),"Visible"),prefix:Hook(nameof(Visible)));
        h.Patch(AccessTools.Method(vanilla,"SortQuestsByTab"),transpiler:Hook(nameof(Include)));
        h.Patch(AccessTools.Method(vanilla,"DoSelectedQuestInfo"),prefix:Hook(nameof(VanillaDetails)));
        var lfs=AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a=>a.GetName().Name=="UIRethemedQuests");
        if(lfs==null) return;
        Type TypeOf(string name)=>lfs.GetType("UIRethemed.Quests."+name,true);
        var data=TypeOf("QuestData");
        var tab=TypeOf("QuestsTab");
        selected=AccessTools.PropertyGetter(tab,"Selected") ?? throw new MissingMemberException("Selected");
        quest=AccessTools.Field(TypeOf("QuestInfo"),"quest") ?? throw new MissingFieldException("quest");
        dirty=AccessTools.Method(data,"SetDirty");
        h.Patch(AccessTools.Method(TypeOf("DetailsPanel"),"Draw"),prefix:Hook(nameof(LfsDetails)));
        h.Patch(AccessTools.Method(TypeOf("QuestMenu"),"Open"),prefix:Hook(nameof(AllowAction)));
        foreach(string method in new[]{"Dismiss","FlipDismissed","SetDismissed"})
            h.Patch(AccessTools.Method(tab,method),prefix:Hook(nameof(AllowAction)));
        deletable=AccessTools.Method(tab,"DeletableShown");
        h.Patch(deletable,postfix:Hook(nameof(ExcludeCards)));
        h.Patch(AccessTools.Method(tab,"DeletableCount"),postfix:Hook(nameof(ExcludeCount)));
        h.Patch(AccessTools.Method(data,"Gather"),transpiler:Hook(nameof(Include)));
    }

    // Only decorate the two reads used for display. Other callers, including the
    // storyteller, quest sharing and saves, see the original list at all times.
    internal static IEnumerable<CodeInstruction> Include(IEnumerable<CodeInstruction> instructions)
    {
        var field=AccessTools.Field(typeof(QuestManager),"questsInDisplayOrder");
        int found=0;
        foreach(var instruction in instructions)
        {
            yield return instruction;
            if(!instruction.LoadsField(field)) continue;
            found++;
            yield return new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(QuestView),nameof(Decorate)));
        }
        if(found!=1) throw new InvalidOperationException("Quest display list changed");
    }

    private static List<Quest> Decorate(List<Quest> source)
    {
        if(Cards.Count==0 || !Tracker.CurrentView) return source;
        var copy=new List<Quest>(source);
        copy.AddRange(Cards.Values);
        return copy;
    }

    private static bool Visible(Quest __0,ref bool __result)
    {
        if(__0 is not VeilQuest card) return true;
        __result=Cards.ContainsValue(card) && Tracker.CurrentView;
        return false;
    }

    private static bool AllowAction(Quest __0) => __0 is not VeilQuest;
    private static void ExcludeCards(List<Quest> __result) => __result.RemoveAll(q=>q is VeilQuest);
    private static void ExcludeCount(ref int __result)
    {
        if(__result>0 && Cards.Values.Any(card=>card.Historical))
            __result=((List<Quest>)deletable.Invoke(null,null)).Count;
    }
    private static bool VanillaDetails(Rect __0,Quest ___selected) => Details(__0,___selected);
    private static bool LfsDetails(Rect __0) =>
        Cards.Count==0 || selected.Invoke(null,null) is not { } info || Details(__0,quest.GetValue(info) as Quest);

    private static bool Details(Rect rect,Quest q)
    {
        if(q is not VeilQuest card) return true;
        if(Cards.ContainsValue(card) && Tracker.CurrentView) card.Draw(rect);
        return false;
    }

    private static void Forget(int id)
    {
        if(!Cards.Remove(id,out var card)) return;
        card.hiddenInUI=true;
        card.Row=null;
        card.name=card.Status=string.Empty;
        card.description=string.Empty;
    }

    internal static void Clear()
    {
        if(Cards.Count==0) return;
        foreach(int id in Cards.Keys.ToArray()) Forget(id);
        dirty?.Invoke(null,null);
    }

    internal static void Apply(List<SpiritRow> rows,bool fr,int now)
    {
        bool changed=false;
        var ids=rows.Select(r=>r.Id).ToHashSet();
        foreach(int id in Cards.Keys.Where(id=>!ids.Contains(id)).ToArray())
        {
            Forget(id);
            changed=true;
        }
        foreach(var row in rows)
        {
            if(Cards.TryGetValue(row.Id,out var card))
            {
                if(card.Row==row && card.French==fr) continue;
                if(card.Historical && row.State!=Phase.Returned) Forget(row.Id);
            }
            if(Cards.TryGetValue(row.Id,out card)) card.Update(row,fr);
            else Cards.Add(row.Id,new VeilQuest(row,fr,now));
            changed=true;
        }
        if(changed) dirty?.Invoke(null,null);
    }
}
