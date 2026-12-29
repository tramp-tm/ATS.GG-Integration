using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AtS.GGintegration.Game;
using Eremite.Buildings;
using Eremite.Characters;
using Eremite.Characters.Behaviours;
using Eremite.Characters.Villagers;
using Eremite.Controller;
using Eremite.Services;
using HarmonyLib;
using UnityEngine;

namespace AtS.GGintegration;

public partial class Plugin
{
    // Runs before RestoreStack, and again when ChangeProfession replaces the entire behaviour.
    [HarmonyPostfix, HarmonyPatch(typeof(ActorBrain), "SetUpBehaviour")]
    private static void RestoreStrikeTask(ActorBrain __instance)
    {
        try
        {
            if (Instance is not { _active: true } plugin || GameController.Instance?.GameServices is not { } services ||
                (plugin._loadingEffects?.Matches(services.GameModelService) != true &&
                 plugin._activeEffects?.Matches(services.GameModelService) != true)) return;
            StrikeWorker.AttachSaved(__instance, services.StateService, services.GameModelService);
        }
        catch (Exception ex) { LogError($"Strike behaviour unavailable: {ex}"); }
    }
}

internal sealed class StrikeWorker(IStateService owner, Villager villager, VillagerState state)
{
    private static readonly FieldInfo Brain = AccessTools.Field(typeof(Actor), "brain");
    private static readonly FieldInfo ActorField = AccessTools.Field(typeof(ActorBrain), "actor");
    private static readonly FieldInfo Behaviour = AccessTools.Field(typeof(ActorBrain), "behaviour");
    private static readonly FieldInfo LiveStack = AccessTools.Field(typeof(ActorBrain), "stack");
    private static readonly FieldInfo ExportStorage = AccessTools.Field(typeof(EmptyBuildingStorage), "storage");
    private StrikeState? _marker;
    private StrikeState? _joiningPoint;
    private Rally _rally = null!;
    private int _slot;
    private int _revision;
    public int Id => state.id;
    public bool Pending => _marker?.Phase == StrikePhase.Pending;
    private StrikeDuty _duty;
    private ActorTask? _selected;

#if TEMPORARY_EFFECTS_TEST
    public string Name => string.IsNullOrWhiteSpace(state.name) ? $"Житель №{state.id}" : state.name;

    public static void Trace(IStateService owner, StrikeDuty duty, bool active)
    {
        try
        {
            var residents = owner.Actors?.villagers;
            Plugin.LogInfo($"[StrikeTrace] click duty={duty} active={active} hearth={MainHearth()?.Id} count={residents?.Count}");
            if (residents == null) return;
            foreach (var resident in residents) TraceResident("candidate", owner, resident, duty);
        }
        catch (Exception ex) { Plugin.LogError($"[StrikeTrace] snapshot: {ex}"); }
    }

    private static void TraceResident(string phase, IStateService owner, VillagerState resident, StrikeDuty duty)
    {
        try
        {
            var brain = Live(owner, resident) is { } actor ? Brain.GetValue(actor) as ActorBrain : null;
            var row = Describe(resident, brain, duty).Replace("\r", " ").Replace("\n", " ");
            Plugin.LogInfo($"[StrikeTrace] {phase} {row}");
        }
        catch (Exception ex) { Plugin.LogError($"[StrikeTrace] {phase} id={resident?.id}: {ex}"); }
    }

