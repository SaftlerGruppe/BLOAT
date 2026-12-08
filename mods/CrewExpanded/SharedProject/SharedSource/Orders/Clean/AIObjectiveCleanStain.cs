using Barotrauma;
using CrewExpanded.Core;
using Barotrauma.Extensions;
using Barotrauma.Items.Components;
using FarseerPhysics.Dynamics;
using FarseerPhysics;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Clean;

/// <summary>
/// Cleans one stain (docs/CLEAN_STAINS.md 4.3): walk to it, aim the sprayer at it and spray until it's gone.
/// </summary>
/// <remarks>
/// <para>
/// A bot's sprayer cleans nothing by itself: vanilla only cleans for the character the local player controls, and does
/// nothing on the server (Sprayer.Use, docs 2.1). So the bot holds Aim and Shoot like a player (vanilla then shows the
/// spray, plays the sound and drains the ethanol), and this objective does the cleaning with the same public call the
/// sprayer uses, <see cref="Hull.CleanSection"/>, under the same rules: within the sprayer's range from the barrel, a
/// clear line (no wall, closed door or blocking item), a 3×3 block of sections around the spot, <c>CleanStrength</c> per
/// second split over the block. The server syncs the result to clients itself.
/// </para>
/// <para>
/// It only ever sprays a sprayer that holds ethanol and nothing else (rule 1, <see cref="SprayerTools.IsReady"/>).
/// </para>
/// </remarks>
public sealed class AIObjectiveCleanStain : AIObjective
{
    public override Identifier Identifier { get; set; } = "bloat_crewexpanded_cleanstain".ToIdentifier();
    protected override bool RequireBothHandsAvailable => true;

    private enum Phase { Walk, Spray }

    /// <summary>The walk ends this close (horizontally and vertically) to the spot below the stain.</summary>
    private const float WalkCloseEnough = 120.0f;
    /// <summary>Stand this far above the hull's floor: about a character's centre.</summary>
    private const float StandHeight = 100.0f;
    /// <summary>Spray only within this share of the sprayer's range, so a small step doesn't break it off.</summary>
    private const float RangeMargin = 0.9f;
    /// <summary>The sprayer must point at the stain within this angle (as the plasma cutter, AIObjectiveHarvest).</summary>
    private const float MaxSprayAngle = MathHelper.PiOver4;
    /// <summary>Walking speed (m/s) for the last steps towards the stain.</summary>
    private const float StepSpeed = 1.0f;

    /// <summary>Time limits before the stain is given up.</summary>
    private static float MaxSpraySeconds => ModSettings.Clean.MaxSprayTime.Value;
    private const float MaxCleanSeconds = 8.0f;
    private const int MaxWalks = 2;
    private const float AlphaLogInterval = 0.5f;

    public Stain Target { get; }
    public Item Sprayer { get; }

    private AIObjectiveGoTo? goTo;
    private Phase phase = Phase.Walk;
    private float phaseTime;
    private float cleanTime;
    private int walks;
    private bool spraying;
    private float alphaLogTimer;

    public AIObjectiveCleanStain(Character character, AIObjectiveManager objectiveManager, float priorityModifier, Stain target, Item sprayer)
        : base(character, objectiveManager, priorityModifier)
    {
        Target = target;
        Sprayer = sprayer;
        CleanTrace.Log(character, $"target {Describe(target)}, {Vector2.Distance(character.WorldPosition, target.AimWorldPosition) / 100.0f:0.0} m away");
    }

    public static string Describe(Stain stain) => $"{stain.Kind} in {stain.Hull.DisplayName} (alpha {stain.Decal.BaseAlpha:0.00})";

    protected override bool CheckObjectiveState() => IsCompleted;

    public override void Update(float deltaTime)
    {
        base.Update(deltaTime);
        // Act doesn't run while walking (vanilla acts only once subobjectives are done): keep the claim alive here, but
        // only while this is what the bot is doing, so claims of interrupted work run out.
        if (!IsCompleted && !Abandon && IsInActiveChain()) { StainRegistry.TryClaim(Target, character); }
    }

