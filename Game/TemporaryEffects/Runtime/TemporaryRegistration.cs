using System;
using System.Collections.Generic;
using AtS.GGintegration.Game;
using AtS.GGintegration.Interaction;
using static AtS.GGintegration.TemporaryDefinitions;
using Eremite.Services;
using UnityEngine;

namespace AtS.GGintegration;

#if TEMPORARY_EFFECTS_TEST
internal enum TemporaryProbe { Timer, Giant, Giants, WorkshopTempo, ProductionBoost, ProductionSlowdown, Strike, StopStrike, NextStrikeDuty }
#endif

internal sealed class TemporaryRegistration(IGameModelService service, TemporaryEffectCatalog catalog) : IDisposable
{
    public TemporaryRegistration(IGameModelService service) : this(service, Catalog) { }

    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly System.Random _random = new();

    public ActionResult StartRandom(EffectCategory category, Func<double>? draw = null)
    {
        if (Environment.CurrentManagedThreadId != _thread || _session is not { Starting: false } session)
            return ActionResult.Unavailable;
        var services = Eremite.Controller.GameController.Instance?.GameServices;
        if (services?.PerksService == null || !Matches(services.GameModelService) ||
            !ReferenceEquals(services.StateService, session.Owner) || session.Owner.HookedEffects == null)
            return ActionResult.Unavailable;

        draw ??= _random.NextDouble;
        bool Eligible(TemporaryEffectEntry entry)
        {
            var definition = entry.Definition;
            if (!_models.TryGetValue(definition, out var model)) return false;
            try
            {
                if (definition.Independent) return model.CanOffer(session, null);
                return session.Owner.Actors?.villagers?.Exists(v => v != null && v.isAlive && model.CanOffer(session, v.id)) == true;
            }
            catch (Exception ex)
            {
                Plugin.LogError($"Temporary unavailable {definition.Name}: {ex}");
                return false;
            }
        }

        TemporaryEffectEntry? chosen;
        int? target = null;
        session.Starting = true;
        try
        {
            chosen = TemporaryEffectSelection.Pick(catalog, category, Eligible, draw);
            if (chosen == null) return ActionResult.NoTarget;
            if (!ReferenceEquals(session, _session) || !_models.TryGetValue(chosen.Definition, out var model))
                return ActionResult.Unavailable;
            if (!chosen.Definition.Independent)
            {
                // Targets have no weight in the effect lottery. Draw within the winning ID only.
                var actors = session.Owner.Actors?.villagers;
                if (actors == null) return ActionResult.NoTarget;
                var candidates = actors.FindAll(v => v != null && v.isAlive && model.CanOffer(session, v.id));
                if (candidates.Count == 0) return ActionResult.NoTarget;
                var roll = candidates.Count == 1 ? 0 : draw();
                if (!(roll >= 0 && roll < 1)) return ActionResult.NoTarget;
                var actor = candidates[(int)(roll * candidates.Count)];
                if (!actor.isAlive || session.Owner.Actors?.villagers?.Exists(v => ReferenceEquals(v, actor)) != true)
                    return ActionResult.NoTarget;
                target = actor.id;
            }
        }
        catch (Exception ex)
        {
            Plugin.LogError($"Temporary draw failed for {category}: {ex}");
            return ActionResult.Failed("Temporary effect selection failed");
        }
        finally { session.Starting = false; }

        if (!ReferenceEquals(session, _session) || !_models.TryGetValue(chosen.Definition, out var selected))
            return ActionResult.Unavailable;
        var title = selected.DisplayName;
        var detail = selected.Description;
        var result = selected.TryStart(chosen.Definition.Context, target);
        var seconds = chosen.Definition.Seconds;
        return result switch
        {
            TimerResult.Started => ActionResult.Applied($"{title} · {seconds} с\n{detail}", icon: selected.overrideIcon),
            TimerResult.Extended => ActionResult.Applied($"{title} · добавлено {seconds} с\n{detail}", icon: selected.overrideIcon),
            TimerResult.Partial => ActionResult.Partial($"{chosen.Definition.Name}: timer not confirmed", title, selected.overrideIcon),
            TimerResult.HudPending => ActionResult.PendingHud(title, selected.overrideIcon),
            _ => ActionResult.NoTarget
        };
    }

#if TEMPORARY_EFFECTS_TEST
    private TemporaryEffectDefinition? _requested;
    private bool _stopStrike;
    private static readonly (StrikeDuty Duty, string Label)[] Duties =
    [
        (StrikeDuty.Crowd, "Случайные 50–100%"), (StrikeDuty.Everyone, "Все (100%)"),
        (StrikeDuty.Production, "Производство"), (StrikeDuty.Construction, "Стройка"),
        (StrikeDuty.Materials, "Стройматериалы"), (StrikeDuty.Ingredients, "Ингредиенты в мастерскую"),
        (StrikeDuty.Harvest, "Добыча"),
        (StrikeDuty.Return, "С добычей в лагерь"), (StrikeDuty.Field, "Работа на поле"),
        (StrikeDuty.ExportPickup, "Вынос продукции: за товаром"), (StrikeDuty.ExportDelivery, "Вынос продукции: с товаром"),
        (StrikeDuty.Pickup, "Грузчик: за товаром"), (StrikeDuty.Delivery, "Грузчик: с товаром"),
        (StrikeDuty.Fuel, "Топливо для очага"), (StrikeDuty.Blight, "Сжигание цисты"),
        (StrikeDuty.Investigation, "Расследование"), (StrikeDuty.Break, "Отдых")
    ];
    private int _dutyIndex;
    private string _strikeHint = "";
    public string NativeLabel(string id)
    {
        if (id == "StrikeDuty") return $"{Duties[_dutyIndex].Label} →";
        if (catalog.Current(id) is not { } entry || !_models.TryGetValue(entry.Definition, out var model)) return string.Empty;
        if (id == "Strike")
        {
            var name = (_session?.Active(StrikeState.Key)?.Impact as StrikeImpact)?.WorkerName;
            return name == null ? $"Забастовка ({entry.Definition.Seconds} с)\n{_strikeHint}" : $"Бастует: {name}";
        }
        if (entry is PeriodicEntry && model.Periodic is not { RestoreOnly: false }) return "Эффект недоступен";
        if (entry is MixedEntry && model.ImpactModel.Mixed is not { RestoreOnly: false }) return "Эффект недоступен";
        if (entry is TemporaryDefinitions.ProductionEntry) return $"{model.DisplayName} ({entry.Definition.Seconds} с)";
        return System.Text.RegularExpressions.Regex.Replace(model.DisplayName + "\n" + model.Description, "<sprite [^>]+> ?|<[^>]+>", string.Empty);
    }
    public void RequestNative(string id)
    {
        var entry = catalog.Current(id);
        if (entry is NativeModifier.CatalogEntry or PeriodicEntry or MixedEntry) _requested = entry.Definition;
    }
    public void RequestProbe(TemporaryProbe probe)
    {
        if (probe == TemporaryProbe.NextStrikeDuty)
        {
            _dutyIndex = (_dutyIndex + 1) % Duties.Length;
            _strikeHint = "";
            return;
        }
        _stopStrike = probe == TemporaryProbe.StopStrike;
        _requested = probe switch
        {
            TemporaryProbe.Strike or TemporaryProbe.StopStrike => catalog.Current("Strike")?.Definition,
            TemporaryProbe.Timer => ProbeDefinition,
            TemporaryProbe.ProductionBoost => catalog.Current("ProductionBoost")?.Definition,
            TemporaryProbe.ProductionSlowdown => catalog.Current("ProductionSlowdown")?.Definition,
            TemporaryProbe.WorkshopTempo => WorkshopTempoDefinition,
            TemporaryProbe.Giant => GiantDefinition,
            TemporaryProbe.Giants => GiantsDefinition,
            _ => null
        };
    }
#endif