    private static string Describe(VillagerState v, ActorBrain? brain, StrikeDuty duty)
    {
        var saved = v.tasksStack == null ? "-" : string.Join(">", v.tasksStack.Select(t =>
            t == null ? "null" : $"{t.type}(started={t.started},completed={t.completed})"));
        var live = brain != null && LiveStack.GetValue(brain) is Stack<ActorTask> stack
            ? string.Join(">", stack.Select(t => t?.GetType().Name ?? "null")) : "-";
        var request = v.servedGoodRequest;
        var row = $"id={v.id} name={v.name} profession={v.profession} behaviour={v.behaviour} work={v.workId} slot={v.workplaceIndex} " +
            $"alive={v.isAlive} charm={v.perks?.charmOwnerId} stack={saved} live={live} cargo={v.carriedGood.name}:{v.carriedGood.amount} " +
            $"request={request.good.name}:{request.good.amount} from={request.fromId} to={request.toId}";
        string reason;
        try
        {
            if (!v.isAlive) reason = "dead";
            else if (v.perks?.charmOwnerId != 0) reason = "charmed-or-missing-perks";
            else if (v.tasksStack is not { Count: > 0 }) reason = "empty-stack";
            else if (v.tasksStack.Peek() == null) reason = "stack-mismatch";
            else if (!v.tasksStack.Peek().started) reason = "not-started";
            else if (v.tasksStack.Peek().completed) reason = "completed";
            else if (duty is StrikeDuty.Crowd or StrikeDuty.Everyone)
            {
                if (!Eligible(v)) reason = "excluded";
                else if (brain == null) reason = "missing-live-brain";
                else if (SafeTask(brain, v, out reason) == null) reason = "pending-" + reason;
            }
            else if (!Matches(v, duty)) reason = Mismatch(v, duty);
            else if (brain == null) reason = "missing-live-brain";
            else CheckTask(brain, v, duty, out reason);
        }
        catch (Exception ex) { reason = ex.GetType().Name; }
        return $"{row} reason={reason} {Reservations(v)}";
    }

    private static string Mismatch(VillagerState v, StrikeDuty duty) => (duty, v.tasksStack.Peek().type) switch
    {
        (StrikeDuty.Pickup, ActorTaskType.CollectRequestedProduct) or (StrikeDuty.ExportPickup, ActorTaskType.GoToWorkplace) => "unexpected-cargo",
        (StrikeDuty.ExportDelivery, ActorTaskType.GoToNearestStorage) => "missing-cargo",
        (StrikeDuty.Materials or StrikeDuty.Ingredients, ActorTaskType.ReturnWithIngredients) =>
            v.carriedGood.IsNone() ? "missing-cargo" : "wrong-delivery-sequence",
        (StrikeDuty.Delivery, ActorTaskType.StoreRequestedProduct)
            or (StrikeDuty.Fuel, ActorTaskType.ReturnWithFuel) => "missing-cargo",
        (StrikeDuty.Production, ActorTaskType.ExecuteProductionInWorkshop) or (StrikeDuty.Return, ActorTaskType.ReturnToStore) => "wrong-assignment",
        _ => "wrong-task"
    };

    private static string Reservations(VillagerState v)
    {
        var request = v.servedGoodRequest;
        var export = v.tasksStack?.Any(t => t is { type: ActorTaskType.EmptyBuildingStorage, started: true }) == true;
        if (!export && request.good.amount <= 0) return "lock=- reserved=-";
        var sourceId = export ? v.workId : request.fromId;
        var services = GameController.Instance.GameServices;
        var locked = "-";
        var reserved = "-";
        try
        {
            if (services.BuildingsService.HasBuilding(sourceId) &&
                services.StorageService.GetStorage(sourceId) is BuildingStorage source && source != null)
            {
                locked = "none";
                if (source.Goods.ContainsLock(v.id))
                {
                    var good = source.Goods.PeekLockedGood(v.id);
                    locked = $"{good.name}:{good.amount}";
                }
            }
            if (v.tasksStack?.Any(t => t?.type == ActorTaskType.DeliverMaterials) == true &&
                services.BuildingsService.HasBuilding(request.toId) &&
                services.BuildingsService.GetBuilding(request.toId)?.BuildingState.deliveredGoods is { } space)
                reserved = space.GetReservedAmount(request.good.name).ToString();
        }
        catch (KeyNotFoundException) { reserved = "missing"; }
        catch (Exception ex) { return $"lock={locked} reservation-error={ex.GetType().Name}"; }
        return $"lock={locked} reserved={reserved}";
    }
#endif

