using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Eremite;
using Eremite.Buildings;
using Eremite.Characters;
using Eremite.Characters.Behaviours;
using Eremite.Characters.Villagers;
using Eremite.Controller;
using Eremite.Model;
using Eremite.Model.Effects;
using Eremite.Model.State;
using Eremite.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

internal static partial class Program
{
    // Observe the actual InjectState -> Restore sequence without Unity RNG or a live nav agent.
    private sealed class RestoreWalk : IdleWalk
    {
        public Func<VillagerState, bool> HasMarker;
        public bool Restored;
        protected override void OnSetUp() { }
        protected override UnityEngine.Pose InitHook()
        {
            if (!HasMarker(((Villager)actor).state)) throw new Exception("Missing participant in InitHook");
            return default(UnityEngine.Pose);
        }
        protected override void OnRestore() { Restored = true; }
    }

    private static void SaveStrike(GameState snapshot, string file)
    {
        // Only the computed Euler getter needs a Unity icall. Keep quaternion fields and game JsonIO.
        var contract = (JsonObjectContract)new JsonSerializer().ContractResolver.ResolveContract(typeof(UnityEngine.Quaternion));
        var angles = contract.Properties["eulerAngles"];
        var ignored = angles.Ignored;
        try { angles.Ignored = true; Save(snapshot, file); }
        finally { angles.Ignored = ignored; }
    }

    private static void WriteResidents(Assembly plugin, GameState snapshot, int context)
    {
        snapshot.actors = new ActorsState();
        var type = plugin.GetType("AtS.GGintegration.Game.StrikeState");
        var phase = plugin.GetType("AtS.GGintegration.Game.StrikePhase");
        foreach (var id in new[] { 71, 72, 73, 74 })
        {
            var v = new VillagerState { id = id, workId = id == 72 ? 88 : 54, workplaceIndex = 1,
                behaviour = id == 72 ? ActorTaskType.Woodcutter : id == 73 ? ActorTaskType.Farmer : ActorTaskType.Craftsman };
            snapshot.actors.villagers.Add(v);
            v.tasksStringStates["foreign"] = "keep";
            if (id == 74)
            {
                v.tasksStringStates["ATS.GG-Integration.Strike.v1.Excluded"] = context + ":74:";
                continue;
            }
            v.tasksStack.Push(new ActorTaskState(v.behaviour) { started = true, completed = true });
            v.tasksStack.Push(new ActorTaskState(id == 73 ? ActorTaskType.ReturnToStore : ActorTaskType.IdleWalk) { started = true });
            if (id == 73) v.carriedGood = new Good(flour, 3);
            var marker = Activator.CreateInstance(type, context, id, false, 42, id - 69.5f, 4.5f,
                Enum.Parse(phase, id == 71 ? "Moving" : id == 72 ? "Gathered" : "Pending"));
            type.GetMethod("Save").Invoke(marker, new object[] { v.tasksStringStates });
        }
        SaveStrike(snapshot, "strike-group");
    }

    private static void RestoreResidents(Assembly plugin, GameServices services, GameState snapshot, bool active)
    {
        var buildings = Empty<BuildingsService>();
        var target = Empty<Decoration>();
        target.state = Empty<DecorationState>();
        target.state.id = 42;
        target.state.placed = target.state.finished = true;
        target.model = Empty<DecorationModel>();
        target.model.size = UnityEngine.Vector2Int.one;
        typeof(Building).GetField("<IsRemoved>k__BackingField", Private).SetValue(target, new UniRx.ReactiveProperty<bool>(false));
        Set(buildings, "<Decorations>k__BackingField", new Dictionary<int, Decoration> { { 42, target } });
        Set(services, "<BuildingsService>k__BackingField", buildings);
        var villagers = Empty<VillagersService>();
        var actors = new Dictionary<int, Villager>();
        Set(villagers, "<Villagers>k__BackingField", actors);
        Set(services, "<VillagersService>k__BackingField", villagers);
        var worker = plugin.GetType("AtS.GGintegration.StrikeWorker");
        var shim = new HarmonyLib.Harmony("GG.Timer.Tests.Group");
        var skip = new HarmonyLib.HarmonyMethod(typeof(Program).GetMethod("SkipStrikeNavigation", Static));
        var facing = worker.GetMethod("Facing", Static);
        var navigation = typeof(ActorNavAgent).GetMethod("SetDestination", Private);
        shim.Patch(facing, prefix: skip);
        shim.Patch(navigation, prefix: skip);
        try
        {
            foreach (var v in snapshot.actors.villagers)
            {
                var actor = Empty<Villager>();
                actor.state = v;
                actor.navAgent = Empty<ActorNavAgent>();
                var brain = new ActorBrain();
                typeof(Actor).GetField("brain", Private).SetValue(actor, brain);
                Set(brain, "actor", actor);
                BaseBehaviourTask root = v.id == 72 ? (BaseBehaviourTask)new Woodcutter() : new Craftsman();
                Set(brain, "behaviour", root);
                worker.GetMethod("AttachSaved").Invoke(null, new object[] { brain, services.StateService, services.GameModelService });
                actors.Add(v.id, actor);
                var task = root.GetTasks().Single(t => t is IdleWalk);
                Check((task.GetType().Name == "StrikeTask") == (active && v.id <= 72), "strike pre-registration attachment " + v.id);
                if (!active || v.id > 72) continue;
                typeof(ActorBrain).GetMethod("RestoreStack", Private).Invoke(brain, null);
                var live = (Stack<ActorTask>)typeof(ActorBrain).GetField("stack", Private).GetValue(brain);
                Check(live.Peek() == task && ReferenceEquals(task.GetState(), v.tasksStack.Peek()) && task.CanStartTask(),
                    "strike group restores both stack tops " + v.id);
                Check((string)task.GetType().GetMethod("GetDescription").Invoke(task, null) ==
                    "Идёт на забастовку\nДо окончания забастовки: 02:19", "strike resident countdown uses saved native timer");
                // Simulate a later foreign task. No Unity navigation or real workplace is available at expiry.
                live.Push(new IdleWalk());
            }
        }
        finally
        {
            shim.Unpatch(facing, HarmonyLib.HarmonyPatchType.Prefix, shim.Id);
            shim.Unpatch(navigation, HarmonyLib.HarmonyPatchType.Prefix, shim.Id);
        }
    }

