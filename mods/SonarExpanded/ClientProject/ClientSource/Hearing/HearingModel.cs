using System.Diagnostics;
using Barotrauma;
using Barotrauma.Items.Components;
using Microsoft.Xna.Framework;
using SonarExpanded.Display;

namespace SonarExpanded.Hearing;

/// <summary>
/// M3: what one nav terminal's hydrophones hear. Client only and local: every client works it out from the same
/// game state, nothing is synced, and creature AI is not touched (D32).
/// </summary>
/// <remarks>
/// <para>Sources:</para>
/// <list type="bullet">
/// <item>Creature calls, recorded by <see cref="SoundEvents"/>, plus synthetic calls for creatures the game has
/// frozen far away and for creatures a monster event holds hidden at a known spot (D38); neither makes a sound of
/// its own.</item>
/// <item>Swim noise of everything in the water, from the game's own movement noise (the AI sound range that
/// creatures hear each other by).</item>
/// <item>Other subs' machinery, from their hulls' AI sound range (engines and turrets push it up).</item>
/// </list>
/// <para>
/// Hidden-on-sonar creatures are heard too (D14). Each source gets a level from its vanilla range and distance
/// (<see cref="Acoustics"/>), rock damping from a cached ray, and is heard when it would be visible on the
/// waterfall against the background there, the biome (D17) plus our own sub's noise (<see cref="SelfNoise"/>):
/// its swim band or chatter lines, or one of its calls, judged as the waterfall draws them (D34). The waterfall
/// shows one bearing; this asks whether the contact would show if the ring pointed at it.
/// </para>
/// </remarks>
internal sealed class HearingModel
{
    /// <summary>A contact stays on the display this long after it was last heard, fading out.</summary>
    public const double HoldSeconds = 4.0;

    /// <summary>
    /// The level scale's margin (<see cref="Acoustics.ReceivedDb"/>): a sound at ten times its vanilla range sits this
    /// far above the quietest background.
    /// </summary>
    public const float DetectDb = 3.0f;

    // The thresholds a contact is judged against (D34) live with the colour scale they are read from:
    // WaterfallLook.VisibleLineDb and WaterfallLook.VisibleCallDb.

    /// <summary>
    /// Sounds this far below the quietest background are still tracked: drawn chatter lines and calls are boosted
    /// over their true level, so they can show from well below it.
    /// </summary>
    private const float TrackMarginDb = 20.0f;

    /// <summary>The longest a creature heard calling stays marked without being heard again.</summary>
    public const double MaxCallHoldSeconds = 15.0;

    private const float RefreshInterval = 0.25f;
    private const double RockRefreshSeconds = 0.5;
    private const int MaxRaysPerRefresh = 8;
    private const float InHullCallDampingDb = 10.0f;

    /// <summary>D29: range uncertainty right after a ping measured it (a smear of about 3% of the range: a blip).</summary>
    private const float FixedUncertainty = 0.03f;

    /// <summary>D29: how long a measured range takes to smear out again, at Helm 0 and Helm 100.</summary>
    private const float MinFixSeconds = 3.0f, MaxFixSeconds = 20.0f;

    private readonly record struct PingSweep(Vector2 Source, float PreviousFront, float Front, bool Directional, Vector2 WorldDirection);

    /// <summary>Wave fronts of our pings since the last update (D29).</summary>
    private readonly List<PingSweep> sweeps = new();

    private readonly Dictionary<Entity, Contact> bySource = new();
    private readonly List<Contact> contacts = new();
    private readonly Dictionary<Submarine, List<Hull>> subHulls = new();
    private double subHullsRefreshAt;

    private float refreshTimer;
    private long nextEventSequence;
    private Level? level;

    public IReadOnlyList<Contact> Contacts => contacts;

    /// <summary>
    /// A test counter (issue 52): how many times a contact was due to be judged while its rock had never been measured.
    /// It is then left unjudged (never heard). The ray cast when a contact is made keeps this at 0.
    /// </summary>
    public int UnknownRockJudged { get; private set; }

    public bool IsTracked(Entity source) => bySource.ContainsKey(source);

    public SelfNoise SelfNoise { get; } = new();

