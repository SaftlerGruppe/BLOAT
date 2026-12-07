using Barotrauma;
using Barotrauma.Extensions;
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
/// Phases, switched on distance with a margin (hysteresis) so the bot never flips between them every update:
/// </para>
/// <list type="number">
/// <item><b>Swim:</b> <see cref="AIObjectiveGoTo"/> with <c>AllowGoingOutside</c> (fetches a suit, passes the airlock)
/// to a spot in open water in front of the resource, not to the resource itself: a GoTo to an item only completes once
/// the bot can interact with it (AIObjectiveGoTo.CheckObjectiveState), and outside its wall avoidance keeps pushing the
/// bot off the wall the resource grows on, so it circles forever.</item>
/// <item><b>Close in:</b> steer straight at the spot, slowing down near it. Manual steering, because the steering
/// manager in use may be the indoor one, whose seek follows waypoints (IndoorsSteeringManager.DoSteeringSeek).</item>
/// <item><b>Pick (plants):</b> hold position at the spot and run vanilla's timed pick (<see cref="Holdable.Pick"/>), the
/// path a player's interaction takes. A pick is cancelled when the bot drifts out of reach (Pickable.WaitForPick); it
/// is simply started again until the time for this phase is up.</item>
/// <item><b>Cut (minerals):</b> hold the plasma cutter, aim at the mineral and fire, as a player does: the bot's Aim and
/// Shoot inputs make the game use the held cutter (Character.Control), and each hit on an attached mineral adds to its
/// deattach timer (RepairTool.FixBody). The beam fires only when the cutter points at the mineral and no friendly or
/// sub wall is in the way, like vanilla's leak welding (RepairTool.CrewAIOperate). The animation turns a swimming,
/// aiming bot towards the cursor by itself. From closing in until the cut ends, the bot is kept out of simple physics
/// (<see cref="FullPhysics"/>): far from players vanilla disables its limbs, and the cutter then can't aim.</item>
/// <item><b>Take (minerals):</b> the mineral came loose; take it straight away (an instant pick once detached), or
/// follow it if it drifted out of reach.</item>
/// </list>
/// <para>
/// A give-up caused by the tool rather than the resource (no cutter, empty tank, can't hold it) sets
/// <see cref="ToolFault"/>, so the order doesn't hold it against the resource.
/// </para>
/// </remarks>
public sealed class AIObjectiveHarvest : AIObjective
{
    public override Identifier Identifier { get; set; } = "bloat_crewexpanded_harvest".ToIdentifier();
    protected override bool AllowOutsideSubmarine => true;
    public override bool KeepDivingGearOn => true;
    protected override bool RequireOneHandAvailable => true;

    private enum Phase { Swim, CloseIn, Pick, Cut, Take }

    // Distances in world units (100 = 1 m), from the bot to the spot in front of the resource.
    /// <summary>For plants: how far out from the wall the spot is; the default interact distance is 120 from the item's edge.</summary>
    private const float PlantSpotDistance = 70.0f;
    /// <summary>For minerals: the spot's distance as a share of the cutter's reach (vanilla welds from 0.25-0.75 of it).</summary>
    private const float MineralSpotReach = 0.5f;
    /// <summary>The swim's "close enough" to the spot.</summary>
    private const float SwimCloseEnough = 100.0f;
    /// <summary>Closer than this, the swim ends and the bot closes in itself.</summary>
    private const float CloseInDistance = 200.0f;
    /// <summary>Closing in ends here (or once the resource is in reach).</summary>
    private const float WorkDistance = 40.0f;
    /// <summary>Working is only given up beyond this (well past <see cref="WorkDistance"/>, so drift doesn't flip it back).</summary>
    private const float LeaveWorkDistance = 200.0f;
    /// <summary>Beyond this, closing in hands back to the swim (e.g. pushed away by the current).</summary>
    private const float LeaveCloseInDistance = 500.0f;

