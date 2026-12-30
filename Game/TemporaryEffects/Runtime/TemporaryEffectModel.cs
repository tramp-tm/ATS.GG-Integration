using System;
using System.Collections.Generic;
using System.Linq;
using AtS.GGintegration.Game;
using Eremite.Buildings;
using Eremite.Model;
using Eremite.Model.Effects;
using UnityEngine;

namespace AtS.GGintegration;

internal enum TimerResult { Unchanged, Started, Partial, Conflict, Extended, HudPending, Refreshed }

internal sealed class TemporaryEffectModel : HookedEffectModel
{
    private TemporaryEffectCatalog _catalog = null!;
    private TemporaryEffectEntry? _entry;
    private bool CanExtend => _entry?.Repeat == EffectRepeat.Extend;
    private List<int>? _removing;
    // References only; progress and expiry are still owned by the game.
    private Dictionary<int, HookedEffectState>? _boundTimers;
    private List<HookedEffectState>? _waiting;
    private bool _hudPending;
    private bool _hudInterrupted;
    private bool _syncingHud;
    private TemporaryEffectDefinition _definition = null!;
    private int _thread;
    // Apply would add a stack before OnApply can confirm a timer. Publish explicitly instead.
    public override bool IsPerk => false;
    public override Color GetTypeColor() => _presentation?.Frame switch
    {
        EffectFrame.Gold => new Color(1f, 215f / 255f, 0f),
        EffectFrame.Green => new Color(0.25f, 0.82f, 0.32f),
        EffectFrame.Red => new Color(0.95f, 0.22f, 0.18f),
        _ => base.GetTypeColor()
    };

    public TemporaryEffects? Session
    {
        get => ImpactModel.Session;
        set
        {
            if (!ReferenceEquals(value, ImpactModel.Session))
            {
                _boundTimers = null;
                _hudPending = false;
                _hudInterrupted = false;
            }
            ImpactModel.Session = value;
            if (value == null)
            {
                _removing = null;
                _waiting = null;
            }
        }
    }
    public TemporaryImpactModel ImpactModel { get; private set; } = null!;
    private EffectPresentation? _presentation;
    public bool HasPresentation => _presentation != null;
    public TemporaryEffectArt Art { get; } = new();
    public TemporaryProductionModel? Production { get; private set; }
    public PeriodicChild? Periodic { get; set; }

    private void Assemble(TemporaryProductionModel? rate)
    {
        if (_entry is TemporaryDefinitions.ProductionEntry recipe)
        {
            Production = rate ?? ScriptableObject.CreateInstance<TemporaryProductionModel>();
            Production.amount = recipe.Amount;
            instantEffects = [ImpactModel, Production];
            return;
        }
        if (rate is not null) throw new InvalidOperationException("Unexpected production child");
        instantEffects = [ImpactModel];
    }

    private bool PartsReady() => _entry is TemporaryDefinitions.ProductionEntry recipe
        ? Production is not null && Production.amount == recipe.Amount &&
            instantEffects.Length == 2 && ReferenceEquals(instantEffects[0], ImpactModel) && ReferenceEquals(instantEffects[1], Production)
        : _entry is PeriodicEntry
            ? Periodic != null && instantEffects.Length == 2 && ReferenceEquals(instantEffects[0], ImpactModel) && ReferenceEquals(instantEffects[1], Periodic.Model)
            : instantEffects.Length == 1 && ReferenceEquals(instantEffects[0], ImpactModel);

    private string ProductionTotal(TemporaryEffects session) => Production is null ? string.Empty :
        $"; globalProductionRateBonus={session.Owner.Effects.globalProductionRateBonus:0.####}";