    /// <summary>Our own pings: drawn on the waterfall, and they mask contacts here the same way (D28).</summary>
    public OwnPings OwnPings { get; } = new();

    /// <summary>The crew's estimate of how far our sub can be heard, drawn on the sonar (D36).</summary>
    public NoiseRing Noise { get; } = new();

    /// <summary>Background power per coarse band (biome plus own noise), linear, 1 = quietest possible.</summary>
    public readonly float[] FloorPower = { 1.0f, 1.0f, 1.0f };

    public float BiomeFloorDb { get; private set; }

    /// <summary>The known background per waterfall column, blurred as the waterfall draws it (linear power).</summary>
    private readonly float[] visibleFloor = Enumerable.Repeat(1.0f, WaterfallLook.Columns).ToArray();
    private readonly ColumnBlur blur = new();
    private readonly float[] scratchBands = new float[Bands.Count];
    private readonly float[] scratchColumns = new float[WaterfallLook.Columns];
    private readonly float[] callColumns = new float[WaterfallLook.Columns];
    private readonly float[] backgroundBands = new float[Bands.Count];
    private readonly float[] pingSteady = new float[Bands.Count];
    private readonly float[] pingNoisy = new float[Bands.Count];
    private readonly float[] pingFloor = new float[WaterfallLook.Columns];

    /// <summary>Where the hydrophones are: the same origin the sonar display draws from.</summary>
    public Vector2 Origin { get; private set; }

    public float HelmSkill { get; set; }

    /// <summary>M7 (D12): hearing range multiplier from the terminal's hydrophone upgrade (1 = none).</summary>
    public float RangeMultiplier { get; set; } = 1.0f;

    /// <summary>Average time per update in milliseconds, for the debug overlay (M3 budget: under 1 ms).</summary>
    public float AverageMilliseconds { get; private set; }

    private readonly Stopwatch stopwatch = new();

    public void Clear()
    {
        bySource.Clear();
        contacts.Clear();
        subHulls.Clear();
        OwnPings.Clear();
        sweeps.Clear();
        Noise.Clear();
        nextEventSequence = SoundEvents.TotalAdded;
    }

    public void Update(Sonar sonar, float deltaTime)
    {
        stopwatch.Restart();
        double now = Timing.TotalTime;
        Submarine? ownSub = sonar.Item.Submarine;
        Origin = sonar.GetTransducerPos();
        OwnPings.Update(sonar, Origin, now);
        Noise.Update(ownSub, now, deltaTime, HelmSkill);

        if (Level.Loaded != level)
        {
            level = Level.Loaded;
            Clear();
        }

        refreshTimer -= deltaTime;
        if (refreshTimer <= 0.0f)
        {
            refreshTimer = RefreshInterval;
            SelfNoise.Update(ownSub, now);
            BiomeFloorDb = Acoustics.BiomeFloorDb();
            float biome = Bands.FromDb(BiomeFloorDb);
            for (int b = 0; b < Bands.CoarseCount; b++) { FloorPower[b] = biome + SelfNoise.CoarsePower[b]; }
            UpdateVisibleFloor();
            SyntheticCalls.Update(now);
            RefreshSources(ownSub, now);
        }

        ProcessCalls(ownSub, now);
        UpdateContacts(now, WaterfallLook.BeamBearing(sonar.pingDirection));

        stopwatch.Stop();
        float ms = (float)stopwatch.Elapsed.TotalMilliseconds;
        AverageMilliseconds = AverageMilliseconds <= 0.0f ? ms : MathHelper.Lerp(AverageMilliseconds, ms, 0.05f);
    }

    /// <summary>The background each column of the waterfall is evened out against, as <see cref="Waterfall"/> computes it.</summary>
    private void UpdateVisibleFloor()
    {
        blur.Update(WaterfallLook.BlurSigma(HelmSkill));
        WaterfallLook.Background(BiomeFloorDb, SelfNoise.CoarsePower, backgroundBands);
        WaterfallLook.AddOwnEngine(backgroundBands, SelfNoise.EngineThrottle);
        WaterfallLook.ToColumns(backgroundBands, scratchColumns);
        blur.Apply(scratchColumns, visibleFloor);
    }