    private static void StrikeSnapshot(Assembly plugin, bool write)
    {
        StrikePlacement(plugin);
        StrikeCancellation(plugin);
        const string file = "strike-moving";
        const string key = "ATS.GG-Integration.Strike.v1";
        var type = plugin.GetType("AtS.GGintegration.Game.StrikeState", true);
        if (write)
        {
            var game = Empty<GameState>();
            game.actors = new ActorsState();
            game.hookedEffects = new GameHookedEffectsState();
            game.hookedEffects.activeEffects.Add(new HookedEffectState
            {
                model = key, contextId = 19, isRemovalHook = true,
                contextType = EffectContextType.ParentEffect, contextModel = key,
                hooks = new[] { new HookState { type = HookLogicType.GameTimePassed, currentFloatAmount = 41.5f } }
            });
            var phase = plugin.GetType("AtS.GGintegration.Game.StrikePhase", true);
            foreach (var id in new[] { 71, 72, 73 })
            {
                var v = new VillagerState { id = id, workId = 54, workplaceIndex = 1, behaviour = ActorTaskType.Craftsman };
                game.actors.villagers.Add(v);
                v.tasksStringStates["foreign"] = "untouched";
                v.tasksStack.Push(new ActorTaskState(v.behaviour) { started = true, completed = true });
                v.tasksStack.Push(new ActorTaskState(ActorTaskType.IdleWalk) { started = true });
                if (id == 73) continue;
                var marker = Activator.CreateInstance(type, id == 71 ? 19 : 18, id, false, 42, -2.25f, 4.5f,
                    Enum.Parse(phase, "Moving"));
                type.GetMethod("Save").Invoke(marker, new object[] { v.tasksStringStates });
            }
            SaveStrike(game, file);
        }

        var snapshot = Load(file);
        var service = Empty<StateService>();
        service.InjectState(snapshot);
        var timer = service.HookedEffects.activeEffects.Single();
        var villagers = snapshot.actors.villagers;
        var read = type.GetMethod("Read");
        Func<VillagerState, object> decode = v => read.Invoke(null, new object[] { v.tasksStringStates, v.id, service.HookedEffects });
        var worker = villagers.Single(v => v.id == 71);
        var saved = decode(worker);
        StrikeRoster(plugin, Load(file));
        Check(plugin.GetType("AtS.GGintegration.StrikeTask") != null, "strike task available in both builds");
        Check(timer.hooks.Single().currentFloatAmount == 41.5f && worker.workId == 54 && worker.workplaceIndex == 1 &&
            villagers.Count == 3 && villagers.All(v => v.tasksStringStates["foreign"] == "untouched") &&
            villagers.Where(v => decode(v) != null).Single() == worker &&
            (int)type.GetProperty("TargetId").GetValue(saved) == 42 &&
            (float)type.GetProperty("X").GetValue(saved) == -2.25f && (float)type.GetProperty("Z").GetValue(saved) == 4.5f &&
            type.GetProperty("Phase").GetValue(saved).ToString() == "Moving",
            "strike JsonIO: timer, worker, target, phase, stale and foreign states; writer=" + write);

        var actor = Empty<Villager>();
        actor.state = worker;
        var brain = new ActorBrain();
        var root = new Craftsman();
        VerifyTask(plugin, brain, actor, root, saved);
        VerifyTask(plugin, brain, actor, new Woodcutter(), saved);
        foreach (var behaviour in new BaseBehaviourTask[] { new Builder(), new Farmer(), new Gatherer(), new Hauler(),
            new FireKeeper(), new BlightFighter(), new Scout() }) VerifyTask(plugin, brain, actor, behaviour, saved);
        var producing = plugin.GetType("AtS.GGintegration.StrikeWorker", true).GetMethod("Producing");
        Func<bool> eligible = () => (bool)producing.Invoke(null, new object[] { worker });
        Check(!eligible(), "strike ignores idle walks for fresh selection");
        var production = new ActorTaskState(ActorTaskType.ExecuteProductionInWorkshop) { started = true };
        worker.tasksStack.Push(production);
        Check(eligible(), "strike selects active workshop production");
        production.completed = true;
        Check(!eligible(), "strike ignores completed production");
        worker.tasksStack.Pop();
        var duty = plugin.GetType("AtS.GGintegration.StrikeDuty");
        Check(duty != null, "strike selectable work scenarios");
        var crowd = plugin.GetType("AtS.GGintegration.StrikeWorker").GetMethod("Eligible", Static);
        Check(crowd != null, "strike crowd admission available");
        Func<bool> joins = () => (bool)crowd.Invoke(null, new object[] { worker });
        var previousJob = worker.behaviour;
        worker.behaviour = ActorTaskType.Builder;
        worker.workId = 0;
        Check(joins(), "strike admits unassigned resident");
        foreach (var job in new[] { ActorTaskType.FireKeeper, ActorTaskType.Scout, ActorTaskType.BlightFighter, ActorTaskType.Farmer })
        {
            worker.behaviour = job;
            Check(joins(), "strike no profession exemption " + job);
        }
        worker.behaviour = ActorTaskType.HaulerAutomaton;
        Check(!joins(), "strike excludes automaton");
        worker.behaviour = previousJob;
        worker.workId = 54;
        worker.isAlive = false;
        Check(!joins(), "strike excludes dead");
        worker.isAlive = true;
        worker.perks.charmOwnerId = 7;
        Check(!joins(), "strike excludes kelpie");
        worker.perks.charmOwnerId = 0;
        foreach (var status in new[] { ActorTaskType.Die, ActorTaskType.Charmed, ActorTaskType.Leave })
        {
            worker.tasksStack.Push(new ActorTaskState(status) { started = true });
            Check(!joins(), "strike excludes active status " + status);
            worker.tasksStack.Pop();
        }
        var matches = plugin.GetType("AtS.GGintegration.StrikeWorker").GetMethod("Matches");
        Func<string, bool> accepts = name => (bool)matches.Invoke(null, new object[] { worker, Enum.Parse(duty, name) });
        foreach (var item in new[] {
            "Production:ExecuteProductionInWorkshop", "Construction:ExecuteConstruction", "Materials:ReturnWithIngredients",
            "Harvest:HarvestDeposit", "Harvest:HarvestTree", "Return:ReturnToStore", "Field:ExecutePlanting", "Field:ExecuteHarvesting",
            "Field:ExecutePlowing", "Pickup:CollectRequestedProduct", "Delivery:StoreRequestedProduct",
            "Fuel:ReturnWithFuel", "Blight:BurnCyst", "Investigation:ExecuteWorkingOnRelic", "Break:Rest" })
        {
            var pair = item.Split((char)58);
            worker.behaviour = pair[0] == "Return" ? ActorTaskType.Woodcutter : ActorTaskType.Craftsman;
            var top = new ActorTaskState((ActorTaskType)Enum.Parse(typeof(ActorTaskType), pair[1])) { started = true };
            if (pair[0] == "Materials") worker.tasksStack.Push(new ActorTaskState(ActorTaskType.DeliverMaterials) { started = true });
            worker.tasksStack.Push(top);
            worker.carriedGood = pair[0] == "Delivery" || pair[0] == "Fuel" || pair[0] == "Materials" ? new Good(flour, 3) : Good.None;
            Check(accepts(pair[0]) && Enum.GetNames(duty).Count(accepts) == 1, "strike unique filter " + item);
            if (pair[0] == "Return")
            {
                worker.behaviour = ActorTaskType.Farmer;
                Check(!accepts(pair[0]), "strike does not drop harvested crops during return");
                worker.behaviour = ActorTaskType.Gatherer;
                Check(accepts(pair[0]), "strike accepts gatherer returning to camp");
            }
            top.completed = true;
            Check(!accepts(pair[0]), "strike skips completed " + pair[1]);
            worker.tasksStack.Pop();
            if (pair[0] == "Materials") worker.tasksStack.Pop();
        }
        worker.carriedGood = Good.None;
        foreach (var typeId in new[] { ActorTaskType.ReturnToStoreBatch, ActorTaskType.ReturnToStoreAnyBatch,
            ActorTaskType.Die, ActorTaskType.Charmed, ActorTaskType.StoreRequestedProduct })
        {
            worker.tasksStack.Push(new ActorTaskState(typeId) { started = true });
            Check(!Enum.GetNames(duty).Any(accepts), "strike ignores automaton, status or empty delivery: " + typeId);
            worker.tasksStack.Pop();
        }
        var walk = new RestoreWalk { HasMarker = v => decode(v) != null };
        var tasks = root.GetTasks();
        tasks[Array.FindIndex(tasks, t => t is IdleWalk)] = walk;
        Set(brain, "actor", actor);
        Set(brain, "behaviour", root);
        // Full profession setup requires a live workshop. Only the restored leaf needs an actor here.
        walk.SetUp(actor, brain, new ActorTaskState(walk.Type));
        typeof(ActorBrain).GetMethod("RestoreStack", Private).Invoke(brain, null);
        var active = typeof(ActorBrain).GetMethod("GetActiveTask", Private).Invoke(brain, null);
        Check(ReferenceEquals(active, walk) && walk.Restored && ReferenceEquals(walk.GetState(), worker.tasksStack.Peek()) &&
            ReferenceEquals(root.GetState(), worker.tasksStack.Last()) && worker.tasksStack.Count == 2,
            "strike ActorBrain.RestoreStack: marker before restore and in InitHook, both stacks aligned");

        // Repeat on the production leaf. Suppress only the call into Unity navigation.
        var navigation = new HarmonyLib.Harmony("GG.Timer.Tests.Strike");
        var restore = typeof(ActorNavAgent).GetMethod("SetDestination", Private);
        navigation.Patch(restore, prefix: new HarmonyLib.HarmonyMethod(typeof(Program).GetMethod("SkipStrikeNavigation", Static)));
        try
        {
            // RestoreStack reverses the deserialized stack in place. Never restore an already live stack.
            worker = Load(file).actors.villagers.Single(v => v.id == 71);
            actor.state = worker;
            actor.navAgent = Empty<ActorNavAgent>();
            brain = new ActorBrain();
            root = new Craftsman();
            Set(brain, "actor", actor);
            Set(brain, "behaviour", root);
            var task = (ActorTask)plugin.GetType("AtS.GGintegration.StrikeTask").GetMethod("Install").Invoke(null,
                new object[] { brain, actor, root, saved, new UnityEngine.Pose(new UnityEngine.Vector3(-2.25f, 0, 4.5f), UnityEngine.Quaternion.identity) });
            typeof(ActorBrain).GetMethod("RestoreStack", Private).Invoke(brain, null);
            var destination = (UnityEngine.Vector3)typeof(ActorNavAgent).GetField("position", Private).GetValue(actor.navAgent);
            Check(destination.x == -2.25f && destination.z == 4.5f, "strike restored HookTo destination before pathfinding");
            Check(ReferenceEquals(typeof(ActorBrain).GetMethod("GetActiveTask", Private).Invoke(brain, null), task) &&
                ReferenceEquals(worker.tasksStack.Peek(), task.GetState()) && task.CanStartTask(),
                "strike production task restored into both stacks");
            var owns = plugin.GetType("AtS.GGintegration.StrikeWorker").GetMethod("OwnsTop", Static);
            Func<bool> ownsTop = () => (bool)owns.Invoke(null, new object[] { brain, task });
            Check(ownsTop(), "strike owns both active stack entries");
            var redirect = task.GetType().GetMethod("Redirect");
            Check(redirect != null, "strike can redirect the same owned task");
            var moved = Activator.CreateInstance(type, 19, 71, true, 99, 2.5f, 3.5f,
                Enum.Parse(plugin.GetType("AtS.GGintegration.Game.StrikePhase"), "Moving"));
            var pose = new UnityEngine.Pose(new UnityEngine.Vector3(2.5f, 0, 3.5f), UnityEngine.Quaternion.identity);
            redirect.Invoke(task, new object[] { moved, pose });
            destination = (UnityEngine.Vector3)typeof(ActorNavAgent).GetField("position", Private).GetValue(actor.navAgent);
            Check(ownsTop() && destination.x == 2.5f && destination.z == 3.5f &&
                worker.tasksStringStates[key] == "19:71:1:99:2.5:3.5:1", "strike redirects HookTo and marker without replacing stack");
            var live = (System.Collections.Generic.Stack<ActorTask>)typeof(ActorBrain).GetField("stack", Private).GetValue(brain);
            live.Push(new IdleWalk());
            Check(!ownsTop(), "strike must not stop a replacement task of the same type");
            live.Pop();
            worker.tasksStack.Push(new ActorTaskState(ActorTaskType.IdleWalk));
            Check(!ownsTop(), "strike must not stop a mismatched state stack");
            worker.tasksStack.Pop();
            var current = worker.tasksStringStates[key];
            worker.tasksStringStates[key] = "20:71:0:42:1.5:2.5:1";
            Check(!task.CanStartTask(), "strike stale context cannot take over a new strike");
            redirect.Invoke(task, new object[] { moved, pose });
            task.GetType().GetMethod("OnMovementCompleted").Invoke(task, null);
            Check(worker.tasksStringStates[key].StartsWith("20:"), "strike stale movement cannot rewrite a new marker");
            worker.tasksStringStates[key] = current;
            worker.perks.charmOwnerId = 24;
            task.GetType().GetMethod("OnUpdate").Invoke(task, null);
            Check(task.GetState().completed && !worker.tasksStringStates.ContainsKey(key) && worker.perks.charmOwnerId == 24 &&
                root.GetTasks().Single(t => t is IdleWalk).GetType() == typeof(IdleWalk), "strike yields without cancelling real charm");

            // A detached leaf left on the stack must finish even without charm.
            worker.perks.charmOwnerId = 0;
            task.GetState().completed = false;
            task.GetType().GetMethod("OnUpdate").Invoke(task, null);
            Check(ownsTop() && task.GetState().completed, "strike release before pop completes on next update");

            // ClearCurrentStack pops the leaf before cancellation. No live Unity view or navigation remains.
            worker.tasksStack.Last().started = false;
            task.GetState().started = true;
            Set(task, "_praying", true);
            actor.navAgent = null;
            typeof(ActorBrain).GetMethod("ClearCurrentStack", Private).Invoke(brain, null);
            Check(live.Count == 0 && worker.tasksStack.Count == 0 && !task.GetState().started && !task.GetState().completed,
                "strike release after pop drains both stacks and resets leaf without navigation");
        }
        finally { navigation.Unpatch(restore, HarmonyLib.HarmonyPatchType.Prefix, navigation.Id); }
    }