    /// <summary>Speeds in m/s for the manual steering.</summary>
    private const float CloseInMaxSpeed = 1.5f;
    private const float CloseInMinSpeed = 0.3f;
    private const float HoldSpeed = 0.4f;
    /// <summary>Inside this distance the bot doesn't steer at all while working.</summary>
    private const float HoldDeadZone = 25.0f;
    /// <summary>The cutter fires only when it points at the mineral within this angle (as vanilla's leak welding).</summary>
    private const float MaxFiringAngle = MathHelper.PiOver4;

    /// <summary>Time limits per phase before the resource is given up.</summary>
    private const float MaxCloseInSeconds = 10.0f;
    private const float MaxPickSeconds = 12.0f;
    /// <summary>Generous: a low-skill bot misses many shots (RepairTool.Use fails on a skill roll).</summary>
    private const float MaxCutSeconds = 45.0f;
    private const float MaxTakeSeconds = 10.0f;
    private const float TankLogInterval = 2.0f;
    /// <summary>How often the swim may be restarted before the resource is given up.</summary>
    private const int MaxSwims = 3;

    private AIObjectiveGoTo? goTo;
    private Phase phase = Phase.Swim;
    private float phaseTime;
    private int swims;
    private int picksStarted;
    private OrderTarget? spot;
    private bool firing;
    private bool firedInRock;
    private float tankLogTimer;

    public Item Target { get; }
    public ResourceKind Kind { get; }
    /// <summary>The plasma cutter for a mineral (carried by the bot); null for plants.</summary>
    public Item? Cutter { get; }
    /// <summary>Given up because of the cutter, not the resource.</summary>
    public bool ToolFault { get; private set; }
    /// <summary>Given up for a reason that says nothing about the resource (another bot claimed it, or ToolFault).</summary>
    public bool Blameless { get; private set; }

    /// <summary>
    /// Roughly how long the work at a resource takes, for the oxygen budget (MiningSafety.OxygenForTarget): a plant's
    /// pick is about a second; a mineral's 4 s deattach time is stretched by missed shots and turning to aim.
    /// </summary>
    public static float WorkSeconds(ResourceKind kind) => kind == ResourceKind.Plant ? 10.0f : 30.0f;

    public AIObjectiveHarvest(Character character, AIObjectiveManager objectiveManager, float priorityModifier, Item target, ResourceKind kind, Item? cutter)
        : base(character, objectiveManager, priorityModifier)
    {
        Target = target;
        Kind = kind;
        Cutter = cutter;
        MiningTrace.Log(character, $"target {Target.Name} ({Kind}) at {Vector2.Distance(character.WorldPosition, Target.WorldPosition) / 100.0f:0.0} m");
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
        if (Target.Removed || Target.ParentInventory != null)
        {
            GiveUp("gone or picked by someone else");
            return;
        }
        if (!TargetReservations.TryReserve(Target, character))
        {
            GiveUp("claimed by another bot", blameless: true);
            return;
        }
        bool attached = Target.GetComponent<Holdable>()?.Attached ?? false;
        if (!attached && phase != Phase.Take)
        {
            if (phase == Phase.Cut)
            {
                // Our cut freed it: take it in this same update, before it drifts or sinks.
                MiningTrace.Log(character, $"{Target.Name} came loose");
                SetPhase(Phase.Take);
            }
            else
            {
                GiveUp("no longer attached (freed by someone else?)");
                return;
            }
        }
        if (Kind == ResourceKind.Mineral && phase != Phase.Take && !CheckCutter()) { return; }

        spot ??= FindSpot();
        phaseTime += deltaTime;
        float distance = Distance();
        Phase work = Kind == ResourceKind.Plant ? Phase.Pick : Phase.Cut;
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
                if (distance < WorkDistance || (distance < LeaveWorkDistance && IsInWorkingReach()))
                {
                    SetPhase(work);
                    if (work == Phase.Pick) { goto case Phase.Pick; }
                    goto case Phase.Cut;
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
                Steer(SpotPosition, distance, MathHelper.Clamp(ConvertUnits.ToSimUnits(distance) * 2.0f, CloseInMinSpeed, CloseInMaxSpeed));
                break;

            case Phase.Pick:
                if (distance > LeaveWorkDistance)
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
                Steer(SpotPosition, distance, distance > HoldDeadZone ? HoldSpeed : 0.0f);
                // Aiming cancels a pick (Pickable.WaitForPick).
                character.ClearInput(InputType.Aim);
                Pick();
                break;

            case Phase.Cut:
                if (distance > LeaveWorkDistance)
                {
                    SetFiring(false, "drifted off");
                    SetPhase(Phase.CloseIn);
                    break;
                }
                if (phaseTime > MaxCutSeconds)
                {
                    GiveUp($"couldn't cut it free in {MaxCutSeconds:0} s (tank {PlasmaCutter.TankPercentage(Cutter!):0} %)");
                    break;
                }
                Steer(SpotPosition, distance, distance > HoldDeadZone ? HoldSpeed : 0.0f);
                Cut(deltaTime);
                break;

            case Phase.Take:
                Take();
                break;
        }

        // Aiming the cutter needs the limbs, which simple physics disables far from players. Held from closing in on,
        // so the limbs have settled and IsInWorkingReach (it reads the aim source) is right by the time the bot cuts.
        if (Kind == ResourceKind.Mineral && phase is Phase.CloseIn or Phase.Cut && !Abandon && !IsCompleted)
        {
            FullPhysics.Hold(character);
        }
    }