    public void Configure(TemporaryEffectDefinition definition, TemporaryImpactModel impact,
        TemporaryEffectCatalog? catalog = null, TemporaryProductionModel? rate = null)
    {
        if (ImpactModel is not null) throw new InvalidOperationException("Timer already configured");
        ImpactModel = impact;
        _thread = Environment.CurrentManagedThreadId;
        _definition = definition;
        _catalog = catalog ?? TemporaryDefinitions.Catalog;
        _entry = _catalog.Saved(definition.Name);
        _presentation = _entry?.Category == EffectCategory.Diagnostic ? null : _entry?.Presentation;
        if (_presentation is { } hud)
        {
            if (_entry is NativeModifier.CatalogEntry or TemporaryDefinitions.ProductionEntry)
            {
                var spec = (_entry as NativeModifier.CatalogEntry)?.Modifier;
                var amount = spec?.Amount ?? (int)Math.Round(((TemporaryDefinitions.ProductionEntry)_entry).Amount * 100);
                displayName = new LocaText { key = hud.Title };
                description = new NativeDescription(this, spec, amount) { key = hud.Detail };
            }
            else
            {
                displayName = new OverriddenLocaText { key = hud.Title };
                description = new OverriddenLocaText { key = hud.Detail };
            }
            formatDescription = false;
            // None lets the native EffectSlot use GetTypeColor rather than a rarity tint.
            rarity = EffectRarity.None;
            frameColorByPositive = false;
            isPositive = _entry?.Category != EffectCategory.Debuff;
            removalDynamicPreviewText = new LocaText { key = "Effect_RemovalStatePreview_Generic_TimeLeft" };
            removalStatePreviewArgs = [new HookedStateTextArg
            {
                source = HookedStateTextArg.HookedStateTextSource.RemovalProgressLeftFloat,
                sourceIndex = 0,
                asTime = true
            }];
            hasRemovalDynamicStatePreview = true;
        }
        impact.TimerName = definition.Name;
        hooks = [];
        hookedEffects = [];
        Assemble(rate);
        showInstantRewardsAsPerks = true;
        hasRemovalHooks = true;
        fireAndRemove = false;
        removalHooks = [new GameTimePassedHook
        {
            seconds = definition.Seconds,
            startWithCurrentValue = false,
            limit = 1,
            isStaticLimit = true
        }];
    }

    private bool IsCurrent(TemporaryEffects session)
    {
        var services = Eremite.Controller.GameController.Instance?.GameServices;
        return ReferenceEquals(services?.StateService, session.Owner) &&
            ReferenceEquals(services!.GameModelService.GetEffect(Name), this);
    }

    private bool Busy(GameHookedEffectsState state, int id) =>
        state.toRemove.Contains(new KeyValuePair<string, int>(Name, id)) ||
        state.toAdd.Exists(x => x != null && x.contextId == id && x.model == Name) ||
        state.activeEffects.Exists(x => x != null && x.contextId == id && x.model == Name);

    // None is persisted by the game as the wrapper itself, not as the instant impact.
    private HookedEffectState? Timer(GameHookedEffectsState state, int id, bool starting = false) =>
        FindTimer(state, Name, id, _definition.Independent ? EffectContextType.ParentEffect : _definition.Context,
            _definition.Independent ? Name : string.Empty, starting);

    // Actor restoration can precede model binding. Match the same saved identity in both paths.
    internal static HookedEffectState? FindTimer(GameHookedEffectsState state, string name, int id,
        EffectContextType context, string parent, bool starting = false)
    {
        if (state.toRemove.Contains(new KeyValuePair<string, int>(name, id))) return null;
        var ordinary = false;
        HookedEffectState? removal = null;
        bool Scan(List<HookedEffectState> entries)
        {
            foreach (var entry in entries)
            {
                if (entry == null || entry.contextId != id || entry.model != name) continue;
                if (entry.contextType != context || entry.contextModel != parent) return false;
                if (entry.isRemovalHook)
                {
                    if (removal != null) return false;
                    removal = entry;
                }
                else if (ordinary) return false;
                else ordinary = true;
            }
            return true;
        }
        return Scan(state.toAdd) && Scan(state.activeEffects) && (!starting || ordinary) ? removal : null;
    }