    private static void StrikeRoster(Assembly plugin, GameState snapshot)
    {
        const string key = "ATS.GG-Integration.Strike.v1";
        var instance = typeof(GameController).GetField("<Instance>k__BackingField", Static);
        var previous = instance.GetValue(null);
        var game = Empty<GameController>();
        var services = Empty<GameServices>();
        var owner = Empty<StateService>();
        owner.InjectState(snapshot);
        var buildings = Empty<BuildingsService>();
        var target = Empty<Decoration>();
        target.state = Empty<DecorationState>();
        target.state.id = 42;
        target.state.placed = target.state.finished = true;
        target.model = Empty<DecorationModel>();
        target.model.size = UnityEngine.Vector2Int.one;
        typeof(Building).GetField("<IsRemoved>k__BackingField", Private).SetValue(target, new UniRx.ReactiveProperty<bool>(false));
        Set(buildings, "<Decorations>k__BackingField", new Dictionary<int, Decoration> { { 42, target } });
        var villagers = Empty<VillagersService>();
        var actors = new Dictionary<int, Villager>();
        Set(villagers, "<Villagers>k__BackingField", actors);
        Set(services, "<VillagersService>k__BackingField", villagers);
        Set(services, "<BuildingsService>k__BackingField", buildings);
        Set(services, "<StateService>k__BackingField", owner);
        Set(game, "<GameServices>k__BackingField", services);
        var type = plugin.GetType("AtS.GGintegration.StrikeWorker");
        foreach (var v in snapshot.actors.villagers)
        {
            var actor = actors[v.id] = Empty<Villager>();
            actor.state = v;
            var brain = new ActorBrain();
            Set(brain, "actor", actor);
            typeof(Actor).GetField("brain", Private).SetValue(actor, brain);
            if (v.id == 73) continue;
            v.tasksStringStates[key] = "19:" + v.id + ":0:42:1.5:2.5:0";
            v.behaviour = ActorTaskType.Farmer;
            v.tasksStack.Clear();
            v.tasksStack.Push(new ActorTaskState(ActorTaskType.ReturnToStore) { started = true });
            v.carriedGood = new Good(flour, 3);
        }
        instance.SetValue(null, game);
        try
        {
            var restored = (System.Collections.IList)type.GetMethod("Restore").Invoke(null, new object[] { owner, 19 });
            Check(restored.Count == 2 && restored.Cast<object>().All(w => (bool)type.GetProperty("Pending").GetValue(w)),
                "strike restore full pending group without unmarked resident");
            var refresh = type.GetMethod("RefreshSite");
            Check(restored.Cast<object>().All(w => (bool)refresh.Invoke(w, null)), "strike pending farmers wait while returning crops");
            var resident = actors[71].state;
            var marker = resident.tasksStringStates[key];
            Set(services, "<StateService>k__BackingField", Empty<StateService>());
            type.GetMethod("Stop").Invoke(restored[0], null);
            Check(resident.tasksStringStates.ContainsKey(key), "strike foreign settlement cannot clear the previous marker");
            Set(services, "<StateService>k__BackingField", owner);
            target.state.lifted = true;
            Check((bool)refresh.Invoke(restored[0], null), "strike lift keeps the rally");
            target.state.lifted = false;
            Check((bool)refresh.Invoke(restored[0], null) && resident.tasksStringStates[key] == marker, "strike cancelled lift preserves point");
            resident.tasksStringStates[key] = "20:71:0:42:1.5:2.5:0";
            Check(!(bool)refresh.Invoke(restored[0], null), "strike pending worker yields to another context");
            resident.tasksStringStates[key] = "19:71:0:42:1.5:2.5:1";
            var changed = (System.Collections.IList)type.GetMethod("Restore").Invoke(null, new object[] { owner, 19 });
            var brain = (ActorBrain)typeof(Actor).GetField("brain", Private).GetValue(actors[71]);
            Set(brain, "behaviour", new Farmer());
            resident.workId = 123;
            Check((bool)refresh.Invoke(changed[0], null) && (bool)refresh.Invoke(changed[0], null) &&
                resident.tasksStringStates[key] == marker && resident.workId == 123 && resident.carriedGood.amount == 3,
                "strike replaced behaviour defers takeover without cancelling harvest or reverting assignment");
            resident.tasksStack.Push(new ActorTaskState(ActorTaskType.Leave) { started = true });
            Check(!(bool)refresh.Invoke(restored[0], null), "strike yields to leave");
            resident.tasksStack.Pop();
            Check((bool)refresh.Invoke(restored[0], null), "strike retains living resident when loss was prevented before death");
            resident.isAlive = false;
            Check(!(bool)refresh.Invoke(restored[0], null) && (bool)refresh.Invoke(restored[1], null), "strike death is local");
            resident.isAlive = true;
            actors[71].state.perks.charmOwnerId = 99;
            var mode = Enum.Parse(plugin.GetType("AtS.GGintegration.StrikeDuty"), "Everyone");
            var candidates = (System.Collections.IList)type.GetMethod("Candidates").Invoke(null, new object[] { owner, mode });
            Check(candidates.Cast<object>().Select(w => (int)type.GetProperty("Id").GetValue(w)).OrderBy(id => id).SequenceEqual(new[] { 72, 73 }),
                "strike live roster excludes kelpie, separate from restored membership");
            Check(!(bool)refresh.Invoke(restored[0], null) && (bool)refresh.Invoke(restored[1], null),
                "strike pending kelpie loss independent of other participant");
            foreach (var w in restored) type.GetMethod("Stop").Invoke(w, null);
            Check(snapshot.actors.villagers.All(v => !v.tasksStringStates.ContainsKey(key)) &&
                actors[72].state.carriedGood.amount == 3 && actors[72].state.tasksStack.Peek().type == ActorTaskType.ReturnToStore,
                "strike cancellation during pending does not stop or change cargo");
            var impact = plugin.GetType("AtS.GGintegration.StrikeImpact");
            var group = Activator.CreateInstance(impact, owner);
            impact.GetProperty("ContextId").SetValue(group, 19);
            var existing = actors[72].state;
            resident.tasksStringStates[key] = marker;
            existing.tasksStringStates[key] = "19:72:0:42:1.5:2.5:0";
            impact.GetMethod("Restore").Invoke(group, null);
            resident.perks.charmOwnerId = 0;
            Check(resident.tasksStringStates.ContainsKey(key + ".Excluded"), "strike charm at load excludes participant after cure");
            target.state.lifted = true;
            Func<int> recruit = () => (int)impact.GetMethod("Recruit").Invoke(group, null);
            Check(recruit() == 1 && recruit() == 0 && !resident.tasksStringStates.ContainsKey(key) &&
                actors[73].state.tasksStringStates[key] == "19:73:0:42:1.5:2.5:0" &&
                existing.tasksStringStates[key] == "19:72:0:42:1.5:2.5:0", "strike repeat after restore shares lifted target without duplicates or kelpie");
            target.state.lifted = false;
            impact.GetMethod("Remove").Invoke(group, null);
            Check(snapshot.actors.villagers.All(v => !v.tasksStringStates.ContainsKey(key)), "strike repeat releases joined pending workers");
            Check(!resident.tasksStringStates.ContainsKey(key + ".Excluded"), "strike restored exclusion cleared on release");
            target.IsRemoved.Value = true;
            var hearth = Empty<Hearth>();
            hearth.state = Empty<HearthState>();
            hearth.state.id = 8;
            hearth.state.placed = hearth.state.finished = true;
            hearth.state.field = new UnityEngine.Vector2Int(4, 4);
            hearth.model = Empty<HearthModel>();
            hearth.model.size = UnityEngine.Vector2Int.one;
            typeof(Building).GetField("<IsRemoved>k__BackingField", Private).SetValue(hearth, new UniRx.ReactiveProperty<bool>(false));
            Set(buildings, "<Hearths>k__BackingField", new Dictionary<int, Hearth> { { 8, hearth } });
            var site = plugin.GetType("AtS.GGintegration.StrikeSite");
            var lookup = site.GetMethod("Find");
            var placement = new HarmonyLib.Harmony("GG.Timer.Tests.RestoreSite");
            placement.Patch(lookup, prefix: new HarmonyLib.HarmonyMethod(typeof(Program).GetMethod("RestoreTerrain", Static)));
            try
            {
                resident.tasksStringStates[key] = marker;
                existing.tasksStringStates[key] = "19:72:0:42:1.5:2.5:2";
                var moved = (System.Collections.IList)type.GetMethod("Restore").Invoke(null, new object[] { owner, 19 });
                Check(moved.Count == 2 && new[] { resident, existing }.All(v =>
                    v.tasksStringStates[key].StartsWith("19:" + v.id + ":1:8:") && v.tasksStringStates[key].EndsWith(":0")),
                    "strike saved before demolition update resumes safely at hearth");
                hearth.IsRemoved.Value = true;
                var gone = (System.Collections.IList)type.GetMethod("Restore").Invoke(null, new object[] { owner, 19 });
                Check(gone.Count == 0 && !existing.tasksStringStates.ContainsKey(key), "strike lost all targets cleans up");
            }
            finally { placement.Unpatch(lookup, HarmonyLib.HarmonyPatchType.Prefix, placement.Id); }
        }
        finally { instance.SetValue(null, previous); }
    }

