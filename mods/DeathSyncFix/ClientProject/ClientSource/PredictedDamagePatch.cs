using Barotrauma;
using HarmonyLib;

namespace DeathSyncFix.Client;

/// <summary>
/// Controls how much of a hit a multiplayer client applies to a character's health by itself.
/// </summary>
/// <remarks>
/// Clients simulate attacks and projectile hits locally and add the resulting afflictions
/// straight away, as a guess at what the server will decide. The guess does not always match:
/// the target was somewhere else for the server, the shot hit another limb, armor absorbed
/// more. Clients are not allowed to kill, so a guessed "lethal" hit leaves the target at zero
/// vitality: it collapses with an empty health bar and looks dead, until the server's next
/// health update puts it back on its feet with a sliver of health.
/// <br/><br/>
/// <b>Server has the mod</b> (<see cref="HealthPushClient.ServerPushesHealth"/>): the server
/// sends the exact result of every hit right away, so the client applies nothing by itself.
/// Turrets and other weapons fire on the server first and the client replays the shot, so the
/// server's result arrives at about the moment the client's own projectile lands.
/// <br/><br/>
/// <b>Server does not have the mod</b>: the guess is what makes health bars react at all
/// between the game's sparse health updates, so it stays, except for a hit that would take a
/// standing character to zero. That hit is applied and taken back again. Going down is the one
/// thing a vanilla server announces at once (a death is sent as its own event on the next
/// server tick), so a real kill still shows promptly and a kill only the client saw never does.
/// </remarks>
[HarmonyPatch(typeof(CharacterHealth), nameof(CharacterHealth.ApplyDamage))]
internal static class PredictedDamagePatch
{
    /// <summary>
    /// Skips the hit when the server reports its result. Otherwise records every affliction's
    /// strength before the hit, so <see cref="Postfix"/> can take a lethal guess back.
    /// </summary>
    public static bool Prefix(CharacterHealth __instance, bool recalculateVitality, out Dictionary<Affliction, float>? __state)
    {
        __state = null;

        // Singleplayer and the server apply damage for real.
        if (GameMain.NetworkMember is not { IsClient: true }) { return true; }

        // The server sends no health for corpses, so damage dealt to one is never corrected
        // or reported. Leave that to the game.
        if (__instance.Character.IsDead) { return true; }

        if (HealthPushClient.ServerPushesHealth) { return false; }

        // Already down: there is no collapse left to prevent.
        if (__instance.Vitality <= 0.0f) { return true; }

        // The caller updates vitality later by itself, so the hit cannot be judged here.
        // Only the husk transformation does this, which is not weapon damage.
        if (!recalculateVitality) { return true; }

        IReadOnlyCollection<Affliction> afflictions = __instance.GetAllAfflictions();
        __state = new Dictionary<Affliction, float>(afflictions.Count);
        foreach (Affliction affliction in afflictions)
        {
            __state[affliction] = affliction.Strength;
        }
        return true;
    }

    public static void Postfix(CharacterHealth __instance, Dictionary<Affliction, float>? __state)
    {
        if (__state == null || __instance.Vitality > 0.0f) { return; }

        // Same way the game drops afflictions the server no longer reports: an affliction
        // the hit added goes to zero strength and is removed on the next health update.
        foreach (Affliction affliction in __instance.GetAllAfflictions())
        {
            affliction.Strength = __state.TryGetValue(affliction, out float strengthBefore) ? strengthBefore : 0.0f;
        }
        __instance.RecalculateVitality();
    }
}
