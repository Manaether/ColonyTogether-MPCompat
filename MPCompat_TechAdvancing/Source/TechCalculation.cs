using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace MPCompat_TechAdvancing
{
    // Pure count-to-level arithmetic matching the configured strict percentage
    // threshold and first-incomplete-era rule. Levels 0..7 match RimWorld 1.7.
    public static class TechCalculation
    {
        public static TechLevel RuleA(int[] total, int[] finished, int increment)
        {
            int highest = 0, firstIncomplete = -1;
            for (int i = 0; i < 8; ++i)
            {
                if (total[i] > 0) highest = i;
                if (firstIncomplete < 0 && total[i] > finished[i]) firstIncomplete = i;
            }
            return Clamp((firstIncomplete < 0 ? highest + 1 : firstIncomplete) - 1 + increment);
        }
        public static TechLevel RuleB(int[] total, int[] finished, int increment, int percentage)
        {
            int highest = 0;
            for (int i = 0; i < 8; ++i)
                if (total[i] > 0 && (float)finished[i] / total[i] > percentage / 100f) highest = i;
            return Clamp(highest + increment);
        }
        public static TechLevel Base(TechLevel original, int setting) =>
            setting == 1 ? original : setting == 0 ? TechLevel.Neolithic : TechLevel.Industrial;
        public static TechLevel Level(TechLevel baseline, TechLevel a, TechLevel b, bool needsColonists, bool hasColonists)
        {
            int level = Math.Max((int)baseline, Math.Max((int)a, (int)b));
            return Clamp(needsColonists && !hasColonists ? Math.Min(level, (int)TechLevel.Medieval) : level);
        }
        public static TechLevel Clamp(int i) => (TechLevel)Math.Clamp(i, 0, 7);
        public static bool NeedsTechprints(ResearchProjectDef project, HashSet<ResearchProjectDef> seen)
        {
            if (project == null || !seen.Add(project)) return false;
            if (project.techprintCount > 0) return true;
            if (project.prerequisites != null)
                foreach (var prerequisite in project.prerequisites)
                    if (NeedsTechprints(prerequisite, seen)) return true;
            if (project.hiddenPrerequisites != null)
                foreach (var prerequisite in project.hiddenPrerequisites)
                    if (NeedsTechprints(prerequisite, seen)) return true;
            return false;
        }
    }
}