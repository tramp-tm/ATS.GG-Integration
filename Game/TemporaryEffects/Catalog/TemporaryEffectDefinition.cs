using System;
using System.Globalization;
using Eremite.Model.Effects;
using Eremite.Services;

namespace AtS.GGintegration.Game;

internal interface ITemporaryImpact : IDisposable
{
    void Apply();
    void Restore();
    void Remove();
}

internal enum TargetAvailability { Waiting, Ready, Gone }

internal sealed class TemporaryEffectDefinition
{
    private const string Prefix = "ATS.GG-Integration.";
    public string Id { get; }
    public int Version { get; }
    public string Name { get; }
    public float Seconds { get; }
    public EffectContextType Context { get; }
    public bool Independent => Context == EffectContextType.None;
    public bool CanStart { get; }

    // Both callbacks receive the current settlement; definitions must not capture one.
    public Func<IStateService, int?, TargetAvailability> Availability { get; }
    public Func<IStateService, int?, ITemporaryImpact> Create { get; }

    public TemporaryEffectDefinition(string id, int version, float seconds, EffectContextType context,
        Func<IStateService, int?, TargetAvailability> availability, Func<IStateService, int?, ITemporaryImpact> create, bool canStart = true)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException(nameof(id));
        if (version <= 0) throw new ArgumentOutOfRangeException(nameof(version));
        if (!(seconds > 0) || float.IsInfinity(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (context is not (EffectContextType.None or EffectContextType.Villager))
            throw new ArgumentOutOfRangeException(nameof(context));

        Id = id;
        Version = version;
        Name = Prefix + id + ".v" + version.ToString(CultureInfo.InvariantCulture);
        Seconds = seconds;
        Context = context;
        CanStart = canStart;
        Availability = availability ?? throw new ArgumentNullException(nameof(availability));
        Create = create ?? throw new ArgumentNullException(nameof(create));
    }

    // Unknown versions may block a launch, but must never resolve to a different definition.
    internal static string? SavedId(string name)
    {
        if (!name.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var marker = name.LastIndexOf(".v", StringComparison.Ordinal);
        return marker > Prefix.Length && int.TryParse(name.Substring(marker + 2), NumberStyles.None,
            CultureInfo.InvariantCulture, out var version) && version > 0
            ? name.Substring(Prefix.Length, marker - Prefix.Length) : null;
    }

    public bool CanApply(IStateService owner, EffectContextType context, int? targetId) =>
        context == Context && targetId.HasValue != Independent && Availability(owner, targetId) == TargetAvailability.Ready;
}