    private static bool RestoreTerrain(MethodBase __originalMethod, Building specific, int count, ref object __result)
    {
        Func<UnityEngine.Vector2Int, bool> free = p => true;
        Func<int, int> draw = n => 0;
        __result = __originalMethod.DeclaringType.GetMethod("Around", Static).Invoke(null,
            new object[] { specific, 12, 12, free, draw, count });
        return false;
    }

    private static void StrikePlacement(Assembly plugin)
    {
        var type = plugin.GetType("AtS.GGintegration.StrikeSite");
        Check(type != null, "strike bounded rally placement available in both builds");
        var buildings = Empty<BuildingsService>();
        var decorations = new Dictionary<int, Decoration>();
        var hearths = new Dictionary<int, Hearth>();
        Set(buildings, "<Decorations>k__BackingField", decorations);
        Set(buildings, "<Hearths>k__BackingField", hearths);
        var choose = type.GetMethod("Choose", Static);
        var visited = new HashSet<UnityEngine.Vector2Int>();
        Func<UnityEngine.Vector2Int, bool> free = p => true;
        Func<UnityEngine.Vector2Int, bool> probe = p =>
        {
            if (p.x < 0 || p.y < 0 || p.x >= 12 || p.y >= 10) throw new Exception("out of bounds");
            visited.Add(p);
            return free(p);
        };
        Func<int, int> draw = n => 0;
        Func<object> select = () => choose.Invoke(null, new object[] { buildings, 12, 10, probe, draw, 30 });
        Func<object, Building> target = s => (Building)type.GetProperty("Target").GetValue(s);
        Func<object, int, UnityEngine.Vector2Int> cell = (s, i) => (UnityEngine.Vector2Int)type.GetMethod("Cell").Invoke(s, new object[] { i });
        Check(select() == null, "strike no decoration or hearth");
        var hearth = Empty<Hearth>();
        hearth.state = Empty<HearthState>();
        hearth.state.id = 1;
        hearth.state.finished = hearth.state.placed = true;
        hearth.state.field = new UnityEngine.Vector2Int(8, 6);
        hearth.model = Empty<HearthModel>();
        hearth.model.size = new UnityEngine.Vector2Int(3, 3);
        var removed = typeof(Building).GetField("<IsRemoved>k__BackingField", Private);
        removed.SetValue(hearth, new UniRx.ReactiveProperty<bool>(false));
        hearths.Add(1, hearth);
        var statue = Empty<Decoration>();
        statue.state = Empty<DecorationState>();
        statue.state.id = 2;
        statue.state.placed = true;
        statue.model = Empty<DecorationModel>();
        statue.model.size = new UnityEngine.Vector2Int(3, 1);
        statue.state.rotation = 1;
        removed.SetValue(statue, new UniRx.ReactiveProperty<bool>(false));
        decorations.Add(2, statue);
        Check(ReferenceEquals(target(select()), hearth), "strike unfinished decoration falls back to main hearth");
        statue.state.finished = true;
        statue.IsRemoved.Value = true;
        Check(ReferenceEquals(target(select()), hearth), "strike removed decoration ignored");
        statue.IsRemoved.Value = false;
        statue.state.lifted = true;
        Check(ReferenceEquals(target(select()), hearth), "strike lifted decoration ignored");
        statue.state.lifted = false;
        visited.Clear();
        var site = select();
        Check(ReferenceEquals(target(site), statue) && !visited.Any(p => p.x == 0 && p.y < 3) &&
            cell(site, 0).x <= 1 && cell(site, 0).y <= 3 && visited.Count == 21,
            "strike rotated footprint at map corner, three bounded rings");
        free = p => p.x == 2 && p.y == 1;
        site = select();
        Check(cell(site, 0) == new UnityEngine.Vector2Int(2, 1) && cell(site, 99) == cell(site, 0),
            "strike expands then reuses only passable position");
        var marker = type.GetMethod("Marker").Invoke(site, new object[] { 19, 71, 0 });
        var fields = new Dictionary<string, string>();
        marker.GetType().GetMethod("Save").Invoke(marker, new object[] { fields });
        Check(fields.Values.Single() == "19:71:0:2:2.5:1.5:1", "strike decoration marker uses cell center and target id");
        var second = Empty<Decoration>();
        second.state = Empty<DecorationState>();
        second.state.id = 3;
        second.state.placed = second.state.finished = true;
        second.state.field = new UnityEngine.Vector2Int(6, 2);
        second.model = statue.model;
        removed.SetValue(second, new UniRx.ReactiveProperty<bool>(false));
        decorations.Add(3, second);
        free = p => p.x == 6;
        Check(ReferenceEquals(target(select()), second), "strike tries remaining decorations before hearth");
        free = p => true;
        var firstDraw = target(select());
        draw = n => n - 1;
        Check(!ReferenceEquals(target(select()), firstDraw), "strike identical decoration models are separate draws");
        decorations.Remove(3);
        free = p => p.x == 11 && p.y == 9;
        Check(ReferenceEquals(target(select()), hearth), "strike blocked decoration uses hearth");
        free = p => false;
        Check(select() == null, "strike no safe position refuses takeover");
        var terrain = type.GetMethod("Terrain", Static);
        Func<object, bool> accepts = o => (bool)terrain.Invoke(null, new[] { o });
        Check(accepts(Empty<Eremite.View.Field>()) && accepts(Empty<Road>()) && !accepts(statue) && !accepts(null),
            "strike terrain allows roads and ground only");
    }

