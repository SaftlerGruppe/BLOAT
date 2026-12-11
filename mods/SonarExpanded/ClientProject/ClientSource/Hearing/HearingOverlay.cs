using Barotrauma;
using Barotrauma.Items.Components;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SonarExpanded.Components;

namespace SonarExpanded.Hearing;

/// <summary>
/// Draws what the hydrophones hear onto the nav terminal's sonar display, without labels (D5):
/// <list type="bullet">
/// <item>Each heard contact as a smear of blips along its bearing. Its length comes from the range guess
/// (loudness only, D19): sharp when loud, long and faint when barely heard.</item>
/// <item>Contacts beyond the display edge as very faint ticks on the rim (D13).</item>
/// <item>The listening beam (what the waterfall shows) in passive mode.</item>
/// <item>A debug view (console command <c>bloat_sonarexpanded_hearingdebug</c>) with true positions and levels.</item>
/// </list>
/// </summary>
internal static class HearingOverlay
{
    public static bool DebugEnabled;

    /// <summary>Adds the contact smears to the blip list vanilla is about to draw.</summary>
    public static void AppendBlips(SonarExpandedConsole console, Sonar sonar, List<SonarBlip> blips)
    {
        HearingModel hearing = console.Hearing;
        if (sonar.DisplayScale <= 0.0f) { return; }
        double now = Timing.TotalTime;
        float worldRadius = sonar.DisplayRadius / sonar.DisplayScale;
        float worldPerPixel = 1.0f / sonar.DisplayScale;
        List<SonarBlip> pool = console.ContactBlipPool;
        int used = 0;

        foreach (Contact contact in hearing.Contacts)
        {
            float visibility = contact.Visibility(now);
            if (visibility <= 0.0f || contact.RangeEstimate >= worldRadius) { continue; }

            float halfLength = contact.RangeEstimate * 0.55f * contact.Uncertainty;
            float near = Math.Max(contact.RangeEstimate - halfLength, worldPerPixel * 10.0f);
            float far = Math.Min(contact.RangeEstimate + halfLength, worldRadius * 0.97f);
            if (far <= near) { continue; }

            var direction = new Vector2(MathF.Cos(contact.DisplayBearing), MathF.Sin(contact.DisplayBearing));
            var normal = new Vector2(-direction.Y, direction.X);
            int count = Math.Clamp((int)((far - near) / (worldPerPixel * 5.0f)), 3, 30);
            // A creature smear is thin; machinery noise is wider and lumpier.
            float spread = worldPerPixel * (contact.IsMachine ? 5.0f : 2.5f);
            // Small, like vanilla's creature blips; bigger animals a little bigger. (Wall-blip size, tried once,
            // made a crawler look like a hammerhead on an active ping.)
            float scale = contact.IsMachine ? 1.0f : Math.Clamp(0.5f + contact.Mass * 0.004f, 0.5f, 1.5f);

            for (int i = 0; i < count; i++)
            {
                float along = (i + 0.5f) / count;
                // Brightest where the guess is, fading toward both ends.
                float profile = 1.0f - MathF.Abs(along * 2.0f - 1.0f);
                // Stable per contact and index, slowly changing, so the smear shimmers instead of flickering.
                float wobble = MathF.Sin(i * 12.9898f + contact.WanderPhase + (float)now * 0.8f);
                Vector2 position = hearing.Origin + direction * MathHelper.Lerp(near, far, along) + normal * wobble * spread;

                SonarBlip blip;
                if (used < pool.Count)
                {
                    blip = pool[used];
                    blip.Position = position;
                }
                else
                {
                    blip = new SonarBlip(position, 0.0f, scale);
                    pool.Add(blip);
                }
                used++;
                blip.Scale = scale;
                blip.FadeTimer = 2.0f * visibility * (0.35f + 0.65f * profile);
                blip.Alpha = 1.0f;
                blip.Rotation = null;
                blips.Add(blip);
            }
        }
    }

