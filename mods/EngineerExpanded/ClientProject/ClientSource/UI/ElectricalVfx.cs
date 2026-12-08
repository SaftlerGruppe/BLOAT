using Barotrauma;
using Barotrauma.Sounds;
using EngineerExpanded.Core;
using Microsoft.Xna.Framework;

namespace EngineerExpanded.UI;

/// <summary>
/// Client-side audio and particle bursts for electric shocks, arc flashes, wet shorts, and breaker trips.
/// </summary>
public static class ElectricalVfx
{
    private static Sound? electrocutionSound;
    private static bool attemptedLoadSound;

    public static void Play(ushort itemId, ushort characterId, ElectricalEffectKind kind)
    {
        Item? item = itemId != 0 ? Entity.FindEntityByID(itemId) as Item : null;
        Character? character = characterId != 0 ? Entity.FindEntityByID(characterId) as Character : null;

        Vector2 origin = item?.WorldPosition ?? character?.WorldPosition ?? Vector2.Zero;
        Hull? hull = item?.CurrentHull ?? character?.CurrentHull;

        if (kind is ElectricalEffectKind.Shock or ElectricalEffectKind.ArcFlash)
        {
            Sound? sfx = GetElectrocutionSound();
            if (sfx != null)
            {
                SoundPlayer.PlaySound(sfx, origin, volume: 1.0f, range: 900.0f, hullGuess: hull);
            }
            SoundPlayer.PlaySound("zap", origin, volume: 1.0f, range: 700.0f, hullGuess: hull);

            int shockCount = kind == ElectricalEffectKind.ArcFlash ? 14 : 8;
            int sparkCount = kind == ElectricalEffectKind.ArcFlash ? 24 : 14;
            float maxVel = kind == ElectricalEffectKind.ArcFlash ? 480.0f : 320.0f;

            SpawnBurst("ElectricShock", origin, shockCount, 120.0f, hull, scaleMult: 0.20f);
            SpawnBurst("spark", origin, sparkCount, maxVel, hull, scaleMult: 1.0f);

            if (character != null && !character.Removed)
            {
                SpawnBurst("ElectricShock", character.WorldPosition, shockCount / 2 + 2, 140.0f, character.CurrentHull ?? hull, scaleMult: 0.18f);
                SpawnBurst("spark", character.WorldPosition, sparkCount / 2, maxVel * 0.85f, character.CurrentHull ?? hull, scaleMult: 0.9f);
            }

            if (kind == ElectricalEffectKind.ArcFlash)
            {
                SpawnBurst("fleshsmoke", origin, 6, 70.0f, hull, scaleMult: 1.2f);
            }

            if (character != null && character == Character.Controlled && Screen.Selected?.Cam != null)
            {
                Screen.Selected.Cam.Shake = Math.Max(kind == ElectricalEffectKind.ArcFlash ? 14.0f : 8.5f, Screen.Selected.Cam.Shake);
            }
        }
        else if (kind == ElectricalEffectKind.WetShort)
        {
            SoundPlayer.PlaySound("zap", origin, volume: 1.0f, range: 700.0f, hullGuess: hull);
            SpawnBurst("spark", origin, 14, 340.0f, hull, scaleMult: 1.0f);
            SpawnBurst("fleshsmoke", origin, 5, 65.0f, hull, scaleMult: 1.1f);
        }
        else if (kind == ElectricalEffectKind.BreakerTrip)
        {
            SoundPlayer.PlaySound("zap", origin, volume: 0.75f, range: 600.0f, hullGuess: hull);
            if (Character.Controlled != null && Vector2.DistanceSquared(Character.Controlled.WorldPosition, origin) < 600.0f * 600.0f)
            {
                SoundPlayer.PlayUISound(GUISoundType.UISwitch);
            }
            SpawnBurst("spark", origin, 10, 260.0f, hull, scaleMult: 0.85f);
            SpawnBurst("fleshsmoke", origin, 4, 50.0f, hull, scaleMult: 1.0f);
        }
    }

    public static void Dispose()
    {
        electrocutionSound?.Dispose();
        electrocutionSound = null;
        attemptedLoadSound = false;
    }

    private static Sound? GetElectrocutionSound()
    {
        if (attemptedLoadSound) { return electrocutionSound; }
        attemptedLoadSound = true;

        try
        {
            electrocutionSound = GameMain.SoundManager?.LoadSound("Content/Sounds/Damage/Electrocution1.ogg");
        }
        catch
        {
            electrocutionSound = null;
        }
        return electrocutionSound;
    }

    private static void SpawnBurst(string particleName, Vector2 pos, int count, float maxSpeed, Hull? hull, float scaleMult)
    {
        if (GameMain.ParticleManager == null) { return; }
        for (int i = 0; i < count; i++)
        {
            var particle = GameMain.ParticleManager.CreateParticle(
                particleName,
                pos + Rand.Vector(14.0f),
                Rand.Vector(maxSpeed),
                0.0f,
                hull);
            if (particle != null)
            {
                particle.Size *= Rand.Range(0.75f, 1.25f) * scaleMult;
            }
        }
    }
}