    /// <summary>
    /// A contact's continuous noise as the waterfall draws it on average, per column at a level of 1: the swim band at
    /// its mean stroke loudness plus the species' chatter lines at their mean loudness, or a sub's machinery.
    /// </summary>
    private void UpdateVisibleProfile(Contact contact)
    {
        Array.Clear(scratchBands);
        if (contact.IsMachine)
        {
            WaterfallLook.AddMachinery(scratchBands, 1.0f);
        }
        else
        {
            (float low, float high) = WaterfallLook.SwimBand(contact.Mass);
            WaterfallLook.AddShape(scratchBands, WaterfallLook.MeanStrokePulse(contact), low, high);
            // Until the species' sounds are analysed (a moment after it first appears), only the swim band counts.
            if (contact.Source is Character character && Signatures.Get(character) is Signature signature)
            {
                float chatter = WaterfallLook.ChatterGain * signature.MeanPattern;
                foreach (ChatterLine line in signature.Lines)
                {
                    scratchBands[2 * line.Column] += chatter * line.Level;
                    scratchBands[2 * line.Column + 1] += chatter * line.Level;
                }
            }
        }
        WaterfallLook.ToColumns(scratchBands, scratchColumns);
        blur.Apply(scratchColumns, contact.VisibleProfile);
    }

    /// <summary>A call's current frame as the waterfall draws it, into <see cref="callColumns"/>; false once it has ended.</summary>
    private bool UpdateCallColumns(ActiveCall call, double now, float level)
    {
        double elapsed = now - call.Start;
        Fingerprint? fingerprint = Fingerprints.Get(call.Sound);
        Array.Clear(scratchBands);
        if (fingerprint != null)
        {
            int frame = (int)(elapsed / Fingerprint.FrameDuration);
            if (frame >= fingerprint.Frames.Length) { return false; }
            float[] bands = fingerprint.Frames[frame];
            for (int b = 0; b < Bands.Count; b++) { scratchBands[b] = MathF.Sqrt(bands[b]) * level * WaterfallLook.CallDisplayGain; }
        }
        else if (elapsed < call.Duration)
        {
            WaterfallLook.AddShape(scratchBands, level * 0.5f * WaterfallLook.CallDisplayGain, 150.0f, 1500.0f);
        }
        else
        {
            return false;
        }
        WaterfallLook.ToColumns(scratchBands, scratchColumns);
        blur.Apply(scratchColumns, callColumns);
        return true;
    }

    /// <summary>
    /// The background a contact on <paramref name="bearing"/> is judged against: the known one, plus our own pings
    /// while they ring (D28), as the waterfall would show them on that bearing.
    /// </summary>
    private float[] FloorFor(float bearing, double now)
    {
        if (!OwnPings.IsActive) { return visibleFloor; }
        Array.Clear(pingSteady);
        Array.Clear(pingNoisy);
        if (!OwnPings.AddExcess(now, bearing, pingSteady, pingNoisy)) { return visibleFloor; }
        for (int b = 0; b < Bands.Count; b++)
        {
            scratchBands[b] = backgroundBands[b] * (pingSteady[b] + pingNoisy[b] * OwnPings.NoisyMean);
        }
        WaterfallLook.ToColumns(scratchBands, scratchColumns);
        blur.Apply(scratchColumns, pingFloor);
        for (int c = 0; c < WaterfallLook.Columns; c++) { pingFloor[c] += visibleFloor[c]; }
        return pingFloor;
    }

    /// <summary>How far <paramref name="columns"/> times <paramref name="level"/> stands above <paramref name="floor"/>, best column (dB).</summary>
    private static float ContrastDb(float[] columns, float level, float[] floor)
    {
        float best = 0.0f;
        for (int c = 0; c < WaterfallLook.Columns; c++) { best = Math.Max(best, level * columns[c] / floor[c]); }
        return best > 0.0f ? Bands.ToDb(1.0f + best) : float.NegativeInfinity;
    }

    private static bool IsOwn(Submarine? ownSub, Submarine? other) =>
        ownSub != null && other != null && (other == ownSub || ownSub.IsConnectedTo(other));