    /// <summary>Rim ticks, the listening beam and the debug view, drawn after vanilla's display.</summary>
    public static void Draw(SpriteBatch spriteBatch, SonarExpandedConsole console, Sonar sonar)
    {
        HearingModel hearing = console.Hearing;
        float radius = sonar.DisplayRadius;
        if (radius <= 0.0f || sonar.DisplayScale <= 0.0f) { return; }
        double now = Timing.TotalTime;
        float worldRadius = radius / sonar.DisplayScale;

        hearing.Noise.Draw(spriteBatch, sonar);

        foreach (Contact contact in hearing.Contacts)
        {
            float visibility = contact.Visibility(now);
            if (visibility <= 0.0f || contact.RangeEstimate < worldRadius) { continue; }
            for (int k = -1; k <= 1; k++)
            {
                float angle = contact.DisplayBearing + MathHelper.ToRadians(1.6f) * k;
                var screenDirection = new Vector2(MathF.Cos(angle), -MathF.Sin(angle));
                float alpha = (k == 0 ? 0.4f : 0.22f) * visibility;
                sonar.DrawLine(spriteBatch, screenDirection * radius * 0.9f, screenDirection * radius * 0.985f,
                    Color.LightCyan * alpha, width: 2);
            }
        }

        if (sonar.CurrentMode == Sonar.Mode.Passive && console.Waterfall.BeamBearing is float beam)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                float angle = beam + MathHelper.ToRadians(15.0f) * side;
                var screenDirection = new Vector2(MathF.Cos(angle), -MathF.Sin(angle));
                sonar.DrawLine(spriteBatch, Vector2.Zero, screenDirection * radius, Color.LightCyan * 0.12f, width: 2);
            }
        }

        if (DebugEnabled) { DrawDebug(spriteBatch, hearing, sonar, now); }
    }

    private static void DrawDebug(SpriteBatch spriteBatch, HearingModel hearing, Sonar sonar, double now)
    {
        Vector2 centre = sonar.center;
        float radius = sonar.DisplayRadius;
        float[] self = hearing.SelfNoise.CoarsePower;
        GUI.DrawString(spriteBatch, centre + new Vector2(-radius, -radius),
            $"Hearing: {hearing.Contacts.Count} contacts, {hearing.AverageMilliseconds:0.00} ms, biome {hearing.BiomeFloorDb:0} dB, " +
            $"own L/M/H {Bands.ToDb(1 + self[0]):0}/{Bands.ToDb(1 + self[1]):0}/{Bands.ToDb(1 + self[2]):0} dB",
            Color.Yellow, font: GUIStyle.SmallFont);
        // If creatures are around but "from the game" stays 0, the call capture is not working.
        CallCounts counts = SoundEvents.CountRecent(now, 10.0);
        GUI.DrawString(spriteBatch, centre + new Vector2(-radius, -radius + 18),
            $"Calls in the last 10 s: {counts.Game} from the game, {counts.Frozen} for frozen creatures, {counts.Hidden} for hidden ones",
            Color.Yellow, font: GUIStyle.SmallFont);

        // Creatures on the display the hydrophones do not track at all (never heard calling, too quiet to swim).
        foreach (Character character in Character.CharacterList)
        {
            if (character.Removed || character.IsDead || character == Character.Controlled || character.IsHuman) { continue; }
            if (hearing.IsTracked(character)) { continue; }
            Vector2 untracked = (character.WorldPosition - hearing.Origin) * sonar.DisplayScale;
            untracked.Y = -untracked.Y;
            if (untracked.LengthSquared() > radius * radius) { continue; }
            string state = character.AIController is EnemyAIController ai ? ai.State.ToString() : "-";
            GUI.DrawRectangle(spriteBatch, centre + untracked - Vector2.One * 3, Vector2.One * 6, Color.Red, isFilled: true);
            GUI.DrawString(spriteBatch, centre + untracked + new Vector2(6, -6),
                $"{character.SpeciesName.Value} untracked, {(character.Enabled ? "active" : "frozen")}, {state}",
                Color.Red, font: GUIStyle.SmallFont);
        }

        foreach (Contact contact in hearing.Contacts)
        {
            Vector2 offset = (contact.Position - hearing.Origin) * sonar.DisplayScale;
            offset.Y = -offset.Y;
            if (offset.LengthSquared() > radius * radius)
            {
                offset = Vector2.Normalize(offset) * radius * 0.85f;
            }
            Color color = contact.IsHeard(now) ? Color.Yellow : Color.Gray;
            GUI.DrawRectangle(spriteBatch, centre + offset - Vector2.One * 3, Vector2.One * 6, color, isFilled: true);

            string name = contact.Source switch
            {
                Character character => character.SpeciesName.Value,
                Submarine sub => sub.Info?.Name ?? "sub",
                _ => "?"
            };
            string calls = contact.Calls.Count > 0 ? " CALL" :
                now - contact.LastCallTime < 30.0 ? $" call {now - contact.LastCallTime:0}s ago" : "";
            GUI.DrawString(spriteBatch, centre + offset + new Vector2(6, -6),
                $"{name} {contact.Distance / 100:0} m, contrast {contact.SnrDb:0.0} dB, rock {contact.RockDb:0} dB ({contact.RockCells} cells){(contact.RockKnown ? "" : " UNKNOWN")}, " +
                $"would show {(contact.WouldShowNow ? "yes" : "no")}, shows {(contact.ShowsNow ? "yes" : "no")} ({contact.ShownDb:0.0} dB on the beam){calls}",
                color, font: GUIStyle.SmallFont);
        }
    }
}