    private bool IsInActiveChain()
    {
        for (AIObjective? current = objectiveManager.CurrentObjective; current != null; current = current.CurrentSubObjective)
        {
            if (current == this) { return true; }
        }
        return false;
    }

    protected override void Act(float deltaTime)
    {
        if (!Target.IsAlive)
        {
            Complete();
            return;
        }
        if (Sprayer.Removed || !character.HasItem(Sprayer) || !SprayerTools.IsReady(Sprayer))
        {
            GiveUp("the sprayer isn't ready", blameless: true);
            return;
        }
        if (!StainRegistry.TryClaim(Target, character))
        {
            GiveUp("claimed by another bot", blameless: true);
            return;
        }

        phaseTime += deltaTime;
        switch (phase)
        {
            case Phase.Walk:
                if (IsInRange())
                {
                    StopWalking();
                    SetPhase(Phase.Spray);
                    goto case Phase.Spray;
                }
                Walk();
                break;

            case Phase.Spray:
                if (phaseTime > MaxSpraySeconds || cleanTime > MaxCleanSeconds)
                {
                    GiveUp($"not gone after {phaseTime:0} s ({cleanTime:0.0} s spraying)");
                    break;
                }
                Spray(deltaTime);
                break;
        }
    }

    // ---- Walking ----

    /// <summary>Where the bot stands: below the stain, about a character's height above the hull's floor.</summary>
    private Vector2 StandPosition
    {
        get
        {
            Rectangle hull = Target.Hull.WorldRect;
            Vector2 aim = Target.AimWorldPosition;
            float floor = hull.Y - hull.Height;
            return new Vector2(aim.X, Math.Min(floor + StandHeight, aim.Y));
        }
    }

    private void Walk()
    {
        if (goTo != null) { return; }
        if (walks >= MaxWalks)
        {
            GiveUp($"still out of reach after {MaxWalks} walks");
            return;
        }
        walks++;
        Vector2 stand = StandPosition;
        CleanTrace.Log(character, $"walk #{walks} to {Target.Hull.DisplayName} ({Vector2.Distance(character.WorldPosition, stand) / 100.0f:0.0} m)");
        TryAddSubObjective(ref goTo,
            constructor: () => new AIObjectiveGoTo(new OrderTarget(stand, Target.Hull), character, objectiveManager, repeat: false,
                getDivingGearIfNeeded: false, minimumCloseEnoughDistance: WalkCloseEnough)
            {
                AlwaysUseEuclideanDistance = false,
                SpeakIfFails = false,
            },
            // Arrived: the next update checks the range and steps closer if needed.
            onCompleted: () =>
            {
                StopWalking();
                if (!IsInRange()) { SetPhase(Phase.Spray); }
            },
            onAbandon: () =>
            {
                StopWalking();
                GiveUp("no path");
            });
    }

    private void StopWalking()
    {
        if (goTo != null) { RemoveSubObjective(ref goTo); }
        goTo = null;
    }

    // ---- Spraying ----

    private float Range() => SprayerTools.GetStats(Sprayer)?.Range ?? 0.0f;

    private Vector2 BarrelWorldPosition()
    {
        var weapon = Sprayer.GetComponent<RangedWeapon>();
        return weapon == null ? Sprayer.WorldPosition : Sprayer.WorldPosition + ConvertUnits.ToDisplayUnits(weapon.TransformedBarrelPos);
    }

    /// <summary>
    /// Close enough to spray: from the shoulder (the barrel isn't where it will be until the sprayer is aimed), within the
    /// range minus a margin for the arm.
    /// </summary>
    private bool IsInRange()
    {
        return Target.Hull == character.CurrentHull
            && Vector2.Distance(character.AnimController.AimSourceWorldPos, Target.AimWorldPosition) < Range() * RangeMargin;
    }