    private static bool SkipStrikeNavigation() => false;

    // Build the two matching stacks just before interruption. Game code pops them and runs Cancel/End.
    private static void CancelWork(Villager actor, params ActorTask[] tasks)
    {
        var brain = new ActorBrain();
        Set(brain, "actor", actor);
        var stack = (Stack<ActorTask>)typeof(ActorBrain).GetField("stack", Private).GetValue(brain);
        foreach (var task in tasks)
        {
            var state = new ActorTaskState(task.Type) { started = true };
            typeof(ActorTask).GetField("actor", Private).SetValue(task, actor);
            typeof(ActorTask).GetField("state", Private).SetValue(task, state);
            typeof(ActorTask).GetField("brain", Private).SetValue(task, brain);
            stack.Push(task);
            actor.state.tasksStack.Push(state);
        }
        var clear = typeof(ActorBrain).GetMethod("ClearCurrentStack", Private);
        clear.Invoke(brain, null);
        clear.Invoke(brain, null);
        if (stack.Count != 0 || actor.state.tasksStack.Count != 0 || actor.state.workId != 54 || actor.state.workplaceIndex != 1)
            throw new Exception("stack or workplace changed");
    }

    private static void StrikeCancellation(Assembly plugin)
    {
        var actor = Empty<Villager>();
        var v = actor.state = new VillagerState { id = 71, workId = 54, workplaceIndex = 1,
            isHavingBreak = true, restProgress = 0.6f, lastNeedsFulfillment = 17 };
        var needs = new FulfillNeeds();
        Set(needs, "villager", actor);
        CancelWork(actor, needs, new Rest());
        Check(!v.isHavingBreak && v.restProgress == 0.6f && v.lastNeedsFulfillment == 17,
            "strike cancel rest preserves progress without satisfying needs");

        var shop = Empty<Workshop>();
        var order = new WorkshopProductionState { startTime = 1, worker = v.id, progress = 0.99f,
            ingredients = new List<Good> { new Good(flour, 3) } };
        var other = new WorkshopProductionState { startTime = 1, worker = 72 };
        shop.state = Empty<WorkshopState>();
        shop.state.id = 54;
        shop.state.ingredientsStorage = new GoodsCollection();
        shop.state.production = new[] { other, order };
        Set(shop, "listsPool", new Queue<List<Good>>());
        var work = new ProduceInWorkshop();
        Set(work, "workshop", shop);
        Set(work, "production", order);
        CancelWork(actor, work);
        Check(shop.state.ingredientsStorage.GetAmount(flour) == 3 && shop.state.production[1] == null &&
            shop.state.production[0] == other, "strike workshop returns ingredients once, keeps neighbour");

        var sites = new LimitedGoodsCollection(new[] { new Good(flour, 12) });
        shop.state.deliveredGoods = sites;
        sites.ReserveSpace(flour, 2);
        sites.ReserveSpace(flour, 3);
        v.servedGoodRequest = new GoodRequest(new Good(flour, 3), 9, 54);
        var materials = new DeliverMaterials();
        Set(materials, "building", shop);
        CancelWork(actor, materials);
        Check(sites.GetReservedAmount(flour) == 2 && v.servedGoodRequest.IsNone(),
            "strike construction releases only own reserved space and request");

        var shim = new HarmonyLib.Harmony("GG.Timer.Tests.Work");
        var skip = new HarmonyLib.HarmonyMethod(typeof(Program).GetMethod("SkipStrikeNavigation", Static));
        try
        {
            shim.Patch(typeof(ExecuteConstruction).GetMethod("SwitchAnimations", Private), prefix: skip);
            shim.Patch(typeof(BaseAnimTask).GetMethod("OnEnd", Private), prefix: skip);
            var build = new ExecuteConstruction();
            Set(build, "building", shop);
            shop.state.villagersInside = 2;
            CancelWork(actor, build);
            var relic = Empty<Relic>();
            relic.state = Empty<RelicState>();
            relic.state.villagersInside = 2;
            var investigate = new ExecuteWorkingOnRelic();
            Set(investigate, "relic", relic);
            CancelWork(actor, investigate);
            Check(shop.state.villagersInside == 1 && relic.state.villagersInside == 1,
                "strike construction and investigation decrement each worker count once");
            shim.Patch(HarmonyLib.AccessTools.Method(typeof(BaseMB), "LogInfo", new[] { typeof(object) }), prefix: skip);
            var goods = new BuildingGoodsCollection();
            goods.Add(flour, 10);
            goods.Lock(72, new Good(flour, 2));
            var source = Empty<BuildingStorage>();
            Set(source, "owner", shop);
            Set(source, "<Goods>k__BackingField", goods);
            var carry = new EmptyBuildingStorage();
            Set(carry, "storage", source);
            goods.Lock(v.id, new Good(flour, 3));
            CancelWork(actor, carry);
            Check(goods.GetAmount(flour) == 8 && !goods.ContainsLock(v.id) && goods.ContainsLock(72),
                "strike before pickup releases own lock only");
            goods.Lock(v.id, new Good(flour, 3));
            v.carriedGood = goods.Take(v.id);
            Check(goods.GetAmount(flour) == 5 && v.carriedGood.amount == 3, "strike goods in transit");
            CancelWork(actor, carry);
            Check(goods.GetAmount(flour) == 8 && goods.FullSum() == 10 && v.carriedGood.IsNone(),
                "strike in transit restores source once and clears cargo");
            StrikeHauling(plugin, actor, shop, source, shim);
        }
        finally { shim.UnpatchSelf(); }
    }