    /// <summary>
    /// The contact of <paramref name="source"/>, made if there is none. A new contact casts its rock ray at once: it
    /// is judged on the frame it appears (a call can create it), and with rock unknown, damping 0 would count a
    /// creature behind a rock wall as heard (issue 52).
    /// </summary>
    private Contact GetOrCreate(Entity source, bool isMachine, double now)
    {
        if (!bySource.TryGetValue(source, out Contact? contact))
        {
            contact = new Contact
            {
                Source = source,
                IsMachine = isMachine,
                RangeBias = Rand.Range(-1.0f, 1.0f),
                WanderPhase = Rand.Range(0.0f, MathHelper.TwoPi)
            };
            contact.RockDb = Acoustics.RockDampingDb(Origin, HiddenGroups.PositionOf(source), out contact.RockCells);
            contact.RockCheckedAt = now;
            contact.WasHidden = HiddenGroups.IsHidden(source);
            bySource.Add(source, contact);
            contacts.Add(contact);
        }
        return contact;
    }

    /// <summary>Continuous noise: swimmers in the water and other subs' machinery (4 times a second).</summary>
    private void RefreshSources(Submarine? ownSub, double now)
    {
        foreach (Contact contact in contacts) { contact.ContinuousDb = float.NegativeInfinity; }

        float quietest = Bands.ToDb(Math.Min(FloorPower[0], Math.Min(FloorPower[1], FloorPower[2])));

        foreach (Character character in Character.CharacterList)
        {
            // Frozen (far from every player) creatures keep their last movement noise but are not moving.
            if (character.Removed || character.IsDead || !character.Enabled || character == Character.Controlled) { continue; }
            // Inside a hull (ours, another sub, a wreck or ruin): footsteps there are not swim noise in the water.
            if (character.CurrentHull != null || IsOwn(ownSub, character.Submarine)) { continue; }

            float range = character.AiTarget?.SoundRange ?? 0.0f;
            if (range <= 0.0f) { continue; }
            float distance = Vector2.Distance(character.WorldPosition, Origin);
            float db = Acoustics.ReceivedDb(range * RangeMultiplier, 1.0f, distance);
            if (db < quietest - TrackMarginDb && !bySource.ContainsKey(character)) { continue; }

            Contact contact = GetOrCreate(character, isMachine: false, now);
            contact.ContinuousDb = db;
            contact.Speed = character.CurrentSpeed;
            if (contact.Mass <= 0.0f) { contact.Mass = Math.Max(character.Mass, 0.5f); }
            UpdateVisibleProfile(contact);
        }

        if (now >= subHullsRefreshAt)
        {
            subHulls.Clear();
            subHullsRefreshAt = now + 10.0;
        }
        foreach (Submarine sub in Submarine.Loaded)
        {
            if (sub.Removed || IsOwn(ownSub, sub)) { continue; }
            if (!subHulls.TryGetValue(sub, out List<Hull>? hulls))
            {
                hulls = sub.GetHulls(alsoFromConnectedSubs: false);
                subHulls.Add(sub, hulls);
            }

            float range = 0.0f;
            foreach (Hull hull in hulls)
            {
                if (hull.AiTarget != null) { range = Math.Max(range, hull.AiTarget.SoundRange); }
            }
            if (range <= 0.0f) { continue; }

            float distance = Vector2.Distance(sub.WorldPosition, Origin);
            float db = Acoustics.ReceivedDb(range * RangeMultiplier, 1.0f, distance);
            if (db < quietest - TrackMarginDb && !bySource.ContainsKey(sub)) { continue; }

            Contact contact = GetOrCreate(sub, isMachine: true, now);
            contact.ContinuousDb = db;
            contact.Speed = sub.Velocity.Length();
            UpdateVisibleProfile(contact);
        }

        // Rock checks: the stalest first, a few rays per refresh, only for contacts that could be audible.
        int rays = 0;
        foreach (Contact contact in contacts.OrderBy(c => c.RockCheckedAt))
        {
            if (rays >= MaxRaysPerRefresh || now - contact.RockCheckedAt < RockRefreshSeconds) { break; }
            contact.RockDb = Acoustics.RockDampingDb(Origin, HiddenGroups.PositionOf(contact.Source), out contact.RockCells);
            contact.RockCheckedAt = now;
            rays++;
        }
    }

