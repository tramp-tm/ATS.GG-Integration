using System;
using System.Collections.Generic;
using AtS.GGintegration.Game;
using Eremite.Buildings;
using Eremite.Characters;
using Eremite.Characters.Behaviours;
using Eremite.Characters.Villagers;
using Eremite.Services;
using UnityEngine;

namespace AtS.GGintegration;

internal sealed class StrikeSite
{
    private const int MaxRings = 3;
    private readonly List<Vector2Int> _cells = [];
    public Building Target { get; }
    public Vector2Int Origin { get; }
    public Vector2Int Size { get; }

    internal StrikeSite(Building target)
    {
        Target = target;
        Origin = target.Field;
        Size = target.Size;
    }

    public Vector2Int Cell(int index) => _cells[index % _cells.Count];

    public StrikeState Marker(int context, int villager, int index)
    {
        var cell = Cell(index);
        return new StrikeState(context, villager, Target is Hearth, Target.Id, cell.x + 0.5f, cell.y + 0.5f, StrikePhase.Moving);
    }

    public static bool Available(Building? building) => building != null && !building.IsRemoved.Value &&
        building.BuildingState is { placed: true, finished: true, lifted: false };

    private static bool Terrain(Eremite.IMapObject? cell) => cell is Eremite.View.Field or Road;

    public static StrikeSite? Find(IGameServices services, int count, Building? specific = null)
    {
        var map = services.MapService;
        if (map?.Fields is not { } fields || services.BuildingsService == null) return null;
        bool Free(Vector2Int p) => Terrain(map.GetObjectOn(p)) && !services.GladesService.IsGlade(p) && map.IsTraversable(p);
        int Draw(int max) => UnityEngine.Random.Range(0, max);
        return specific is null
            ? Choose(services.BuildingsService, fields.width, fields.height, Free, Draw, count)
            : Around(specific, fields.width, fields.height, Free, Draw, count);
    }

    private static StrikeSite? Choose(IBuildingsService buildings, int width, int height, Func<Vector2Int, bool> free,
        Func<int, int> draw, int count)
    {
        // Random order without replacement: a larger perimeter does not give a decoration extra votes.
        var candidates = new List<Decoration>();
        foreach (var decoration in buildings.Decorations.Values)
            if (Available(decoration)) candidates.Add(decoration);
        for (var n = candidates.Count; n > 0; n--)
        {
            var i = draw(n);
            var candidate = candidates[i];
            candidates[i] = candidates[n - 1];
            if (Around(candidate, width, height, free, draw, count) is { } site) return site;
        }
        return buildings.Hearths.Count > 0 ? Around(buildings.GetMainHearth(), width, height, free, draw, count) : null;
    }

    private static StrikeSite? Around(Building target, int width, int height, Func<Vector2Int, bool> free,
        Func<int, int> draw, int count)
    {
        if (!Available(target)) return null;
        var site = new StrikeSite(target);
        var origin = site.Origin;
        var size = site.Size;
        if (size.x <= 0 || size.y <= 0 || origin.x < 0 || origin.y < 0 ||
            origin.x > width - size.x || origin.y > height - size.y) return null;
        var cells = site._cells;
        for (var r = 1; r <= MaxRings && cells.Count < count; r++)
        {
            var first = cells.Count;
            var left = origin.x - r;
            var bottom = origin.y - r;
            var right = origin.x + size.x - 1 + r;
            var top = origin.y + size.y - 1 + r;
            for (var x = left; x <= right; x++) { Add(x, bottom); Add(x, top); }
            for (var y = bottom + 1; y < top; y++) { Add(left, y); Add(right, y); }
            // Fill closer rings first, randomizing only within the new ring.
            for (var i = cells.Count - 1; i > first; i--)
            {
                var j = first + draw(i - first + 1);
                (cells[i], cells[j]) = (cells[j], cells[i]);
            }
        }
        return cells.Count == 0 ? null : site;

        void Add(int x, int y)
        {
            if (x < 0 || y < 0 || x >= width || y >= height) return;
            var cell = new Vector2Int(x, y);
            if (free(cell)) cells.Add(cell);
        }
    }
}

// Keep one native IdleWalk ID for RestoreStack. Only the participating brain owns this array.
internal sealed class StrikeTask : IdleWalk
{
    private readonly ActorTask[] _tasks;
    private readonly ActorTask _walk;
    private readonly int _index;
    private StrikeState _marker;
    private Pose _pose;
    private bool _praying;
    private bool _attached = true;

