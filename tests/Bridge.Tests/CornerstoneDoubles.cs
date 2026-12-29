using System.Collections.Generic;

namespace Eremite.Model;

public enum EffectRarity { Epic, Legendary }
public class EffectModel : UnityEngine.Object
{
    public string Name, DisplayName;
    public bool isEthereal, Enabled = true;
    public EffectRarity rarity;
    public EffectModel[] blockedBy = [];
    public bool CanBeDrawn() => Enabled;
}
public class AltarEffectModel : UnityEngine.Object
{
    public EffectModel regularEffect, upgradedEffect;
    public bool Unlocked = true;
    public bool CanBeDrawn() => Unlocked && upgradedEffect.CanBeDrawn();
}
public class SeasonRewardModel
{
    public int year;
    public int Date => year;
    public Table effectsTable = new();
}
public class Table : UnityEngine.Object { public Entry[] effects = []; }
public record Entry(EffectModel effect, int chance);
public class RewardPickState
{
    public List<string> options;
    public int id, seed, date;
    public bool isExtra;
    public string viewConfiguration;
}
public class StoneState
{
    public List<RewardPickState> currentPicks = [];
    public List<string> activeCornerstones = [];
}
public class StoneServices : UnityEngine.Object
{
    public StoneServices seasons => this;
    public List<SeasonRewardModel> SeasonRewards = [];
    public int Year = 1, Changes, Id;
    public HashSet<string> Owned = [];
    public bool HasPerk(string name) => Owned.Contains(name);
    public int GetUniqueTwitchId() => ++Id;
    public StoneServices OnPicksChanged => this;
    public System.Action OnChanged;
    public void OnNext(int unit) { Changes++; OnChanged?.Invoke(); }
}