    private void ProcessCalls(Submarine? ownSub, double now)
    {
        IReadOnlyList<CallEvent> events = SoundEvents.Events;
        int first = (int)Math.Max(nextEventSequence - SoundEvents.FirstSequence, 0);
        nextEventSequence = SoundEvents.TotalAdded;
        for (int i = first; i < events.Count; i++)
        {
            CallEvent call = events[i];

            Character source = call.Source;
            if (source.Removed || source == Character.Controlled) { continue; }
            // A creature inside our own sub is heard by the crew directly, not through the hydrophones. A hidden
            // creature has not been put into the level, so its own Submarine and CurrentHull are not where the call is:
            // the call carries the hull at its position instead.
            Hull? hull = call.IsHidden ? call.Hull : source.CurrentHull;
            if (IsOwn(ownSub, call.IsHidden ? call.Hull?.Submarine : source.Submarine)) { continue; }

            float distance = Vector2.Distance(call.Position, Origin);
            float db = Acoustics.ReceivedDb(call.Range * RangeMultiplier, call.Volume, distance);
            if (hull != null) { db -= InHullCallDampingDb; }
            if (db < -TrackMarginDb) { continue; }

            Contact contact = GetOrCreate(source, isMachine: false, now);
            if (contact.Mass <= 0.0f) { contact.Mass = Math.Max(source.Mass, 0.5f); }
            contact.Calls.Add(new ActiveCall
            {
                Sound = call.Sound,
                Start = call.Time,
                LevelDb = db,
                Duration = Math.Max((float)(call.Sound.DurationSeconds ?? 1.0), 0.3f)
            });
            contact.LastCallTime = call.Time;
        }
    }

