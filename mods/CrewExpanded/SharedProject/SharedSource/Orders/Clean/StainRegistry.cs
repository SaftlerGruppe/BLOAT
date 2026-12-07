using Barotrauma;
using CrewExpanded.Core;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Clean;

/// <summary>
/// One stain (decal) on a hull's wall, as recorded by <see cref="StainRegistry"/>.
/// </summary>
/// <remarks>
/// Its position is worked out from the hull's background sections it covers, not from <see cref="Decal.WorldPosition"/>
/// (that one is built on the sub's draw position and the clipped sprite): the sections are what
/// <see cref="Hull.CleanSection"/> works on, and they're the same on every machine.
/// </remarks>
public sealed class Stain
{
    /// <summary>Hull.Update removes a stain at or below this alpha (Hull.DecalAlphaRemoveThreshold, private).</summary>
    public const float RemoveAlpha = 0.001f;

    public Hull Hull { get; }
    public Decal Decal { get; }
    /// <summary>The hull's background sections the stain covers; fixed when the stain is created (Decal constructor).</summary>
    public IReadOnlyList<BackgroundSection> Sections { get; }
    /// <summary>The covered section nearest to the stain's centre: where bots aim.</summary>
    public BackgroundSection? AimSection { get; }

    public Stain(Hull hull, Decal decal)
    {
        Hull = hull;
        Decal = decal;
        Sections = hull.BackgroundSections?.Where(decal.AffectsSection).ToList() ?? new List<BackgroundSection>();
        // CenterPosition is relative to the hull's top-left corner, like the sections' rectangles.
        Vector2 center = decal.CenterPosition;
        AimSection = Sections.MinBy(section => Vector2.DistanceSquared(SectionCenter(section), center));
    }

    public Identifier Kind => Decal.Prefab.Identifier;

    /// <summary>Still on the wall: <see cref="Hull.Update"/> hasn't removed it and won't on its next update.</summary>
    public bool IsAlive => !Hull.Removed && Decal.BaseAlpha > RemoveAlpha && Decal.FadeTimer < Decal.LifeTime;

    /// <summary>Covers at least one background section, so spraying can clean it (SQ4).</summary>
    public bool IsCleanable => AimSection != null;

    /// <summary>The centre of <see cref="AimSection"/> in world coordinates; the hull's position if it covers none.</summary>
    public Vector2 AimWorldPosition => AimSection is BackgroundSection section
        ? Hull.GetBackgroundSectionWorldPos(section) + new Vector2(Hull.BackgroundSectionSize / 2f, -Hull.BackgroundSectionSize / 2f)
        : Hull.WorldPosition;

    private static Vector2 SectionCenter(BackgroundSection section)
        => new(section.Rect.X + section.Rect.Width / 2f, section.Rect.Y - section.Rect.Height / 2f);
}

/// <summary>
/// Every stain in the level, recorded as it's created (docs/CLEAN_STAINS.md, decision S1), and which bot is cleaning
/// which (rule 2).
/// </summary>
/// <remarks>
/// <para>
/// Vanilla keeps a hull's stains in a private list. Every stain goes through the public
/// <c>Hull.AddDecal(Identifier, ...)</c> (wounds, explosions, fires, and stains saved with the sub in Hull.Load; the
/// <c>uint</c> overload forwards to it), so a Harmony postfix on it records them. On the server and in singleplayer a
/// stain only leaves the hull's list in Hull.Update, when it has faded or been cleaned (<see cref="Stain.IsAlive"/>), so a
/// recorded stain is alive exactly as long as vanilla keeps it.
/// </para>
/// <para>
/// Nothing is recorded on multiplayer clients: they run no bot AI. Stains created before the plugin loaded (a reload
/// mid-round) aren't known until the next round.
/// </para>
/// </remarks>
public static class StainRegistry
{
    private const double PruneIntervalSeconds = 5.0;
    private const double ClaimSeconds = 3.0;

    private static readonly Dictionary<Hull, List<Stain>> stains = new();
    private static readonly Dictionary<Stain, (Character Holder, double Until)> claims = new();
    private static double nextPruneTime;