    private static Hearth? MainHearth()
    {
        var buildings = GameController.Instance?.GameServices?.BuildingsService;
        if (buildings?.Hearths is not { Count: > 0 }) return null;
        var hearth = buildings.GetMainHearth();
        return hearth != null && !hearth.IsRemoved.Value && hearth.IsFinished() ? hearth : null;
    }

    private static Building? Resolve(StrikeState marker)
    {
        if (marker.Hearth) return MainHearth() is { } hearth && hearth.Id == marker.TargetId ? hearth : null;
        var buildings = GameController.Instance.GameServices.BuildingsService;
        return buildings.Decorations.TryGetValue(marker.TargetId, out var decoration) && decoration != null &&
            !decoration.IsRemoved.Value && decoration.IsFinished() ? decoration : null;
    }

    private static Pose Facing(StrikeState marker, Building target)
    {
        var center = target.Center;
        var point = new Vector3(marker.X, center.y, marker.Z);
        var direction = center - point;
        direction.y = 0;
        return new Pose(point, direction.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(direction) : Quaternion.identity);
    }

    private static Villager? Live(IStateService owner, VillagerState state)
    {
        var services = GameController.Instance?.GameServices;
        return services != null && ReferenceEquals(owner, services.StateService) &&
            services.VillagersService?.Villagers?.TryGetValue(state.id, out var current) == true &&
            current != null && ReferenceEquals(current.state, state) ? current : null;
    }

    public static bool Producing(VillagerState state) => state is { isAlive: true, perks.charmOwnerId: 0,
        workId: > 0, behaviour: ActorTaskType.Craftsman, tasksStack.Count: > 0 } &&
        state.tasksStack.Peek() is { type: ActorTaskType.ExecuteProductionInWorkshop, started: true, completed: false };

    public static bool Matches(VillagerState state, StrikeDuty duty)
    {
        if (state is not { isAlive: true, perks.charmOwnerId: 0, tasksStack.Count: > 0 } ||
            state.tasksStack.Peek() is not { started: true, completed: false } top) return false;
        return duty switch
        {
            StrikeDuty.Production => Producing(state),
            StrikeDuty.Construction => top.type == ActorTaskType.ExecuteConstruction,
            StrikeDuty.Materials or StrikeDuty.Ingredients => top.type == ActorTaskType.ReturnWithIngredients &&
                !state.carriedGood.IsNone() && HasSequence(state, duty == StrikeDuty.Materials
                    ? ActorTaskType.DeliverMaterials : ActorTaskType.DeliverWorkshopIngredients),
            StrikeDuty.Harvest => top.type is ActorTaskType.HarvestDeposit or ActorTaskType.HarvestTree,
            // Harvest.OnCancel discards the field yield; only camp jobs settle finished production in OnEnd.
            StrikeDuty.Return => top.type == ActorTaskType.ReturnToStore &&
                state.behaviour is ActorTaskType.Woodcutter or ActorTaskType.Gatherer,
            StrikeDuty.Field => top.type is ActorTaskType.ExecuteHarvesting or ActorTaskType.ExecutePlanting or ActorTaskType.ExecutePlowing,
            StrikeDuty.ExportPickup => top.type == ActorTaskType.GoToWorkplace && state.carriedGood.IsNone(),
            StrikeDuty.ExportDelivery => top.type == ActorTaskType.GoToNearestStorage && !state.carriedGood.IsNone(),
            StrikeDuty.Pickup => top.type == ActorTaskType.CollectRequestedProduct && state.carriedGood.IsNone(),
            StrikeDuty.Delivery => top.type == ActorTaskType.StoreRequestedProduct && !state.carriedGood.IsNone(),
            StrikeDuty.Fuel => top.type == ActorTaskType.ReturnWithFuel && !state.carriedGood.IsNone(),
            StrikeDuty.Blight => top.type == ActorTaskType.BurnCyst,
            StrikeDuty.Investigation => top.type == ActorTaskType.ExecuteWorkingOnRelic,
            StrikeDuty.Break => top.type == ActorTaskType.Rest,
            _ => false
        };
    }

    private static bool HasSequence(VillagerState state, ActorTaskType type)
    {
        foreach (var task in state.tasksStack)
            if (task is { started: true } && task.type == type) return true;
        return false;
    }

