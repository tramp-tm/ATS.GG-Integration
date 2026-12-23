using System;
using System.Collections.Generic;
using Eremite.MapObjects;
using Eremite.Model;
using UnityEngine;

namespace Eremite.MapObjects
{
    public class Ore : UnityEngine.Object { public Vector2Int Field; }
}

namespace Eremite.Buildings
{
    public class Hearth : UnityEngine.Object
    {
        public bool Lit = true, Finished = true;
        public readonly HashSet<Vector2Int> Area = new();
        public bool IsInRange(Vector2Int p) => Area.Contains(p);
        public bool IsFireOn() => Lit;
        public bool IsFinished() => Finished;
    }
}

namespace Eremite.Model
{
    public enum FieldType { Sand, Water, Grass }
    public class OreModel : UnityEngine.Object
    {
        public bool isActive = true;
        public int[] mainCharges = [100, 40, 1], extraChargesLevels = [0, 20, 12];
        public string Name;
        public LocaText displayName = new();
        public UnityEngine.Object prefab = new();
    }
}

namespace Eremite.Model.Effects
{
    public class SpawnOreAroundEffectModel : UnityEngine.Object
    {
        public OreModel ore;
        public void SpawnAround(List<Vector2Int> fields)
        {
            foreach (var field in fields)
            {
                var map = GameMB.MapService;
                map.Attempts++;
                if (map.ThrowOnSpawn) throw new InvalidOperationException("spawn failed");
                if (map.Ignore) continue;
                map.Ore[field] = new() { Field = field };
                if (!map.IsFieldEmpty(field)) throw new InvalidOperationException("occupied");
                GameMB.StateService.World.ore.Add(field, new()
                {
                    model = ore.Name, mainCharges = [.. ore.mainCharges], extraCharges = [.. ore.extraChargesLevels]
                });
                map.AfterSpawn?.Invoke();
            }
        }
    }
}

namespace Eremite
{
    public class WorldDouble { public Dictionary<Vector2Int, OreStateDouble> ore = new(); }
    public class OreStateDouble { public string model; public int[] mainCharges, extraCharges; }
    public class MapDouble
    {
        public bool ThrowOnSpawn;
        public Dictionary<Vector2Int, Ore> Ore = new();
        public Ore Focused;
        public void Focus(Ore target, bool pick)
        {
            if (pick) throw new InvalidOperationException("ore cannot be selected");
            Focused = target;
        }
        public MapDouble Fields => this;
        public int width = 101, height = 3, Attempts;
        public bool Ignore;
        public Action AfterSpawn;
        public HashSet<Vector2Int> Taken = new(), Hidden = new(), Springs = new();
        public Dictionary<Vector2Int, FieldType> Terrain = new();
        public bool IsFieldEmpty(Vector2Int p) => p.x >= 0 && p.y >= 0 && p.x < width && p.y < height
            ? !Taken.Contains(p) : throw new IndexOutOfRangeException();
        public bool IsGlade(Vector2Int p) => Hidden.Contains(p);
        public readonly HashSet<Vector2Int> Roads = new();
        public bool CanPlaceOnGrid(Buildings.BuildingModel model, Vector2Int p, int rotation, bool mirror)
        {
            for (int x = p.x; x < p.x + model.size.x; x++)
            for (int y = p.y; y < p.y + model.size.y; y++)
                if (!IsFieldEmpty(new(x, y)) || Roads.Contains(new(x, y))) return false;
            return true;
        }
        public bool InBounds(Vector2Int p) => p.x >= 0 && p.y >= 0 && p.x < width && p.y < height;
        public bool IsTraversable(Vector2Int p) => !Taken.Contains(p);
        public bool IsSpringField(Vector2Int p) => Springs.Contains(p);
        public bool HasOre(Vector2Int p) => GameMB.StateService.World.ore.ContainsKey(p);
        public FieldDouble GetField(Vector2Int p) => new() { Type = Terrain.GetValueOrDefault(p) };
    }
    public class FieldDouble { public FieldType Type; }
}
