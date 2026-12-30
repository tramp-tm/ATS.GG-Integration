using System;
using System.Collections.Generic;
using System.IO;
using AtS.GGintegration.Game;
using Eremite.Services;
using UnityEngine;
using UnityEngine.UI;

namespace AtS.GGintegration;

internal sealed class TemporaryFrames : IDisposable
{
    private readonly TemporaryEffectArt _art = new();
    private readonly Dictionary<Image, (Sprite? Previous, Image.Type Type, Color Color, Color Applied)> _slots = new();
    private Sprite? _frame;

    // PerksHUD reuses the same Image for different effects. Never replace its base sprite.
    public void Bind(Image image, TemporaryEffectModel? model, bool coloringDisabled)
    {
        if (model == null || !model.HasPresentation)
        {
            if (_slots.ContainsKey(image))
            {
                Restore(image, coloringDisabled);
                _slots.Remove(image);
            }
            return;
        }

        if (_frame == null) _frame = _art.Load("Frame.png");
        if (_frame == null) return;
        if (!_slots.TryGetValue(image, out var saved))
        {
            // The pool normally reuses Images. Only inspect destroyed wrappers on growth.
            List<Image>? destroyed = null;
            foreach (var slot in _slots.Keys)
                if (slot == null) (destroyed ??= new()).Add(slot!);
            if (destroyed != null) foreach (var slot in destroyed) _slots.Remove(slot);
            saved = (image.overrideSprite == image.sprite ? null : image.overrideSprite, image.type, image.color, default);
            image.overrideSprite = _frame;
            image.type = Image.Type.Simple;
        }
        else if (image.overrideSprite != _frame || coloringDisabled && !image.color.Equals(saved.Applied)) return;
        saved.Applied = model.GetTypeColor();
        _slots[image] = saved;
        image.color = saved.Applied;
    }

    private void Restore(Image image, bool restoreColor)
    {
        if (image == null || image.overrideSprite != _frame) return;
        var saved = _slots[image];
        image.overrideSprite = saved.Previous;
        if (image.type == Image.Type.Simple) image.type = saved.Type;
        // Normally SetUpFrame has already assigned the next native color.
        if (restoreColor && image.color.Equals(saved.Applied)) image.color = saved.Color;
    }

    public void Dispose()
    {
        foreach (var image in _slots.Keys) Plugin.TryRelease("HUD slot", () => Restore(image, true));
        _slots.Clear();
        _art.Dispose();
        _frame = null;
    }
}

internal sealed class TemporaryEffectArt : IDisposable
{
    private Texture2D? _texture;
    private Sprite? _icon;

    public void Configure(TemporaryEffectModel model, EffectPresentation hud)
    {
        var effects = Serviceable.Settings.effects ?? Array.Empty<Eremite.Model.EffectModel>();
        static bool HasArt(Eremite.Model.EffectModel e) => e != null && e.label != null && e.overrideIcon != null;
        var preferred = hud.Source == EffectIconSource.Native ? hud.Icon : "Workers carry more for Tablets";
        var named = Array.Find(effects, e => e != null && e.Name == preferred && e.overrideIcon != null);
        var source = named != null && named.label != null ? named : Array.Find(effects, HasArt);
        if (source == null)
        {
            Plugin.LogError($"No native HUD icon and label for {model.Name}");
            return;
        }
        model.label = source.label;
        model.overrideIcon = hud.Source == EffectIconSource.Embedded ? Load(hud.Icon) ?? source.overrideIcon :
            named != null ? named.overrideIcon : source.overrideIcon;
        if (hud.Source == EffectIconSource.Native && named == null)
            Plugin.LogInfo($"Temporary HUD {model.Name}: missing {preferred}, fallback {source.Name}");
    }

    internal Sprite? Load(string resource)
    {
        try
        {
            using var stream = typeof(TemporaryRegistration).Assembly.GetManifestResourceStream(resource)
                ?? throw new FileNotFoundException($"Missing {resource}");
            using var reader = new BinaryReader(stream);
            var png = reader.ReadBytes(checked((int)stream.Length));
            _texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(_texture, png, true)) throw new InvalidDataException(resource);
            _texture.wrapMode = TextureWrapMode.Clamp;
            _icon = Sprite.Create(_texture, new Rect(0, 0, _texture.width, _texture.height),
                new Vector2(0.5f, 0.5f), 50f);
            _icon.name = Path.GetFileNameWithoutExtension(resource);
            return _icon;
        }
        catch (Exception ex)
        {
            Dispose();
            Plugin.LogError($"Using fallback icon for {resource}: {ex}");
            return null;
        }
    }

    public void Dispose()
    {
        if (_icon != null) Plugin.TryRelease("icon", () => UnityEngine.Object.Destroy(_icon));
        if (_texture != null) Plugin.TryRelease("texture", () => UnityEngine.Object.Destroy(_texture));
        _icon = null;
        _texture = null;
    }
}
