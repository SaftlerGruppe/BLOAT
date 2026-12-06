using Barotrauma;

namespace CrewExpanded.Core;

/// <summary>
/// Keeps bots from getting in each other's way (plan, behaviour rule 4).
/// </summary>
/// <remarks>
/// <para>
/// Two kinds of claim, both short and refreshed while the bot keeps working, so they run out by themselves when the
/// bot dies, gets distracted or the item disappears:
/// </para>
/// <list type="bullet">
/// <item><b>Reservations</b> are exclusive: one bot per target or per item being carried.</item>
/// <item><b>Space claims</b> share a container: as many bots as it has free slots may head for it.</item>
/// </list>
/// <para>Vanilla's objectives have no such checks.</para>
/// </remarks>
public static class TargetReservations
{
    private const double ClaimSeconds = 3.0;
    private const double PurgeIntervalSeconds = 30.0;

    private static readonly Dictionary<Item, (Character Holder, double Until)> reservations = new();
    private static readonly Dictionary<Item, Dictionary<Character, double>> spaceClaims = new();
    private static double nextPurgeTime;

    /// <summary>
    /// Reserves <paramref name="item"/> for <paramref name="character"/>, or refreshes their reservation.
    /// Returns <c>false</c> if another bot holds it.
    /// </summary>
    public static bool TryReserve(Item item, Character character)
    {
        PurgeExpired();
        if (IsReservedByOther(item, character)) { return false; }
        reservations[item] = (character, Timing.TotalTime + ClaimSeconds);
        return true;
    }

    public static bool IsReservedByOther(Item item, Character character)
    {
        if (!reservations.TryGetValue(item, out var reservation)) { return false; }
        if (reservation.Holder == character) { return false; }
        return IsActive(reservation.Holder, reservation.Until);
    }

    /// <summary>
    /// Whether another bot holds a reservation on something within <paramref name="radius"/> (world units) of
    /// <paramref name="item"/>: lets bots spread out over different clusters instead of crowding one.
    /// </summary>
    public static bool IsNearOtherClaim(Item item, Character character, float radius)
    {
        float radiusSquared = radius * radius;
        foreach (var (claimed, reservation) in reservations)
        {
            if (reservation.Holder == character || claimed == item || claimed.Removed) { continue; }
            if (!IsActive(reservation.Holder, reservation.Until)) { continue; }
            if (Microsoft.Xna.Framework.Vector2.DistanceSquared(claimed.WorldPosition, item.WorldPosition) < radiusSquared) { return true; }
        }
        return false;
    }

    public static void Release(Item item, Character character)
    {
        if (reservations.TryGetValue(item, out var reservation) && reservation.Holder == character)
        {
            reservations.Remove(item);
        }
    }

    /// <summary>
    /// Claims one of <paramref name="freeSlots"/> free slots of <paramref name="container"/>, or refreshes the claim.
    /// Returns <c>false</c> if other bots have already claimed all of them.
    /// </summary>
    public static bool TryClaimSpace(Item container, Character character, int freeSlots)
    {
        PurgeExpired();
        if (OtherSpaceClaims(container, character) >= freeSlots) { return false; }
        if (!spaceClaims.TryGetValue(container, out var claims))
        {
            claims = new Dictionary<Character, double>();
            spaceClaims[container] = claims;
        }
        claims[character] = Timing.TotalTime + ClaimSeconds;
        return true;
    }

    /// <summary>How many other bots are heading for a free slot of <paramref name="container"/>.</summary>
    public static int OtherSpaceClaims(Item container, Character character)
    {
        if (!spaceClaims.TryGetValue(container, out var claims)) { return 0; }
        return claims.Count(claim => claim.Key != character && IsActive(claim.Key, claim.Value));
    }

    public static void ReleaseSpace(Item container, Character character)
    {
        if (spaceClaims.TryGetValue(container, out var claims) && claims.Remove(character) && claims.Count == 0)
        {
            spaceClaims.Remove(container);
        }
    }

    public static void Clear()
    {
        reservations.Clear();
        spaceClaims.Clear();
    }

    private static bool IsActive(Character holder, double until)
    {
        return Timing.TotalTime < until && !holder.Removed && !holder.IsDead;
    }

    private static void PurgeExpired()
    {
        if (Timing.TotalTime < nextPurgeTime) { return; }
        nextPurgeTime = Timing.TotalTime + PurgeIntervalSeconds;

        foreach (Item item in reservations.Keys.ToList())
        {
            var (holder, until) = reservations[item];
            if (item.Removed || !IsActive(holder, until)) { reservations.Remove(item); }
        }
        foreach (Item container in spaceClaims.Keys.ToList())
        {
            var claims = spaceClaims[container];
            foreach (Character holder in claims.Keys.ToList())
            {
                if (!IsActive(holder, claims[holder])) { claims.Remove(holder); }
            }
            if (container.Removed || claims.Count == 0) { spaceClaims.Remove(container); }
        }
    }
}
