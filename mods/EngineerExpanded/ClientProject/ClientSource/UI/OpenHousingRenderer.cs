using Barotrauma;
using Barotrauma.Items.Components;
using EngineerExpanded.Core;
using EngineerExpanded.Simulation;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace EngineerExpanded.UI;

/// <summary>
/// How a managed box looks in the world:
/// <list type="bullet">
/// <item>Its status lamp shows the box's state from outside: green while it works, red while it has a fault,
/// dark with the breaker off (or with no power and nothing wrong). The vanilla lamps, which only know overload,
/// are suppressed on managed boxes.</item>
/// <item>With the housing open, the box is drawn open: the inside in the door hole and the door swung out on its
/// hinges (Content/UI/OpenHousing.png, painted by art/make_ui_sprites.py).</item>
/// </list>
/// The open box is painted on the pixel grid of the vanilla Junction Box and Power Distributor sprites and drawn
/// with the item's own position, origin, rotation, scale and colour, so it lines up with the closed box exactly
/// and the vanilla frame stays visible around it. Other boxes (modded ones) get the Junction Box art scaled to fit.
/// </summary>
[HarmonyPatch]
internal static class OpenHousingRenderer
{
    private enum Lamp { Off, Green, Red }

    private static readonly Color LampGreen = new(90, 255, 120);
    private static readonly Color LampRed = new(255, 60, 45);

    /// <summary>The open-box art for one vanilla box sprite. Pixel positions are on the vanilla sprite's grid.</summary>
    private sealed class BoxArt
    {
        public required string TextureFile;
        public required Rectangle VanillaRect;
        public required Rectangle SheetRect;
        public required Point OriginPx;
        /// <summary>The status lamp inside the open box.</summary>
        public required Point InnerLampPx;
        /// <summary>
        /// Where to light our own LED on the closed box. The vanilla Power Distributor has one lamp sprite, with a
        /// green and a red LED, for both states, so the state needs a dot of its own. Null for the Junction Box,
        /// whose two vanilla lamp sprites are green and red already.
        /// </summary>
        public Point? GreenLedPx;
        public Point? RedLedPx;
        public Sprite? Overlay;
    }

    // Rects as make_ui_sprites.py prints them.
    private static readonly BoxArt JunctionBox = new()
    {
        TextureFile = "signalcomp.png",
        VanillaRect = new Rectangle(264, 1, 110, 176),
        SheetRect = new Rectangle(0, 0, 140, 176),
        OriginPx = new Point(55, 88),
        InnerLampPx = new Point(88, 29),
    };

    private static readonly BoxArt PowerDistributor = new()
    {
        TextureFile = "PowerDistributor.png",
        VanillaRect = new Rectangle(0, 0, 112, 128),
        SheetRect = new Rectangle(0, 178, 142, 128),
        OriginPx = new Point(56, 64),
        InnerLampPx = new Point(87, 80),
        GreenLedPx = new Point(21, 16),
        RedLedPx = new Point(21, 26),
    };

    private static readonly BoxArt[] KnownBoxes = { JunctionBox, PowerDistributor };
    private static readonly Rectangle LedRect = new(0, 308, 16, 16);

    private static Sprite? led;
    private static bool attemptedLoad;

    private static void EnsureLoaded()
    {
        if (attemptedLoad) { return; }
        attemptedLoad = true;
        string? packageDir = Services.ContentPackage.ContentPackage?.Dir;
        if (string.IsNullOrEmpty(packageDir)) { return; }
        string path = Path.Combine(packageDir, "Content", "UI", "OpenHousing.png");
        if (!File.Exists(path)) { return; }
        foreach (BoxArt box in KnownBoxes)
        {
            var origin = new Vector2(box.OriginPx.X / (float)box.SheetRect.Width, box.OriginPx.Y / (float)box.SheetRect.Height);
            box.Overlay = new Sprite(path, box.SheetRect, origin, 0f);
        }
        led = new Sprite(path, LedRect, new Vector2(0.5f, 0.5f), 0f);
    }

    public static void Dispose()
    {
        foreach (BoxArt box in KnownBoxes)
        {
            box.Overlay?.Remove();
            box.Overlay = null;
        }
        led?.Remove();
        led = null;
        attemptedLoad = false;
    }

    /// <summary>The art made for this item's sprite, or null for a box the mod has no art for.</summary>
    private static BoxArt? FindArt(Item item)
    {
        Sprite? sprite = item.Prefab.Sprite;
        if (sprite == null) { return null; }
        foreach (BoxArt box in KnownBoxes)
        {
            if (sprite.SourceRect == box.VanillaRect && sprite.FilePath.Value.EndsWith(box.TextureFile, StringComparison.OrdinalIgnoreCase))
            {
                return box;
            }
        }
        return null;
    }

    private static Lamp GetLamp(Item item, ElectricalDeviceState state)
    {
        if (state.BreakerOff) { return Lamp.Off; }
        // Anything the Status Monitor shows (a fault, a provisional repair, an open housing) lights it red.
        if (state.Severity > FaultSeverity.Healthy) { return Lamp.Red; }
        return SafetyAndRepair.IsLive(item, state) ? Lamp.Green : Lamp.Off;
    }

