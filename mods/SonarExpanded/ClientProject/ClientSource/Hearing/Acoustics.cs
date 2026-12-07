using Barotrauma;
using FarseerPhysics;
using Microsoft.Xna.Framework;
using Voronoi2;

namespace SonarExpanded.Hearing;

/// <summary>
/// The propagation rules (D11, D15–D17). Levels are in dB above the quietest possible background (open water in
/// the quietest biome with the sub silent), which is 0 dB.
/// </summary>
internal static class Acoustics
{
    /// <summary>
    /// D11: the level scale's anchor. A sound at this multiple of its vanilla audible range sits
    /// <see cref="HearingModel.DetectDb"/> above the quietest background. Not a cap: calls are drawn stronger on the
    /// waterfall and only need to stand 3 dB above the background there (D34), so they reach about 15-25x in the best case.
    /// </summary>
    public const float HearingFactor = 10.0f;

    /// <summary>
    /// Level of a sound at <paramref name="distance"/>, for the loudest band of the sound. D11: a sound with
    /// vanilla range R sits exactly the detection margin (<see cref="HearingModel.DetectDb"/>) above the quietest
    /// background at 10 R; it is 20 dB louder at R (spherical spreading). D15: distance only changes the loudness, never the spectrum.
    /// </summary>
    public static float ReceivedDb(float range, float volume, float distance)
    {
        if (range <= 0.0f) { return float.NegativeInfinity; }
        float db = 20.0f * MathF.Log10(HearingFactor * range / Math.Max(distance, 50.0f)) + HearingModel.DetectDb;
        return db + 20.0f * MathF.Log10(Math.Clamp(volume, 0.1f, 4.0f));
    }

    /// <summary>D17: each biome has its own background level, added to every band.</summary>
    public static float BiomeFloorDb()
    {
        Identifier biome = Level.Loaded?.LevelData?.Biome?.Identifier ?? Identifier.Empty;
        if (biome == "coldcaverns") { return 0.0f; }
        if (biome == "europanridge") { return 1.0f; }
        if (biome == "theaphoticplateau") { return 2.0f; }
        if (biome == "thegreatsea" || biome == "thegreatvoid") { return 3.0f; }
        if (biome == "hydrothermalwastes") { return 5.0f; }
        if (biome == "endzone") { return 4.0f; }
        // Outpost levels and modded biomes.
        return 1.0f;
    }

    /// <summary>
    /// D16: rock between the source and the hydrophone damps the sound heavily; a straight line only, nothing
    /// follows tunnels. The first cave cell in the way costs most, each further one less, and the total is capped
    /// to leave a little sound bending around corners. Main thread only (physics world).
    /// </summary>
    public static float RockDampingDb(Vector2 from, Vector2 to, out int cells)
    {
        cells = 0;
        if (GameMain.World == null || Level.Loaded == null) { return 0.0f; }
        if (Vector2.DistanceSquared(from, to) < 1.0f) { return 0.0f; }

        crossedCells.Clear();
        GameMain.World.RayCast((fixture, point, normal, fraction) =>
        {
            if (fixture?.UserData is VoronoiCell cell) { crossedCells.Add(cell); }
            // Keep going to the end of the ray so every cell in the way is counted.
            return 1.0f;
        }, ConvertUnits.ToSimUnits(from), ConvertUnits.ToSimUnits(to), Physics.CollisionLevel);

        cells = crossedCells.Count;
        crossedCells.Clear();
        return cells == 0 ? 0.0f : Math.Min(12.0f + 6.0f * (cells - 1), 30.0f);
    }

    private static readonly HashSet<VoronoiCell> crossedCells = new();

    /// <summary>
    /// How enclosed the hydrophones are, 0 (open water) to 1 (rock close all round), from eight rays of 40 m.
    /// Used for how long a ping's echoes and reverb last (D28). Main thread only.
    /// </summary>
    public static float Tightness(Vector2 position)
    {
        if (GameMain.World == null || Level.Loaded == null) { return 0.0f; }
        const float Radius = 4000.0f;
        const int Directions = 8;

        Vector2 start = ConvertUnits.ToSimUnits(position);
        float open = 0.0f;
        for (int i = 0; i < Directions; i++)
        {
            float angle = MathHelper.TwoPi * i / Directions;
            Vector2 end = ConvertUnits.ToSimUnits(position + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * Radius);
            float closest = 1.0f;
            GameMain.World.RayCast((fixture, point, normal, fraction) =>
            {
                if (fixture?.UserData is VoronoiCell && fraction < closest) { closest = fraction; }
                return fraction;
            }, start, end, Physics.CollisionLevel);
            open += closest;
        }
        return Math.Clamp(1.0f - open / Directions, 0.0f, 1.0f);
    }
}