    public GiantsImpact? Giants => GiantsDefinition == null ? null : _session?.Active(GiantsDefinition.Name)?.Impact as GiantsImpact;

    public ActionResult StartGiants()
    {
        if (_session == null || GiantsDefinition == null || catalog.Current("Giants")?.Definition != GiantsDefinition ||
            !_models.TryGetValue(GiantsDefinition, out var model) ||
            _session.Owner.Actors?.villagers is not { } actors ||
            Eremite.Controller.GameController.Instance?.GameServices?.VillagersService?.Villagers == null)
            return ActionResult.Unavailable;
        if (!actors.Exists(v => v != null && v.isAlive)) return ActionResult.NoTarget;
        return model.TryStart(GiantsDefinition.Context) switch
        {
            TimerResult.Conflict => ActionResult.Rejected("Дождитесь завершения несовместимого эффекта."),
            TimerResult.Extended => ActionResult.Applied($"Добавлено {GiantsV1.Seconds} с. {GiantsV1.Detail}", icon: model.overrideIcon),
            TimerResult.Started => ActionResult.Applied($"На {GiantsV1.Seconds} с. {GiantsV1.Detail}", icon: model.overrideIcon),
            TimerResult.Partial => ActionResult.Partial("Giants timer not confirmed"),
            TimerResult.HudPending => ActionResult.PendingHud(GiantsV1.Title, model.overrideIcon),
            _ => ActionResult.Unavailable
        };
    }

