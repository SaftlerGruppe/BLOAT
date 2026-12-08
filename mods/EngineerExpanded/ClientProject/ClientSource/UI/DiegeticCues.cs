using Barotrauma;
using Barotrauma.Items.Components;
using EngineerExpanded.Core;
using EngineerExpanded.Simulation;
using Microsoft.Xna.Framework;

namespace EngineerExpanded.UI;

/// <summary>
/// Client-side throttled particle cues (smoke, sparks, wet bubbles) so engineers can spot
/// electrical trouble outside the panel before opening housings.
/// </summary>
public static class DiegeticCues
{
    private const float StepInterval = 0.6f;
    private static float accumulator;

    public static void Reset() => accumulator = 0f;

    public static void Update(float deltaTime)
    {
        if (GameMain.GameSession is not { IsRunning: true }) { return; }

        accumulator += deltaTime;
        if (accumulator < StepInterval) { return; }
        accumulator = 0f;

        Submarine? sub = Character.Controlled?.Submarine ?? Submarine.MainSub;
        if (sub == null) { return; }

        foreach (ElectricalDeviceState state in ElectricalDeviceRegistry.AllStates.Values)
        {
            if (state.Severity == FaultSeverity.Healthy) { continue; }
            if (Entity.FindEntityByID(state.ItemId) is not Item item || item.Removed || item.Submarine != sub) { continue; }

            bool energized = state.IsOperational && (item.GetComponent<Powered>()?.Voltage ?? 0f) > 0.1f;

            if ((state.InsulationDamage >= 0.35f || state.TemperatureCelsius >= 85.0f) && !item.InWater)
            {
                GameMain.ParticleManager?.CreateParticle("fleshsmoke", item.WorldPosition,
                    new Vector2(Rand.Range(-15f, 15f), Rand.Range(15f, 45f)), 0f, item.CurrentHull);
            }

            if (energized && (state.LooseTerminal >= 0.45f || state.Moisture >= 0.40f) && Rand.Range(0f, 1f) < 0.35f)
            {
                var spark = GameMain.ParticleManager?.CreateParticle("spark", item.WorldPosition,
                    Rand.Vector(140.0f), 0f, item.CurrentHull);
                if (spark != null) { spark.Size *= Rand.Range(0.5f, 0.9f); }
            }

            if (item.InWater && state.Moisture >= 0.25f)
            {
                GameMain.ParticleManager?.CreateParticle("damagebubbles", item.WorldPosition,
                    new Vector2(Rand.Range(-8f, 8f), Rand.Range(20f, 50f)), 0f, item.CurrentHull);
            }
        }
    }
}