    /// <summary>
    /// Applies the postfix. Never throws: if the game changed, bots find no stains, but the rest of the plugin keeps working.
    /// </summary>
    public static bool Apply(Harmony harmony)
    {
        try
        {
            var original = AccessTools.Method(typeof(Hull), nameof(Hull.AddDecal),
                    [typeof(Identifier), typeof(Vector2), typeof(float), typeof(bool), typeof(bool), typeof(int?)])
                ?? throw new MissingMethodException(nameof(Hull), nameof(Hull.AddDecal));
            harmony.Patch(original, postfix: new HarmonyMethod(typeof(StainRegistry), nameof(AddDecalPostfix)));
            return true;
        }
        catch (Exception e)
        {
            Services.DebugConsole.NewMessage($"[CrewExpanded] Couldn't patch Hull.AddDecal ({e.Message}); bots won't find stains to clean.", Color.Orange);
            return false;
        }
    }

    public static void AddDecalPostfix(Hull __instance, Decal? __result)
    {
        if (__result == null || GameMain.NetworkMember is { IsClient: true }) { return; }
        Record(__instance, __result);
    }

    private static void Record(Hull hull, Decal decal)
    {
        if (!stains.TryGetValue(hull, out var list)) { stains[hull] = list = new List<Stain>(); }
        if (list.Any(stain => stain.Decal == decal)) { return; }
        list.Add(new Stain(hull, decal));
    }

    /// <summary>Every live stain in the level.</summary>
    public static IEnumerable<Stain> All()
    {
        Prune(force: false);
        return stains.Values.SelectMany(list => list).Where(stain => stain.IsAlive);
    }

    /// <summary>
    /// Live, cleanable stains in the character's own sub and the subs docked to it, never in outposts, wrecks or beacons (S5).
    /// </summary>
    public static IEnumerable<Stain> InOwnSub(Character character)
    {
        if (ItemQueries.HomeSub(character) is not Submarine home) { return Enumerable.Empty<Stain>(); }
        return All().Where(stain => stain.IsCleanable && IsInOwnSub(stain.Hull, home));
    }

    public static bool IsInOwnSub(Hull hull, Submarine home)
    {
        return hull.Submarine is Submarine sub && (sub == home || sub.IsConnectedTo(home)) && sub.Info is { IsOutpost: false, IsWreck: false, IsBeacon: false };
    }

    // ---- Claims (one bot per stain, rule 2) ----

    /// <summary>Claims <paramref name="stain"/> for <paramref name="character"/>, or refreshes the claim. False if another bot holds it.</summary>
    public static bool TryClaim(Stain stain, Character character)
    {
        if (IsClaimedByOther(stain, character)) { return false; }
        claims[stain] = (character, Timing.TotalTime + ClaimSeconds);
        return true;
    }

    public static bool IsClaimedByOther(Stain stain, Character character)
    {
        if (!claims.TryGetValue(stain, out var claim) || claim.Holder == character) { return false; }
        return Timing.TotalTime < claim.Until && !claim.Holder.Removed && !claim.Holder.IsDead;
    }

    public static void Release(Stain stain, Character character)
    {
        if (claims.TryGetValue(stain, out var claim) && claim.Holder == character) { claims.Remove(stain); }
    }

    /// <summary>Drops dead stains and expired claims every few seconds (lists stay small: at most 10 stains per hull).</summary>
    private static void Prune(bool force)
    {
        if (!force && Timing.TotalTime < nextPruneTime) { return; }
        nextPruneTime = Timing.TotalTime + PruneIntervalSeconds;
        foreach (Hull hull in stains.Keys.ToList())
        {
            List<Stain> list = stains[hull];
            list.RemoveAll(stain => !stain.IsAlive);
            if (hull.Removed || list.Count == 0) { stains.Remove(hull); }
        }
        foreach (Stain stain in claims.Keys.ToList())
        {
            var (holder, until) = claims[stain];
            if (!stain.IsAlive || Timing.TotalTime >= until || holder.Removed || holder.IsDead) { claims.Remove(stain); }
        }
    }

    /// <summary>Forgets everything; at round end (the hulls go) and on unload.</summary>
    public static void Clear()
    {
        stains.Clear();
        claims.Clear();
        nextPruneTime = 0.0;
    }
}