    private readonly Dictionary<TemporaryEffectDefinition, TemporaryEffectModel> _models = new();
    private TemporaryEffects? _session;

    public bool Matches(IGameModelService candidate) => ReferenceEquals(service, candidate);

    public void Register()
    {
        foreach (var error in catalog.Errors) Plugin.LogError($"Temporary catalog: {error}");
        foreach (var entry in catalog.Entries)
        {
            var definition = entry.Definition;
            var name = definition.Name;
            TemporaryEffectModel? model = null;
            try
            {
                // GetEffect falls through to a throwing settings indexer for missing names.
                if (Serviceable.Settings.ContainsEffect(name) ||
                    service is GameModelService native && native.dynamicEffects.ContainsKey(name))
                    throw new InvalidOperationException("Effect name already in use");

                model = ScriptableObject.CreateInstance<TemporaryEffectModel>();
                model.name = name;
                model.Configure(definition, ScriptableObject.CreateInstance<TemporaryImpactModel>(), catalog);
                model.ImpactModel.name = name + ".Impact";
                if (model.Production != null) model.Production.name = name + ".Rate";
                if (entry.Presentation is { } hud && entry.Category != EffectCategory.Diagnostic)
                    model.Art.Configure(model, hud);
                if (entry is NativeModifier.CatalogEntry batch && batch.Modifier.Icon(Serviceable.Settings) is { } icon)
                    model.overrideIcon = icon;
                if (entry is MixedEntry mixed)
                {
                    model.ImpactModel.Mixed = MixedParts.Create(mixed, model);
                    if (model.ImpactModel.Mixed == null)
                    {
                        model.ImpactModel.Mixed = MixedParts.Restore(mixed, model);
                        Plugin.LogInfo($"Temporary unavailable for grants {name}: check {mixed.Presentation!.Icon}");
                    }
                }
                if (entry is PeriodicEntry periodic)
                {
                    model.Periodic = PeriodicChild.Create(periodic, model);
                    if (model.Periodic is { } schedule)
                    {
                        if (schedule.RestoreOnly) Plugin.LogInfo($"Temporary restore only {name}: check {entry.Presentation!.Icon}");
                        var child = schedule.Model;
                        if (Serviceable.Settings.ContainsEffect(child.Name) || service is GameModelService registry && registry.dynamicEffects.ContainsKey(child.Name))
                            throw new InvalidOperationException("Periodic model name already in use");
                        service.Register(child);
                        if (!ReferenceEquals(service.GetEffect(child.Name), child)) throw new InvalidOperationException("Periodic model lookup mismatch");
                    }
                    else Plugin.LogInfo($"Temporary unavailable {name}: missing {entry.Presentation!.Icon}");
                }
                service.Register(model);
                if (!ReferenceEquals(service.GetEffect(name), model))
                    throw new InvalidOperationException("Temporary model lookup mismatch");
                _models.Add(definition, model);
                Plugin.LogDebug($"Temporary registered {name}, {definition.Seconds}s");
            }
            catch (Exception ex)
            {
                if (model != null) Plugin.TryRelease(name, () => Release(name, model));
                Plugin.LogError($"Cannot register {name}: {ex}");
            }
        }
        Plugin.LogInfo($"Temporary catalog: registered {_models.Count}/{catalog.Entries.Count}");
    }