    private void Spray(float deltaTime)
    {
        if (!character.HeldItems.Contains(Sprayer))
        {
            if (character.AIController is not HumanAIController ai
                || !ai.TakeItem(Sprayer, character.Inventory, equip: true, dropOtherIfCannotMove: false))
            {
                GiveUp("couldn't take the sprayer in hand", blameless: true);
                return;
            }
            CleanTrace.Log(character, "sprayer in hand");
        }

        Vector2 aim = Target.AimWorldPosition;
        // Step closer while out of range (a stain far along a wide room, or high up).
        SteeringManager steering = character.AIController.SteeringManager;
        steering.Reset();
        float dx = aim.X - character.WorldPosition.X;
        if (!IsInRange() && Math.Abs(dx) > 20.0f)
        {
            steering.SteeringManual(1.0f, new Vector2(Math.Sign(dx) * StepSpeed, 0.0f));
        }

        // Inside a sub the cursor is in the sub's coordinates.
        character.CursorPosition = aim;
        if (character.Submarine != null) { character.CursorPosition -= character.Submarine.Position; }
        character.SetInput(InputType.Aim, hit: false, held: true);

        if (!CanSpray(aim, out string? blockedBy))
        {
            SetSpraying(false, blockedBy);
            return;
        }
        // Vanilla uses the sprayer (spray, sound, ethanol drain); we clean.
        character.SetInput(InputType.Shoot, hit: false, held: true);
        SetSpraying(true, null);
        Clean(aim, deltaTime);
    }

    /// <summary>
    /// The rules of the player's sprayer (client Sprayer.UpdateHUDComponentSpecific): within range of the barrel, pointing
    /// at the spot, nothing between shoulder and barrel, and no wall, closed door or blocking item between barrel and spot.
    /// </summary>
    private bool CanSpray(Vector2 aim, out string? blockedBy)
    {
        blockedBy = null;
        if (!SprayerTools.IsReady(Sprayer))
        {
            blockedBy = "no ethanol";
            return false;
        }
        Vector2 barrel = BarrelWorldPosition();
        if (Vector2.Distance(barrel, aim) > Range())
        {
            blockedBy = "out of range";
            return false;
        }
        if (Sprayer.body != null && VectorExtensions.Forward(Sprayer.body.TransformedRotation).Angle(aim - Sprayer.WorldPosition) > MaxSprayAngle)
        {
            blockedBy = "turning towards it";
            return false;
        }
        Vector2 offset = character.Submarine?.Position ?? Vector2.Zero;
        Vector2 shoulder = ConvertUnits.ToSimUnits(character.AnimController.AimSourceWorldPos - offset);
        Vector2 barrelSim = ConvertUnits.ToSimUnits(barrel - offset);
        Vector2 aimSim = ConvertUnits.ToSimUnits(aim - offset);
        const Category Blocking = Physics.CollisionItem | Physics.CollisionItemBlocking | Physics.CollisionWall;
        if (Submarine.PickBody(shoulder, barrelSim, collisionCategory: Blocking) is { } body && IsBlocking(body))
        {
            blockedBy = "something at the barrel";
            return false;
        }
        foreach (var hit in Submarine.PickBodies(barrelSim, aimSim, collisionCategory: Blocking))
        {
            if (IsBlocking(hit))
            {
                blockedBy = hit.UserData is Item item ? $"{item.Name} in the way" : "a wall in the way";
                return false;
            }
        }
        if (Hull.GetCleanTarget(aim) != Target.Hull)
        {
            blockedBy = "aiming outside the hull";
            return false;
        }
        return true;
    }

    private bool IsBlocking(Body body)
    {
        if (body.UserData is not Item item) { return true; }
        if (item.GetComponent<Door>() is Door door && (door.IsOpen || door.IsBroken)) { return false; }
        return item.GetComponent<SelectiveColliderComponent>()?.ShouldBlockCharacter(character) != false;
    }

