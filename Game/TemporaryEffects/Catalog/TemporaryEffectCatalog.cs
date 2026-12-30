using System;
using System.Collections.Generic;
using Eremite.Model.Effects;

namespace AtS.GGintegration.Game;

internal enum EffectCategory { Buff, Debuff, Mixed, Diagnostic }
internal enum EffectRepeat { Exclude, Extend, Independent, Refresh }

internal enum EffectIconSource { Embedded, Native }
internal enum EffectFrame { Gold, Green, Red }

internal sealed class EffectPresentation(string title, string detail, string icon, EffectFrame frame = EffectFrame.Gold,
    EffectIconSource source = EffectIconSource.Embedded)
{
    // Native entries store localization keys. Read DisplayName and Description on the configured model for UI.
    public string Title { get; } = title;
    public string Detail { get; } = detail;
    public string Icon { get; } = icon;
    public EffectIconSource Source { get; } = source;
    public EffectFrame Frame { get; } = frame;
}

internal class TemporaryEffectEntry(TemporaryEffectDefinition definition, EffectCategory category,
    EffectRepeat repeat, EffectPresentation? presentation, bool random = false, double weight = 1, params string[] conflicts)
{
    public TemporaryEffectDefinition Definition { get; } = definition;
    public EffectCategory Category { get; } = category;
    public EffectRepeat Repeat { get; } = repeat;
    public EffectPresentation? Presentation { get; } = presentation;
    public bool Random { get; } = random;
    public double Weight { get; } = weight;
    public IReadOnlyList<string> Conflicts { get; } = Array.AsReadOnly((string[])conflicts.Clone());
}

internal sealed class TemporaryEffectCatalog
{
    public const int DurationSeconds = 180;
    private readonly Dictionary<string, TemporaryEffectEntry> _saved = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TemporaryEffectEntry> _current = new(StringComparer.Ordinal);
    public IReadOnlyList<string> Errors { get; }
    public IReadOnlyList<TemporaryEffectEntry> Entries { get; }

    // Build each definition inside its own factory: a bad new version must not poison type initialization.
    public TemporaryEffectCatalog(params Func<TemporaryEffectEntry>[] factories)
    {
        var entries = new List<TemporaryEffectEntry>();
        var errors = new List<string>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var blocked = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < factories.Length; i++)
        {
            try
            {
                var entry = factories[i]();
                var model = entry.Definition;
                if (_saved.ContainsKey(model.Name))
                {
                    blocked.Add(model.Id);
                    errors.Add($"Duplicate saved name: {model.Name}");
                    continue;
                }
                _saved.Add(model.Name, entry);
                entries.Add(entry);
                ids.Add(model.Id);
            }
            catch (Exception ex)
            {
                errors.Add($"Definition #{i + 1}: {ex.Message}");
            }
        }

        // Resolve forward references only after collecting every saved version. An invalid
        // launch policy must not prevent restoring or removing an already saved contribution.
        foreach (var entry in entries)
        {
            var model = entry.Definition;
            var offered = model.CanStart && entry.Category != EffectCategory.Diagnostic;
            if (offered)
            {
                if (_current.ContainsKey(model.Id))
                {
                    blocked.Add(model.Id);
                    errors.Add($"Multiple current versions: {model.Id}");
                }
                else _current.Add(model.Id, entry);
            }
            var error = Validate(entry, ids);
            if (error != null)
            {
                errors.Add($"{model.Name}: {error}");
                if (offered) blocked.Add(model.Id);
            }
        }
        foreach (var id in blocked) _current.Remove(id);
        Entries = entries.AsReadOnly();
        Errors = errors.AsReadOnly();
    }

    private static string? Validate(TemporaryEffectEntry entry, HashSet<string> ids)
    {
        var model = entry.Definition;
        if (!Enum.IsDefined(typeof(EffectCategory), entry.Category) || !Enum.IsDefined(typeof(EffectRepeat), entry.Repeat))
            return "Unknown category or repeat policy";
        if (entry.Repeat == EffectRepeat.Independent && model.Context != EffectContextType.None)
            return "Independent instances require independent context IDs";
        if (!(entry.Weight > 0) || double.IsInfinity(entry.Weight)) return "Invalid weight";
        if (entry.Random && (!model.CanStart || entry.Category == EffectCategory.Diagnostic)) return "Invalid random admission";
        if (entry.Presentation is { } hud)
        {
            if (!Enum.IsDefined(typeof(EffectIconSource), hud.Source)) return "Unknown HUD icon source";
            if (!Enum.IsDefined(typeof(EffectFrame), hud.Frame)) return "Unknown HUD frame";
            if (string.IsNullOrWhiteSpace(hud.Title) || string.IsNullOrWhiteSpace(hud.Detail) || string.IsNullOrWhiteSpace(hud.Icon))
                return "Incomplete HUD presentation";
        }
        else if (entry.Category != EffectCategory.Diagnostic) return "Missing HUD presentation";
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in entry.Conflicts)
            if (!ids.Contains(id) || id == model.Id || !seen.Add(id)) return $"Invalid conflict: {id}";
        return null;
    }

    public TemporaryEffectEntry? Saved(string name) => _saved.TryGetValue(name, out var entry) ? entry : null;
    public TemporaryEffectEntry? Current(string id) => _current.TryGetValue(id, out var entry) ? entry : null;
}