    public void RestoreSaved()
    {
        if (Session is not { } session || Environment.CurrentManagedThreadId != _thread) return;
        var state = session.Owner.HookedEffects;
        void Read(List<HookedEffectState> entries)
        {
            foreach (var entry in entries)
                if (entry is { isRemovalHook: true } && entry.model == _definition.Name && TryRestoreOrWait(session, entry))
                    (_waiting ??= new()).Add(entry);
        }
        Read(state.activeEffects);
        Read(state.toAdd);
        SyncPerk(session);
    }

    // Reconcile v1 saves with and without a PerkState. Never replay the impact to show an icon.
    private bool SyncPerk(TemporaryEffects session)
    {
        if (_presentation == null) return true;
        if (_syncingHud) return false;
        _syncingHud = true;
        try
        {
            if (!ReferenceEquals(Session, session) || !IsCurrent(session)) return false;
            var perks = Eremite.Controller.GameController.Instance.GameServices.PerksService;
            if (perks == null) return HudFailure("missing PerksService");
            var bound = session.Active(Name) is { } active && _boundTimers?.ContainsKey(active.Key.ContextId) == true;
            var visible = bound && label != null && overrideIcon != null;
            // A callback can throw after committing the change. Always read first.
            var changed = visible != perks.HasPerk(Name);
            if (changed)
            {
                _hudInterrupted = true;
                if (visible) perks.AddPerk(Name, false);
                else perks.RemovePerk(Name);
                _hudInterrupted = false;
                if (perks.HasPerk(Name) != visible) return HudFailure("perk mutation not confirmed");
            }
            if (bound && !visible) return HudFailure("missing icon or label");
            // PerksHUD reads SortedPerks and skips hidden entries. Dictionary membership alone is insufficient.
            if (visible || changed || _hudPending)
            {
                var found = false;
                foreach (var slot in perks.SortedPerks)
                {
                    if (slot.name != Name) continue;
                    if (found || slot.hidden || slot.stacks != 1) return HudFailure("unexpected perk slot");
                    found = true;
                }
                if (found != visible) return HudFailure("slot not confirmed");
            }
            // Sorting or a subscriber may have interrupted Add/Remove after both lists
            // changed but before PerksHUD refreshed. Repaint, never add another stack.
            if (_hudInterrupted)
            {
                perks.OnPerksChanged.OnNext(default);
                _hudInterrupted = false;
            }
            if (changed || _hudPending) Plugin.LogDebug($"Temporary HUD {Name}: visible={visible}");
            _hudPending = false;
            return true;
        }
        catch (Exception ex)
        {
            return HudFailure(ex);
        }
        finally
        {
            _syncingHud = false;
        }
    }

    private bool HudFailure(object reason)
    {
        if (!_hudPending) Plugin.LogError($"Temporary HUD failed {Name}: {reason}");
        _hudPending = true;
        return false;
    }

    // Only wait for an explicitly unavailable target. Never retry a failed impact or follow a reused ID.
    private bool TryRestoreOrWait(TemporaryEffects session, HookedEffectState entry)
    {
        var id = entry.contextId;
        try
        {
            var state = session.Owner.HookedEffects;
            if (!IsCurrent(session) || !ReferenceEquals(Timer(state, id), entry) || session.Find(Name, id) != null) return false;
            var queued = state.toAdd.Contains(entry);
            if (entry.hooks == null && !queued) return false;
            if (entry.hooks != null && (entry.hooks.Length != 1 || entry.hooks[0]?.type != removalHooks[0].Type)) return false;
            var elapsed = entry.hooks?[0].currentFloatAmount ?? 0;
            if (!ValidProgress(elapsed) || elapsed > _definition.Seconds) return false;
            if (_entry is MixedEntry && ImpactModel.Mixed == null ||
                _entry is PeriodicEntry && (Periodic == null || !Periodic.Owns(session.Owner, id)))
            {
                Plugin.LogError($"Temporary restore blocked {Name} #{id}: incompatible donor or missing schedule; timer retained");
                return false;
            }
            if (session.Restore(Name, _definition.Context, id, out var waiting) != null)
            {
                (_boundTimers ??= new())[id] = entry;
                Plugin.LogDebug($"Temporary restored {Name} #{id}; remaining={_definition.Seconds - elapsed:0.###}s; queued={queued}{ProductionTotal(session)}");
            }
            return waiting;
        }
        catch (Exception ex)
        {
            Plugin.LogError($"Temporary restore failed {Name} #{id}: {ex}");
            return false;
        }
    }