    private void UpdateContacts(double now, float beamBearing)
    {
        float wanderAmplitude = MathHelper.ToRadians(MathHelper.Lerp(3.0f, 0.8f, HelmSkill));

        for (int i = contacts.Count - 1; i >= 0; i--)
        {
            Contact contact = contacts[i];
            contact.Calls.RemoveAll(call => now - call.Start > call.Duration + 0.2);

            // A hidden creature whose event no longer has a spot for it (switched off, finished) is nowhere to be heard.
            bool gone = contact.Source.Removed || (contact.Source is Character { IsDead: true } && contact.Calls.Count == 0)
                || (HiddenGroups.IsHidden(contact.Source) && !HiddenGroups.TryGet((Character)contact.Source, out _));
            if (gone || (!contact.IsHeard(now) && contact.Calls.Count == 0 && float.IsNegativeInfinity(contact.ContinuousDb)
                && now - contact.LastHeard > 2 * MaxCallHoldSeconds))
            {
                contacts.RemoveAt(i);
                bySource.Remove(contact.Source);
                continue;
            }

            // A hidden creature the game switches on jumps from its spot to its real place (scattered up to 100 m): the
            // ray from before the flip is for the wrong place, so cast it again in the frame the state flips.
            bool hidden = HiddenGroups.IsHidden(contact.Source);
            if (hidden != contact.WasHidden)
            {
                contact.WasHidden = hidden;
                contact.RockDb = Acoustics.RockDampingDb(Origin, HiddenGroups.PositionOf(contact.Source), out contact.RockCells);
                contact.RockCheckedAt = now;
            }

            contact.Position = HiddenGroups.PositionOf(contact.Source);
            Vector2 diff = contact.Position - Origin;
            contact.Distance = diff.Length();
            contact.Bearing = MathF.Atan2(diff.Y, diff.X);

            // D34: two judgements with the waterfall's own maths, both only once the rock is known (a contact is never
            // judged with rock 0, issue 52):
            //  - "would show": the contrast with the ring pointing at the contact (gain 1). Feeds the marks on the display.
            //  - "shows now": the contrast with the beam's real gain at its true bearing, i.e. what the rows being drawn
            //    show of it. Feeds the corner text and the name.
            // The contrast is linear in the gain before its dB(1 + x), so the second one costs a multiply.
            float best = float.NegativeInfinity;
            contact.WouldShowNow = false;
            contact.ShowsNow = false;
            contact.ShownDb = float.NegativeInfinity;
            if (contact.RockKnown)
            {
                float rock = Bands.FromDb(-contact.RockDb);
                float gain = WaterfallLook.BeamGain(contact.Bearing, beamBearing);
                float[] floor = FloorFor(contact.Bearing, now);
                float lineDb = float.IsNegativeInfinity(contact.ContinuousDb)
                    ? float.NegativeInfinity
                    : ContrastDb(contact.VisibleProfile, Bands.FromDb(contact.ContinuousDb) * rock, floor);
                float lineShownDb = float.IsNegativeInfinity(contact.ContinuousDb)
                    ? float.NegativeInfinity
                    : ContrastDb(contact.VisibleProfile, Bands.FromDb(contact.ContinuousDb) * rock * gain, floor);
                float bestCall = float.NegativeInfinity, bestCallShown = float.NegativeInfinity;
                foreach (ActiveCall call in contact.Calls)
                {
                    if (now < call.Start || !UpdateCallColumns(call, now, Bands.FromDb(call.LevelDb) * rock)) { continue; }
                    float callDb = ContrastDb(callColumns, 1.0f, floor);
                    bestCall = Math.Max(bestCall, callDb);
                    bestCallShown = Math.Max(bestCallShown, ContrastDb(callColumns, gain, floor));
                    // M6: remember which call files were actually heard, for naming and suggestions.
                    if (callDb >= WaterfallLook.VisibleCallDb && call.Sound.Filename is string file)
                    {
                        string key = CallFileKey(file);
                        contact.HeardCallFiles[key] = now;
                        if (contact.Source is Character caller) { NoteCallSpecies(key, caller.SpeciesName); }
                    }
                }
                best = Math.Max(lineDb, bestCall);
                contact.WouldShowNow = lineDb >= WaterfallLook.VisibleLineDb || bestCall >= WaterfallLook.VisibleCallDb;
                contact.ShowsNow = lineShownDb >= WaterfallLook.VisibleLineDb || bestCallShown >= WaterfallLook.VisibleCallDb;
                contact.ShownDb = Math.Max(lineShownDb, bestCallShown);

                if (contact.WouldShowNow)
                {
                    if (!contact.IsHeard(now))
                    {
                        contact.FirstHeard = now;
                        contact.Hold = HoldSeconds;
                    }
                    contact.LastHeard = now;
                }
                if (contact.ShowsNow) { contact.LastShown = now; }
                if (bestCall >= WaterfallLook.VisibleCallDb)
                {
                    contact.LastCallHeard = now;
                    // Keep a calling creature marked until about its next call (vanilla calls once per SoundInterval).
                    float interval = contact.Source is Character character ? character.Params.SoundInterval : 0.0f;
                    contact.Hold = Math.Clamp(interval * 1.2, HoldSeconds, MaxCallHoldSeconds);
                }
            }
            else if (contact.Calls.Count > 0 || !float.IsNegativeInfinity(contact.ContinuousDb))
            {
                // Judging was due but the rock is unknown: left unjudged, and counted so a test can see that a path
                // makes contacts without a ray (GetOrCreate casts it, so this stays 0).
                UnknownRockJudged++;
            }
            contact.SnrDb = best;
            if (contact.RockKnown) { TruthRecords.Note(contact, now); }
            if (!contact.IsHeard(now)) { continue; }
            if (IsSwept(contact))
            {
                // D29: the echo measures the range, and counts as hearing the contact once more.
                contact.RangeFixTime = now;
                contact.FixedRange = contact.Distance;
                contact.LastHeard = now;
            }

            // Rises quickly (a call is heard at once), falls slowly (the mark lingers).
            float target = Math.Max(best, -5.0f);
            contact.SmoothSnrDb = float.IsNegativeInfinity(contact.SmoothSnrDb) || target > contact.SmoothSnrDb
                ? Math.Max(target, contact.SmoothSnrDb)
                : MathHelper.Lerp(contact.SmoothSnrDb, target, 0.02f);

            // D19: the range guess comes from loudness, so it is only rough; faint contacts are bearing only.
            float passiveUncertainty = Math.Clamp(1.1f - contact.SmoothSnrDb / 25.0f, 0.2f, 1.0f);
            float passiveRange = contact.Distance * (1.0f + contact.RangeBias * 0.35f * passiveUncertainty);
            // D29: a ping measured the range; it smears out from there back to the passive guess.
            float recovered = RangeFixRecovery(contact, now);
            contact.Uncertainty = MathHelper.Lerp(FixedUncertainty, passiveUncertainty, recovered);
            contact.RangeEstimate = MathHelper.Lerp(contact.FixedRange, passiveRange, recovered);
            contact.DisplayBearing = contact.Bearing
                + wanderAmplitude * (0.4f + contact.Uncertainty) * MathF.Sin((float)now * 0.6f + contact.WanderPhase);
        }
        sweeps.Clear();
    }

