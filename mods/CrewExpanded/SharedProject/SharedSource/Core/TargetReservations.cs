using Barotrauma;

namespace CrewExpanded.Core;

/// <summary>
/// Keeps two bots from working on the same item at the same time (plan, behaviour rule 4).
/// </summary>
/// <remarks>
/// Vanilla's loop objectives have no such check: two bots with a Load Items order can walk to the same container.
/// A reservation lasts a few seconds and is refreshed while the bot keeps working on the item, so it runs out by
/// itself when the bot dies, gets distracted or the item disappears.
/// </remarks>
public static class TargetReservations
{
    private const double ReservationSeconds = 3.0;
    private const double PurgeIntervalSeconds = 30.0;

    private static readonly Dictionary<Item, (Character Holder, double Until)> reservations = new();
    private static double nextPurgeTime;

    /// <summary>
    /// Reserves <paramref name="item"/> for <paramref name="character"/>, or refreshes their reservation.
    /// Returns <c>false</c> if another bot holds it.
    /// </summary>
    public static bool TryReserve(Item item, Character character)
    {
        PurgeExpired();
        if (IsReservedByOther(item, character)) { return false; }
        reservations[item] = (character, Timing.TotalTime + ReservationSeconds);
        return true;
    }

    public static bool IsReservedByOther(Item item, Character character)
    {
        if (!reservations.TryGetValue(item, out var reservation)) { return false; }
        if (reservation.Holder == character) { return false; }
        return IsActive(reservation);
    }

    public static void Release(Item item, Character character)
    {
        if (reservations.TryGetValue(item, out var reservation) && reservation.Holder == character)
        {
            reservations.Remove(item);
        }
    }

    public static void Clear() => reservations.Clear();

    private static bool IsActive((Character Holder, double Until) reservation)
    {
        return Timing.TotalTime < reservation.Until && !reservation.Holder.Removed && !reservation.Holder.IsDead;
    }

    private static void PurgeExpired()
    {
        if (Timing.TotalTime < nextPurgeTime) { return; }
        nextPurgeTime = Timing.TotalTime + PurgeIntervalSeconds;

        foreach (Item item in reservations.Keys.ToList())
        {
            if (item.Removed || !IsActive(reservations[item]))
            {
                reservations.Remove(item);
            }
        }
    }
}