    // ---- Where to work from ----

    private Vector2 SpotPosition => spot?.WorldPosition ?? Target.WorldPosition;

    private float Distance() => Vector2.Distance(character.WorldPosition, SpotPosition);

    /// <summary>Close enough to do the work: the plant in reach, or the mineral within the cutter's comfortable reach.</summary>
    private bool IsInWorkingReach()
    {
        if (Kind == ResourceKind.Plant) { return character.CanInteractWith(Target, checkLinked: false); }
        return Vector2.Distance(character.AnimController.AimSourceWorldPos, Target.WorldPosition) < CutterReach() * 0.75f;
    }

    private float CutterReach() => Cutter?.GetComponent<RepairTool>()?.CalculateReach(character) ?? 200.0f;

    /// <summary>
    /// A point in open water in front of the resource: out along the wall's normal, which level generation encodes in
    /// the item's rotation (Level.cs: Rotation = -angle(normal) + 90°). If that point is inside rock (e.g. a resource
    /// placed another way), the side facing the bot instead. Plants are picked from close by; minerals are cut from half
    /// the cutter's reach.
    /// </summary>
    private OrderTarget FindSpot()
    {
        float spotDistance = Kind == ResourceKind.Plant ? PlantSpotDistance : CutterReach() * MineralSpotReach;
        float normalAngle = MathHelper.PiOver2 - Target.RotationRad;
        Vector2 wallNormal = new(MathF.Cos(normalAngle), MathF.Sin(normalAngle));
        Vector2 towardsBot = character.WorldPosition - Target.WorldPosition;
        towardsBot = towardsBot.LengthSquared() > 1.0f ? Vector2.Normalize(towardsBot) : wallNormal;

        foreach (Vector2 direction in new[] { wallNormal, towardsBot })
        {
            Vector2 point = Target.WorldPosition + direction * spotDistance;
            bool blocked = Submarine.PickBody(ConvertUnits.ToSimUnits(Target.WorldPosition), ConvertUnits.ToSimUnits(point),
                collisionCategory: Physics.CollisionLevel) != null;
            if (!blocked)
            {
                MiningTrace.Log(character, $"spot {spotDistance / 100.0f:0.0} m in front of {Target.Name}: {(direction == wallNormal ? "wall normal" : "towards the bot")}");
                return new OrderTarget(point, hull: null);
            }
        }
        MiningTrace.Log(character, $"no open spot in front of {Target.Name}, heading for it directly");
        return new OrderTarget(Target.WorldPosition + towardsBot * spotDistance, hull: null);
    }

    // ---- Plants ----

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

    // ---- Minerals ----

