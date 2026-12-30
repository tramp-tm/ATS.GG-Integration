using System;
using System.Linq;
using Eremite;
using Eremite.Model;
using Eremite.Services;
using static AtS.GGintegration.NativeStat;

namespace AtS.GGintegration;

// Resolve at tooltip time, not during model registration: the game owns the language and asset names.
internal sealed class NativeDescription(EffectModel owner, NativeModifier? modifier, int amount) : LocaText
{
    public override string Text => Format(base.Text);

    private static string Localize(string id) => new LocaText { key = id }.Text;
    private string Scoped(string subject, string text) => owner.TryFormat(Localize("Generic_Keys00dot01"), subject, text);

    private string Format(string template)
    {
        string Percent() => owner.GetPercentage(Math.Abs(amount), false, false);
        string Signed() => owner.GetPercentage(amount, true, true);
        switch (modifier?.Stat)
        {
            case Output:
                var goods = string.Join(", ", modifier.Keys.Select(target => Array.Find(Serviceable.Settings.Goods ?? [],
                    g => g != null && g.Name == target)?.GetNameWithIcon()).Where(name => !string.IsNullOrEmpty(name)));
                return goods.Length == 0 ? owner.DisplayName : owner.TryFormat(template, goods, amount.ToString("+0;0;0"));
            case BuildingOutput or BuildingSpeed or BuildingExtra:
                var building = string.Join(", ", modifier.Keys.Select(target => Array.Find(Serviceable.Settings.Buildings ?? [],
                    b => b != null && b.Name == target)?.displayName?.Text).Where(name => !string.IsNullOrEmpty(name)));
                if (building.Length == 0) return owner.DisplayName;
                return modifier.Stat switch
                {
                    BuildingExtra => Scoped(building, template),
                    BuildingSpeed when amount < 0 => Scoped(building, owner.TryFormat(template, Percent())),
                    _ => owner.TryFormat(template, building, amount < 0 ? Signed() : Percent())
                };
            case JobCapacity or JobSpeed:
                var job = Array.Find(Serviceable.Settings.Professions ?? [], p => p != null && p.Name == modifier.Key)?.displayName?.Text;
                if (job == null) return owner.DisplayName;
                return modifier.Stat == JobCapacity ? owner.TryFormat(template, job, amount) : Scoped(job, owner.TryFormat(template, Percent()));
            case TagOutput when modifier.Scope != null:
                return owner.TryFormat(template, Localize(modifier.Scope), Signed());
            case TagSpeed or TagChance when modifier.Scope != null:
                return Scoped(Localize(modifier.Scope), owner.TryFormat(template, Percent()));
            case Planting or Harvest or Construction when amount < 0:
                // The regular rate templates explicitly say faster, even for negative values.
                var label = template.StartsWith("+", StringComparison.Ordinal) ? template.Substring(1) : template;
                return owner.TryFormat(Localize("Generic_Keys00and01"), label, Signed());
            case Capacity:
                return owner.TryFormat(template, amount);
            default:
                return owner.TryFormat(template, Percent());
        }
    }
}
