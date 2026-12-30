using System;
using System.Collections.Generic;
using Eremite.Model.Effects;
using Eremite.Services;

namespace AtS.GGintegration.Game;

internal interface ITimerContext
{
    int ContextId { set; }
}

internal interface ITemporaryVisual : ITemporaryImpact
{
    void Refresh();
}

internal enum RemovalState { Active, Removing, Confirmed, Partial }

internal interface IGroupedRemoval
{
    void RemoveTracked(RemovalProgress progress);
}

// A throwing native call may already have mutated the aggregate. Never retry it.
internal sealed class RemovalProgress
{
    public RemovalState[] Children { get; private set; } = [];

    public void Undo(int count, Action<int> remove)
    {
        Children = new RemovalState[count];
        List<Exception>? errors = null;
        for (var i = count - 1; i >= 0; i--)
        {
            Children[i] = RemovalState.Removing;
            try
            {
                remove(i);
                Children[i] = RemovalState.Confirmed;
            }
            catch (Exception ex)
            {
                Children[i] = RemovalState.Partial;
                (errors ??= new()).Add(new InvalidOperationException($"Unconfirmed removal child {i}", ex));
            }
        }
        if (errors != null) throw new AggregateException(errors);
    }
}

internal sealed class TemporaryEffectInstance(IStateService owner, TemporaryEffectDefinition definition,
    int contextId, int? targetId, ITemporaryImpact impact)
{
    public IStateService Owner { get; } = owner;
    public (string Name, int ContextId) Key { get; } = (definition.Name, contextId);
    public int? TargetId { get; } = targetId;
    public ITemporaryImpact Impact { get; } = impact;
    public RemovalState Removal { get; private set; }
    public RemovalProgress Progress { get; } = new();
    public bool PendingRemoval => Removal != RemovalState.Active;
    public bool RefreshFailed { get; set; }

    public void MarkPartial() => Removal = RemovalState.Partial;

    public void BeginRemoval(Action<RemovalProgress>? extra)
    {
        Removal = RemovalState.Removing;
        try
        {
            if (Impact is IGroupedRemoval grouped) grouped.RemoveTracked(Progress);
            else Impact.Remove();
            extra?.Invoke(Progress);
            Removal = RemovalState.Confirmed;
        }
        catch
        {
            MarkPartial();
            throw;
        }
    }
}

// Settlement-local bindings only. The game owns time and queue processing.
internal sealed class TemporaryEffects : IDisposable
{
    private readonly IStateService _owner;
    private readonly Dictionary<string, TemporaryEffectDefinition> _models = new(StringComparer.Ordinal);
    private readonly Dictionary<(string, int), TemporaryEffectInstance> _instances = new();
    private bool _disposed;

    public TemporaryEffects(IStateService owner, params TemporaryEffectDefinition[] models)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        foreach (var model in models) _models.Add(model.Name, model);
    }

    public IStateService Owner => _owner;
    internal IEnumerable<TemporaryEffectInstance> Bindings => _instances.Values;
    internal bool Starting { get; set; }

    public TemporaryEffectInstance? Active(string name)
    {
        foreach (var instance in _instances.Values)
            if (!instance.PendingRemoval && instance.Key.Name == name) return instance;
        return null;
    }

    public void RefreshVisuals(Func<bool> current, Action<string> report)
    {
        foreach (var instance in _instances.Values)
        {
            if (instance.PendingRemoval || instance.Impact is not ITemporaryVisual visual) continue;
            if (!current()) return;
            try
            {
                visual.Refresh();
                instance.RefreshFailed = false;
            }
            catch (Exception ex)
            {
                if (!instance.RefreshFailed) report($"Temporary refresh {instance.Key}: {ex}");
                instance.RefreshFailed = true;
            }
        }
    }

    public TemporaryEffectInstance? Find(string name, int id) =>
        _instances.TryGetValue((name, id), out var instance) ? instance : null;

    public TemporaryEffectInstance? Reserve(string name, EffectContextType context, int? targetId, Func<int, bool> busy)
    {
        if (_disposed || !_models.TryGetValue(name, out var model) || !model.CanStart ||
            !model.CanApply(_owner, context, targetId))
            return null;

        var id = targetId ?? _owner.GetUniqueId();
        if (_instances.ContainsKey((name, id)) || busy(id)) return null;
        return Bind(model, id, targetId);
    }

    public TemporaryEffectInstance? Restore(string name, EffectContextType context, int contextId) =>
        Restore(name, context, contextId, out _);

    public TemporaryEffectInstance? Restore(string name, EffectContextType context, int contextId, out bool waiting)
    {
        waiting = false;
        if (_disposed || !_models.TryGetValue(name, out var model) || model.Context != context) return null;
        if (_instances.TryGetValue((name, contextId), out var existing))
            return existing.PendingRemoval ? null : existing;

        int? targetId = model.Independent ? null : contextId;
        var availability = model.Availability(_owner, targetId);
        waiting = availability == TargetAvailability.Waiting;
        if (availability != TargetAvailability.Ready) return null;
        var instance = Bind(model, contextId, targetId);
        try
        {
            instance.Impact.Restore();
            return instance;
        }
        catch
        {
            Release(instance);
            throw;
        }
    }

    private TemporaryEffectInstance Bind(TemporaryEffectDefinition model, int id, int? targetId)
    {
        var instance = new TemporaryEffectInstance(_owner, model, id, targetId, model.Create(_owner, targetId));
        if (instance.Impact is ITimerContext timed) timed.ContextId = id;
        _instances.Add(instance.Key, instance);
        return instance;
    }

    private bool Owns(TemporaryEffectInstance instance) =>
        !_disposed && _instances.TryGetValue(instance.Key, out var current) && current == instance;

    public bool Remove(TemporaryEffectInstance instance, Action<RemovalProgress>? extra = null)
    {
        if (!Owns(instance) || instance.PendingRemoval) return false;
        instance.BeginRemoval(extra);
        return true;
    }

    // Release the key only after the game finishes processing toRemove.
    public bool CompleteRemoval(TemporaryEffectInstance instance)
    {
        if (!Owns(instance) || instance.Removal is not (RemovalState.Confirmed or RemovalState.Partial)) return false;
        Release(instance);
        return true;
    }

    public void Release(TemporaryEffectInstance instance)
    {
        if (!Owns(instance)) return;
        _instances.Remove(instance.Key);
        instance.Impact.Dispose();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        List<Exception>? errors = null;
        foreach (var instance in _instances.Values)
        {
            try { instance.Impact.Dispose(); }
            catch (Exception ex)
            {
                (errors ??= new()).Add(new InvalidOperationException($"Temporary dispose {instance.Key}", ex));
            }
        }
        _instances.Clear();
        if (errors != null) throw new AggregateException(errors);
    }
}