    public string? DecorationName => _rally.Site.Target is Decoration decoration ? decoration.DisplayName ?? string.Empty : null;

    private static bool Resident(VillagerState v) => v is { id: > 0, isAlive: true } &&
        v.behaviour is not (ActorTaskType.HaulerAutomaton or ActorTaskType.BlightFighterAutomaton or
            ActorTaskType.BuildingStorageAutomaton or ActorTaskType.CollectorWorkerAutomaton or ActorTaskType.WoodcutterLargeAutomaton);

    public static int PopulationSize(IStateService owner) => owner.Actors.villagers.Count(Resident);

    private static bool Eligible(VillagerState v) => Resident(v) && v is { perks.charmOwnerId: 0, tasksStack: not null } &&
        !HasSequence(v, ActorTaskType.Die) && !HasSequence(v, ActorTaskType.Charmed) && !HasSequence(v, ActorTaskType.Leave);

    public static List<StrikeWorker> Candidates(IStateService owner, StrikeDuty duty)
    {
        var result = new List<StrikeWorker>();
        if (owner.Actors?.villagers is not { } actors) return result;
        foreach (var state in actors)
        {
            if (!Eligible(state) || Live(owner, state) is not { } villager || Brain.GetValue(villager) is not ActorBrain brain) continue;
            if (duty is StrikeDuty.Crowd or StrikeDuty.Everyone) result.Add(new StrikeWorker(owner, villager, state) { _duty = duty });
            else if (Matches(state, duty) && Interruptible(brain, state, duty) is { } task)
            {
                result.Add(new StrikeWorker(owner, villager, state) { _duty = duty, _selected = task });
                break;
            }
        }
        return result;
    }

    public static bool Place(List<StrikeWorker> workers)
    {
        var site = StrikeSite.Find(GameController.Instance.GameServices, workers.Count);
        if (site == null)
        {
#if TEMPORARY_EFFECTS_TEST
            Plugin.LogInfo("[StrikeTrace] no rally position");
#endif
            return false;
        }
        var rally = new Rally(site, workers.Count);
        for (var i = 0; i < workers.Count; i++)
        {
            workers[i]._rally = rally;
            workers[i]._slot = i;
        }
        return true;
    }

    // Pending workers are checked every frame. Only the test panel needs the reason.
    [System.Diagnostics.Conditional("TEMPORARY_EFFECTS_TEST")]
    private static void TraceReason(ref string reason, string value) => reason = value;

    // Choose the cancellation contract from the running sequence, not a queued sibling.
    private static ActorTask? SafeTask(ActorBrain brain, VillagerState v, out string reason)
    {
        reason = string.Empty;
        TraceReason(ref reason, "transition");
        if (v.tasksStack is not { Count: > 0 } || v.tasksStack.Peek() is not { started: true, completed: false } top) return null;
        var duty = top.type switch
        {
            ActorTaskType.ReturnWithIngredients when HasSequence(v, ActorTaskType.DeliverMaterials) => StrikeDuty.Materials,
            ActorTaskType.ReturnWithIngredients when HasSequence(v, ActorTaskType.DeliverWorkshopIngredients) => StrikeDuty.Ingredients,
            ActorTaskType.CollectRequestedProduct => StrikeDuty.Pickup,
            ActorTaskType.StoreRequestedProduct => StrikeDuty.Delivery,
            ActorTaskType.GoToWorkplace when HasSequence(v, ActorTaskType.EmptyBuildingStorage) => StrikeDuty.ExportPickup,
            ActorTaskType.GoToNearestStorage when HasSequence(v, ActorTaskType.EmptyBuildingStorage) => StrikeDuty.ExportDelivery,
            ActorTaskType.ReturnWithFuel => StrikeDuty.Fuel,
            ActorTaskType.ReturnToStore => StrikeDuty.Return,
            _ => StrikeDuty.Crowd
        };
        if (duty != StrikeDuty.Crowd)
        {
            TraceReason(ref reason, "unsafe-phase");
            if (!Matches(v, duty)) return null;
        }
        else
        {
            // Let unverified deliveries finish natively. Never drop harvested crops.
            TraceReason(ref reason, "delivery");
            if (!v.servedGoodRequest.IsNone() || !v.carriedGood.IsNone() &&
                !(top.type == ActorTaskType.ReturnWithRelicGoods && HasSequence(v, ActorTaskType.UnloadRelic))) return null;
        }
        return CheckTask(brain, v, duty, out reason);
    }