    public void Bind(IStateService state)
    {
        if (_session != null || _models.Count == 0) return;
        var definitions = new TemporaryEffectDefinition[_models.Count];
        _models.Keys.CopyTo(definitions, 0);
        _session = new TemporaryEffects(state, definitions);
        foreach (var model in _models.Values) model.Session = _session;
        foreach (var model in _models.Values) model.RestoreSaved();
        if (Current() && catalog.Saved(StrikeState.Key) is { } strike && _models.ContainsKey(strike.Definition))
            StrikeImpact.Reconcile(state, _session.Active(StrikeState.Key)?.Key.ContextId);
#if TEMPORARY_EFFECTS_TEST
        Plugin.LogInfo("Temporary test session bound; probe available in the GoodGame panel");
#endif
    }

    private Func<bool>? _current;

    private bool Current()
    {
        var controller = Eremite.Controller.GameController.Instance;
        return controller != null && _session != null && controller.GameServices is { } services &&
            Matches(services.GameModelService) && ReferenceEquals(services.StateService, _session.Owner);
    }

    public ActionResult StartStrike(StrikeDuty duty = StrikeDuty.Crowd)
    {
        if (Environment.CurrentManagedThreadId != _thread || _session is not { Starting: false } session || !Current() ||
            catalog.Current("Strike") is not { } entry || !_models.TryGetValue(entry.Definition, out var model))
            return ActionResult.Unavailable;

        if (session.Active(StrikeState.Key) != null)
        {
            var repeat = model.TryStart(entry.Definition.Context);
            if (repeat is not (TimerResult.Refreshed or TimerResult.HudPending) || !Current() ||
                session.Active(StrikeState.Key)?.Impact is not StrikeImpact current) return ActionResult.Unavailable;
            var added = current.Recruit();
#if TEMPORARY_EFFECTS_TEST
            Plugin.LogInfo($"[StrikeTrace] repeat={repeat} joined={added}");
#endif
            return ActionResult.StrikeResult(new(added > 0 ? StrikeNotice.Joined : StrikeNotice.Refresh), model.overrideIcon);
        }

        if (StrikeImpact.Select(session.Owner, duty, _random.Next) is not { } workers) return ActionResult.NoTarget;
        var result = model.TryStart(entry.Definition.Context);
        if (result == TimerResult.Partial) return ActionResult.Partial("Strike timer not confirmed");
        if (result is not (TimerResult.Started or TimerResult.HudPending) || !Current() ||
            session.Active(StrikeState.Key)?.Impact is not StrikeImpact impact) return ActionResult.Unavailable;
        impact.Begin(workers);
        if (impact.Finished)
        {
            FinishStrike(false);
            return ActionResult.NoTarget;
        }
        return ActionResult.StrikeResult(new(StrikeNotice.Start, impact.Participants, impact.Population, impact.DecorationName),
            model.overrideIcon);
    }