    /// <summary>Managed boxes draw their own lamp (below); the vanilla lamps would only show overload.</summary>
    [HarmonyPatch(typeof(LightComponent), nameof(LightComponent.Draw))]
    [HarmonyPrefix]
    private static bool SuppressVanillaLamp(LightComponent __instance)
    {
        Item? item = __instance.Item;
        return item == null || !ElectricalDeviceRegistry.TryGet(item, out _);
    }

    [HarmonyPatch(typeof(Repairable), nameof(Repairable.Draw))]
    [HarmonyPostfix]
    private static void DrawBox(Repairable __instance, SpriteBatch spriteBatch, bool editing, float itemDepth)
    {
        if (editing) { return; }
        Item item = __instance.Item;
        if (item == null || item.Removed || item.IsHidden) { return; }
        if (!ElectricalDeviceRegistry.TryGet(item, out ElectricalDeviceState state)) { return; }
        EnsureLoaded();

        float baseDepth = itemDepth >= 0.0f ? itemDepth : item.GetDrawDepth();
        Lamp lamp = GetLamp(item, state);
        BoxArt? art = FindArt(item);

        if (state.HousingOpen)
        {
            DrawOpenBox(spriteBatch, item, art, lamp, baseDepth);
        }
        else
        {
            DrawClosedLamp(spriteBatch, item, art, lamp, baseDepth);
        }
    }

    private static void DrawOpenBox(SpriteBatch sb, Item item, BoxArt? art, Lamp lamp, float baseDepth)
    {
        BoxArt drawn = art ?? JunctionBox;
        Sprite? overlay = drawn.Overlay;
        if (overlay == null) { return; }

        // Known box: the item's own scale lines the art up with its sprite. Other box: fit the Junction Box art.
        float scale = art != null
            ? item.Scale
            : Math.Min(item.Rect.Width / (float)JunctionBox.VanillaRect.Width, item.Rect.Height / (float)JunctionBox.VanillaRect.Height);
        var pos = new Vector2(item.DrawPosition.X, -item.DrawPosition.Y);
        // In front of the box and of its lamp sprite (vanilla draws that at itemDepth - 0.0001).
        float depth = baseDepth - 0.0002f;
        overlay.Draw(sb, pos, item.GetSpriteColor(), overlay.Origin, item.RotationRad, scale, SpriteEffects.None, depth);

        if (lamp != Lamp.Off)
        {
            DrawLed(sb, item, pos, drawn.InnerLampPx - drawn.OriginPx, scale, lamp, depth - 0.0001f, 1.1f);
        }
    }

    private static void DrawClosedLamp(SpriteBatch sb, Item item, BoxArt? art, Lamp lamp, float baseDepth)
    {
        if (lamp == Lamp.Off) { return; }

        // The vanilla lamp sprites: on the Junction Box the first is green and the second red.
        LightComponent? first = null, second = null;
        foreach (LightComponent light in item.GetComponents<LightComponent>())
        {
            if (light.Light?.LightSprite == null) { continue; }
            if (first == null) { first = light; } else { second ??= light; }
        }
        if (first == null) { return; }
        bool hasRedSprite = second != null && second.Light!.LightSprite!.SourceRect != first.Light!.LightSprite!.SourceRect;

        if (lamp == Lamp.Red && hasRedSprite)
        {
            DrawLightSprite(sb, item, second!, Color.White, baseDepth - 0.0001f);
        }
        else if (lamp == Lamp.Green || art?.RedLedPx != null)
        {
            DrawLightSprite(sb, item, first, Color.White, baseDepth - 0.0001f);
        }
        else
        {
            // A box with one lamp sprite and no art for it: tint the lamp towards red.
            DrawLightSprite(sb, item, first, LampRed, baseDepth - 0.0001f);
        }

        Point? ledPx = lamp == Lamp.Green ? art?.GreenLedPx : art?.RedLedPx;
        if (art != null && ledPx is Point px)
        {
            var pos = new Vector2(item.DrawPosition.X, -item.DrawPosition.Y);
            DrawLed(sb, item, pos, px - art.OriginPx, item.Scale, lamp, baseDepth - 0.0002f, 0.7f);
        }
    }

    /// <summary>Draws a vanilla lamp sprite the way <see cref="LightComponent.Draw"/> does, at full brightness.</summary>
    private static void DrawLightSprite(SpriteBatch sb, Item item, LightComponent light, Color color, float depth)
    {
        Sprite sprite = light.Light!.LightSprite!;
        Vector2 offset = Vector2.Transform(light.LightOffset * item.Scale, Matrix.CreateRotationZ(-item.RotationRad));
        Vector2 drawPos = item.DrawPosition + offset;
        sprite.Draw(sb, new Vector2(drawPos.X, -drawPos.Y), color, sprite.Origin, -light.Light.Rotation,
            item.Scale * light.LightSpriteScale, SpriteEffects.None, depth);
    }

    /// <summary>A soft LED glow at a pixel offset from the box sprite's origin.</summary>
    private static void DrawLed(SpriteBatch sb, Item item, Vector2 pos, Point offsetPx, float scale, Lamp lamp, float depth, float size)
    {
        if (led == null) { return; }
        Vector2 offset = Vector2.Transform(new Vector2(offsetPx.X, offsetPx.Y) * scale, Matrix.CreateRotationZ(item.RotationRad));
        Color color = lamp == Lamp.Green ? LampGreen : LampRed;
        led.Draw(sb, pos + offset, color, led.Origin, 0f, scale * size, SpriteEffects.None, depth);
    }
}