    private static ActorTask? Interruptible(ActorBrain brain, VillagerState state, StrikeDuty duty) =>
        CheckTask(brain, state, duty, out _);

    private static ActorTask? CheckTask(ActorBrain brain, VillagerState state, StrikeDuty duty, out string reason)
    {
        reason = string.Empty;
        TraceReason(ref reason, "stack-count");
        if (LiveStack.GetValue(brain) is not Stack<ActorTask> { Count: > 0 } stack ||
            state.tasksStack == null || stack.Count != state.tasksStack.Count) return null;
        TraceReason(ref reason, "stack-top");
        if (!OwnsTop(brain, stack.Peek())) return null;
        // A sequence also has queued, not-yet-started siblings. The native brain skips these on cancel.
        var saved = state.tasksStack.GetEnumerator();
        var construction = false;
        var workshop = false;
        EmptyBuildingStorage? export = null;
        foreach (var task in stack)
        {
            TraceReason(ref reason, "stack-mismatch");
            if (task == null || !saved.MoveNext() || saved.Current is not { } entry ||
                !ReferenceEquals(entry, task.GetState()) || task.Type != entry.type) return null;
            TraceReason(ref reason, "protected-task");
            if (task is Die or Charmed or StrikeTask) return null;
            if (task is DeliverMaterials && entry.started) construction = true;
            if (task is DeliverWorkshopIngredients && entry.started) workshop = true;
            if (task is EmptyBuildingStorage carry && entry.started) export = carry;
        }
        if (duty is StrikeDuty.ExportPickup or StrikeDuty.ExportDelivery)
        {
            // Cancel releases a lock before Take, but puts the carried goods back afterwards.
            TraceReason(ref reason, "missing-export-sequence");
            if (export == null) return null;
            var services = GameController.Instance.GameServices;
            TraceReason(ref reason, "export-source-mismatch");
            if (!services.BuildingsService.HasBuilding(state.workId) ||
                ExportStorage.GetValue(export) is not BuildingStorage storage || storage == null ||
                !ReferenceEquals(storage.Owner, services.BuildingsService.GetBuilding(state.workId)) ||
                !ReferenceEquals(storage, services.StorageService.GetStorage(state.workId))) return null;
            var pickup = duty == StrikeDuty.ExportPickup;
            TraceReason(ref reason, pickup ? "lock-missing" : "unexpected-lock");
            if (storage.Goods.ContainsLock(state.id) != pickup) return null;
            TraceReason(ref reason, "empty-export");
            if ((pickup ? storage.Goods.PeekLockedGood(state.id) : state.carriedGood).amount <= 0) return null;
        }
        if (duty is StrikeDuty.Materials or StrikeDuty.Ingredients)
        {
            // ReturnIngredients credits the request, not the cargo. A mismatch would mint or lose stock.
            var request = state.servedGoodRequest;
            var sites = GameController.Instance.GameServices.BuildingsService;
            TraceReason(ref reason, "wrong-delivery-sequence");
            if (construction == workshop || construction != (duty == StrikeDuty.Materials)) return null;
            TraceReason(ref reason, "cargo-mismatch");
            if (request.good.amount <= 0 || request.good.name != state.carriedGood.name ||
                request.good.amount != state.carriedGood.amount) return null;
            TraceReason(ref reason, "target-missing");
            if (!sites.HasBuilding(request.toId)) return null;
            var target = sites.GetBuilding(request.toId);
            if (target == null) return null;
            if (workshop)
            {
                TraceReason(ref reason, "workshop-mismatch");
                if (state.workId != request.toId || target is not IWorkshop) return null;
            }
            else
            {
                TraceReason(ref reason, "reservation-missing");
                if (target.BuildingState.deliveredGoods is not { } space) return null;
                try
                {
                    if (space.GetReservedAmount(request.good.name) < request.good.amount) return null;
                }
                catch (KeyNotFoundException) { return null; }
            }
            TraceReason(ref reason, "storage-missing");
            if (sites.HasBuilding(request.fromId) && GameController.Instance.GameServices.StorageService.GetStorage(request.fromId) == null)
                return null;
        }
        if (duty is StrikeDuty.Pickup or StrikeDuty.Delivery)
        {
            // StoreRequestedProduct.ReturnGoods does nothing if the source disappeared. Do not take over then.
            var services = GameController.Instance.GameServices;
            var id = state.servedGoodRequest.fromId;
            TraceReason(ref reason, "source-missing");
            if (!services.BuildingsService.HasBuilding(id)) return null;
            TraceReason(ref reason, "storage-missing");
            if (services.StorageService.GetStorage(id) is not BuildingStorage source || source == null) return null;
            TraceReason(ref reason, "storage-owner-mismatch");
            if (!ReferenceEquals(source.Owner, services.BuildingsService.GetBuilding(id))) return null;
            TraceReason(ref reason, duty == StrikeDuty.Pickup ? "lock-missing" : "unexpected-lock");
            if (source.Goods.ContainsLock(state.id) != (duty == StrikeDuty.Pickup)) return null;
            TraceReason(ref reason, "goods-mismatch");
            var actual = duty == StrikeDuty.Pickup ? source.Goods.PeekLockedGood(state.id) : state.carriedGood;
            var requested = state.servedGoodRequest.good;
            if (actual.amount <= 0 || actual.name != requested.name || actual.amount != requested.amount) return null;
        }
        TraceReason(ref reason, "eligible");
        return stack.Peek();
    }