    // Keep the actual storage write; only drop the subsequent Unity sound effect.
    private static IEnumerable<HarmonyLib.CodeInstruction> WithoutStoreSound(IEnumerable<HarmonyLib.CodeInstruction> instructions)
    {
        foreach (var instruction in instructions)
        {
            yield return instruction;
            var method = instruction.operand as MethodInfo;
            if (method == null || method.DeclaringType != typeof(IStorageService) || method.Name != "Store") continue;
            yield return new HarmonyLib.CodeInstruction(System.Reflection.Emit.OpCodes.Ret);
            yield break;
        }
        throw new Exception("Missing native store call");
    }

    private static void StrikeHauling(Assembly plugin, Villager actor, Workshop shop, BuildingStorage source, HarmonyLib.Harmony shim)
    {
        var instance = typeof(GameController).GetField("<Instance>k__BackingField", Static);
        var previous = instance.GetValue(null);
        var game = Empty<GameController>();
        var services = Empty<GameServices>();
        var buildings = Empty<BuildingsService>();
        var main = Empty<Storage>();
        var store = Empty<StorageService>();
        var state = Empty<StateService>();
        var world = Empty<GameState>();
        world.goods = new GoodsStorageState();
        world.trends = new TrendsState();
        world.engine = Empty<EngineState>();
        Set(state, "state", world);
        var board = Empty<GameBlackboardService>();
        Set(board, "<GoodAdded>k__BackingField", new UniRx.Subject<Good>());
        Set(board, "<OnGoodDiscovered>k__BackingField", new UniRx.Subject<string>());
        var sites = new Dictionary<int, Building> { { 54, shop } };
        Set(buildings, "<Buildings>k__BackingField", sites);
        Set(buildings, "<Storages>k__BackingField", new Dictionary<int, Storage> { { 1, main } });
        Set(store, "main", main);
        Set(store, "<LocalStorages>k__BackingField", new Dictionary<int, BuildingStorage> { { 54, source } });
        Set(services, "<BuildingsService>k__BackingField", buildings);
        Set(services, "<StorageService>k__BackingField", store);
        Set(services, "<StateService>k__BackingField", state);
        Set(services, "<GameBlackboardService>k__BackingField", board);
        Set(game, "<GameServices>k__BackingField", services);
        shop.model = Empty<WorkshopModel>();
        Name(shop.model, "Workshop");
        actor.navAgent = Empty<ActorNavAgent>();
        shim.Patch(typeof(ActorNavAgent).GetMethod("Stop"), prefix: new HarmonyLib.HarmonyMethod(typeof(Program).GetMethod("SkipStrikeNavigation", Static)));
        shim.Patch(typeof(ActorTask).GetMethods(Private).Single(m => m.Name == "StoreWithSound" && m.GetParameters().Length == 4),
            transpiler: new HarmonyLib.HarmonyMethod(typeof(Program).GetMethod("WithoutStoreSound", Static)));
        var check = plugin.GetType("AtS.GGintegration.StrikeWorker").GetMethod("Interruptible", Static);
        var duty = plugin.GetType("AtS.GGintegration.StrikeDuty");
        var v = actor.state;
        var goods = source.Goods;
        var brain = new ActorBrain();
        Set(brain, "actor", actor);
        var live = (Stack<ActorTask>)typeof(ActorBrain).GetField("stack", Private).GetValue(brain);
        Func<string, bool> allowed = name => check.Invoke(null, new object[] { brain, v, Enum.Parse(duty, name) }) != null;
        var parcel = new Good(flour, 3);
        var clear = typeof(ActorBrain).GetMethod("ClearCurrentStack", Private);
        Action<ActorTask, bool> push = (task, started) =>
        {
            var entry = new ActorTaskState(task.Type) { started = started };
            typeof(ActorTask).GetField("actor", Private).SetValue(task, actor);
            typeof(ActorTask).GetField("state", Private).SetValue(task, entry);
            live.Push(task);
            v.tasksStack.Push(entry);
        };
        instance.SetValue(null, game);
        try
        {
            var matches = plugin.GetType("AtS.GGintegration.StrikeWorker").GetMethod("Matches");
            var safe = plugin.GetType("AtS.GGintegration.StrikeWorker").GetMethod("SafeTask", Static);
            Func<bool> safeNow = () => safe.Invoke(null, new object[] { brain, v, null }) != null;
            v.behaviour = ActorTaskType.Farmer;
            push(new ReturnToStore(), true);
            var harvest = new object[] { brain, v, null };
            Check(safe.Invoke(null, harvest) == null, "strike crowd defers harvest even without a visible parcel");
            var diagnostic = plugin.GetType("AtS.GGintegration.TemporaryProbe") != null;
            Check((string)harvest[2] == (diagnostic ? "unsafe-phase" : string.Empty), "strike pending reason only in test build");
            live.Pop();
            v.tasksStack.Pop();
            push(new IdleWait(), true);
            Check(safeNow(), "strike crowd admits farmer after delivery");
            live.Push(null);
            v.tasksStack.Push(new ActorTaskState(ActorTaskType.IdleWait) { started = true });
            Check(!safeNow(), "strike malformed live top blocks interruption");
            push(new IdleWait(), true);
            Check(!safeNow() && live.Count == 3 && v.tasksStack.Count == 3, "strike malformed live sibling preserves stacks");
            live.Pop();
            v.tasksStack.Pop();
            live.Pop();
            v.tasksStack.Pop();
            push(new IdleWait(), false);
            typeof(ActorTask).GetField("state", Private).SetValue(live.Peek(), null);
            v.tasksStack.Pop();
            v.tasksStack.Push(null);
            push(new IdleWait(), true);
            Check(!safeNow(), "strike malformed saved sibling blocks interruption");
            live.Pop();
            v.tasksStack.Pop();
            live.Pop();
            v.tasksStack.Pop();
            Check(safeNow(), "strike valid stack still interruptible");
            live.Pop();
            v.tasksStack.Pop();
            Func<string, bool> selectable = name => Enum.IsDefined(duty, name) &&
                (bool)matches.Invoke(null, new object[] { v, Enum.Parse(duty, name) }) && allowed(name);
            v.behaviour = ActorTaskType.Craftsman;
            foreach (var loaded in new[] { false, true })
            {
                var mode = loaded ? "ExportDelivery" : "ExportPickup";
                var carry = new EmptyBuildingStorage();
                Set(carry, "storage", source);
                push(carry, true);
                v.tasksStack.Peek().completed = true;
                push(new GoToNearestStorage(), loaded);
                if (!loaded)
                {
                    push(new TakeGoodsFromWorkplaceStorage(), false);
                    push(new GoToWorkplace(), true);
                    Check(!selectable(mode), "strike export requires own lock");
                }
                goods.Lock(v.id, parcel);
                if (loaded) v.carriedGood = goods.Take(v.id);
                sites.Remove(54);
                Check(!selectable(mode) && !safeNow(), "strike export refuses removed workplace");
                sites.Add(54, shop);
                Check(safeNow() && selectable(mode) && !selectable(loaded ? "ExportPickup" : "ExportDelivery"), "strike export selection " + mode);
                clear.Invoke(brain, null);
                clear.Invoke(brain, null);
                Check(goods.FullSum() == 10 && goods.GetAmount(flour) == 8 && goods.ContainsLock(72) &&
                    !goods.ContainsLock(v.id) && v.carriedGood.IsNone(), "strike export clears native stack once " + mode);
            }
            var relic = Empty<Relic>();
            relic.state = Empty<RelicState>();
            var rewards = relic.state.rewards = new LockedGoodsCollection();
            rewards.Add(flour, 10);
            rewards.Lock(72, parcel);
            foreach (var loaded in new[] { false, true })
            {
                rewards.Lock(v.id, parcel);
                var unload = new UnloadRelic();
                Set(unload, "relic", relic);
                push(unload, true);
                v.tasksStack.Peek().completed = true;
                push(new ReturnWithRelicGoods(), loaded);
                if (loaded) v.carriedGood = rewards.PeekLockedGood(v.id);
                else push(new GoToUnloadRelic(), true);
                clear.Invoke(brain, null);
                Check(rewards.GetAmount(flour) == 7 && rewards.ContainsLock(72) && !rewards.ContainsLock(v.id) &&
                    v.carriedGood.IsNone() && main.GetAmount(flour) == 0, "strike relic cancel releases only own reward; loaded=" + loaded);
            }
            v.behaviour = ActorTaskType.Hauler;
            v.servedGoodRequest = new GoodRequest(parcel, 54, 1);
            push(new HaulProducts(), true);
            push(new StoreRequestedProduct(), false);
            push(new CollectRequestedProduct(), true);
            Check(!allowed("Pickup"), "strike refuses pickup without a lock");
            goods.Lock(v.id, parcel);
            Check(allowed("Pickup"), "strike accepts native queued delivery sibling");
            var describe = plugin.GetType("AtS.GGintegration.StrikeWorker").GetMethod("Describe", Static);
            Check((describe != null) == diagnostic, "strike trace test build only");
            if (describe != null)
            {
                var row = (string)describe.Invoke(null, new object[] { v, brain, Enum.Parse(duty, "Pickup") });
                Check(new[] { "Hauler", "from=54", "to=1", "lock=" + flour + ":3", "CollectRequestedProduct",
                    "StoreRequestedProduct(started=False", "HaulProducts", "reason=eligible" }.All(row.Contains) && allowed("Pickup"),
                    "strike trace preserves pickup and shows queued tasks and lock: " + row);
            }
            v.tasksStack.Last().type = ActorTaskType.Craftsman;
            Check(!allowed("Pickup"), "strike mismatched parent prevents stack cancellation");
            v.tasksStack.Last().type = ActorTaskType.HaulProducts;
            clear.Invoke(brain, null);
            Check(goods.GetAmount(flour) == 8 && !goods.ContainsLock(v.id) && v.servedGoodRequest.IsNone(),
                "strike hauler pickup releases lock and skips unstarted delivery");
            foreach (var complete in new[] { false, true })
            {
                v.servedGoodRequest = new GoodRequest(parcel, 54, 1);
                goods.Lock(v.id, parcel);
                v.carriedGood = goods.Take(v.id);
                push(new HaulProducts(), true);
                var delivery = new StoreRequestedProduct();
                push(delivery, true);
                sites.Remove(54);
                Check(!allowed("Delivery") && v.carriedGood.amount == 3, "strike missing source leaves loaded hauler alone");
                if (describe != null)
                {
                    var row = (string)describe.Invoke(null, new object[] { v, brain, Enum.Parse(duty, "Delivery") });
                    Check(row.Contains("reason=source-missing") && row.Contains("cargo=" + flour + ":3"), "strike trace rejected delivery: " + row);
                }
                sites.Add(54, shop);
                Check(allowed("Delivery"), "strike accepts loaded hauler with source");
                v.carriedGood = new Good(eggs, 3);
                Check(!allowed("Delivery"), "strike refuses cargo not matching request");
                v.carriedGood = parcel;
                if (complete)
                {
                    v.tasksStack.Pop();
                    live.Pop().Complete();
                }
                clear.Invoke(brain, null);
                clear.Invoke(brain, null);
                Check(goods.GetAmount(flour) == (complete ? 5 : 8) && main.GetAmount(flour) == (complete ? 3 : 0) &&
                    goods.ContainsLock(72) && v.carriedGood.IsNone() && v.servedGoodRequest.IsNone(),
                    "strike hauler source, main, cargo and foreign lock; delivered=" + complete);
                sites.Remove(54);
                clear.Invoke(brain, null);
                Check(goods.FullSum() + main.GetAmount(flour) == 10, "strike removing source after cleanup does not replay delivery");
                sites.Add(54, shop);
            }

            // ReturnWithIngredients falls back to main when the local source no longer exists.
            var target = Empty<Workshop>();
            target.model = shop.model;
            target.state = Empty<WorkshopState>();
            target.state.id = 55;
            sites.Add(55, target);
            var space = target.state.deliveredGoods = new LimitedGoodsCollection(new[] { new Good(flour, 9) });
            space.ReserveSpace(flour, 2);
            v.behaviour = ActorTaskType.Craftsman;
            v.workId = 55;
            push(new DeliverWorkshopIngredients(), true);
            v.tasksStack.Peek().completed = true;
            push(new ReturnWithIngredients(), true);
            v.servedGoodRequest = new GoodRequest(parcel, 54, 55);
            goods.Lock(v.id, parcel);
            v.carriedGood = goods.Take(v.id);
            Check(selectable("Ingredients") && !selectable("Materials"), "strike workshop ingredients without construction reservation");
            v.workId = 54;
            Check(!selectable("Ingredients"), "strike ingredients refuse reassignment");
            v.workId = 55;
            v.carriedGood = new Good(flour, 1);
            Check(!selectable("Ingredients"), "strike ingredients refuse cargo mismatch");
            v.carriedGood = parcel;
            clear.Invoke(brain, null);
            Check(goods.FullSum() + main.GetAmount(flour) == 10 && goods.GetAmount(flour) == 5 &&
                space.GetReservedAmount(flour) == 2 && v.carriedGood.IsNone() && v.servedGoodRequest.IsNone(),
                "strike workshop returns cargo without touching site reservations");
            v.workId = 54;
            v.behaviour = ActorTaskType.Builder;
            foreach (var removed in new[] { false, true })
            {
                space.ReserveSpace(parcel);
                v.servedGoodRequest = new GoodRequest(parcel, 54, 55);
                goods.Lock(v.id, parcel);
                v.carriedGood = goods.Take(v.id);
                var delivery = new DeliverMaterials();
                Set(delivery, "building", target);
                push(delivery, true);
                push(new ReturnWithIngredients(), true);
                if (removed) sites.Remove(54);
                Check(allowed("Materials"), "strike construction can return materials; removed=" + removed);
                clear.Invoke(brain, null);
                Check(space.GetReservedAmount(flour) == 2 && v.carriedGood.IsNone() && v.servedGoodRequest.IsNone() &&
                    main.GetAmount(flour) == (removed ? 6 : 3) && goods.FullSum() + main.GetAmount(flour) == 10,
                    "strike construction returns cargo and releases space; removed=" + removed);
            }
            var hearth = Empty<Hearth>();
            hearth.model = Empty<HearthModel>();
            Name(hearth.model, "Hearth");
            hearth.state = Empty<HearthState>();
            hearth.state.id = 57;
            var fuel = new ReturnWithFuel();
            Set(fuel, "hearth", hearth);
            v.carriedGood = new Good("[Mat Raw] Wood", 4);
            CancelWork(actor, fuel);
            Check(main.GetAmount("[Mat Raw] Wood") == 4 && v.carriedGood.IsNone() && hearth.state.burningTimeLeft == 0,
                "strike fuel returned to main, not burned");
            v.servedGoodRequest = new GoodRequest(parcel, 54, 55);
            v.carriedGood = new Good(flour, 1);
            var invalid = new DeliverMaterials();
            Set(invalid, "building", target);
            push(invalid, true);
            push(new ReturnWithIngredients(), true);
            space.ReserveSpace(parcel);
            Check(!allowed("Materials"), "strike refuses material quantity mismatch before native refund");
            v.carriedGood = parcel;
            Check(allowed("Materials"), "strike accepts matching request and reservation");
            space.UnreserveSpace(parcel);
            Check(!allowed("Materials"), "strike refuses insufficient construction reservation");
        }
        finally { instance.SetValue(null, previous); }
    }

