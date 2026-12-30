using System;
using System.Collections.Generic;
using System.Globalization;
using Eremite.Model.Effects;

namespace AtS.GGintegration.Game;

internal enum StrikePhase { Pending = 0, Moving = 1, Gathered = 2 }

internal sealed class StrikeState(int contextId, int villagerId, bool hearth, int targetId, float x, float z, StrikePhase phase)
{
    public int ContextId { get; } = contextId;
    public int VillagerId { get; } = villagerId;
    public bool Hearth { get; } = hearth;
    public int TargetId { get; } = targetId;
    public float X { get; } = x;
    public float Z { get; } = z;
    public StrikePhase Phase { get; } = phase;

    public const string Key = "ATS.GG-Integration.Strike.v1";
    public const string ExcludedKey = Key + ".Excluded";

    public static string Identity(int context, int actor) => FormattableString.Invariant($"{context}:{actor}:");

    public static bool Excluded(Dictionary<string, string>? fields, int context, int actor) =>
        fields != null && fields.TryGetValue(ExcludedKey, out var value) && value == Identity(context, actor);

    // The point and phase may change independently of the worker. Avoid decoding every frame.
    private readonly string _identity = Identity(contextId, villagerId);

    public bool Owns(Dictionary<string, string>? fields) => fields != null &&
        fields.TryGetValue(Key, out var value) && value?.StartsWith(_identity, StringComparison.Ordinal) == true;

    // Stored in ActorState.tasksStringStates. Pending does not own the current IdleWalk yet.
    public void Save(Dictionary<string, string> fields)
    {
        if (!Valid()) throw new InvalidOperationException("Invalid strike participant");
        fields[Key] = FormattableString.Invariant($"{ContextId}:{VillagerId}:{(Hearth ? 1 : 0)}:{TargetId}:{X:G9}:{Z:G9}:{(int)Phase}");
    }

    public void Remove(Dictionary<string, string> fields)
    {
        if (Decode(fields) is { } entry && entry.ContextId == ContextId && entry.VillagerId == VillagerId)
            fields.Remove(Key);
    }

    public static StrikeState? Read(Dictionary<string, string>? fields, int actorId, GameHookedEffectsState? timers)
    {
        var entry = Decode(fields);
        return entry != null && entry.VillagerId == actorId && !Excluded(fields, entry.ContextId, actorId) &&
            entry.Remaining(timers) != null ? entry : null;
    }

    public int? Remaining(GameHookedEffectsState? timers)
    {
        if (timers is not { activeEffects: not null, toAdd: not null, toRemove: not null }) return null;
        var timer = TemporaryEffectModel.FindTimer(timers, Key, ContextId, EffectContextType.ParentEffect, Key);
        if (timer == null) return null;
        const int seconds = TemporaryEffectCatalog.DurationSeconds;
        if (timer.hooks == null) return timers.toAdd.Contains(timer) ? seconds : null;
        return timer.hooks.Length == 1 && timer.hooks[0] is { } hook && hook.type == TimeHook.Type &&
            hook.currentFloatAmount is >= 0 and < seconds ? seconds - (int)hook.currentFloatAmount : null;
    }

    private static readonly GameTimePassedHook TimeHook = new();

    private bool Valid() => ContextId > 0 && VillagerId > 0 && TargetId > 0 &&
        Phase is StrikePhase.Pending or StrikePhase.Moving or StrikePhase.Gathered &&
        !float.IsInfinity(X) && !float.IsNaN(X) && !float.IsInfinity(Z) && !float.IsNaN(Z);

    private static StrikeState? Decode(Dictionary<string, string>? fields)
    {
        if (fields == null || !fields.TryGetValue(Key, out var value) || value is not { Length: > 0 and <= 128 }) return null;
        var parts = value.Split(':');
        var culture = CultureInfo.InvariantCulture;
        if (parts.Length != 7 || !int.TryParse(parts[0], NumberStyles.None, culture, out var context) ||
            !int.TryParse(parts[1], NumberStyles.None, culture, out var actor) || parts[2] is not ("0" or "1") ||
            !int.TryParse(parts[3], NumberStyles.None, culture, out var target) ||
            !float.TryParse(parts[4], NumberStyles.Float, culture, out var x) ||
            !float.TryParse(parts[5], NumberStyles.Float, culture, out var z) ||
            !int.TryParse(parts[6], NumberStyles.None, culture, out var phase)) return null;
        var entry = new StrikeState(context, actor, parts[2] == "1", target, x, z, (StrikePhase)phase);
        return entry.Valid() ? entry : null;
    }
}
