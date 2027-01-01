using System;
using System.Linq;
using UnityEngine;
using Verse;
using UIRethemed.Core;

namespace MPCompat_VehicleInteriorFramework;

// Keep LFS references out of field types, signatures and startup. Hosts and clients
// without the optional UI mod can load the same DLL and use the standard controls.
internal class CabinWidgets
{
    internal static CabinWidgets Create() => AppDomain.CurrentDomain.GetAssemblies()
        .Any(a => a.GetName().Name == "UIRethemedCore") ? new LfsCabinWidgets() : new CabinWidgets();

    internal virtual void Heading(Rect rect, string title) => Widgets.Label(rect, title.Truncate(rect.width));
    internal virtual bool Button(Rect rect, string label, bool primary = false) => Widgets.ButtonText(rect, label);

    protected static Rect ExpandBounds(Rect rect) => new(rect.x, rect.y, rect.width - 42, rect.height);
    protected static Rect TickBounds(Rect rect) => new(rect.xMax - 31, rect.y + 7, 24, 24);
    protected static string ExpandLabel(string label, bool expanded) => (expanded ? "−  " : "+  ") + label;

    internal virtual (bool Expand, bool Toggle) Section(Rect rect, CabinSection section, string label,
        bool expanded, int assigned, int total, string expandTip, string toggleTip)
    {
        var expand = ExpandBounds(rect);
        var tick = TickBounds(rect);
        TooltipHandler.TipRegion(expand, expandTip);
        bool clicked = Widgets.ButtonText(expand, ExpandLabel(label, expanded).Truncate(expand.width - 14));
        if (total == 0) return (clicked, false);
        TooltipHandler.TipRegion(tick, toggleTip);
        GUI.DrawTexture(tick, assigned == total ? Widgets.CheckboxOnTex :
            assigned > 0 ? Widgets.CheckboxPartialTex : Widgets.CheckboxOffTex);
        return (clicked, Widgets.ButtonInvisible(tick));
    }

    internal virtual bool Search(Rect rect, ref string input, string hint)
    {
        TooltipHandler.TipRegion(rect, hint);
        string previous = input;
        input = Widgets.TextField(rect, input);
        return previous != input;
    }

    internal virtual Rect Begin(Rect outer, ref Vector2 scroll, float height)
    {
        var view = new Rect(0, 0, outer.width - 20, height);
        Widgets.BeginScrollView(outer, ref scroll, view);
        return view;
    }

    internal virtual void End() => Widgets.EndScrollView();

    internal virtual bool Row(Rect rect, CabinRow row, bool on, int index)
    {
        if (index % 2 == 0) Widgets.DrawLightHighlight(rect);
        Widgets.CheckboxLabeled(rect, row.Name.Truncate(rect.width - 40), ref on);
        return on;
    }
}

internal sealed class LfsCabinWidgets : CabinWidgets
{
    internal override void Heading(Rect rect, string title) =>
        Theme.LabelTruncated(rect, title, TextAnchor.MiddleLeft, Theme.TextBright, GameFont.Medium);

    internal override bool Button(Rect rect, string label, bool primary = false) =>
        CoreWidgets.Button(rect, label, accent: primary ? Theme.TitleAccent : null, raised: primary);

    internal override (bool Expand, bool Toggle) Section(Rect rect, CabinSection section, string label,
        bool expanded, int assigned, int total, string expandTip, string toggleTip)
    {
        var expand = ExpandBounds(rect);
        bool on = total > 0 && assigned == total;
        CoreWidgets.Card(rect, on, Theme.TitleAccent);
        TooltipHandler.TipRegion(expand, expandTip);
        float inset = 8;
        if (section.Race != null)
        {
            Widgets.ThingIcon(new Rect(expand.x + 6, expand.y + 4, 30, 30), section.Race);
            inset = 42;
        }
        Theme.LabelTruncated(new Rect(expand.x + inset, expand.y, expand.width - inset, expand.height),
            ExpandLabel(label, expanded), TextAnchor.MiddleLeft, section.Race == null ? Theme.TitleAccent : Theme.TextBright);
        bool? next = CoreWidgets.Tick(TickBounds(rect), section, on, Theme.TitleAccent,
            enabled: total > 0, partial: assigned > 0 && !on, tip: total > 0 ? toggleTip : null);
        return (Widgets.ButtonInvisible(expand), next.HasValue && next.Value != on);
    }

    internal override bool Search(Rect rect, ref string input, string hint)
    {
        SearchField.StopOnClickAway();
        return SearchField.Draw(rect, ref input, "AE_VIF_CabinSearch", hint);
    }

    internal override Rect Begin(Rect outer, ref Vector2 scroll, float height) =>
        Theme.BeginScroll(outer, ref scroll, height);

    internal override void End() => Theme.EndScroll();

    internal override bool Row(Rect rect, CabinRow row, bool on, int index)
    {
        CoreWidgets.Card(rect, on, Theme.TitleAccent);
        if (row.Pawn is { Destroyed: false, Dead: false } pawn)
            CoreWidgets.Portrait(new Rect(rect.x + 5, rect.y + 3, 32, 32), pawn);
        Theme.LabelTruncated(new Rect(rect.x + 45, rect.y, rect.width - 84, rect.height),
            row.Name, TextAnchor.MiddleLeft, Theme.TextBright);
        bool? tick = CoreWidgets.Tick(TickBounds(rect), this, on, Theme.TitleAccent);
        return tick ?? (Widgets.ButtonInvisible(new Rect(rect.x, rect.y, rect.width - 36, rect.height)) ? !on : on);
    }
}
