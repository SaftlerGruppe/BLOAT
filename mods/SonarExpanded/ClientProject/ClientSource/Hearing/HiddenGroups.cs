using Barotrauma;
using Microsoft.Xna.Framework;

namespace SonarExpanded.Hearing;

/// <summary>
/// Creatures that a monster event holds hidden for a place (a cave, wreck, ruin or beacon station, a path point) and
/// has not put into the level yet. D38 (owner, 2026-12-11): while the event has a spot for them they are heard there.
/// </summary>
/// <remarks>
/// <para>
/// Reads only the game's own state, and names no mod and no species: every monster event of the round, its
/// <c>SpawnPos</c> and its members. The game keeps such a creature out of <c>Character.CharacterList</c>
/// (<c>DisabledByEvent</c>) and at position zero until a player comes within the event's spawn distance, so nothing
/// else in the game or in this mod sees it. Events exist only where the game simulates the round, and hearing is client
/// code, so only singleplayer has any: in multiplayer every client, the host included, has an event manager that
/// creates no events, and finds nothing here.
/// </para>
/// <para>
/// A member stops being listed the moment it is switched on (it then is in the character list and heard as any
/// active creature), dies, is removed, or its event is switched off, finished or loses its spot.
/// </para>
/// </remarks>
internal static class HiddenGroups
{
    /// <summary>Where a hidden creature is heard, and what surrounds that place.</summary>
    /// <param name="Hull">The hull at the position (a wreck's or ruin's room), or null in open water or rock.</param>
    internal readonly record struct Spot(Vector2 Position, Hull? Hull, MonsterEvent Group);

    /// <summary>
    /// A hidden creature sits at position zero. One farther from zero than this (world units, 5 m) is taken to have
    /// been placed on purpose (a mod may move it), and is heard where it is.
    /// </summary>
    private const float RealPositionDistance = 500.0f;

    /// <summary>
    /// Members are spread around the spot within the event's own scatter distance (at most <see cref="MaxSpread"/>),
    /// and within <see cref="IndoorSpread"/> inside a wreck, ruin or beacon station (the game puts those on the exact
    /// spot), or <see cref="DefaultSpread"/> if the event has no scatter.
    /// </summary>
    private const float IndoorSpread = 200.0f, DefaultSpread = 300.0f, MaxSpread = 1000.0f;

    /// <summary>The golden angle: successive members land in different directions however many there are.</summary>
    private const float GoldenAngle = 2.3999632f;

    /// <summary>The pass runs at most this often, however many terminals ask.</summary>
    private const double PassInterval = 0.1;

    private static readonly Dictionary<Character, Spot> spots = new();
    private static readonly HashSet<Character> seen = new();
    private static readonly List<Character> stale = new();
    private static double lastPass = double.NegativeInfinity;

    /// <summary>A read-only, allocation-free view of every hidden creature heard at a spot (as of the last <see cref="Refresh"/>).</summary>
    public readonly struct SpotView
    {
        public int Count => spots.Count;
        public Dictionary<Character, Spot>.Enumerator GetEnumerator() => spots.GetEnumerator();
    }

    public static SpotView Spots => default;

    /// <summary>
    /// The spot of <paramref name="character"/> if it is hidden by an event that has one. Checked against the
    /// character's live state, so a member the game has just switched on is never reported.
    /// </summary>
    public static bool TryGet(Character character, out Spot spot)
    {
        spot = default;
        return character.DisabledByEvent && spots.TryGetValue(character, out spot);
    }

    /// <summary>The place a source is heard from: a hidden creature's spot, else its own world position.</summary>
    public static Vector2 PositionOf(Entity source) =>
        source is Character character && TryGet(character, out Spot spot) ? spot.Position : source.WorldPosition;

    /// <summary>Hidden by an event, whether or not the event has a spot: the creature's own state is not where it will be.</summary>
    public static bool IsHidden(Entity source) => source is Character { DisabledByEvent: true };

    /// <summary>
    /// Walks the round's monster events and lists their hidden members that have a spot. Every event of the event
    /// manager is looked at, not only the active ones: an event of a set that has not opened yet already holds its
    /// creatures, and another mod may give it a spot early. An event that finds no spot is switched off by the game
    /// (<c>disallowed</c>), as is one whose spot a player's character has seen into (wreck, beacon); those, and
    /// finished events, are skipped.
    /// </summary>
    public static void Refresh(double now)
    {
        if (now - lastPass < PassInterval) { return; }
        lastPass = now;

        seen.Clear();
        EventManager? manager = GameMain.GameSession?.EventManager;
        if (manager != null && Level.Loaded != null)
        {
            // The private lists are read directly (the publicized game assembly): the public accessors hand out
            // boxed enumerators, which would allocate on every pass.
            foreach (List<Event> events in manager.selectedEvents.Values)
            {
                foreach (Event ev in events) { Collect(ev); }
            }
            foreach (Event ev in manager.activeEvents) { Collect(ev); }
        }

        if (spots.Count == 0) { return; }
        stale.Clear();
        foreach (Character character in spots.Keys)
        {
            if (!seen.Contains(character)) { stale.Add(character); }
        }
        foreach (Character character in stale) { spots.Remove(character); }
        stale.Clear();
    }

    private static void Collect(Event ev)
    {
        if (ev is not MonsterEvent group || group.IsFinished || group.disallowed || group.SpawnPos is not Vector2 spot) { return; }

        IReadOnlyList<Character> members = group.Monsters;
        float spread = SpreadOf(group);
        for (int i = 0; i < members.Count; i++)
        {
            Character member = members[i];
            if (!member.DisabledByEvent || member.Removed || member.IsDead) { continue; }
            // The same creature can be reached through the set's list and the active list.
            if (!seen.Add(member)) { continue; }

            Vector2 own = member.WorldPosition;
            Vector2 position;
            if (own.LengthSquared() > RealPositionDistance * RealPositionDistance)
            {
                position = own;
            }
            else
            {
                // A fixed offset per member (its index in the event): the same for the whole round, and the group
                // does not sound like one point. The first member sits on the spot.
                float angle = i * GoldenAngle;
                float radius = spread * MathF.Sqrt((float)i / members.Count);
                position = spot + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
            }

            // The surroundings only change if the position does (hulls of wrecks and ruins do not move).
            Hull? hull;
            if (spots.TryGetValue(member, out Spot previous) && previous.Position == position)
            {
                hull = previous.Hull;
            }
            else
            {
                // A spread position that falls into rock or open water next to a room still belongs to the spot's room.
                hull = Hull.FindHull(position) ?? Hull.FindHull(spot);
            }
            spots[member] = new Spot(position, hull, group);
        }
    }

    /// <summary>How far around the spot the members of <paramref name="group"/> are spread.</summary>
    public static float SpreadOf(MonsterEvent group)
    {
        if (group.SpawnPosType.IsIndoorsArea()) { return IndoorSpread; }
        return group.scatter > 0.0f ? Math.Min(group.scatter, MaxSpread) : DefaultSpread;
    }

    /// <summary>Forgets everything (a new round, or the plugin unloading).</summary>
    public static void Clear()
    {
        spots.Clear();
        seen.Clear();
        stale.Clear();
        lastPass = double.NegativeInfinity;
    }
}