    /// <summary>The cutter is still carried and can fire; otherwise give up as a tool fault.</summary>
    private bool CheckCutter()
    {
        if (Cutter == null || Cutter.Removed || !character.HasItem(Cutter))
        {
            GiveUp("no plasma cutter", toolFault: true);
            return false;
        }
        if (!PlasmaCutter.IsReady(Cutter))
        {
            GiveUp("the cutter's tank is empty", toolFault: true);
            return false;
        }
        return true;
    }

    private void Cut(float deltaTime)
    {
        Item cutter = Cutter!;
        if (!character.HeldItems.Contains(cutter))
        {
            if (character.AIController is not HumanAIController ai
                || !ai.TakeItem(cutter, character.Inventory, equip: true, dropOtherIfCannotMove: false))
            {
                GiveUp("couldn't take the cutter in hand", toolFault: true);
                return;
            }
            MiningTrace.Log(character, $"cutter in hand (tank {PlasmaCutter.TankPercentage(cutter):0} %)");
        }

        // Aim at the mineral; outside the sub the cursor is in world coordinates.
        character.CursorPosition = Target.WorldPosition;
        if (character.Submarine != null) { character.CursorPosition -= character.Submarine.Position; }
        character.SetInput(InputType.Aim, hit: false, held: true);

        if (CanFire(cutter, out string? blockedBy))
        {
            character.SetInput(InputType.Shoot, hit: false, held: true);
            SetFiring(true, null);
        }
        else
        {
            SetFiring(false, blockedBy);
        }

        // Vanilla starts the beam at the muzzle only if nothing solid is between the shoulder and the muzzle; otherwise at
        // the rock the muzzle is stuck in, and the beam then runs on through the rock, past the mineral (RepairTool.Use).
        bool inRock = MuzzleInRock(cutter, out Vector2 muzzle);
        float muzzleDistance = Vector2.Distance(muzzle, Target.WorldPosition) / 100.0f;
        if (firing && inRock && !firedInRock)
        {
            MiningTrace.Log(character, $"fired with the muzzle in the rock ({muzzleDistance:0.00} m from {Target.Name})");
        }
        firedInRock = firing && inRock;

        tankLogTimer -= deltaTime;
        if (firing && tankLogTimer <= 0.0f)
        {
            tankLogTimer = TankLogInterval;
            MiningTrace.Log(character, $"cutting {Target.Name}, tank {PlasmaCutter.TankPercentage(cutter):0} %, "
                + $"muzzle {muzzleDistance:0.00} m from it{(inRock ? ", in the rock" : "")}");
        }
    }

    /// <summary>
    /// Where the beam starts (world position of the cutter's barrel end, as RepairTool.Use computes it), and whether vanilla
    /// would find it blocked: a wall, level rock or blocking item between the bot's shoulder and the muzzle.
    /// </summary>
    private bool MuzzleInRock(Item cutter, out Vector2 muzzle)
    {
        RepairTool? tool = cutter.GetComponent<RepairTool>();
        muzzle = cutter.WorldPosition + (tool?.TransformedBarrelPos ?? Vector2.Zero);
        Vector2 shoulder = character.AnimController.AimSourceWorldPos;
        return Submarine.PickBody(ConvertUnits.ToSimUnits(shoulder), ConvertUnits.ToSimUnits(muzzle),
            collisionCategory: Physics.CollisionWall | Physics.CollisionLevel | Physics.CollisionItemBlocking) != null;
    }

    /// <summary>
    /// Fire only when the cutter points at the mineral and nothing it mustn't hit is on the line: a friendly character
    /// (it burns and can sever limbs) or a sub wall (it cuts hull). Mirrors RepairTool.CrewAIOperate.
    /// </summary>
    private bool CanFire(Item cutter, out string? blockedBy)
    {
        blockedBy = null;
        if (cutter.body == null) { return true; }
        Vector2 toTarget = Target.WorldPosition - cutter.WorldPosition;
        if (VectorExtensions.Forward(cutter.body.TransformedRotation).Angle(toTarget) > MaxFiringAngle)
        {
            blockedBy = "turning towards it";
            return false;
        }
        var hits = Submarine.PickBodies(cutter.SimPosition, Target.SimPosition,
            collisionCategory: Physics.CollisionCharacter | Physics.CollisionWall);
        foreach (var body in hits)
        {
            if (body.UserData is Character other && other != character && HumanAIController.IsFriendly(character, other))
            {
                blockedBy = $"{other.Name} in the way";
                return false;
            }
            if (body.UserData is Structure)
            {
                blockedBy = "a sub wall in the way";
                return false;
            }
        }
        return true;
    }

