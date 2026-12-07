using Barotrauma;
using Barotrauma.Items.Components;
using Microsoft.Xna.Framework;

namespace SonarExpanded.Display;

/// <summary>
/// M2: the wall outlines from this terminal's pings (active, and vanilla's passive echoes from noise sources such as
/// our own sub), kept longer than vanilla and moved with the sub by
/// estimated motion (D30, D31). One per nav terminal, on each client.
/// </summary>
/// <remarks>
/// <para>
/// Vanilla keeps wall echoes in the sonar's own blip list for a few seconds. That list also throttles new echoes
/// once it holds more than 500 blips, so keeping walls there for a minute would starve every new ping. The wall
/// echoes of this terminal's pings are therefore moved out of it into this list and inserted again only while the display is
/// drawn.
/// </para>
/// <para>
/// Lifetime: a wall blip lives <c>FadeTimer / 0.5</c> seconds in vanilla. At Helm 0 we keep exactly that; at Helm
/// 100 every outline lasts 60 seconds. The brightness curve keeps vanilla's shape, only stretched.
/// </para>
/// <para>
/// Dead reckoning: vanilla stores blips in world coordinates, which is perfect dead reckoning. We add an error
/// that grows with the distance the sub travels (10% of it at Helm 0, 2% at Helm 100) in a direction that wanders a
/// little with every ping. A remembered outline is shown off by the error gathered since it was pinged, so newer
/// outlines are more accurate. When a new ping's wave passes a place, older outlines there are dropped and
/// replaced by fresh echoes, which is the "a new ping corrects them" rule. A passive echo (vanilla repeats them
/// about once a second) only replaces dimmer outlines right next to its own points, like vanilla's blip dedupe, so it
/// refreshes what it hits without wiping what is already known.
/// </para>
/// </remarks>
internal sealed class WallMemory
{
    /// <summary>Outline lifetime at Helm 100, in seconds (D30).</summary>
    private const float MaxLifetime = 60.0f;

    /// <summary>Dead-reckoning error as a share of the distance travelled, at Helm 0 and Helm 100 (D31).</summary>
    private const float DriftAtLowSkill = 0.10f, DriftAtHighSkill = 0.02f;

    /// <summary>Vanilla's blip fade per second on an intact terminal.</summary>
    private const float VanillaFadeRate = 0.5f;

    /// <summary>Vanilla starts skipping new wall echoes above this many blips.</summary>
    private const int VanillaBlipLimit = 500;

    /// <summary>Hard cap, so a long session of directional pings in every direction cannot grow without bound.</summary>
    private const int MaxEntries = 12000;

    /// <summary>A jump larger than this between two frames is a level change or a switch to another sub, not travel.</summary>
    private const float TeleportDistance = 5000.0f;

    private sealed class Entry
    {
        public required SonarBlip Blip;
        public Vector2 Position;
        public float FadeTimer;
        public float Lifetime;
        public float VanillaLifetime;
        public double CaptureTime;
        public Vector2 ErrorAtCapture;
        public int PingId;

        // Set when the entry leaves the list, so the spatial grid (rebuilt only now and then) can skip it.
        public bool Removed;

        public float CurrentFadeTimer(double now, float damageFadeFactor)
        {
            float elapsed = (float)(now - CaptureTime) * damageFadeFactor;
            return FadeTimer * (1.0f - elapsed / Lifetime);
        }
    }

    private sealed class PingTrack
    {
        public int Id;
        public float LastState;
    }

    private readonly List<Entry> entries = new();

    /// <summary>Cell size of the grid used to find outlines near a passive echo (vanilla's dedupe distance at zoom 1).</summary>
    private const float GridCellSize = 200.0f;

    // Entries by grid cell, for the passive-echo dedupe. May still hold removed entries until the next rebuild.
    private readonly Dictionary<(int X, int Y), List<Entry>> grid = new();
    private int gridCount;

    private float damageFadeFactor = 1.0f;

    // Vanilla reuses its ActivePing objects, so a ping is recognised as new when its State starts over.
    private readonly Dictionary<Sonar.ActivePing, PingTrack> pingTracks = new();
    private int lastPingId;

    private float helmSkill;
    private Vector2 error;
    private float biasAngle;
    private float biasScale = 1.0f;
    private bool biasRolled;
    private Vector2? lastSubPosition;
    private Level? level;

    // Outlines still inside their vanilla lifetime; they count toward vanilla's 500-blip throttle.
    private int freshCount;