    private StrikeTask(ActorTask[] tasks, int index, StrikeState marker, Pose pose)
    {
        _tasks = tasks;
        _walk = tasks[index];
        _index = index;
        _marker = marker;
        _pose = pose;
    }

    public int ContextId => _marker.ContextId;
    public override ActorTaskPrio Prio => ActorTaskPrio.Statuses;
    public override string GetDescription()
    {
        var status = _praying ? "Участвует в забастовке" : "Идёт на забастовку";
        var timers = Eremite.Controller.GameController.Instance?.GameServices?.StateService?.HookedEffects;
        return _marker.Remaining(timers) is int seconds
            ? $"{status}\nДо окончания забастовки: {seconds / 60:00}:{seconds % 60:00}" : status;
    }

    public static StrikeTask? Install(ActorBrain brain, Villager villager, BaseBehaviourTask root, StrikeState marker, Pose pose)
    {
        var tasks = root.GetTasks();
        if (tasks.Length < 3 || tasks[0] is not Die || tasks[1] is not Charmed) return null;
        if (tasks[2] is StrikeTask existing) return existing.ContextId == marker.ContextId ? existing : null;
        var index = Array.FindIndex(tasks, t => t.GetType() == typeof(IdleWalk));
        if (index < 2) return null;
        var task = new StrikeTask(tasks, index, marker, pose);
        task.SetUp(villager, brain, new ActorTaskState(ActorTaskType.IdleWalk));
        Array.Copy(tasks, 2, tasks, 3, index - 2);
        tasks[2] = task;
        return task;
    }

    public void Redirect(StrikeState marker, Pose pose)
    {
        if (!CanStart() || marker.ContextId != ContextId || marker.VillagerId != _marker.VillagerId) return;
        if (_praying) SetAnim("Pray", false);
        _praying = false;
        _marker = marker;
        _pose = pose;
        marker.Save(((Villager)actor).state.tasksStringStates);
        actor.navAgent.HookTo(pose);
    }

    public void Detach()
    {
        _attached = false;
        if (!ReferenceEquals(_tasks[2], this)) return;
        Array.Copy(_tasks, 3, _tasks, 2, _index - 2);
        _tasks[_index] = _walk;
    }

    public override void OnSetUp() { } // No random idle interval.
    public override void OnComplete() { } // Do not write lastIdleMove.
    public override Pose InitHook() => _pose;
    public override bool CanStart() => _attached && ((Villager)actor).state is { isAlive: true, perks.charmOwnerId: 0 } v &&
        v.id == _marker.VillagerId && _marker.Owns(v.tasksStringStates);

    public override void OnUpdate()
    {
        if (CanStart()) base.OnUpdate();
        else
        {
            // Charmed has equal priority. Waiting for GetBetterTask would not release the worker.
            Detach();
            _marker.Remove(((Villager)actor).state.tasksStringStates);
            SetAsCompleted();
        }
    }

    public override void OnMovementCompleted()
    {
        if (_praying || !CanStart()) return;
        _praying = true;
        SetAnim("Pray", true);
        new StrikeState(ContextId, _marker.VillagerId, _marker.Hearth, _marker.TargetId,
            _marker.X, _marker.Z, StrikePhase.Gathered).Save(((Villager)actor).state.tasksStringStates);
    }

    // The brain has already popped this task. A failed navigation stop must not abort the remaining stack cleanup.
    public override void OnCancel()
    {
        try
        {
            if (actor.navAgent != null) base.OnCancel();
        }
        catch (Exception ex) { Plugin.LogError($"Strike #{ContextId}: cannot stop navigation for {_marker.VillagerId}: {ex}"); }
    }

    public override void OnEnd()
    {
        if (_praying)
        {
            _praying = false;
            try { SetAnim("Pray", false); }
            catch (Exception ex) { Plugin.LogError($"Strike #{ContextId}: cannot stop animation for {_marker.VillagerId}: {ex}"); }
        }
        // Stop alone leaves the old target for CheckForPositionUpdate. No next task has started yet.
        try
        {
            if (actor.navAgent != null && ((Villager)actor).state.isAlive) actor.navAgent.MoveTo(actor.transform.position);
        }
        catch (Exception ex) { Plugin.LogError($"Strike #{ContextId}: cannot reset destination for {_marker.VillagerId}: {ex}"); }
        base.OnEnd();
    }
}
