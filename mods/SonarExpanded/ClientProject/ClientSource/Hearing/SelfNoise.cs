using Barotrauma;
using Barotrauma.Items.Components;

namespace SonarExpanded.Hearing;

/// <summary>
/// Our own sub's noise at the hydrophones (D21–D23): flow noise from speed, the engines, reactor and pumps, and
/// crew moving around. Read from the sub's state, not from audio, so it works the same on every client.
/// </summary>
/// <remarks>
/// Levels are linear power per coarse band, where 1 is the quietest background. Flow noise grows with the square
/// of speed up to 20 m/s and sits mostly in the low band (D22). Machinery masks fully; crew noise is muffled by the hull to the
/// low band (D23). Tuned to D11 and D21: stopped and silent hears close to D11's best case; cruising (about half
/// speed with the engine running) still hears calls at about 2-4x their vanilla range; full speed hides big low
/// sounds and leaves mostly small high ones. A first version (2026-12-07) was about four times louder and left
/// even a coasting sub with the engine off nearly deaf beyond 20 m.
/// </remarks>
internal sealed class SelfNoise
{
    private const double MachineryRefreshSeconds = 10.0;

    /// <summary>Speed (m/s) at which flow noise reaches its full level; it grows with the square of speed below it.</summary>
    private const float FullFlowSpeed = 20.0f;

    /// <summary>Linear power per coarse band (0 when silent).</summary>
    public readonly float[] CoarsePower = new float[Bands.CoarseCount];

    /// <summary>Throttle of our loudest engine (0..1); the waterfall draws its harmonic lines from it.</summary>
    public float EngineThrottle { get; private set; }

    private Submarine? machinerySub;
    private double machineryRefreshAt;
    private readonly List<Engine> engines = new();
    private readonly List<Reactor> reactors = new();
    private readonly List<Pump> pumps = new();

    public void Update(Submarine? sub, double now)
    {
        Array.Clear(CoarsePower);
        EngineThrottle = 0.0f;
        if (sub == null) { return; }

        if (sub != machinerySub || now >= machineryRefreshAt) { RefreshMachinery(sub, now); }

        // Flow noise reaches its full level at 20 m/s (sim units/s). Vanilla's water ambience treats 10 as full speed,
        // but that maxed the flow noise out at ordinary cruising speeds (the user's choice, 2026-12-07).
        float speed = Math.Clamp(sub.Velocity.Length() / FullFlowSpeed, 0.0f, 1.0f);
        float flow = speed * speed;

        float throttle = 0.0f;
        foreach (Engine engine in engines)
        {
            if (engine.Item.Removed) { continue; }
            throttle = Math.Max(throttle, Math.Clamp(engine.CurrentVolume, 0.0f, 1.0f));
        }
        EngineThrottle = throttle;

        float fission = 0.0f;
        foreach (Reactor reactor in reactors)
        {
            if (reactor.Item.Removed) { continue; }
            fission = Math.Max(fission, Math.Clamp(reactor.FissionRate / 100.0f, 0.0f, 1.0f));
        }

        float pumping = 0.0f;
        foreach (Pump pump in pumps)
        {
            if (pump.Item.Removed || !pump.IsActive) { continue; }
            pumping += Math.Abs(pump.FlowPercentage) / 100.0f;
        }
        pumping = Math.Clamp(pumping / 2.0f, 0.0f, 1.0f);

        // Crew moving around (their AI sound range, which comes from movement), muffled by the hull.
        float crew = 0.0f;
        foreach (Character character in Character.CharacterList)
        {
            if (character.Removed || character.IsDead || character.Submarine == null) { continue; }
            if (character.Submarine != sub && !sub.IsConnectedTo(character.Submarine)) { continue; }
            crew += character.AiTarget?.SoundRange ?? 0.0f;
        }
        crew = Math.Min(crew / 1500.0f, 4.0f);

        CoarsePower[Bands.Low] = 40.0f * flow + 60.0f * throttle + 10.0f * fission + 3.0f * crew;
        CoarsePower[Bands.Mid] = 7.0f * flow + 10.0f * throttle + 3.0f * fission + 5.0f * pumping;
        CoarsePower[Bands.High] = 1.0f * flow + 2.0f * throttle + 2.0f * pumping;
    }

    private void RefreshMachinery(Submarine sub, double now)
    {
        machinerySub = sub;
        machineryRefreshAt = now + MachineryRefreshSeconds;
        engines.Clear();
        reactors.Clear();
        pumps.Clear();
        foreach (Item item in sub.GetItems(alsoFromConnectedSubs: true))
        {
            if (item.GetComponent<Engine>() is Engine engine) { engines.Add(engine); }
            if (item.GetComponent<Reactor>() is Reactor reactor) { reactors.Add(reactor); }
            if (item.GetComponent<Pump>() is Pump pump) { pumps.Add(pump); }
        }
    }
}
