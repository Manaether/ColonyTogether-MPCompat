using System;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace MPCompat_Spirits;

// A presentation object only. Never Accept, End, generate an ID, or register it
// with QuestManager. CT treats detached initiallyAccepted quests as board offers.
internal sealed class VeilQuest : Quest
{
    internal SpiritRow Row;
    internal Vector2 Scroll;
    internal string Status;
    internal bool French;

    internal VeilQuest(SpiritRow row,bool fr,int now)
    {
        id=-row.Id;
        acceptanceTick=appearanceTick=Math.Max(0,now);
        Update(row,fr);
    }

    internal void Update(SpiritRow row,bool fr)
    {
        Row=row;
        French=fr;
        name=(fr ? "Au-delà du voile — " : "Beyond the Veil — ")+row.Name;
        if(row.State==Phase.Returned)
        {
            AccessTools.Field(typeof(Quest),"ended").SetValue(this,true);
            AccessTools.Field(typeof(Quest),"endOutcome").SetValue(this,QuestEndOutcome.Success);
            AccessTools.Field(typeof(Quest),"cleanedUp").SetValue(this,true);
            cleanupTick=row.ReturnedAt;
            Status=fr ? "De retour à la colonie" : "Back at the colony";
            description=fr ? $"Sous la lune des esprits, {row.Name} a franchi le voile. Les rêves ont laissé place aux voix familières de la colonie." :
                $"Under the Spirit Moon, {row.Name} crossed the veil. The familiar voices of the colony are more than a dream once again.";
            return;
        }
        var who=row.Name;
        string story=row.Elysian
            ? (fr ? $"Quand son enveloppe corporelle s’est brisée, {who} a regagné sa dimension de poche. Là-bas, cet esprit élyséen rêve encore de la colonie." :
                $"When {who}’s corporeal form shattered, the Elysian Spirit slipped back into a pocket dimension. There, {who} still dreams of the colony.")
            : (fr ? $"L’esprit de {who} attend au-delà du voile." : $"{who} waits beyond the veil.");
        description=story+"\n\n"+(fr ?
            "La nuit, quand la lune perce les nuages étranges, un esprit peut retrouver le chemin de sa colonie. Si plusieurs peuvent traverser, le hasard décide lequel revient. Les autres attendront la prochaine lune." :
            "At night, moonlight can pierce the Eerie Clouds and guide one Spirit home. If several can cross, chance decides who returns. The others must wait for another Spirit Moon.");
        string time=TimeLeft(row.Left,fr);
        Status=row.State switch {
            Phase.Gathering => fr ? $"Prochaine lune des esprits dans {time}" : $"Next Spirit Moon due in {time}",
            Phase.Cooldown => fr ? $"La lune reprend ses forces. Encore {time}." : $"The moon is gathering strength again. {time} remaining.",
            Phase.Daylight => fr ? "La lune est prête. La nuit doit tomber sur la colonie." : "The moon is ready. Waiting for night at the colony.",
            Phase.Home => fr ? "En attente de la carte de la colonie." : "Waiting for the colony’s home map.",
            Phase.Blocked => fr ? "Aucune entrée accessible. Dégagez un passage au bord de la carte." : "No way in. Clear a path at the edge of the home map.",
            _ => fr ? "La lune est prête. L’esprit cherche un passage." : "The moon is ready. The Spirit seeks a way through."
        };
    }

    private static string TimeLeft(int ticks,bool fr)
    {
        int minutes=(int)Math.Ceiling(ticks*1440d/60000);
        int hours=minutes/60;
        return hours>=24 ? $"{hours/24} {(fr ? "j" : "d")} {hours%24} h {minutes%60} min" :
            hours>0 ? $"{hours} h {minutes%60} min" : $"{minutes} min";
    }

    internal void Draw(Rect rect)
    {
        Widgets.DrawMenuSection(rect);
        var outer=rect.ContractedBy(14f);
        float width=outer.width-18f;
        if(width<48 || outer.height<48) return;
        var font=Text.Font;
        try
        {
            Text.Font=GameFont.Medium;
            float title=Text.CalcHeight(name,width);
            Text.Font=GameFont.Small;
            var text=description.ToString();
            float body=Text.CalcHeight(text,width)+6f;
            string label=Status;
            if(Row.State==Phase.Gathering) label+=$"   ·   {Math.Floor(Row.Progress*100)}%";
            float status=Text.CalcHeight(label,width)+6f;
            float y=title+16f;
            Widgets.BeginScrollView(outer,ref Scroll,new Rect(0,0,width,y+status+body+46f));
            try
            {
                Text.Font=GameFont.Medium;
                Widgets.Label(new Rect(0,0,width,title+4f),name);
                Text.Font=GameFont.Small;
                Widgets.Label(new Rect(0,y,width,status),label);
                y+=status+4f;
                Widgets.DrawBoxSolid(new Rect(0,y,width,10),new Color(.12f,.16f,.21f));
                Widgets.DrawBoxSolid(new Rect(0,y,width*Row.Progress,10),new Color(.47f,.78f,.89f));
                Widgets.Label(new Rect(0,y+28f,width,body),text);
            }
            finally { Widgets.EndScrollView(); }
        }
        finally { Text.Font=font; }
    }
}