    // The tracker adds game delta to currentFloatAmount until it reaches seconds. A negative
    // offset buys extra time without changing the model, total elapsed time or other timers.
    private bool ValidProgress(float elapsed) => !float.IsNaN(elapsed) && !float.IsInfinity(elapsed) &&
        (elapsed >= 0 || CanExtend) && !float.IsInfinity(_definition.Seconds - elapsed);

    public bool HasQueuedExtension(HookedEffectState entry) =>
        CanExtend && Environment.CurrentManagedThreadId == _thread && entry is { isRemovalHook: true } && entry.model == Name &&
        Session is { } session && IsCurrent(session) && session.Owner.HookedEffects is { } state &&
        state.toAdd.Contains(entry) && ReferenceEquals(Timer(state, entry.contextId), entry) &&
        entry.hooks is { Length: 1 } && entry.hooks[0] is { } hook && hook.type == removalHooks[0].Type &&
        hook.currentFloatAmount < 0 && ValidProgress(hook.currentFloatAmount);

    private bool RepeatDuration(GameHookedEffectsState state, int id, bool preview)
    {
        var entry = Timer(state, id);
        if (entry == null || _boundTimers == null || !_boundTimers.TryGetValue(id, out var bound) ||
            !ReferenceEquals(entry, bound)) return false;
        var hooks = entry.hooks;
        if (hooks == null && state.toAdd.Contains(entry))
        {
            // A queued refresh already has a full period. Leave hook creation to the game.
            if (!CanExtend) return true;
            hooks = [new HookState { type = removalHooks[0].Type }];
        }
        if (hooks is not { Length: 1 } || hooks[0] is not { } hook || hook.type != removalHooks[0].Type) return false;
        var elapsed = hook.currentFloatAmount;
        var next = CanExtend ? elapsed - _definition.Seconds : 0f;
        if (!ValidProgress(elapsed) || elapsed >= _definition.Seconds || !ValidProgress(next) ||
            CanExtend && _definition.Seconds - next <= _definition.Seconds - elapsed) return false;
        if (preview) return true;
        hook.currentFloatAmount = next;
        entry.hooks = hooks;
        Plugin.LogDebug($"Temporary {(CanExtend ? "extended" : "refreshed")} {Name} #{id}; remaining={_definition.Seconds - next:0.###}s");
        return true;
    }

