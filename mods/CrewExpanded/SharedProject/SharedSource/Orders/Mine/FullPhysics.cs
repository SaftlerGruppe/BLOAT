using Barotrauma;

namespace CrewExpanded.Orders.Mine;

/// <summary>
/// Keeps a bot out of vanilla's "simple physics" mode while it cuts a mineral (docs/MINE_NEARBY.md, 4.4).
/// </summary>
/// <remarks>
/// <para>
/// Vanilla puts a bot into simple physics when it's far from every player: farther than
/// <c>Params.SimplePhysicsDistanceOutdoors</c> (about 100 m) outdoors, measured on a server from the closest client and
/// in singleplayer from the controlled character or camera (<c>AICharacter.Update</c>). Simple physics disables the limbs,
/// so the held plasma cutter can't aim: it fires, but the beam misses and the mineral never comes loose. Mine Nearby
/// sends bots up to 200 m out, and on a server without clients every bot is always in simple physics.
/// </para>
/// <para>
/// <c>AICharacter.Update</c> decides the mode every frame, before the AI runs, so setting
/// <c>AnimController.SimplePhysicsEnabled</c> from the objective would flip it back and forth every frame (each switch
/// back to full physics snaps all limbs to the collider). Instead this raises the bot's own thresholds, which vanilla
/// reads in that check: <c>Character.Params</c> is a per-character instance, so other characters are untouched. The
/// original values are put back as soon as the bot stops cutting.
/// </para>
/// <para>
/// A hold must be renewed every update (<see cref="Hold"/>) and lapses on its own after <see cref="HoldSeconds"/>
/// (<see cref="Update"/>), so every way the cutting can end (done, given up, order dismissed, the bot pulled away,
/// dead or incapacitated) restores the bot without each of them having to. Dead and incapacitated bots are never held:
/// vanilla already keeps them out of simple physics, and nothing here should override its handling of them.
/// </para>
/// </remarks>
public static class FullPhysics
{
    /// <summary>How long a hold lasts without being renewed.</summary>
    private const float HoldSeconds = 0.5f;

    private sealed class HeldBot
    {
        public float Outdoors;
        public float Indoors;
        public float Offscreen;
        public float TimeLeft;
    }

    private static readonly Dictionary<Character, HeldBot> held = new();

    /// <summary>
    /// Test switch (cheat command <c>bloat_crewexpanded_fullphysics</c>): holds every living bot all the time, as a player
    /// next to it would. Off by default and reset at round end.
    /// </summary>
    public static bool HoldAllBots { get; set; }

    /// <summary>Keeps the bot in full physics for the next <see cref="HoldSeconds"/>; call it every update while cutting.</summary>
    public static void Hold(Character character)
    {
        if (character.Removed || character.IsDead || character.IsIncapacitated) { return; }
        if (!held.TryGetValue(character, out HeldBot? bot))
        {
            CharacterParams p = character.Params;
            bot = new HeldBot
            {
                Outdoors = p.SimplePhysicsDistanceOutdoors,
                Indoors = p.SimplePhysicsDistanceIndoors,
                Offscreen = p.SimplePhysicsDistanceOffscreen,
            };
            held[character] = bot;
            // Never far enough: vanilla compares the (squared) distance with these, so infinity never switches simple
            // physics on and always lets it switch off. A negative offscreen distance turns that check off (its default).
            p.SimplePhysicsDistanceOutdoors = float.PositiveInfinity;
            p.SimplePhysicsDistanceIndoors = float.PositiveInfinity;
            p.SimplePhysicsDistanceOffscreen = -1.0f;
            MiningTrace.Log(character, $"full physics on (was simple: {character.AnimController.SimplePhysicsEnabled})");
        }
        bot.TimeLeft = HoldSeconds;
    }

    /// <summary>Puts the bot's own thresholds back; vanilla then decides the mode again on its next update.</summary>
    public static void Release(Character character)
    {
        if (!held.Remove(character, out HeldBot? bot)) { return; }
        CharacterParams p = character.Params;
        p.SimplePhysicsDistanceOutdoors = bot.Outdoors;
        p.SimplePhysicsDistanceIndoors = bot.Indoors;
        p.SimplePhysicsDistanceOffscreen = bot.Offscreen;
        MiningTrace.Log(character, "full physics off");
    }

    /// <summary>Lets holds that weren't renewed lapse. Called after every game update.</summary>
    public static void Update(float deltaTime)
    {
        if (HoldAllBots)
        {
            foreach (Character character in Character.CharacterList)
            {
                if (character.AIController is HumanAIController) { Hold(character); }
            }
        }
        if (held.Count == 0) { return; }
        List<Character>? lapsed = null;
        foreach ((Character character, HeldBot bot) in held)
        {
            bot.TimeLeft -= deltaTime;
            if (bot.TimeLeft <= 0.0f || character.Removed || character.IsDead || character.IsIncapacitated)
            {
                (lapsed ??= new()).Add(character);
            }
        }
        if (lapsed == null) { return; }
        foreach (Character character in lapsed) { Release(character); }
    }

    /// <summary>Restores every held bot (round end, plugin unload), so no reference to a character outlives them.</summary>
    public static void ReleaseAll()
    {
        HoldAllBots = false;
        foreach (Character character in held.Keys.ToList()) { Release(character); }
    }
}