    private void FinishStrike(bool manual)
    {
        if (_session?.Active(StrikeState.Key) is { Impact: StrikeImpact impact } active && (manual || impact.Finished) &&
            catalog.Saved(StrikeState.Key) is { } entry && _models.TryGetValue(entry.Definition, out var model))
            model.OnRemove(Eremite.Model.Effects.EffectContextType.ParentEffect, StrikeState.Key, active.Key.ContextId);
    }

    public void Update()
    {
        _session?.RefreshVisuals(_current ??= Current, Plugin.LogError);
        if (!Current()) return;
        FinishStrike(false);
        foreach (var model in _models.Values)
        {
            try { model.UpdateBindings(); }
            catch (Exception ex)
            {
                Plugin.LogError($"Temporary bindings {model.name}: {ex}");
                if (!Current()) return;
            }
        }
#if TEMPORARY_EFFECTS_TEST
        if (!Current()) return;
        if (_requested is not { } requested) return;
        _requested = null;
        if (Eremite.Controller.GameController.Instance?.GameServices?.TimeScaleService is TimeScaleService time &&
            !time.IsLocked() && _models.TryGetValue(requested, out var probe))
        {
            if (requested.Name == StrikeState.Key)
            {
                if (_stopStrike) { FinishStrike(true); return; }
                var duty = Duties[_dutyIndex].Duty;
                var active = _session!.Active(StrikeState.Key) != null;
                StrikeWorker.Trace(_session.Owner, duty, active);
                var strike = StartStrike(duty);
                _strikeHint = strike.Status switch
                {
                    ActionStatus.Applied => "",
                    ActionStatus.NoTarget => "Нет подходящей цели",
                    _ => "Не запущена"
                };
                Plugin.LogInfo($"[StrikeTrace] result={strike.Status} duty={duty}");
                if (!Current()) return;
                try { GameNotifications.Publish(GameAction.Strike, strike, "Зритель"); }
                catch (Exception ex) { Plugin.LogError($"Strike news: {ex}"); }
                return;
            }
            if (requested == GiantsDefinition)
            {
                var result = StartGiants();
                Plugin.LogInfo($"Temporary Giants test: {result.Status}; {result.Subject ?? result.Failure}");
                return;
            }
            int? target = requested == GiantDefinition ? GiantImpact.Select(_session!.Owner) : null;
            var status = probe.TryStart(requested.Context, target);
            if (status is TimerResult.Unchanged or TimerResult.Conflict)
                Plugin.LogInfo($"Temporary test {requested.Name}: {status}");
        }
#endif
    }

    private void Release(string name, TemporaryEffectModel model)
    {
        if (model.hookedEffects?.Length == 1 && model.hookedEffects[0] is TemporaryResolveReward reward)
            Plugin.TryRelease(name, () => ScriptableObject.Destroy(reward));
        if (model.Periodic?.Model is { } child)
        {
            if (service is GameModelService registry && registry.dynamicEffects.TryGetValue(child.Name, out var saved) &&
                ReferenceEquals(child, saved)) registry.dynamicEffects.Remove(child.Name);
            Plugin.TryRelease(name, () => ScriptableObject.Destroy(child));
        }
        if (service is GameModelService native && native.dynamicEffects.TryGetValue(name, out var current) &&
            ReferenceEquals(model, current)) native.dynamicEffects.Remove(name);
        if (model.ImpactModel != null) model.Session = null;
        Plugin.TryRelease(name, model.Art.Dispose);
        if (model.Production != null) Plugin.TryRelease(name, () => ScriptableObject.Destroy(model.Production));
        if (model.ImpactModel != null) Plugin.TryRelease(name, () => ScriptableObject.Destroy(model.ImpactModel));
        ScriptableObject.Destroy(model);
    }

    public void Dispose()
    {
        var session = _session;
        _session = null;
        try { session?.Dispose(); }
        catch (AggregateException errors)
        {
            foreach (var error in errors.InnerExceptions) Plugin.LogError(error);
        }
        foreach (var pair in _models) Plugin.TryRelease(pair.Key.Name, () => Release(pair.Key.Name, pair.Value));
        _models.Clear();
    }
}
