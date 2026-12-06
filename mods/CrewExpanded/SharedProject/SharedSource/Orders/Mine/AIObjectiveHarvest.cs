using Barotrauma;
using Barotrauma.Items.Components;
using CrewExpanded.Core;
using FarseerPhysics;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Mine;

/// <summary>
/// Collects one resource on a Mine Nearby trip (docs/MINE_NEARBY.md, 4.4): swim to it, free it, take it.
/// </summary>
/// <remarks>
/// <para>
/// Three phases, switched on distance with a margin (hysteresis) so the bot never flips between them every update:
/// </para>
/// <list type="number">
/// <item><b>Swim:</b> <see cref="AIObjectiveGoTo"/> with <c>AllowGoingOutside</c> (fetches a suit, passes the airlock)
/// to a <see cref="Spot"/> in open water just in front of the plant, not to the plant itself: a GoTo to an item only
/// completes once the bot can interact with it (AIObjectiveGoTo.CheckObjectiveState), and outside its wall avoidance
/// keeps pushing the bot off the wall the plant grows on, so it circles forever.</item>
/// <item><b>Close in:</b> steer straight at the spot, slowing down near it. Manual steering, because the steering
/// manager in use may be the indoor one, whose seek follows waypoints (IndoorsSteeringManager.DoSteeringSeek).</item>
/// <item><b>Pick:</b> hold position at the spot and run vanilla's timed pick (<see cref="Holdable.Pick"/>), the
/// path a player's interaction takes. A pick is cancelled when the bot drifts out of reach (Pickable.WaitForPick); it
/// is simply started again until the time for this phase is up. Vanilla puts the plant into the inventory and detaches
/// it; in multiplayer the server decides and syncs both.</item>
/// </list>
/// <para>Minerals follow in M7.</para>
/// </remarks>
public sealed class AIObjectiveHarvest : AIObjective
{
    public override Identifier Identifier { get; set; } = "bloat_crewexpanded_harvest".ToIdentifier();
    protected override bool AllowOutsideSubmarine => true;
    public override bool KeepDivingGearOn => true;
    protected override bool RequireOneHandAvailable => true;

    private enum Phase { Swim, CloseIn, Pick }

    // Distances in world units (100 = 1 m), from the bot to the spot in front of the plant.
    /// <summary>How far out from the wall the spot is; the default interact distance is 120 from the item's edge.</summary>
    private const float SpotDistance = 70.0f;
    /// <summary>The swim's "close enough" to the spot.</summary>
    private const float SwimCloseEnough = 100.0f;
    /// <summary>Closer than this, the swim ends and the bot closes in itself.</summary>
    private const float CloseInDistance = 200.0f;
    /// <summary>Closing in ends here (or once the plant is in reach).</summary>
    private const float PickDistance = 40.0f;
    /// <summary>Picking is only given up beyond this (well past <see cref="PickDistance"/>, so drift doesn't flip it back).</summary>
    private const float LeavePickDistance = 200.0f;
    /// <summary>Beyond this, closing in hands back to the swim (e.g. pushed away by the current).</summary>
    private const float LeaveCloseInDistance = 500.0f;

    /// <summary>Speeds in m/s for the manual steering.</summary>
    private const float CloseInMaxSpeed = 1.5f;
    private const float CloseInMinSpeed = 0.3f;
    private const float HoldSpeed = 0.4f;
    /// <summary>Inside this distance the bot doesn't steer at all while picking.</summary>
    private const float HoldDeadZone = 25.0f;

    /// <summary>Time limits per phase before the resource is given up.</summary>
    private const float MaxCloseInSeconds = 10.0f;
    private const float MaxPickSeconds = 12.0f;
    /// <summary>How often the swim may be restarted before the resource is given up.</summary>
    private const int MaxSwims = 3;

    private AIObjectiveGoTo? goTo;
    private Phase phase = Phase.Swim;
    private float phaseTime;
    private int swims;
    private int picksStarted;
    private OrderTarget? spot;

    public Item Target { get; }
    public ResourceKind Kind { get; }

