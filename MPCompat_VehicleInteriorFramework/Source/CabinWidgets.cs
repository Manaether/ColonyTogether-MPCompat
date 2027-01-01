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

    internal virtual bool Filter(Rect rect, string label, bool on, string tip)
    {
        TooltipHandler.TipRegion(rect, tip);
        bool next = on;
        Widgets.CheckboxLabeled(rect, label, ref next);
        return next != on;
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

    internal override bool Filter(Rect rect, string label, bool on, string tip) =>
        CoreWidgets.Toggle(rect, label, on, Theme.TitleAccent, tip, GameFont.Small);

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
            CoreWidgets.Portrait(new Rect(5, rect.y + 3, 32, 32), pawn);
        Theme.LabelTruncated(new Rect(45, rect.y, rect.width - 84, rect.height),
            row.Name, TextAnchor.MiddleLeft, Theme.TextBright);
        bool? tick = CoreWidgets.Tick(new Rect(rect.width - 31, rect.y + 7, 24, 24), this, on, Theme.TitleAccent);
        return tick ?? (Widgets.ButtonInvisible(new Rect(0, rect.y, rect.width - 36, rect.height)) ? !on : on);
    }
}