    /// <summary>Helm skill of the player looking at the terminal, 0..1.</summary>
    public float HelmSkill
    {
        get => helmSkill;
        set => helmSkill = MathHelper.Clamp(value, 0.0f, 1.0f);
    }

    public void Clear()
    {
        entries.Clear();
        grid.Clear();
        gridCount = 0;
        pingTracks.Clear();
        error = Vector2.Zero;
        freshCount = 0;
    }

    /// <summary>Returns the id of the ping, starting a new one (and nudging the drift direction) when vanilla restarted it.</summary>
    public int BeginPing(Sonar.ActivePing ping)
    {
        if (!pingTracks.TryGetValue(ping, out PingTrack? track) || ping.State < track.LastState)
        {
            track = new PingTrack { Id = ++lastPingId };
            pingTracks[ping] = track;
            if (!biasRolled)
            {
                biasRolled = true;
                biasAngle = Rand.Range(-MathHelper.Pi, MathHelper.Pi);
                biasScale = Rand.Range(0.5f, 1.0f);
            }
            else
            {
                // Each ping nudges the estimate's error instead of rolling a new one, so the error keeps growing
                // with the distance travelled even while vanilla's continuous Active mode pings every 2 seconds.
                biasAngle += Rand.Range(-0.5f, 0.5f);
                biasScale = MathHelper.Clamp(biasScale + Rand.Range(-0.15f, 0.15f), 0.5f, 1.0f);
            }
        }
        track.LastState = ping.State;
        return track.Id;
    }

    /// <summary>Id for one passive echo (a noise source lighting up the walls around it). Does not change the drift.</summary>
    public int BeginPassivePing() => ++lastPingId;


    /// <summary>Called every frame with the terminal's sonar position, whether or not anyone looks at it.</summary>
    public void TrackMotion(Vector2 subPosition)
    {
        if (Level.Loaded != level)
        {
            Clear();
            level = Level.Loaded;
            lastSubPosition = null;
        }

        if (lastSubPosition is Vector2 last)
        {
            Vector2 travelled = subPosition - last;
            float distance = travelled.Length();
            if (distance > TeleportDistance)
            {
                Clear();
            }
            else if (distance > 0.001f)
            {
                float drift = MathHelper.Lerp(DriftAtLowSkill, DriftAtHighSkill, helmSkill);
                error += MathUtils.RotatePoint(travelled, biasAngle) * (biasScale * drift);
            }
        }
        lastSubPosition = subPosition;
    }

    /// <summary>Chance to keep a new echo, mimicking vanilla's throttle as if remembered walls were still in its list.</summary>
    public float KeepChance(int vanillaBlipCount)
    {
        int count = vanillaBlipCount + freshCount;
        return count <= VanillaBlipLimit ? 1.0f : (VanillaBlipLimit + 1.0f) / count;
    }

    /// <summary>Stores a wall echo.</summary>
    /// <param name="dedupeDistance">
    /// For passive echoes: older outlines closer than this (on both axes) that are dimmer than the new echo are
    /// replaced, the same rule vanilla applies within its own blip list. Everything else is kept, so a passive echo
    /// refreshes the walls it hits without wiping what is already known. 0 for active pings, which replace older
    /// outlines along their wave front instead (<see cref="ClearSwept"/>).
    /// </param>
    public void Capture(SonarBlip blip, int pingId, float dedupeDistance = 0.0f)
    {
        float vanillaLifetime = blip.FadeTimer / VanillaFadeRate;
        if (vanillaLifetime <= 0.0f) { return; }

        if (dedupeDistance > 0.0f) { RemoveDimmerNear(blip.Position, blip.FadeTimer, dedupeDistance, pingId); }

        var entry = new Entry
        {
            Blip = blip,
            Position = blip.Position,
            FadeTimer = blip.FadeTimer,
            Lifetime = MathHelper.Lerp(vanillaLifetime, Math.Max(vanillaLifetime, MaxLifetime), helmSkill),
            VanillaLifetime = vanillaLifetime,
            CaptureTime = Timing.TotalTime,
            ErrorAtCapture = error,
            PingId = pingId
        };
        entries.Add(entry);
        AddToGrid(entry);
        freshCount++;

        if (entries.Count > MaxEntries)
        {
            // Entries are in capture order, so this drops the oldest.
            int count = entries.Count - MaxEntries * 9 / 10;
            for (int i = 0; i < count; i++) { entries[i].Removed = true; }
            entries.RemoveRange(0, count);
        }
    }