    public AIObjectiveHarvest(Character character, AIObjectiveManager objectiveManager, float priorityModifier, Item target, ResourceKind kind)
        : base(character, objectiveManager, priorityModifier)
    {
        Target = target;
        Kind = kind;
        MiningTrace.Log(character, $"target {Target.Name} at {Vector2.Distance(character.WorldPosition, Target.WorldPosition) / 100.0f:0.0} m");
    }

    protected override bool CheckObjectiveState() => IsCompleted;

    public override void Update(float deltaTime)
    {
        base.Update(deltaTime);
        // Act doesn't run while swimming (vanilla only acts once subobjectives are done): keep the claim alive here,
        // but only while this is what the bot is doing, so claims of interrupted trips run out.
        if (!IsCompleted && !Abandon && IsInActiveChain()) { TargetReservations.TryReserve(Target, character); }
    }

    protected override void Act(float deltaTime)
    {
        if (character.HasItem(Target))
        {
            Complete();
            return;
        }
        if (Target.Removed || !MiningTargets.IsAttachedResource(Target, out _))
        {
            GiveUp("gone or picked by someone else");
            return;
        }
        if (!TargetReservations.TryReserve(Target, character))
        {
            GiveUp("claimed by another bot");
            return;
        }
        if (Kind != ResourceKind.Plant)
        {
            // Minerals need the plasma cutter (M7).
            GiveUp("minerals not supported yet");
            return;
        }

        spot ??= FindSpot();
        phaseTime += deltaTime;
        float distance = Distance();
        switch (phase)
        {
            case Phase.Swim:
                if (distance < CloseInDistance)
                {
                    StopSwimming();
                    SetPhase(Phase.CloseIn);
                    goto case Phase.CloseIn;
                }
                SwimTo();
                break;

            case Phase.CloseIn:
                if (distance < PickDistance || (distance < LeavePickDistance && character.CanInteractWith(Target, checkLinked: false)))
                {
                    SetPhase(Phase.Pick);
                    goto case Phase.Pick;
                }
                if (distance > LeaveCloseInDistance)
                {
                    SetPhase(Phase.Swim);
                    break;
                }
                if (phaseTime > MaxCloseInSeconds)
                {
                    GiveUp("couldn't get close (blocked?)");
                    break;
                }
                Steer(distance, MathHelper.Clamp(ConvertUnits.ToSimUnits(distance) * 2.0f, CloseInMinSpeed, CloseInMaxSpeed));
                break;

            case Phase.Pick:
                if (distance > LeavePickDistance)
                {
                    SetPhase(Phase.CloseIn);
                    break;
                }
                if (phaseTime > MaxPickSeconds)
                {
                    GiveUp($"no pick finished in {MaxPickSeconds:0} s ({picksStarted} started, in reach: {character.CanInteractWith(Target, checkLinked: false)})");
                    break;
                }
                // Drift back towards the spot gently; don't stop dead outside reach.
                Steer(distance, distance > HoldDeadZone ? HoldSpeed : 0.0f);
                // Aiming cancels a pick (Pickable.WaitForPick).
                character.ClearInput(InputType.Aim);
                Pick();
                break;
        }
    }

    private Vector2 SpotPosition => spot?.WorldPosition ?? Target.WorldPosition;

    private float Distance() => Vector2.Distance(character.WorldPosition, SpotPosition);

    /// <summary>
    /// A point in open water just in front of the plant: out along the wall's normal, which level generation encodes in
    /// the item's rotation (Level.cs: Rotation = -angle(normal) + 90°). If that point is inside rock (e.g. a plant placed
    /// another way), the side facing the bot instead.
    /// </summary>
    private OrderTarget FindSpot()
    {
        float normalAngle = MathHelper.PiOver2 - Target.RotationRad;
        Vector2 wallNormal = new(MathF.Cos(normalAngle), MathF.Sin(normalAngle));
        Vector2 towardsBot = character.WorldPosition - Target.WorldPosition;
        towardsBot = towardsBot.LengthSquared() > 1.0f ? Vector2.Normalize(towardsBot) : wallNormal;

        foreach (Vector2 direction in new[] { wallNormal, towardsBot })
        {
            Vector2 point = Target.WorldPosition + direction * SpotDistance;
            bool blocked = Submarine.PickBody(ConvertUnits.ToSimUnits(Target.WorldPosition), ConvertUnits.ToSimUnits(point),
                collisionCategory: Physics.CollisionLevel) != null;
            if (!blocked)
            {
                MiningTrace.Log(character, $"spot in front of {Target.Name}: {(direction == wallNormal ? "wall normal" : "towards the bot")}");
                return new OrderTarget(point, hull: null);
            }
        }
        MiningTrace.Log(character, $"no open spot in front of {Target.Name}, heading for the plant itself");
        return new OrderTarget(Target.WorldPosition + towardsBot * SpotDistance, hull: null);
    }