    /// <summary>M6: which species have been heard making each call file, so species that share a call are confused (D37).</summary>
    private static readonly Dictionary<string, HashSet<Identifier>> callSpecies = new();

    private static void NoteCallSpecies(string fileKey, Identifier species)
    {
        if (!callSpecies.TryGetValue(fileKey, out HashSet<Identifier>? set))
        {
            set = new HashSet<Identifier>();
            callSpecies.Add(fileKey, set);
        }
        set.Add(species);
    }

    /// <summary>Every species heard making one of these call files.</summary>
    public static HashSet<Identifier> SpeciesForCalls(IEnumerable<string> fileKeys)
    {
        var result = new HashSet<Identifier>();
        foreach (string key in fileKeys)
        {
            if (callSpecies.TryGetValue(key, out HashSet<Identifier>? set)) { result.UnionWith(set); }
        }
        return result;
    }

    /// <summary>A machine-independent key for a sound file: its last two path parts in lower case.</summary>
    public static string CallFileKey(string path)
    {
        string[] parts = path.Replace('\\', '/').ToLowerInvariant().Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 ? $"{parts[^2]}/{parts[^1]}" : parts.Length == 1 ? parts[0] : string.Empty;
    }

    /// <summary>
    /// D29: notes where one of our pings' wave fronts passed this frame (world units from <paramref name="source"/>,
    /// between the two radii, inside the 30° cone if directional). Called by the ping patch with vanilla's own radii.
    /// </summary>
    public void AddPingSweep(Vector2 source, float previousFront, float front, bool directional, Vector2 worldDirection)
    {
        if (front <= previousFront) { return; }
        sweeps.Add(new PingSweep(source, previousFront, front, directional, worldDirection));
    }

    /// <summary>True if a wave front noted this frame passed the contact's true position, in open water.</summary>
    private bool IsSwept(Contact contact)
    {
        if (sweeps.Count == 0) { return false; }
        // Rock in the way blocks the echo. Vanilla does not show creatures inside hulls or hidden on sonar (D14) on a
        // ping either, so those keep their passive range.
        if (contact.RockCells > 0) { return false; }
        if (contact.Source is Character character && (character.CurrentHull != null || character.Params.HideInSonar)) { return false; }
        // Nor does a creature that has not been put into the level: the game's sonar has nothing to ping there.
        if (HiddenGroups.IsHidden(contact.Source)) { return false; }

        Vector2 position = contact.Source.WorldPosition;
        foreach (PingSweep sweep in sweeps)
        {
            Vector2 diff = position - sweep.Source;
            float distance = diff.Length();
            if (distance < sweep.PreviousFront || distance > sweep.Front) { continue; }
            if (sweep.Directional && (distance <= 0.0f || Vector2.Dot(diff / distance, sweep.WorldDirection) < SonarDisplay.DirectionalDot))
            {
                continue;
            }
            return true;
        }
        return false;
    }

    /// <summary>
    /// D29: how far the range has smeared out again since the last ping fix, 0 (just measured) to 1 (passive guess).
    /// Takes 3 s at Helm 0 up to 20 s at Helm 100 (shorter than the wall memory, D30), less for fast or loud contacts:
    /// a fast swimmer leaves its measured range quickly, and a loud one's own noise covers the fading echo.
    /// </summary>
    private float RangeFixRecovery(Contact contact, double now)
    {
        double since = now - contact.RangeFixTime;
        if (since < 0.0 || double.IsInfinity(since)) { return 1.0f; }
        float seconds = MathHelper.Lerp(MinFixSeconds, MaxFixSeconds, HelmSkill);
        seconds /= 1.0f + contact.Speed / 4.0f + Math.Max(contact.SmoothSnrDb - 10.0f, 0.0f) / 20.0f;
        return Math.Clamp((float)since / seconds, 0.0f, 1.0f);
    }

