using System;
using System.Collections.Generic;
using AtS.GGintegration.Game;
using Eremite.Services;

namespace AtS.GGintegration;

internal enum StrikeDuty
{
    Production, Construction, Materials, Harvest, Return, Field, Pickup, Delivery, Fuel, Blight, Investigation, Break,
    ExportPickup, ExportDelivery, Ingredients, Crowd, Everyone
}

// Membership is a snapshot, not a query rerun when the population changes.
internal sealed class StrikeImpact(IStateService owner) : ITemporaryVisual, ITimerContext
{
    private readonly List<StrikeWorker> _workers = [];
    private readonly HashSet<int> _departed = [];
    public int ContextId { private get; set; }
    public bool Finished { get; private set; }
    public int Participants => _workers.Count;
    public int Population => StrikeWorker.PopulationSize(owner);
    public string? DecorationName => _workers.Count == 0 ? null : _workers[0].DecorationName;
#if TEMPORARY_EFFECTS_TEST
    public string? WorkerName
    {
        get
        {
            if (_workers.Count == 0) return null;
            if (_workers.Count == 1 && !_workers[0].Pending) return _workers[0].Name;
            var active = 0;
            foreach (var worker in _workers) if (!worker.Pending) active++;
            return $"{active} из {_workers.Count}";
        }
    }
#endif

    public static List<StrikeWorker>? Select(IStateService owner, StrikeDuty duty, Func<int, int> draw)
    {
        var candidates = StrikeWorker.Candidates(owner, duty);
        var ids = new HashSet<int>();
        candidates.RemoveAll(w => !ids.Add(w.Id));
        if (candidates.Count == 0) return null;
        if (duty is StrikeDuty.Crowd or StrikeDuty.Everyone)
        {
            var percent = duty == StrikeDuty.Everyone ? 100 : 50 + draw(51);
            var count = (candidates.Count * percent + 99) / 100;
            for (var i = 0; i < count; i++)
            {
                var j = i + draw(candidates.Count - i);
                (candidates[i], candidates[j]) = (candidates[j], candidates[i]);
            }
#if TEMPORARY_EFFECTS_TEST
            Plugin.LogInfo($"[StrikeTrace] draw={percent}% selected={count} eligible={candidates.Count}");
#endif
            candidates.RemoveRange(count, candidates.Count - count);
        }
        return StrikeWorker.Place(candidates) ? candidates : null;
    }

    // No participant may be interrupted before the common timer is confirmed.
    public void Apply() { }

    // Called after timer binding, never on settlement teardown. Only our two v1 keys belong here.
    public static void Reconcile(IStateService state, int? active)
    {
        if (state.Actors?.villagers is not { } residents) return;
        foreach (var resident in residents)
        {
            if (resident.tasksStringStates is not { } fields) continue;
            if (fields.ContainsKey(StrikeState.Key) && (active == null ||
                StrikeState.Read(fields, resident.id, state.HookedEffects)?.ContextId != active)) fields.Remove(StrikeState.Key);
            if (fields.ContainsKey(StrikeState.ExcludedKey) && (active == null ||
                !StrikeState.Excluded(fields, active.Value, resident.id))) fields.Remove(StrikeState.ExcludedKey);
        }
    }

    public void Restore()
    {
        if (Finished || _workers.Count != 0) return;
        _workers.AddRange(StrikeWorker.Restore(owner, ContextId));
        foreach (var resident in owner.Actors.villagers)
            if (StrikeState.Excluded(resident.tasksStringStates, ContextId, resident.id)) _departed.Add(resident.id);
        Finished = _workers.Count == 0;
#if TEMPORARY_EFFECTS_TEST
        Plugin.LogInfo($"[StrikeTrace] restored context={ContextId} participants={_workers.Count}");
#endif
    }

    public void Begin(List<StrikeWorker> workers)
    {
        if (Finished || _workers.Count != 0) return;
        _workers.AddRange(workers);
        UpdateWorkers(true);
    }

    public void Refresh() => UpdateWorkers(false);

    public int Recruit()
    {
        if (Finished || _workers.Count == 0) return 0;
        var ids = new HashSet<int>(_departed);
        foreach (var member in _workers) ids.Add(member.Id);
        var additions = StrikeWorker.Candidates(owner, StrikeDuty.Everyone);
        additions.RemoveAll(w => !ids.Add(w.Id));
        if (additions.Count == 0) return 0;
        var first = _workers.Count;
        _workers[0].ShareRally(additions);
        _workers.AddRange(additions);
        UpdateWorkers(true, first);
        return _workers.Count - first;
    }

    private void UpdateWorkers(bool start, int first = 0)
    {
        if (Finished) return;
        var previous = _departed.Count;
        for (var i = _workers.Count - 1; i >= first; i--)
        {
            var worker = _workers[i];
            try
            {
                if (start ? worker.Start(ContextId) : worker.RefreshSite()) continue;
            }
            catch (Exception ex) { Plugin.LogError($"Strike #{ContextId} worker {worker.Id}: {ex}"); }
            if (!start) _departed.Add(worker.Id);
            Release(i);
        }
        if (_departed.Count != previous)
            foreach (var resident in owner.Actors.villagers)
                if (_departed.Contains(resident.id) && resident.tasksStringStates is { } fields)
                    fields[StrikeState.ExcludedKey] = StrikeState.Identity(ContextId, resident.id);
        Finished = _workers.Count == 0;
    }

    private void Release(int index)
    {
        var worker = _workers[index];
        _workers.RemoveAt(index);
        try { worker.Stop(); }
        catch (Exception ex) { Plugin.LogError($"Strike #{ContextId} release {worker.Id}: {ex}"); }
#if TEMPORARY_EFFECTS_TEST
        Plugin.LogInfo($"[StrikeTrace] removed context={ContextId} id={worker.Id} pending={worker.Pending} remaining={_workers.Count}");
#endif
    }

    public void Remove()
    {
        Finished = true;
        // StopCurrentTask can synchronously rebuild behaviour. No marker may reattach then.
        foreach (var worker in _workers)
        {
            try { worker.Disarm(); }
            catch (Exception ex) { Plugin.LogError($"Strike #{ContextId} disarm {worker.Id}: {ex}"); }
        }
        while (_workers.Count != 0) Release(_workers.Count - 1);
        if (_departed.Count != 0)
            foreach (var resident in owner.Actors.villagers)
                if (StrikeState.Excluded(resident.tasksStringStates, ContextId, resident.id))
                    resident.tasksStringStates.Remove(StrikeState.ExcludedKey);
    }

    // Settlement teardown must not change the saved task or marker.
    public void Dispose() => _workers.Clear();
}