    private void SetPhase(Phase next)
    {
        MiningTrace.Log(character, $"{phase} -> {next} ({Target.Name}, {Distance() / 100.0f:0.0} m)");
        phase = next;
        phaseTime = 0.0f;
    }

    /// <summary>
    /// Steers straight at the plant. Resets first: steering adds up and the manager keeps it until reset, so a removed
    /// swim objective's last direction would otherwise carry on.
    /// </summary>
    private void Steer(float distance, float speed)
    {
        SteeringManager steering = character.AIController.SteeringManager;
        steering.Reset();
        if (speed <= 0.0f || distance < 1.0f) { return; }
        Vector2 direction = (SpotPosition - character.WorldPosition) / distance;
        steering.SteeringManual(1.0f, direction * speed);
    }

    /// <summary>Starts vanilla's timed pick if none is running; it finishes on its own while the bot stays in reach.</summary>
    private void Pick()
    {
        if (character.PickingItem == Target) { return; }
        if (!character.CanInteractWith(Target, checkLinked: false)) { return; }
        if (Target.GetComponent<Holdable>() is not Holdable holdable)
        {
            GiveUp("not pickable");
            return;
        }
        picksStarted++;
        holdable.Pick(character);
        MiningTrace.Log(character, $"pick #{picksStarted} started: {(character.PickingItem == Target ? "running" : "refused")}");
    }

    private void SwimTo()
    {
        if (goTo != null) { return; }
        if (swims >= MaxSwims)
        {
            GiveUp($"swim ended out of reach {MaxSwims} times");
            return;
        }
        swims++;
        MiningTrace.Log(character, $"swim #{swims} to the spot ({Distance() / 100.0f:0.0} m)");
        TryAddSubObjective(ref goTo,
            constructor: () => new AIObjectiveGoTo(spot ?? (ISpatialEntity)Target, character, objectiveManager, repeat: false,
                getDivingGearIfNeeded: true, minimumCloseEnoughDistance: SwimCloseEnough)
            {
                AllowGoingOutside = true,
                SpeakIfFails = false,
            },
            // Arrived: the next update sees the distance and closes in (or swims again if still too far).
            onCompleted: () =>
            {
                MiningTrace.Log(character, $"swim arrived ({Distance() / 100.0f:0.0} m from the spot)");
                StopSwimming();
            },
            onAbandon: () =>
            {
                StopSwimming();
                GiveUp("no path");
            });
    }

    private void StopSwimming()
    {
        if (goTo != null) { RemoveSubObjective(ref goTo); }
        goTo = null;
    }

    private bool IsInActiveChain()
    {
        for (AIObjective? current = objectiveManager.CurrentObjective; current != null; current = current.CurrentSubObjective)
        {
            if (current == this) { return true; }
        }
        return false;
    }

    private void GiveUp(string reason)
    {
        if (Abandon) { return; }
        MiningTrace.Log(character, $"gave up {Target.Name}: {reason}");
        Abandon = true;
    }

    private void Complete()
    {
        MiningTrace.Log(character, $"picked {Target.Name}");
        IsCompleted = true;
        TargetReservations.Release(Target, character);
        character.AIController.SteeringManager.Reset();
    }

    protected override void OnAbandon()
    {
        base.OnAbandon();
        TargetReservations.Release(Target, character);
        character.AIController.SteeringManager.Reset();
    }

    public override void Reset()
    {
        base.Reset();
        goTo = null;
        phase = Phase.Swim;
        phaseTime = 0.0f;
    }

    public override string ToString() => $"{base.ToString()} ({Target.Name}, {phase})";
}