    public void ShareRally(List<StrikeWorker> additions)
    {
        var site = _rally.Site;
        var layout = StrikeSite.Find(GameController.Instance.GameServices, _rally.Capacity + additions.Count, site.Target);
        foreach (var worker in additions)
        {
            worker._rally = _rally;
            worker._revision = _rally.Revision;
            worker._slot = _rally.Capacity++;
            // After reload or during a lift the rally may have saved points but no layout.
            var point = layout?.Marker(_marker!.ContextId, worker.Id, worker._slot) ?? _marker!;
            worker._joiningPoint = new StrikeState(point.ContextId, worker.Id, point.Hearth, point.TargetId,
                point.X, point.Z, StrikePhase.Moving);
        }
    }

    public bool Start(int context)
    {
        var site = _rally.Site;
        if (!Eligible(state) || !ReferenceEquals(Live(owner, state), villager) || Brain.GetValue(villager) is not ActorBrain brain) return false;
        var marker = _joiningPoint ?? site.Marker(context, state.id, _slot);
        if (marker.ContextId != context) return false;
        if (_joiningPoint != null && site.Target.BuildingState.lifted)
        {
            Wait(marker);
            return true;
        }
        if (!StrikeSite.Available(site.Target) || site.Target.Field != site.Origin || site.Target.Size != site.Size) return false;
        if (_duty is StrikeDuty.Crowd or StrikeDuty.Everyone)
        {
            if (SafeTask(brain, state, out var reason) == null)
            {
                Wait(marker);
#if TEMPORARY_EFFECTS_TEST
                Plugin.LogInfo($"Strike #{context}: pending villager {Id}, reason={reason}");
#endif
                return true;
            }
        }
        else if (!Matches(state, _duty) || _selected == null || !ReferenceEquals(_selected, Interruptible(brain, state, _duty))) return false;
        _selected = null;
        return TakeOver(brain, marker);
    }

    private void Wait(StrikeState marker)
    {
        _marker = new StrikeState(marker.ContextId, Id, marker.Hearth, marker.TargetId, marker.X, marker.Z, StrikePhase.Pending);
        _marker.Save(state.tasksStringStates);
    }