    /// <summary>
    /// Calls for creatures that make no sound themselves: those the game has frozen because they are far from every
    /// player, and (D38) those a monster event holds hidden at a known spot. Same rhythm and choice as vanilla: one
    /// call per <c>SoundInterval</c>, attack or idle by AI state. The first kind is heard where the creature is, the
    /// second where its event's spot is (<see cref="HiddenGroups"/>).
    /// </summary>
    private static class SyntheticCalls
    {
        private static readonly Dictionary<Character, double> nextCall = new();
        private static readonly List<Character> finished = new();

        public static void Update(double now)
        {
            foreach (Character character in Character.CharacterList)
            {
                if (character.Enabled || character.Removed || character.IsDead) { continue; }
                MakeCall(character, now, character.WorldPosition, character.CurrentHull, null);
            }

            HiddenGroups.Refresh(now);
            foreach ((Character character, HiddenGroups.Spot spot) in HiddenGroups.Spots)
            {
                // Refresh lists live hidden creatures only, so a member the game has switched on is no longer here.
                MakeCall(character, now, spot.Position, spot.Hull, spot.Group);
            }

            if (nextCall.Count > 0)
            {
                finished.Clear();
                foreach (Character character in nextCall.Keys)
                {
                    if (character.Removed || character.IsDead || character.Enabled) { finished.Add(character); }
                    // Hidden: only while its event has a spot for it. Frozen creatures are in the character list.
                    else if (character.DisabledByEvent && !HiddenGroups.TryGet(character, out _)) { finished.Add(character); }
                }
                foreach (Character character in finished) { nextCall.Remove(character); }
                finished.Clear();
            }
        }

        private static void MakeCall(Character character, double now, Vector2 position, Hull? hull, MonsterEvent? group)
        {
            if (character.AIController is not EnemyAIController ai) { return; }
            float interval = character.Params.SoundInterval;
            if (interval <= 0.0f) { return; }

            if (!nextCall.TryGetValue(character, out double due))
            {
                nextCall[character] = now + Rand.Range(0.0f, interval);
                return;
            }
            if (now < due) { return; }
            nextCall[character] = now + interval * Rand.Range(0.8f, 1.2f);

            if (ai.State is AIState.PlayDead or AIState.Freeze or AIState.Hiding) { return; }
            CharacterSound.SoundType type = ai.State == AIState.Attack && Rand.Range(0.0f, 1.0f) < 0.5f
                ? CharacterSound.SoundType.Attack
                : CharacterSound.SoundType.Idle;
            CharacterSound? sound = Pick(character, type) ?? Pick(character, CharacterSound.SoundType.Idle);
            if (sound?.Sound == null) { return; }

            SoundEvents.Add(new CallEvent(character, sound.Sound, position, sound.Range, sound.Volume, now, Synthetic: true,
                Group: group, Hull: group != null ? hull : null));
        }

        private static CharacterSound? Pick(Character character, CharacterSound.SoundType type)
        {
            List<CharacterSound>? sounds = character.sounds;
            if (sounds == null) { return null; }
            int count = 0;
            foreach (CharacterSound sound in sounds) { if (sound.Type == type) { count++; } }
            if (count == 0) { return null; }
            int pick = Rand.Int(count);
            foreach (CharacterSound sound in sounds)
            {
                if (sound.Type != type) { continue; }
                if (pick-- == 0) { return sound; }
            }
            return null;
        }

        public static void Clear()
        {
            nextCall.Clear();
            finished.Clear();
        }
    }

    /// <summary>
    /// Forgets what is shared by every terminal and tied to one round: the hidden groups, the made-up call timers and the
    /// recorded calls (which hold events and hulls). Called by the round start and end hooks, never by one terminal's own
    /// <see cref="Clear"/>: another terminal would silence every made-up call for up to one interval.
    /// </summary>
    public static void ClearRound()
    {
        SyntheticCalls.Clear();
        HiddenGroups.Clear();
        SoundEvents.Clear();
        HearingCallsCommand.Reset();
    }

    public static void ClearStatic()
    {
        SyntheticCalls.Clear();
        HiddenGroups.Clear();
        callSpecies.Clear();
    }
}
