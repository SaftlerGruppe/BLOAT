using Barotrauma;
using Barotrauma.Sounds;
using Microsoft.Xna.Framework;

namespace SonarExpanded.Hearing;

/// <summary>A call being replayed into the waterfall.</summary>
internal sealed class ActiveCall
{
    public required Sound Sound;
    public required double Start;

    /// <summary>Level of the call's loudest band at the hydrophones before rock damping, in dB.</summary>
    public required float LevelDb;

    public float Duration;
}

/// <summary>
/// Something the hydrophones hear: a creature (or diver) in the water, or another sub's machinery. Internally
/// grouped by the source entity; the player only ever sees a bearing, a range smear and a class hint (D19).
/// </summary>
internal sealed class Contact
{
    public required Entity Source;
    public bool IsMachine;

    /// <summary>Body mass, for the size of a creature (swim noise band and the class hint).</summary>
    public float Mass;

    public Vector2 Position;
    public float Distance;

    /// <summary>World angle from the hydrophones to the source (radians, world Y up).</summary>
    public float Bearing;

    /// <summary>Continuous noise (swimming or machinery) at the hydrophones before rock damping, in dB.</summary>
    public float ContinuousDb = float.NegativeInfinity;

    /// <summary>
    /// The continuous noise as the waterfall draws it on average, per column at a level of 1, blurred (D34). Rebuilt by
    /// <see cref="HearingModel"/> with every refresh.
    /// </summary>
    public readonly float[] VisibleProfile = new float[WaterfallLook.Columns];

    /// <summary>Swim speed (sim units/s), for the stroke rhythm in the waterfall.</summary>
    public float Speed;

    public float RockDb;
    public int RockCells;
    public double RockCheckedAt = double.NegativeInfinity;

    /// <summary>How far the contact stands above the background on the waterfall right now (dB, best column), calls included.</summary>
    public float SnrDb = float.NegativeInfinity;

    /// <summary><see cref="SnrDb"/> smoothed over about a second, for drawing.</summary>
    public float SmoothSnrDb = float.NegativeInfinity;

    public double LastHeard = double.NegativeInfinity;
    public double FirstHeard = double.NegativeInfinity;

    public readonly List<ActiveCall> Calls = new();
    public double LastCallTime = double.NegativeInfinity;

    /// <summary>Fixed per contact, so the range guess is off in a consistent direction instead of jittering.</summary>
    public float RangeBias;
    public float WanderPhase;

    /// <summary>Range guess in world units and its relative uncertainty (0.2 sharp .. 1 bearing only).</summary>
    public float RangeEstimate;
    public float Uncertainty = 1.0f;

    /// <summary>
    /// D29: when our ping's wave last passed this contact while it was heard, and the range that measured. The range
    /// then smears out again over a while (<see cref="HearingModel"/>).
    /// </summary>
    public double RangeFixTime = double.NegativeInfinity;
    public float FixedRange;

    /// <summary>Displayed bearing, including the small wander low skill and faint signals cause.</summary>
    public float DisplayBearing;

    /// <summary>
    /// How long the contact stays marked after it was last heard. Longer for a creature heard calling, so an idle
    /// creature that calls every few seconds stays on the display until about its next call instead of blinking.
    /// </summary>
    public double Hold = HearingModel.HoldSeconds;

    /// <summary>When a call of this contact was last heard (above the background).</summary>
    public double LastCallHeard = double.NegativeInfinity;

    /// <summary>
    /// M6: the call sound files heard from this contact (machine-independent keys, see
    /// <see cref="HearingModel.CallFileKey"/>) and when each was last heard. Recognition needs a recent call (D8, D37).
    /// </summary>
    public readonly Dictionary<string, double> HeardCallFiles = new();

    /// <summary>Call files heard within the last <paramref name="seconds"/>.</summary>
    public List<string> RecentCallFiles(double now, double seconds) =>
        HeardCallFiles.Where(pair => now - pair.Value <= seconds).Select(pair => pair.Key).ToList();

    public bool IsHeard(double now) => now - LastHeard < Hold;

    /// <summary>0..1: how strongly to draw the contact, fading out after it was last heard.</summary>
    public float Visibility(double now)
    {
        if (!IsHeard(now)) { return 0.0f; }
        // Louder is brighter; a call brightens it for a moment.
        float strength = Math.Clamp((SmoothSnrDb + 3.0f) / 30.0f, 0.2f, 1.0f);
        if (now - LastCallHeard < 1.5) { strength += 0.15f; }
        float fade = 1.0f - (float)((now - LastHeard) / Hold);
        // Stay at full strength for the first half of the hold, then fade out.
        return Math.Min(strength, 1.0f) * Math.Clamp(fade * 2.0f, 0.0f, 1.0f);
    }
}