    private void SetFiring(bool value, string? why)
    {
        if (firing == value) { return; }
        firing = value;
        tankLogTimer = 0.0f;
        MiningTrace.Log(character, value ? "cutter firing" : $"cutter holding fire: {why}");
    }

    /// <summary>The mineral is loose: take it if it's in reach (instant once detached, Holdable.Pick), else follow it.</summary>
    private void Take()
    {
        if (phaseTime > MaxTakeSeconds)
        {
            GiveUp($"lost the freed {Target.Name}");
            return;
        }
        if (character.CanInteractWith(Target, checkLinked: false) && Target.GetComponent<Holdable>() is Holdable holdable)
        {
            holdable.Pick(character);
            if (character.HasItem(Target))
            {
                Complete();
                return;
            }
        }
        float distance = Vector2.Distance(character.WorldPosition, Target.WorldPosition);
        Steer(Target.WorldPosition, distance, MathHelper.Clamp(ConvertUnits.ToSimUnits(distance) * 2.0f, CloseInMinSpeed, CloseInMaxSpeed));
    }

    // ---- Movement ----

    /// <summary>
    /// Steers straight at a point. Resets first: steering adds up and the manager keeps it until reset, so a removed
    /// swim objective's last direction would otherwise carry on.
    /// </summary>
    private void Steer(Vector2 worldPosition, float distance, float speed)
    {
        SteeringManager steering = character.AIController.SteeringManager;
        steering.Reset();
        if (speed <= 0.0f || distance < 1.0f) { return; }
        Vector2 direction = (worldPosition - character.WorldPosition) / distance;
        steering.SteeringManual(1.0f, direction * speed);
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

    // ---- Ending ----

    private void SetPhase(Phase next)
    {
        MiningTrace.Log(character, $"{phase} -> {next} ({Target.Name}, {Distance() / 100.0f:0.0} m)");
        phase = next;
        phaseTime = 0.0f;
    }

    private void GiveUp(string reason, bool toolFault = false, bool blameless = false)
    {
        if (Abandon) { return; }
        MiningTrace.Log(character, $"gave up {Target.Name}: {reason}");
        ToolFault = toolFault;
        Blameless = blameless || toolFault;
        Abandon = true;
    }

    private void Complete()
    {
        MiningTrace.Log(character, $"took {Target.Name}");
        IsCompleted = true;
        Stop();
    }

    /// <summary>
    /// Leaves the bot as it found it: steering cleared, the cutter back in its pocket, the claim released. Called on every
    /// way out, also by the order when it drops this objective without abandoning it (RemoveSubObjective skips OnAbandon).
    /// Held Aim/Shoot inputs need nothing: the AI clears all inputs at the start of each update (HumanAIController.Update).
    /// </summary>
    public void Stop()
    {
        TargetReservations.Release(Target, character);
        Pause();
    }

    /// <summary>
    /// The bot was pulled away for a moment (a fight, FindSafety): pocket the cutter and stop steering, but keep the
    /// phase, so it carries on where it left off when the order is current again. The claim isn't refreshed meanwhile
    /// (<see cref="Update"/>) and lapses after a few seconds; if another bot takes the resource, this one gives up
    /// without blame.
    /// </summary>
    public void Pause()
    {
        FullPhysics.Release(character);
        character.AIController.SteeringManager.Reset();
        StowCutter();
        firing = false;
    }

    private void StowCutter()
    {
        if (Cutter != null && !Cutter.Removed && character.HeldItems.Contains(Cutter))
        {
            character.Inventory.TryPutItem(Cutter, character, CharacterInventory.AnySlot);
        }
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
        phase = Phase.Swim;
        phaseTime = 0.0f;
    }

    public override string ToString() => $"{base.ToString()} ({Target.Name}, {phase})";
}
