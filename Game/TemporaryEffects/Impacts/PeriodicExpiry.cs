using System;
using System.Collections.Generic;
using System.Reflection;
using Eremite.Model;
using Eremite.Model.Effects;
using Eremite.Model.State;
using Eremite.Services;

namespace AtS.GGintegration.Game;

internal static class PeriodicExpiry
{
    private const float GraceSeconds = 1f;

    // Called only on natural expiry, immediately before the child removes its schedule.
    // Use the deadline, not the frame time: delayed cleanup must not widen the window.
    internal static void Finish(StorageService storage, EffectsState state, EffectModel child, int contextId, float deadline)
    {
        List<TimedGoodsEffectState> records;
        string method;
        switch (child)
        {
            case GoodsPerMinEffectModel:
                records = state.goodsPerMin;
                method = "UpdateGoodsToAdd";
                break;
            case WaterPerMinEffectModel:
                records = state.waterPerMinute;
                method = "UpdateWaterToAdd";
                break;
            case RemoveGoodsInTimeEffectModel:
                records = state.goodsToRemove;
                method = "UpdateGoodsToRemove";
                break;
            default: return;
        }

        var record = records.Find(r => r.contextId == contextId && r.model == child.Name);
        if (record == null || !(record.nextTick <= deadline + GraceSeconds)) return;

        // Never run the whole storage update: it would also process unrelated schedules.
        var tick = typeof(StorageService).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic,
            null, [typeof(TimedGoodsEffectState)], null) ?? throw new MissingMethodException(nameof(StorageService), method);
        tick.Invoke(storage, [record]);
    }
}
