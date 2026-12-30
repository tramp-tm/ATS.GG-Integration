using System;
using System.Collections.Generic;
using AtS.GGintegration.Game;
using Eremite.Characters.Villagers;
using Eremite.Controller;
using Eremite.Services;
using UnityEngine;

namespace AtS.GGintegration;

// The save owns only the villager ID and the timer. Transforms belong to this settlement.
internal sealed class GiantImpact(IStateService owner, int id) : ITemporaryVisual
{
    private VillagerState? _actor;
    private readonly GiantVisual _binding = new(id);
    private bool _finished;

    internal static Transform? Visual(Villager villager)
    {
        var view = villager.view;
        if (view == null || view.animator == null) return null;
        var visual = view.animator.transform;
        var root = villager.transform;
        return visual != null && root != null && visual != root && visual.IsChildOf(root) ? visual : null;
    }

    private static TargetAvailability Resolve(IStateService state, int target, out VillagerState? actor, out Transform? visual)
    {
        actor = null;
        visual = null;
        var services = GameController.Instance?.GameServices;
        if (services == null || !ReferenceEquals(services.StateService, state)) return TargetAvailability.Gone;
        var actors = state.Actors?.villagers;
        if (actors == null) return TargetAvailability.Waiting;
        foreach (var candidate in actors)
        {
            if (candidate == null || candidate.id != target) continue;
            if (!candidate.isAlive || actor != null) return TargetAvailability.Gone;
            actor = candidate;
        }
        if (actor == null) return TargetAvailability.Gone;
        var villagers = services.VillagersService?.Villagers;
        if (villagers == null || !villagers.TryGetValue(target, out var villager) || villager == null ||
            !ReferenceEquals(villager.state, actor)) return TargetAvailability.Waiting;
        visual = Visual(villager);
        return visual == null ? TargetAvailability.Waiting : TargetAvailability.Ready;
    }

    public static TargetAvailability Availability(IStateService owner, int? id) =>
        id.HasValue ? Resolve(owner, id.Value, out _, out _) : TargetAvailability.Gone;

#if TEMPORARY_EFFECTS_TEST
    public static int? Select(IStateService owner)
    {
        if (owner.Actors?.villagers is not { } actors) return null;
        var villagers = GameController.Instance?.GameServices?.VillagersService?.Villagers;
        if (villagers == null) return null;
        foreach (var actor in actors)
            if (actor != null && actor.isAlive && villagers.TryGetValue(actor.id, out var current) &&
                current != null && ReferenceEquals(current.state, actor) && Visual(current) != null)
                return actor.id;
        return null;
    }
#endif

    public void Apply() => BindVisual();
    public void Restore() => BindVisual();

    public void Refresh()
    {
        if (_finished) return;
        try
        {
            BindVisual();
        }
        catch (Exception ex)
        {
            Dispose();
            Plugin.LogError($"Temporary giant binding failed #{id}: {ex}");
        }
    }

    private void BindVisual()
    {
        var status = Resolve(owner, id, out var actor, out var visual);
        if (status == TargetAvailability.Gone || (_actor != null && actor != null && !ReferenceEquals(actor, _actor)))
        {
            Dispose();
            Plugin.LogDebug($"Temporary giant target gone #{id}");
            return;
        }
        _actor ??= actor;
        _binding.Bind(visual);
    }

    public void Remove() => Dispose();
    public void Dispose()
    {
        _finished = true;
        _actor = null;
        _binding.Detach();
    }
}

internal sealed class GiantVisual(int id, bool trace = true)
{
    private Transform? _visual;
    private Vector3 _original, _applied;

    public void Bind(Transform? visual)
    {
        if (_visual == visual) return;
        Detach();
        if (visual == null) return;
        _original = visual.localScale;
        _applied = _original * GiantsV1.Scale;
        _visual = visual;
        visual.localScale = _applied;
        if (trace) Plugin.LogDebug($"Temporary giant attached #{id}; scale={_original} -> {_applied}");
    }

    public void Detach()
    {
        var visual = _visual;
        _visual = null;
        if (visual == null) return;
        // A later scale change belongs to the game or another mod.
        var owned = visual.localScale.Equals(_applied);
        if (owned) visual.localScale = _original;
        if (trace) Plugin.LogDebug($"Temporary giant detached #{id}; restored={owned}");
    }
}

// One settlement timer; membership follows the live roster, not the roster at donation time.
internal sealed class GiantsImpact(IStateService owner) : ITemporaryVisual
{
    private readonly Dictionary<int, GiantVisual> _bindings = new();
    private readonly List<int> _departed = new();

    public float Speed(float value) => Modified(1, "movement", value, value * (1f + GiantsV1.MovementPercent / 100f));
    public int Capacity(int value) => Modified(2, "capacity", value,
        (int)Math.Min(int.MaxValue, value + ((long)value * GiantsV1.CapacityPercent + 99) / 100));
    public float Production(float value) => Modified(4, "production", value, value * (1f - GiantsV1.ProductionPenaltyPercent / 100f));

#if TEMPORARY_EFFECTS_TEST
    private int _reported;
#endif
    private T Modified<T>(int flag, string stat, T before, T after)
    {
#if TEMPORARY_EFFECTS_TEST
        if ((_reported & flag) == 0)
        {
            _reported |= flag;
            Plugin.LogInfo($"Temporary Giants {stat}: {before} -> {after}");
        }
#endif
        return after;
    }

    public void Apply() => Refresh();
    public void Restore() => Refresh();

    public void Refresh()
    {
        var services = GameController.Instance?.GameServices;
        if (services == null || !ReferenceEquals(services.StateService, owner) ||
            services.VillagersService?.Villagers is not { } villagers) return;

        var previous = _bindings.Count;
        foreach (var id in _bindings.Keys)
            if (!villagers.TryGetValue(id, out var current) || current == null || current.state is not { isAlive: true })
                _departed.Add(id);
        foreach (var id in _departed)
        {
            _bindings[id].Detach();
            _bindings.Remove(id);
        }
        _departed.Clear();
        foreach (var pair in villagers)
        {
            var villager = pair.Value;
            if (villager == null || villager.state is not { isAlive: true }) continue;
            if (!_bindings.TryGetValue(pair.Key, out var binding))
            {
                binding = new GiantVisual(pair.Key, trace: false);
                _bindings.Add(pair.Key, binding);
            }
            binding.Bind(GiantImpact.Visual(villager));
        }
        if (previous != _bindings.Count) Plugin.LogDebug($"Temporary Giants residents: {_bindings.Count}");
    }

    public void Remove() => Dispose();
    public void Dispose()
    {
        foreach (var binding in _bindings.Values) Plugin.TryRelease("giant visual", binding.Detach);
        _bindings.Clear();
        _departed.Clear();
    }
}