    private bool TakeOver(ActorBrain brain, StrikeState marker)
    {
        if (Behaviour.GetValue(brain) is not BaseBehaviourTask root) return false;
        var target = _rally.Site.Target;
        _marker = marker;
        marker.Save(state.tasksStringStates);
        if (StrikeTask.Install(brain, villager, root, marker, Facing(marker, target)) == null) return false;
#if TEMPORARY_EFFECTS_TEST
        Plugin.LogInfo($"Strike #{marker.ContextId}: villager {state.id}, work {state.workId}, task {state.tasksStack.Peek().type}, " +
            $"{target.GetType().Name} {target.Id}, point=({marker.X}, {marker.Z})");
        TraceResident("before", owner, state, _duty);
#endif
        villager.StopCurrentTask();
#if TEMPORARY_EFFECTS_TEST
        TraceResident("after", owner, state, _duty);
#endif
        return CurrentTask() is { } task && OwnsTop(brain, task);
    }

    public static void AttachSaved(ActorBrain brain, IStateService owner, IGameModelService models)
    {
        if (ActorField.GetValue(brain) is not Villager actor || actor.state is not { isAlive: true, perks.charmOwnerId: 0 } state ||
            state.tasksStringStates?.ContainsKey(StrikeState.Key) != true ||
            StrikeState.Read(state.tasksStringStates, state.id, owner.HookedEffects) is not { Phase: not StrikePhase.Pending } marker ||
            !owner.Actors.villagers.Contains(state) || models.GetEffect(StrikeState.Key) is not TemporaryEffectModel ||
            Behaviour.GetValue(brain) is not BaseBehaviourTask root || Resolve(marker) is not { } target) return;
        StrikeTask.Install(brain, actor, root, marker, Facing(marker, target));
    }

    public static List<StrikeWorker> Restore(IStateService owner, int context)
    {
        var workers = new List<StrikeWorker>();
        var ids = new HashSet<int>();
        Rally? rally = null;
        StrikeSite? fallback = null;
        foreach (var state in owner.Actors.villagers)
        {
            var marker = StrikeState.Read(state.tasksStringStates, state.id, owner.HookedEffects);
            if (marker?.ContextId != context) continue;
            if (!Eligible(state) || Live(owner, state) is not { } actor)
            {
                if (state.perks?.charmOwnerId > 0 || state.tasksStack != null && HasSequence(state, ActorTaskType.Charmed))
                    state.tasksStringStates[StrikeState.ExcludedKey] = StrikeState.Identity(context, state.id);
                marker.Remove(state.tasksStringStates);
                continue;
            }
            var target = Resolve(marker);
            if (target == null)
            {
                // Demolition may have been saved before the next rally update. No strike leaf
                // was attached for this missing target, so re-enter through the safe pending path.
                if (!marker.Hearth && MainHearth() is { } hearth)
                    fallback ??= StrikeSite.Find(GameController.Instance.GameServices, owner.Actors.villagers.Count, hearth);
                if (marker.Hearth || fallback == null)
                {
                    marker.Remove(state.tasksStringStates);
                    continue;
                }
                target = fallback.Target;
                var point = fallback.Marker(context, state.id, workers.Count);
                marker = new StrikeState(context, state.id, true, target.Id, point.X, point.Z, StrikePhase.Pending);
                marker.Save(state.tasksStringStates);
            }
            if (!ids.Add(state.id)) continue;
            // Saved points are authoritative. Only a later move needs a new set of cells.
            rally ??= new Rally(new StrikeSite(target), 0);
            var worker = new StrikeWorker(owner, actor, state)
            {
                _marker = marker, _rally = rally, _slot = workers.Count, _duty = StrikeDuty.Crowd
            };
            if (!ReferenceEquals(rally.Site.Target, target)) worker.Stop();
            else workers.Add(worker);
        }
        if (rally != null) rally.Capacity = workers.Count;
        return workers;
    }