    // The ordinary and removal hooks represent one binding. A queue record without a live
    // binding can be waiting for restoration, but must never become an extension target.
    private TimerResult? CheckRepeat(TemporaryEffects session, GameHookedEffectsState state, int? target, bool preview = false)
    {
        if (_entry == null) return TimerResult.Unchanged;
        int? candidate = null;
        bool Blocks(string name, int id, bool removing)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (name != Name)
            {
                var other = _catalog.Saved(name);
                var otherId = other?.Definition.Id ?? TemporaryEffectDefinition.SavedId(name);
                return otherId != null && (otherId == _definition.Id ||
                    _entry.Conflicts.Contains(otherId) || other?.Conflicts.Contains(_definition.Id) == true);
            }
            if (_entry.Repeat == EffectRepeat.Independent || (target.HasValue && target != id)) return false;
            if (_entry.Repeat is not (EffectRepeat.Extend or EffectRepeat.Refresh) || removing || (candidate.HasValue && candidate != id)) return true;
            candidate = id;
            return false;
        }
        foreach (var binding in session.Bindings)
            if (Blocks(binding.Key.Name, binding.Key.ContextId, binding.PendingRemoval)) return TimerResult.Conflict;
        foreach (var key in state.toRemove)
            if (Blocks(key.Key, key.Value, true)) return TimerResult.Conflict;
        foreach (var record in state.toAdd)
            if (record != null && Blocks(record.model, record.contextId, false)) return TimerResult.Conflict;
        foreach (var record in state.activeEffects)
            if (record != null && Blocks(record.model, record.contextId, false)) return TimerResult.Conflict;
        if (candidate is not int id) return null;
        if (session.Find(Name, id) is not { PendingRemoval: false } || _removing?.Contains(id) == true)
            return TimerResult.Conflict;
        if (!_definition.CanApply(session.Owner, _definition.Context, target)) return TimerResult.Unchanged;
        if (!RepeatDuration(state, id, preview)) return TimerResult.Unchanged;
        return CanExtend ? TimerResult.Extended : TimerResult.Refreshed;
    }

    private bool Ready(TemporaryEffects session) => _definition.CanStart && _entry != null && PartsReady() &&
        IsCurrent(session) && (_entry is not NativeModifier.CatalogEntry native || native.Modifier.Available()) &&
        (_entry is not MixedEntry || ImpactModel.Mixed?.Available(this) == true) &&
        (Periodic == null || Periodic.Available(session, Name)) &&
        (_entry.Category == EffectCategory.Diagnostic ||
            (_catalog.Current(_definition.Id) == _entry && _presentation != null && label != null && overrideIcon != null &&
             Eremite.Controller.GameController.Instance.GameServices.PerksService != null));

    // Same guards as TryStart, but never reserve an ID, bind a target or advance a timer.
    public bool CanOffer(TemporaryEffects session, int? target)
    {
        if (Environment.CurrentManagedThreadId != _thread || !ReferenceEquals(Session, session) || !Ready(session) ||
            session.Owner.HookedEffects is not { } state || target.HasValue == _definition.Independent) return false;
        var repeat = CheckRepeat(session, state, target, preview: true);
        if (repeat.HasValue) return repeat is TimerResult.Extended or TimerResult.Refreshed;
        return _definition.CanApply(session.Owner, _definition.Context, target);
    }

    public TimerResult TryStart(EffectContextType context, int? targetId = null)
    {
        if (Environment.CurrentManagedThreadId != _thread || Session is not { Starting: false } session)
            return TimerResult.Unchanged;

        session.Starting = true;
        TemporaryEffectInstance? instance = null;
        try
        {
            if (!Ready(session) || session.Owner.HookedEffects is not { } state ||
                context != _definition.Context || targetId.HasValue == _definition.Independent) return TimerResult.Unchanged;
            if (CheckRepeat(session, state, targetId) is { } result)
                return result is TimerResult.Extended or TimerResult.Refreshed && !SyncPerk(session) ? TimerResult.HudPending : result;
            instance = session.Reserve(Name, context, targetId, id => Busy(state, id));
            if (instance == null) return TimerResult.Unchanged;
            var id = instance.Key.ContextId;
            ImpactModel.Applying = instance;
            ImpactModel.MixedApplied = false;
            Production?.Begin(id);
            Apply(context, string.Empty, id);
            if (ImpactModel.Applying == null && (ImpactModel.Mixed == null || ImpactModel.MixedApplied) && (Production is null || Production.Applied) &&
                (Periodic == null || Periodic.Owns(session.Owner, id)) &&
                instance.Impact is not NativeContribution { Applied: false } &&
                Timer(state, id, starting: true) is { } confirmed)
            {
                Production?.Commit();
                (_boundTimers ??= new())[id] = confirmed;
                var presented = SyncPerk(session);
                Plugin.LogDebug($"Temporary started {Name} #{id}{ProductionTotal(session)}");
                return presented ? TimerResult.Started : TimerResult.HudPending;
            }
        }
        catch (Exception ex)
        {
            Plugin.LogError($"Temporary start failed {Name}: {ex}");
        }
        finally
        {
            session.Starting = false;
        }

        if (instance == null) return TimerResult.Unchanged;
        var untouched = ImpactModel.Applying != null && !Busy(session.Owner.HookedEffects, instance.Key.ContextId);
        ImpactModel.Applying = null;
        if (untouched)
        {
            Production?.Cancel();
            session.Release(instance);
            return TimerResult.Unchanged;
        }
        if (ImpactModel.Mixed != null || Periodic != null || Production is not null || instance.Impact is ITemporaryVisual or NativeContribution)
        {
            // A late exception can leave a valid removal hook. Preserve its saved delta;
            // without a hook compensate only the child that actually finished OnApply.
            var id = instance.Key.ContextId;
            var queue = session.Owner.HookedEffects;
            if ((ImpactModel.Mixed == null || ImpactModel.MixedApplied) && (Production is null || Production.Applied) && instance.Impact is not NativeContribution { Applied: false } &&
                (Periodic == null || Periodic.Owns(session.Owner, id)) &&
                Timer(queue, id) is { } saved)
            {
                Production?.Commit();
                (_boundTimers ??= new())[id] = saved;
                SyncPerk(session);
            }
            else
            {
                Production?.Cancel();
                Periodic?.Cancel(session.Owner, id);
                if (ImpactModel.MixedApplied) ImpactModel.Mixed!.Remove(Name, id);
                if (instance.Impact is NativeContribution contribution) contribution.Rollback();
                DiscardIncompletePair(queue, id);
                session.Release(instance);
            }
        }
        Plugin.LogError($"Temporary partial start {Name} #{instance.Key.ContextId}; not retrying");
        return TimerResult.Partial;
    }

    // Reserve proved this key empty before synchronous Apply. Only discard the single
    // ordinary record queued by CreateHookState when CreateRemovalHookState failed.
    private void DiscardIncompletePair(GameHookedEffectsState state, int id)
    {
        bool Matches(HookedEffectState x) => x != null && x.contextId == id && x.model == Name;
        if (state.activeEffects.Exists(Matches) || state.toRemove.Contains(new(Name, id))) return;
        var index = state.toAdd.FindIndex(Matches);
        if (index < 0 || state.toAdd.FindLastIndex(Matches) != index) return;
        var record = state.toAdd[index];
        if (!record.isRemovalHook && record.contextType == (_definition.Independent ? EffectContextType.ParentEffect : _definition.Context) &&
            record.contextModel == (_definition.Independent ? Name : string.Empty)) state.toAdd.RemoveAt(index);
    }

    // Publishing is best effort. A failed news service must never turn a committed timer into a failed one.
    public override void OnRemove(EffectContextType contextType, string contextModel, int contextId)
    {
        if (Session is not { } session || !IsCurrent(session)) return;
        var state = session.Owner.HookedEffects;
        var key = new KeyValuePair<string, int>(Name, contextId);
        if (_removing?.Contains(contextId) == true || Timer(state, contextId) is not { } timer ||
            timer.contextType != contextType || timer.contextModel != contextModel ||
            (_boundTimers != null && _boundTimers.TryGetValue(contextId, out var bound) && !ReferenceEquals(timer, bound))) return;
        var instance = session.Find(Name, contextId);
        if ((Production is not null || _entry is NativeModifier.CatalogEntry or PeriodicEntry or MixedEntry) && instance == null) return;

        // RemovalExecutor calls us. Let the game remove instant effects and enqueue the pair.
        (_removing ??= new()).Add(contextId);
        try
        {
            if (Periodic is { } periodic && timer.hooks is { Length: 1 } && timer.hooks[0] is { } hook && periodic.Owns(session.Owner, contextId))
                periodic.Finish(session.Owner, contextId, hook.currentFloatAmount - _definition.Seconds);
            base.OnRemove(contextType, contextModel, contextId);
            if (instance != null && instance.Removal != RemovalState.Confirmed) throw new InvalidOperationException("Unconfirmed impact removal");
            if (!state.toRemove.Contains(key)) throw new InvalidOperationException("Missing removal queue entry");
            Plugin.LogDebug($"Temporary removed {Name} #{contextId}; queued{ProductionTotal(session)}");
        }
        catch (Exception ex)
        {
            instance?.MarkPartial();
            // Persist the same terminal marker as native expiry, even if a child
            // interrupted base.OnRemove before it could enqueue the pair.
            if (!state.toRemove.Contains(key)) state.toRemove.Add(key);
            Plugin.LogError($"Temporary partial removal {Name} #{contextId}; not retrying: {ex}");
            try { Periodic?.Cancel(session.Owner, contextId); }
            catch (Exception cleanup) { Plugin.LogError($"Temporary schedule cleanup failed {Name} #{contextId}: {cleanup}"); }
        }
        finally { SyncPerk(session); }
    }

    public void UpdateBindings()
    {
        if (Session is not { } session) return;
        if (_waiting is { Count: > 0 })
        {
            for (var i = _waiting.Count - 1; i >= 0; i--)
                if (!TryRestoreOrWait(session, _waiting[i])) _waiting.RemoveAt(i);
        }
        // A failed removal may outlive both queues and the mechanical binding.
        if (_hudPending || _boundTimers is { Count: > 0 }) SyncPerk(session);
        if (_removing is not { Count: > 0 }) return;
        for (var i = _removing.Count - 1; i >= 0; i--)
        {
            var id = _removing[i];
            if (Busy(session.Owner.HookedEffects, id)) continue;
            _removing.RemoveAt(i);
            _boundTimers?.Remove(id);
            if (session.Find(Name, id) is { } instance) session.CompleteRemoval(instance);
            Plugin.LogDebug($"Temporary released {Name} #{id}");
        }
    }
}