    private static (int X, int Y) CellOf(Vector2 position) =>
        ((int)MathF.Floor(position.X / GridCellSize), (int)MathF.Floor(position.Y / GridCellSize));

    private void AddToGrid(Entry entry)
    {
        var cell = CellOf(entry.Position);
        if (!grid.TryGetValue(cell, out List<Entry>? list))
        {
            list = new List<Entry>();
            grid[cell] = list;
        }
        list.Add(entry);
        gridCount++;
    }

    private void RebuildGridIfStale()
    {
        // Removed entries stay in the grid until it is rebuilt; do that once they are the majority.
        if (gridCount <= entries.Count * 2 + 1000) { return; }
        grid.Clear();
        gridCount = 0;
        foreach (Entry e in entries) { AddToGrid(e); }
    }

    private void RemoveDimmerNear(Vector2 position, float fadeTimer, float distance, int pingId)
    {
        RebuildGridIfStale();
        double now = Timing.TotalTime;
        var (cx, cy) = CellOf(position);
        int reach = (int)MathF.Ceiling(distance / GridCellSize);
        // Only marked here; the list is compacted once per frame in Update, not once per echo point.
        for (int x = cx - reach; x <= cx + reach; x++)
        {
            for (int y = cy - reach; y <= cy + reach; y++)
            {
                if (!grid.TryGetValue((x, y), out List<Entry>? list)) { continue; }
                foreach (Entry e in list)
                {
                    if (e.Removed || e.PingId == pingId) { continue; }
                    if (Math.Abs(e.Position.X - position.X) >= distance || Math.Abs(e.Position.Y - position.Y) >= distance) { continue; }
                    if (e.CurrentFadeTimer(now, damageFadeFactor) >= fadeTimer) { continue; }
                    e.Removed = true;
                }
            }
        }
    }

    /// <summary>
    /// Drops outlines from earlier pings where the current ping's wave has just passed (between the two fronts,
    /// inside its sector). Fresh echoes from this ping take their place.
    /// </summary>
    public void ClearSwept(Vector2 source, float previousFront, float front, bool directional, Vector2 worldDirection, int pingId)
    {
        if (front <= previousFront || entries.Count == 0) { return; }

        float minSqr = previousFront * previousFront;
        float maxSqr = front * front;
        entries.RemoveAll(e =>
        {
            if (e.PingId == pingId) { return false; }
            Vector2 diff = e.Position - source;
            float distSqr = diff.LengthSquared();
            if (distSqr < minSqr || distSqr > maxSqr) { return false; }
            if (directional &&
                (distSqr <= 0.0f || Vector2.Dot(diff / MathF.Sqrt(distSqr), worldDirection) < SonarDisplay.DirectionalDot))
            {
                return false;
            }
            e.Removed = true;
            return true;
        });
    }

    /// <summary>Removes faded outlines and recounts the fresh ones. Called once per HUD frame.</summary>
    public void Update(float damageFadeFactor)
    {
        this.damageFadeFactor = damageFadeFactor;
        double now = Timing.TotalTime;
        int fresh = 0;
        int write = 0;
        for (int read = 0; read < entries.Count; read++)
        {
            Entry e = entries[read];
            if (e.Removed) { continue; }
            float elapsed = (float)(now - e.CaptureTime) * damageFadeFactor;
            if (elapsed >= e.Lifetime)
            {
                e.Removed = true;
                continue;
            }
            if (elapsed < e.VanillaLifetime) { fresh++; }
            entries[write++] = e;
        }
        if (write < entries.Count) { entries.RemoveRange(write, entries.Count - write); }
        freshCount = fresh;
    }

    /// <summary>Adds the remembered outlines to <paramref name="target"/>, at their dead-reckoned position.</summary>
    public void AppendForDrawing(List<SonarBlip> target, float damageFadeFactor)
    {
        double now = Timing.TotalTime;
        foreach (Entry e in entries)
        {
            if (e.Removed) { continue; }
            float fadeTimer = e.CurrentFadeTimer(now, damageFadeFactor);
            if (fadeTimer <= 0.0f) { continue; }

            // The display draws relative to the true sub position; a sub that thinks it is off by "error"
            // sees remembered walls shifted the other way.
            e.Blip.Position = e.Position - (error - e.ErrorAtCapture);
            e.Blip.FadeTimer = fadeTimer;
            target.Add(e.Blip);
        }
    }
}