    /// <summary>
    /// What the player's sprayer does with ethanol (client Sprayer.Spray): the 3×3 block of sections around the spot,
    /// <c>CleanStrength</c> per second split over the block. Server and singleplayer only; the server syncs it.
    /// </summary>
    private void Clean(Vector2 aim, float deltaTime)
    {
        if (GameMain.NetworkMember is { IsClient: true }) { return; }
        Hull hull = Target.Hull;
        if (hull.GetBackgroundSection(aim) is not BackgroundSection center) { return; }
        var sections = new List<BackgroundSection>(9);
        for (int row = -1; row <= 1; row++)
        {
            for (int column = -1; column <= 1; column++)
            {
                int index = center.Index + column + row * hull.xBackgroundMax;
                if (hull.DoesSectionMatch(index, center.RowIndex + row)) { sections.Add(hull.BackgroundSections[index]); }
            }
        }
        float strength = SprayerTools.GetStats(Sprayer)?.CleanStrength ?? 0.0f;
        float perSection = strength / sections.Count * deltaTime;
        // Stains overlap, so one spray can also wipe out a neighbour nobody is working on. The trace names it too, so it
        // has one "cleaned" line per stain like the target (tests count these lines). A stain another bot has claimed is
        // left to that bot's trace, which logs it when it notices.
        List<Stain>? neighbours = CleanTrace.Enabled
            ? StainRegistry.All().Where(stain => stain.Hull == hull && stain.Decal != Target.Decal
                && !StainRegistry.IsClaimedByOther(stain, character)).ToList()
            : null;
        foreach (BackgroundSection section in sections)
        {
            // Negative: cleaning lowers the stains' alpha and the section's grime.
            hull.CleanSection(section, -perSection, updateRequired: true);
        }
        foreach (Stain neighbour in neighbours?.Where(stain => !stain.IsAlive) ?? [])
        {
            CleanTrace.Log(character, $"cleaned {neighbour.Kind} in {hull.DisplayName} (overspray while spraying {Target.Kind})");
        }
        cleanTime += deltaTime;
        alphaLogTimer -= deltaTime;
        if (alphaLogTimer <= 0.0f)
        {
            alphaLogTimer = AlphaLogInterval;
            CleanTrace.Log(character, $"spraying {Target.Kind}: alpha {Target.Decal.BaseAlpha:0.000} after {cleanTime:0.0} s");
        }
    }

    private void SetSpraying(bool value, string? why)
    {
        if (spraying == value) { return; }
        spraying = value;
        CleanTrace.Log(character, value ? "spraying" : $"holding the spray: {why}");
    }

    // ---- Ending ----

    private void SetPhase(Phase next)
    {
        CleanTrace.Log(character, $"{phase} -> {next}");
        phase = next;
        phaseTime = 0.0f;
    }

    /// <summary>Given up because of the sprayer or another bot, not the stain: don't hold it against the stain.</summary>
    public bool Blameless { get; private set; }

    private void GiveUp(string reason, bool blameless = false)
    {
        if (Abandon) { return; }
        CleanTrace.Log(character, $"gave up {Describe(Target)}: {reason}");
        Blameless = blameless;
        Abandon = true;
    }

    private void Complete()
    {
        CleanTrace.Log(character, $"cleaned {Target.Kind} in {Target.Hull.DisplayName} ({cleanTime:0.0} s spraying)");
        IsCompleted = true;
        Stop();
    }

    /// <summary>Leaves the bot as it found it: steering cleared, the sprayer back in a pocket, the claim released.</summary>
    public void Stop()
    {
        StainRegistry.Release(Target, character);
        Pause();
    }

    /// <summary>
    /// The bot was pulled away for a moment (an order, an emergency): pocket the sprayer and stop steering, but keep the
    /// phase. The claim isn't refreshed meanwhile (<see cref="Update"/>) and lapses unless the bot comes back.
    /// </summary>
    public void Pause()
    {
        character.AIController.SteeringManager.Reset();
        if (!Sprayer.Removed && character.HeldItems.Contains(Sprayer))
        {
            character.Inventory.TryPutItem(Sprayer, character, CharacterInventory.AnySlot);
        }
        spraying = false;
    }

    public override void OnDeselected()
    {
        base.OnDeselected();
        Pause();
    }

    protected override void OnAbandon()
    {
        base.OnAbandon();
        Stop();
    }

    public override void Reset()
    {
        Stop();
        base.Reset();
        goTo = null;
        phase = Phase.Walk;
        phaseTime = 0.0f;
    }

    public override string ToString() => $"{base.ToString()} ({Target.Kind}, {phase})";
}