// One synchronous launch at a time (session.Starting). Committed instances belong
// to native removal hooks, never to this short-lived compensation record.
internal sealed class TemporaryProductionModel : GlobalProductionRateEffectModel
{
    public override bool IsPerk => false;
    private int? _starting;
    private Action? _undo;
    public bool Applied => _undo != null;
    public void Begin(int id) => _starting = id;

    public override void OnApply(EffectContextType contextType, string contextModel, int contextId)
    {
        if (_starting != contextId || Applied) throw new InvalidOperationException("Unreserved rate");
        var state = Eremite.Controller.GameController.Instance.GameServices.StateService.Effects;
        var delta = amount;
        Action undo = () => state.globalProductionRateBonus -= delta;
        base.OnApply(contextType, contextModel, contextId);
        _undo = undo;
    }

    public void Commit() { _starting = null; _undo = null; }
    public void Cancel()
    {
        var undo = _undo;
        Commit();
        undo?.Invoke();
    }
}

// Tracks the binding before the optional native impact runs.
internal sealed class TemporaryImpactModel : EffectModel
{
    public override bool IsPerk => false;
    public override string GetAmountText() => string.Empty;
    public override Sprite GetDefaultIcon() => null!;
    public override Color GetTypeColor() => default;
    public override bool HasImpactOn(BuildingModel building) => false;
    public TemporaryEffectInstance? Applying { get; set; }
    public MixedParts? Mixed { get; set; }
    public bool MixedApplied { get; set; }
    public string TimerName { get; set; } = null!;
    public TemporaryEffects? Session { get; set; }

    public override void OnApply(EffectContextType contextType, string contextModel, int contextId)
    {
        var instance = Applying;
        if (instance == null || instance.Key.ContextId != contextId) throw new InvalidOperationException("Unreserved impact");
        Applying = null;
        instance.Impact.Apply();
        if (Mixed == null) return;
        Mixed.Apply(TimerName, contextId);
        MixedApplied = true;
    }

    public override void OnRemove(EffectContextType contextType, string contextModel, int contextId)
    {
        if (Session?.Find(TimerName, contextId) is { } instance)
            Session.Remove(instance, progress => Mixed?.RemoveTracked(TimerName, contextId, progress));
    }
}