    private StrikeTask? CurrentTask() => ReferenceEquals(Live(owner, state), villager) &&
        Brain.GetValue(villager) is ActorBrain brain && Behaviour.GetValue(brain) is BaseBehaviourTask root &&
        root.GetTasks() is { Length: >= 3 } tasks && tasks[2] is StrikeTask task && task.ContextId == _marker?.ContextId ? task : null;

    // A type match is insufficient: another IdleWalk may already belong to a new profession.
    private static bool OwnsTop(ActorBrain brain, ActorTask? task) =>
        task != null && LiveStack.GetValue(brain) is Stack<ActorTask> { Count: > 0 } stack && ReferenceEquals(stack.Peek(), task) &&
        ActorField.GetValue(brain) is Villager actor && actor.state?.tasksStack is { Count: > 0 } saved &&
        saved.Peek() is { } current && ReferenceEquals(task.GetState(), current);

    // All participants share one destination and one layout per move, including after reload.
    private sealed class Rally(StrikeSite site, int capacity)
    {
        public StrikeSite Site { get; private set; } = site;
        public int Capacity { get; set; } = capacity;
        public int Revision { get; private set; }
        private bool _lost;

        public bool Refresh()
        {
            if (_lost) return false;
            var target = Site.Target;
            if (target != null && !target.IsRemoved.Value && target.BuildingState.lifted) return true;
            if (target != null && StrikeSite.Available(target) && target.Field == Site.Origin && target.Size == Site.Size) return true;
            var services = GameController.Instance.GameServices;
            var next = target != null ? StrikeSite.Find(services, Capacity, target) : null;
            if (next == null && target is Decoration && MainHearth() is { } hearth)
                next = StrikeSite.Find(services, Capacity, hearth);
            if (next == null) { _lost = true; return false; }
            Site = next;
            Revision++;
            return true;
        }
    }

    public bool RefreshSite()
    {
        if (_marker is not { } marker || !marker.Owns(state.tasksStringStates) ||
            !Eligible(state) || !ReferenceEquals(Live(owner, state), villager) ||
            Brain.GetValue(villager) is not ActorBrain brain || !_rally.Refresh()) return false;
        var site = _rally.Site;
        if (Pending)
        {
            if (_revision != _rally.Revision)
            {
                Wait(site.Marker(marker.ContextId, Id, _slot));
                _revision = _rally.Revision;
                marker = _marker!;
            }
            if (site.Target.BuildingState.lifted || SafeTask(brain, state, out _) == null) return true;
            return TakeOver(brain, new StrikeState(marker.ContextId, Id, marker.Hearth, marker.TargetId,
                marker.X, marker.Z, StrikePhase.Moving));
        }
        if (CurrentTask() is not { } task)
        {
            // A replacement profession may already be carrying goods. Re-enter through SafeTask,
            // never cancel a foreign stack or restore the previous workplace.
            if (Behaviour.GetValue(brain) is not BaseBehaviourTask root ||
                Array.Exists(root.GetTasks(), t => t is StrikeTask) ||
                LiveStack.GetValue(brain) is Stack<ActorTask> stack && stack.Any(t => t is StrikeTask)) return false;
            Wait(marker);
            return true;
        }
        if (_revision == _rally.Revision || !OwnsTop(brain, task)) return true;
        var next = site.Marker(marker.ContextId, Id, _slot);
        task.Redirect(next, Facing(next, site.Target));
        _marker = next;
        _revision = _rally.Revision;
#if TEMPORARY_EFFECTS_TEST
        Plugin.LogInfo($"Strike #{next.ContextId}: redirected villager {Id} to {site.Target.GetType().Name} {next.TargetId}, cell={site.Cell(_slot)}");
#endif
        return true;
    }

    public void Disarm()
    {
        if (ReferenceEquals(owner, GameController.Instance?.GameServices?.StateService))
            _marker?.Remove(state.tasksStringStates);
    }

    public void Stop()
    {
        Disarm();
        if (Pending) return;
        if (CurrentTask() is not { } task) return;
        task.Detach();
        if (state.isAlive && Brain.GetValue(villager) is ActorBrain brain && OwnsTop(brain, task)) villager.StopCurrentTask();
    }
}