    private static void VerifyTask(Assembly plugin, ActorBrain brain, Villager actor, BaseBehaviourTask root, object marker)
    {
        var type = plugin.GetType("AtS.GGintegration.StrikeTask", true);
        var tasks = root.GetTasks();
        var before = tasks.ToArray();
        var install = type.GetMethod("Install");
        var args = new object[] { brain, actor, root, marker, default(UnityEngine.Pose) };
        var task = (ActorTask)install.Invoke(null, args);
        Check(task != null && task.CanStartTask() && task.Prio == ActorTaskPrio.Statuses &&
            tasks[0] is Die && tasks[1] is Charmed && tasks[2] == task && tasks.Count(t => t is IdleWalk) == 1 &&
            ReferenceEquals(install.Invoke(null, args), task), "strike replaces one walk after native death and charm");
        actor.state.perks.charmOwnerId = 24;
        Check(!task.CanStartTask(), "strike yields to real charm");
        actor.state.perks.charmOwnerId = 0;
        actor.state.isAlive = false;
        Check(!task.CanStartTask(), "strike yields to death");
        actor.state.isAlive = true;
        type.GetMethod("Detach").Invoke(task, null);
        type.GetMethod("Detach").Invoke(task, null);
        Check(tasks.SequenceEqual(before) && !task.CanStartTask(), "strike restores original tasks once");
    }
}
