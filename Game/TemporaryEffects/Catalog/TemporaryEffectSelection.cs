using System;
using System.Collections.Generic;

namespace AtS.GGintegration.Game;

internal static class TemporaryEffectSelection
{
    public static TemporaryEffectEntry? Pick(TemporaryEffectCatalog catalog, EffectCategory category,
        Func<TemporaryEffectEntry, bool> eligible, Func<double> draw)
    {
        if (category is not (EffectCategory.Buff or EffectCategory.Debuff or EffectCategory.Mixed)) return null;
        var pool = new List<TemporaryEffectEntry>();
        double largest = 0;
        foreach (var entry in catalog.Entries)
        {
            if (!entry.Random || entry.Category != category || catalog.Current(entry.Definition.Id) != entry ||
                !eligible(entry)) continue;
            pool.Add(entry);
            largest = Math.Max(largest, entry.Weight);
        }
        if (pool.Count == 0) return null;
        if (pool.Count == 1) return pool[0];

        // Scale before summation so even several double.MaxValue weights stay finite.
        double total = 0;
        foreach (var entry in pool) total += entry.Weight / largest;
        var roll = draw();
        if (!(roll >= 0 && roll < 1)) return null;
        double end = 0;
        foreach (var entry in pool)
        {
            end += entry.Weight / largest;
            if (roll < end / total) return entry;
        }
        return null;
    }
}
