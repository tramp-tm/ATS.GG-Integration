using System.Collections.Generic;
using System.Linq;
using Eremite;
using Eremite.MapObjects;
using Eremite.Model;
using Eremite.Model.Effects;
using UnityEngine;

namespace AtS.GGintegration.Game;

internal static class OreActions
{
    public static ActionResult Dig()
    {
        var settings = MB.Settings;
        var world = GameMB.StateService?.World;
        var map = GameMB.MapService;
        var glades = GameMB.GladesService;
        var springs = GameMB.SpringsService;
        var ore = GameMB.OreService;
        if (settings == null || settings.effects == null || world?.ore == null || map?.Fields == null ||
            glades == null || springs == null || ore == null || GameMB.GameBlackboardService == null ||
            GameMB.ReputationService?.IsGameFinished() != false) return ActionResult.Unavailable;

        var effects = settings.effects.OfType<SpawnOreAroundEffectModel>()
            .Where(e => e != null && e.ore != null && e.ore.isActive && e.ore.prefab != null &&
                e.ore.Name is "Coal Ore" or "Copper Ore" or "Salt Ore")
            .GroupBy(e => e.ore.Name).Select(group => group.First()).ToArray();
        if (effects.Length == 0) return ActionResult.Unavailable;

        var hearths = GameMB.BuildingsService?.Hearths;
        if (hearths == null) return ActionResult.Unavailable;
        var active = hearths.Values.Where(h => h != null && h.IsFinished() && h.IsFireOn()).ToArray();
        if (active.Length == 0) return ActionResult.NoTarget;

        bool Free(Vector2Int p)
        {
            foreach (var hearth in active)
                if (hearth != null && hearth.IsInRange(p)) return false;
            return map.IsFieldEmpty(p) && !world.ore.ContainsKey(p) && !ore.HasOre(p) &&
                map.GetField(p)?.Type == FieldType.Sand && !springs.IsSpringField(p) && !glades.IsGlade(p);
        }

        var tiles = FindPatch(map.Fields.width, map.Fields.height, Free);
        if (tiles.Count == 0) return ActionResult.NoTarget;
        int count = Random.Range(1, System.Math.Min(2, tiles.Count) + 1);
        var names = new List<string>(count);
        var deposits = new List<Ore>(count);
        var target = new List<Vector2Int>(1);
        string? failure = null;
        try
        {
            while (tiles.Count > 0 && names.Count < count)
            {
                int index = Random.Range(0, tiles.Count);
                var position = tiles[index];
                tiles.RemoveAt(index);
                if (!ReferenceEquals(world, GameMB.StateService?.World) || GameMB.ReputationService?.IsGameFinished() != false) break;
                if (!Free(position)) continue;

                var effect = effects[Random.Range(0, effects.Length)];
                var model = effect.ore;
                var name = model.displayName?.Text ?? model.Name;
                // Use the native request path with explicit coordinates, never the source-building overload.
                target.Clear();
                target.Add(position);
                effect.SpawnAround(target);
                if (!world.ore.TryGetValue(position, out var state) || state.model != model.Name || !ore.HasOre(position))
                {
                    failure = $"Ore placement not confirmed after {names.Count} tiles";
                    break;
                }
                names.Add(name);
                if (ore.Ore.TryGetValue(position, out var deposit)) deposits.Add(deposit);
                // OreState owns copies of the model arrays. Keep the same fraction on every level of this tile.
                int remainingPercent = Random.Range(25, 51);
                ReduceCharges(state.mainCharges, remainingPercent);
                ReduceCharges(state.extraCharges, remainingPercent);
            }
        }
        catch (System.Exception ex) when (names.Count > 0) { failure = ex.ToString(); }
        if (names.Count == 0) return failure == null ? ActionResult.NoTarget : ActionResult.Failed(failure);
        var detail = $"Залежи ({names.Count}): {string.Join(", ", names)}";
        var focus = new RemoteBroadcaster(() => FocusDeposit(deposits));
        return failure == null ? ActionResult.Applied(detail, broadcaster: focus)
            : ActionResult.Partial(failure, detail, broadcaster: focus);
    }

    private static void FocusDeposit(List<Ore> deposits)
    {
        foreach (var deposit in deposits)
        {
            if (deposit == null || GameMB.OreService?.Ore.TryGetValue(deposit.Field, out var current) != true ||
                !ReferenceEquals(current, deposit)) continue;
            GameMB.GameInputService?.Focus(deposit, false);
            return;
        }
    }

    private static void ReduceCharges(int[] charges, int percent)
    {
        for (int i = 0; i < charges.Length; i++)
            if (charges[i] > 0)
                charges[i] = System.Math.Max(1, (int)((charges[i] * (long)percent + 50) / 100));
    }

    private static List<Vector2Int> FindPatch(int width, int height, System.Func<Vector2Int, bool> free)
    {
        var tiles = new List<Vector2Int>(9);
        if (width < 3 || height < 3) return tiles;
        if (SpawnActions.FindRandomField(width, height, free) is not { } anchor) return tiles;
        int left = System.Math.Max(0, System.Math.Min(anchor.x - 1, width - 3));
        int top = System.Math.Max(0, System.Math.Min(anchor.y - 1, height - 3));
        for (int x = left; x < left + 3; x++)
        for (int y = top; y < top + 3; y++)
        {
            var p = new Vector2Int(x, y);
            if (free(p)) tiles.Add(p);
        }
        return tiles;
    }
}
