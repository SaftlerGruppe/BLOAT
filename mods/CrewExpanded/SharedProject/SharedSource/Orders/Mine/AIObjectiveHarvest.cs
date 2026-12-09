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
/// bot off the wall the resource grows on, so it circles forever. Outside, vanilla's path can end at the sub's own outer
/// waypoints and be planned there again and again; a swim that gets no closer for a few seconds, with open water to the
/// spot, goes on straight at it. If vanilla finds no path at all from inside the sub (a spot in a cave), the bot first
/// swims out to its own outer waypoint nearest the spot, then on to the spot over the level's waypoints (FindExitWaypoint).
/// If there's still no path outside because intact ice seals a cave off, the bot cuts through the ice first.</item>
/// <item><b>Ice:</b> swim to the free level waypoint in front of the blocking ice chunk, aim the cutter just into it from
/// the same stand-off as for a mineral and fire until it breaks, then swim on (FindBlockingIce, CutIce).</item>
/// <item><b>Close in:</b> steer straight at the spot, slowing down near it. Manual steering, because the steering
/// manager in use may be the indoor one, whose seek follows waypoints (IndoorsSteeringManager.DoSteeringSeek). For a
/// mineral the bot already holds the cutter and aims, so the arms and the cutter are in their working pose and the
/// stand-off below is measured on them, not guessed.</item>
/// <item><b>Pick (plants):</b> hold position at the spot and run vanilla's timed pick (<see cref="Holdable.Pick"/>), the
/// path a player's interaction takes. A pick is cancelled when the bot drifts out of reach (Pickable.WaitForPick); it
/// is simply started again until the time for this phase is up.</item>
/// <item><b>Cut (minerals):</b> hold the plasma cutter, aim at the mineral and fire, as a player does: the bot's Aim and
/// Shoot inputs make the game use the held cutter (Character.Control), and each hit on an attached mineral adds to its
/// deattach timer (RepairTool.FixBody). The bot keeps a stand-off: its shoulder stays one arm-and-cutter length plus
/// half the beam's range from the mineral, so the muzzle hangs in open water in front of it. Vanilla starts the beam at
/// the muzzle only if nothing solid is between the shoulder and the muzzle; with the muzzle in the rock the beam starts
/// where the arm entered the rock instead, which can be beside or past the mineral (RepairTool.Use). The beam fires only when its line from the
/// muzzle passes through the mineral, the muzzle is clear of the rock, and no friendly or sub wall is in the way (like
/// vanilla's leak welding, RepairTool.CrewAIOperate); level rock and neighbouring minerals don't stop the beam. If the line stays
/// blocked for a while, the bot tries another stand point. From closing in until the cut ends, the bot is kept out of
/// simple physics (<see cref="FullPhysics"/>): far from players vanilla disables its limbs, and the cutter then can't
/// aim.</item>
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

    private enum Phase { Swim, CloseIn, Pick, Cut, Take, Ice }

    // Distances in world units (100 = 1 m), from the bot to the spot in front of the resource.
    /// <summary>For plants: how far out from the wall the spot is; the default interact distance is 120 from the item's edge.</summary>
    private const float PlantSpotDistance = 70.0f;
    /// <summary>
    /// For minerals: how far the muzzle stays from the mineral's centre, as a share of the beam's range
    /// (<c>RepairTool.Range</c>, 150 px for the vanilla cutter). Half leaves the muzzle clear of the rock around a mineral
    /// sunk into the wall, with the other half of the beam to spare.
    /// </summary>
    private const float MuzzleStandOff = 0.5f;
    /// <summary>The beam is only fired with the mineral this far along it at most (share of the range): a margin for drift.</summary>
    private const float MaxMuzzleDistance = 0.9f;
    /// <summary>
    /// Nor with the muzzle closer than this (share of the range): the bot backs out to the stand-off first, e.g. when the
    /// next mineral of a cluster is right in front of it, so hands and cutter stay off the rock.
    /// </summary>
    private const float MinMuzzleDistance = 0.3f;
    /// <summary>
    /// Shoulder-to-muzzle length before the cutter is in hand and can be measured: arm, grip and barrel (vanilla cutter:
    /// <c>aimpos="60,0"</c>, <c>barrelpos="55,10"</c>), plus a margin. Replaced by the measured length as soon as the bot
    /// aims the cutter.
    /// </summary>
    private const float GripMargin = 40.0f;
    /// <summary>Stand points other than straight out from the wall, in degrees off the wall normal, tried in this order.</summary>
    private static readonly float[] SpotAngles = [0.0f, 25.0f, -25.0f, 50.0f, -50.0f];
    /// <summary>Open water a stand point needs around the bot's shoulder: sideways, and behind it for the body.</summary>
    private const float SpotClearanceSide = 40.0f;
    private const float SpotClearanceBehind = 100.0f;
    /// <summary>How long the beam's line may stay blocked (muzzle in the rock, a sub wall in the way) before the bot moves to another stand point.</summary>
    private const float MaxBlockedSeconds = 3.0f;
    /// <summary>How many other stand points are tried before the mineral is given up.</summary>
    private const int MaxRespots = 3;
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
    /// <summary>The beam counts as passing through the mineral within this distance of its centre at least (pixels).</summary>
    private const float MinMineralRadius = 15.0f;

    /// <summary>Time limits per phase before the resource is given up.</summary>
    private const float MaxCloseInSeconds = 10.0f;
    private const float MaxPickSeconds = 12.0f;
    /// <summary>Generous: a low-skill bot misses many shots (RepairTool.Use fails on a skill roll).</summary>
    private static float MaxCutSeconds => ModSettings.Mine.MaxCutTime.Value;
    private const float MaxTakeSeconds = 10.0f;
    private const float TankLogInterval = 2.0f;
    /// <summary>How often the swim may be restarted before the resource is given up.</summary>
    private const int MaxSwims = 3;
    /// <summary>
    /// A swim outside that gets no closer by <see cref="SwimProgress"/> for this long is stuck: vanilla's path outside can
    /// end at the sub's own outer waypoints and be planned there again and again, short of the spot. With open water to
    /// the spot, the bot then swims straight at it.
    /// </summary>
    private const float SwimStallSeconds = 8.0f;
    private const float SwimProgress = 100.0f;
    /// <summary>Speed in m/s for the straight swim (vanilla swims at about 2.5 m/s outside, 20 % less in a suit).</summary>
    private const float StraightSwimSpeed = 2.0f;
    /// <summary>
    /// Ice: how many chunks one resource may need cut through, how far a waypoint inside ice counts on the route search
    /// (world units, so a route avoids ice where it can), and how deep into the ice the bot aims.
    /// </summary>
    private const int MaxIceCuts = 3;
    private const float IceRoutePenalty = 10000.0f;
    private const float IceAimDepth = 15.0f;
    /// <summary>The beam counts as on the ice within this distance of the aim point (pixels).</summary>
    private const float IceAimRadius = 25.0f;
    /// <summary>Ice that takes no damage for this long while the bot is at it is given up.</summary>
    private const float IceStallSeconds = 10.0f;
    /// <summary>The whole ice phase, swim there included (a cave chunk has 50 health; the cutter does 5 a second).</summary>
    private const float MaxIceSeconds = 90.0f;
    private const int MaxIceGoTos = 2;

    private AIObjectiveGoTo? goTo;
    /// <summary>
    /// The sub's own outer waypoint nearest the spot, swum to first when there is no path to the spot from inside
    /// (see <see cref="FindExitWaypoint"/>).
    /// </summary>
    private WayPoint? viaWaypoint;
    private bool triedViaWaypoint;
    /// <summary>Once out through <see cref="viaWaypoint"/>: the swims to the spot use only the level's waypoints.</summary>
    private bool levelPathOnly;
    /// <summary>Ice being cut to open the way to the spot (<see cref="Phase.Ice"/>), and the swim to it.</summary>
    private IceBlock? ice;
    private AIObjectiveGoTo? iceGoTo;
    private int iceCuts;
    private Phase phase = Phase.Swim;
    private float phaseTime;
    private int swims;
    /// <summary>Swim progress watchdog: the closest the bot got to the spot, and how long it hasn't got closer.</summary>
    private float swimBest = float.MaxValue;
    private float swimStall;
    /// <summary>Swimming straight at the spot instead of with a vanilla GoTo (after the GoTo got stuck).</summary>
    private bool straightSwim;
    private int picksStarted;
    private OrderTarget? spot;
    /// <summary>Minerals: the direction from the mineral to the stand point, and the directions already given up on.</summary>
    private Vector2 spotDirection;
    private readonly List<Vector2> badDirections = new();
    private int respots;
    private float blockedTime;
    /// <summary>Minerals: the measured shoulder-to-muzzle length, once the bot aims the cutter.</summary>
    private float? muzzleReach;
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
        if (!IsCompleted && !Abandon && IsInActiveChain())
        {
            TargetReservations.TryReserve(Target, character);
            // Act doesn't run while the GoTo does, so a stuck swim is caught here.
            if (goTo != null && IsOutside() && SwimStalled(deltaTime))
            {
                if (IsOpenWater(character.WorldPosition, SpotPosition))
                {
                    MiningTrace.Log(character, $"swim stuck {Distance() / 100.0f:0.0} m from the spot, swimming straight at it");
                    StopSwimming();
                    straightSwim = true;
                }
                ResetSwimProgress();
            }
        }
        TraceSwim(deltaTime);
    }

    private bool IsOutside() => character.Submarine == null && character.CurrentHull == null;

    /// <summary>True once the bot hasn't got <see cref="SwimProgress"/> closer to the spot for <see cref="SwimStallSeconds"/>.</summary>
    private bool SwimStalled(float deltaTime)
    {
        float distance = Distance();
        if (distance < swimBest - SwimProgress)
        {
            swimBest = distance;
            swimStall = 0.0f;
            return false;
        }
        swimStall += deltaTime;
        return swimStall > SwimStallSeconds;
    }

    private void ResetSwimProgress()
    {
        swimBest = float.MaxValue;
        swimStall = 0.0f;
    }

    private float swimTraceTimer;

    /// <summary>Trace only: where a running swim is and which path node it heads for, every few seconds.</summary>
    private void TraceSwim(float deltaTime)
    {
        if (!MiningTrace.Enabled || goTo == null) { return; }
        swimTraceTimer -= deltaTime;
        if (swimTraceTimer > 0.0f) { return; }
        swimTraceTimer = 5.0f;
        string path = "no path";
        if (character.AIController.SteeringManager is IndoorsSteeringManager steering && steering.CurrentPath is SteeringPath current)
        {
            WayPoint? node = current.CurrentNode;
            path = $"node {current.CurrentIndex + 1}/{current.Nodes.Count}"
                + (node == null ? "" : $" #{node.ID} at {node.WorldPosition.X:0},{node.WorldPosition.Y:0}{(node.Submarine != null ? " (sub)" : "")}")
                + (current.Unreachable ? ", unreachable" : "") + (current.Finished ? ", finished" : "");
        }
        MiningTrace.Log(character, $"swimming at {character.WorldPosition.X:0},{character.WorldPosition.Y:0}, "
            + $"{Distance() / 100.0f:0.0} m to the spot, hull {(character.CurrentHull?.ID.ToString() ?? "none")}, {path}");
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

        if (spot == null)
        {
            spot = FindSpot(fallback: true);
            if (spot == null) { return; }
        }
        phaseTime += deltaTime;
        float distance = Distance();
        Phase work = Kind == ResourceKind.Plant ? Phase.Pick : Phase.Cut;
        switch (phase)
        {
            case Phase.Swim:
                if (distance < CloseInDistance)
                {
                    StopSwimming();
                    straightSwim = false;
                    SetPhase(Phase.CloseIn);
                    goto case Phase.CloseIn;
                }
                if (straightSwim)
                {
                    // Straight on while the water stays open and the bot gets closer; otherwise back to a pathed swim.
                    if (IsOutside() && IsOpenWater(character.WorldPosition, SpotPosition) && !SwimStalled(deltaTime))
                    {
                        Steer(SpotPosition, distance, StraightSwimSpeed);
                        break;
                    }
                    MiningTrace.Log(character, $"straight swim ended {distance / 100.0f:0.0} m from the spot, finding a path again");
                    straightSwim = false;
                    ResetSwimProgress();
                }
                SwimTo();
                break;

            case Phase.CloseIn:
                // Minerals: cutter in hand and aimed from here on, so its pose is real when the stand-off is measured.
                if (Kind == ResourceKind.Mineral && !AimCutter(Cutter!, Target.WorldPosition)) { break; }
                if (distance < WorkDistance || (distance < LeaveWorkDistance && IsInWorkingReach()))
                {
                    SetPhase(work);
                    if (work == Phase.Pick) { goto case Phase.Pick; }
                    goto case Phase.Cut;
                }
                if (distance > LeaveCloseInDistance)
                {
                    // The swim's pathing doesn't expect a tool in hand.
                    StowCutter();
                    SetPhase(Phase.Swim);
                    break;
                }
                if (phaseTime > MaxCloseInSeconds)
                {
                    GiveUp("couldn't get close (blocked?)");
                    break;
                }
                Steer(WorkPosition, distance, MathHelper.Clamp(ConvertUnits.ToSimUnits(distance) * 2.0f, CloseInMinSpeed, CloseInMaxSpeed));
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
                Steer(WorkPosition, distance, distance > HoldDeadZone ? HoldSpeed : 0.0f);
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
                // Back to the stand point: gently while it only drifts, faster when the muzzle got into the rock.
                Steer(WorkPosition, distance, distance <= HoldDeadZone ? 0.0f : muzzleInRock ? CloseInMaxSpeed * 0.5f : HoldSpeed);
                Cut(deltaTime, distance);
                break;

            case Phase.Take:
                Take();
                break;

            case Phase.Ice:
                CutIce(deltaTime);
                break;
        }

        // Aiming the cutter needs the limbs, which simple physics disables far from players. Held from closing in on,
        // so the limbs have settled and IsInWorkingReach (it reads the aim source) is right by the time the bot cuts.
        if (Kind == ResourceKind.Mineral && phase is Phase.CloseIn or Phase.Cut or Phase.Ice && !Abandon && !IsCompleted)
        {
            FullPhysics.Hold(character);
        }
    }

    // ---- Where to work from ----

    /// <summary>The spot the swim heads for (for a mineral: where the shoulder should be, by the estimated reach).</summary>
    private Vector2 SpotPosition => spot?.WorldPosition ?? Target.WorldPosition;

    /// <summary>
    /// Where the bot steers to while closing in and working. Plants: the spot. Minerals: the stand point, recomputed every
    /// update from the measured shoulder-to-muzzle length and the shoulder's offset from the body, so the muzzle ends up
    /// <see cref="MuzzleStandOff"/> of the beam's range in front of the mineral whatever the bot's pose.
    /// </summary>
    private Vector2 WorkPosition
    {
        get
        {
            if (Kind != ResourceKind.Mineral || spot == null) { return SpotPosition; }
            Vector2 shoulder = Target.WorldPosition + spotDirection * ShoulderStandOff();
            return shoulder - (character.AnimController.AimSourceWorldPos - character.WorldPosition);
        }
    }

    private float Distance() => Vector2.Distance(character.WorldPosition, WorkPosition);

    /// <summary>Close enough to do the work: the plant in reach, or the cutter able to fire on the mineral from here.</summary>
    private bool IsInWorkingReach()
    {
        if (Kind == ResourceKind.Plant) { return character.CanInteractWith(Target, checkLinked: false); }
        return character.HeldItems.Contains(Cutter!) && CanFire(Cutter!, MuzzleInRock(Cutter!, out _), out _);
    }

    private RepairTool? Tool => Cutter?.GetComponent<RepairTool>();

    /// <summary>The beam's length from the muzzle (vanilla cutter: 150 px).</summary>
    private float BeamRange => Tool?.Range is float range && range > 0.0f ? range : 150.0f;

    /// <summary>
    /// Shoulder-to-muzzle length: measured once the bot aims the cutter, estimated before. Not vanilla's
    /// <c>RepairTool.CalculateReach</c>: that adds the arm length in physics units to pixels, so it is about the beam's
    /// range plus the barrel offset, and half of it (what the order used to work from) put the muzzle in the rock.
    /// </summary>
    private float MuzzleReach()
    {
        if (muzzleReach is float measured) { return measured; }
        float barrel = Tool?.BarrelPos.Length() ?? 0.0f;
        return ConvertUnits.ToDisplayUnits(character.AnimController.ArmLength) + barrel + GripMargin;
    }

    /// <summary>How far the shoulder stays from the mineral's centre: the muzzle's length plus the stand-off in front of it.</summary>
    private float ShoulderStandOff() => MuzzleReach() + BeamRange * MuzzleStandOff;

    /// <summary>
    /// Picks where to work from, in open water in front of the resource: out along the wall's normal, which level
    /// generation encodes in the item's rotation (Level.cs: Rotation = -angle(normal) + 90°). Plants are picked from
    /// close by. Minerals are cut from <see cref="ShoulderStandOff"/>, and a stand point needs open water from the mineral
    /// to the shoulder and around the bot; besides the normal, points at an angle to it are tried, and the side facing
    /// the bot last. Directions given up on (<see cref="Respot"/>) are skipped. With <paramref name="fallback"/>, if no
    /// point is open, the side facing the bot is used anyway (a resource placed some other way); without, null.
    /// </summary>
    private OrderTarget? FindSpot(bool fallback)
    {
        bool mineral = Kind == ResourceKind.Mineral;
        float spotDistance = mineral ? ShoulderStandOff() : PlantSpotDistance;
        float normalAngle = MathHelper.PiOver2 - Target.RotationRad;
        Vector2 wallNormal = new(MathF.Cos(normalAngle), MathF.Sin(normalAngle));
        Vector2 towardsBot = character.WorldPosition - Target.WorldPosition;
        towardsBot = towardsBot.LengthSquared() > 1.0f ? Vector2.Normalize(towardsBot) : wallNormal;

        List<(Vector2 Direction, string Name)> candidates = new();
        if (mineral)
        {
            foreach (float degrees in SpotAngles)
            {
                Vector2 direction = MathUtils.RotatePoint(wallNormal, MathHelper.ToRadians(degrees));
                candidates.Add((direction, degrees == 0.0f ? "wall normal" : $"{degrees:+0;-0}° off the wall normal"));
            }
        }
        else
        {
            candidates.Add((wallNormal, "wall normal"));
        }
        candidates.Add((towardsBot, "towards the bot"));

        foreach ((Vector2 direction, string name) in candidates)
        {
            if (badDirections.Any(bad => Vector2.Dot(bad, direction) > MathF.Cos(MathHelper.ToRadians(10.0f)))) { continue; }
            Vector2 point = Target.WorldPosition + direction * spotDistance;
            if (!IsOpenWater(Target.WorldPosition, point)) { continue; }
            if (mineral && !HasRoomForBot(point, direction)) { continue; }
            MiningTrace.Log(character, $"spot {spotDistance / 100.0f:0.0} m in front of {Target.Name}: {name}");
            spotDirection = direction;
            return new OrderTarget(point, hull: null);
        }
        if (!fallback) { return null; }
        MiningTrace.Log(character, $"no open spot in front of {Target.Name}, heading for it directly");
        spotDirection = towardsBot;
        return new OrderTarget(Target.WorldPosition + towardsBot * spotDistance, hull: null);
    }

    /// <summary>No level rock or sub wall on the straight line between two world positions.</summary>
    private static bool IsOpenWater(Vector2 from, Vector2 to)
    {
        return Submarine.PickBody(ConvertUnits.ToSimUnits(from), ConvertUnits.ToSimUnits(to),
            collisionCategory: Physics.CollisionLevel | Physics.CollisionWall) == null;
    }

    /// <summary>Open water beside a stand point and behind it, where the bot's body and legs go.</summary>
    private static bool HasRoomForBot(Vector2 point, Vector2 direction)
    {
        Vector2 side = new(-direction.Y, direction.X);
        return IsOpenWater(point, point + side * SpotClearanceSide)
            && IsOpenWater(point, point - side * SpotClearanceSide)
            && IsOpenWater(point, point + direction * SpotClearanceBehind);
    }

    /// <summary>
    /// The beam's line stays blocked from this stand point: give up on its direction and work from another one, or
    /// give up on the mineral once <see cref="MaxRespots"/> are used or no other point is open.
    /// </summary>
    private void Respot(string why)
    {
        badDirections.Add(spotDirection);
        respots++;
        blockedTime = 0.0f;
        SetFiring(false, why);
        if (respots > MaxRespots || FindSpot(fallback: false) is not OrderTarget next)
        {
            GiveUp($"no clear line to it from any stand point ({why})");
            return;
        }
        MiningTrace.Log(character, $"moving to another stand point: {why}");
        spot = next;
        SetPhase(Phase.CloseIn);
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

    /// <summary>Takes the cutter in hand if needed and aims it at a point (the mineral, or ice). False if it can't be held (given up).</summary>
    private bool AimCutter(Item cutter, Vector2 aimAt)
    {
        if (!character.HeldItems.Contains(cutter))
        {
            if (character.AIController is not HumanAIController ai
                || !ai.TakeItem(cutter, character.Inventory, equip: true, dropOtherIfCannotMove: false))
            {
                GiveUp("couldn't take the cutter in hand", toolFault: true);
                return false;
            }
            MiningTrace.Log(character, $"cutter in hand (tank {PlasmaCutter.TankPercentage(cutter):0} %)");
        }

        // Outside the sub the cursor is in world coordinates.
        character.CursorPosition = aimAt;
        if (character.Submarine != null) { character.CursorPosition -= character.Submarine.Position; }
        character.SetInput(InputType.Aim, hit: false, held: true);

        // Measure the shoulder-to-muzzle length on the aimed cutter (smoothed: the arms swing a little while swimming).
        if (cutter.body != null && !character.AnimController.SimplePhysicsEnabled)
        {
            MuzzleInRock(cutter, out Vector2 muzzle);
            float measured = Vector2.Distance(character.AnimController.AimSourceWorldPos, muzzle);
            muzzleReach = muzzleReach is float previous ? MathHelper.Lerp(previous, measured, 0.1f) : measured;
        }
        return true;
    }

    private bool muzzleInRock;

    private void Cut(float deltaTime, float distance)
    {
        Item cutter = Cutter!;
        if (!AimCutter(cutter, Target.WorldPosition)) { return; }

        // Vanilla starts the beam at the muzzle only if nothing solid is between the shoulder and the muzzle; otherwise at
        // the point where the arm entered the rock, which can be beside or past the mineral (RepairTool.Use).
        muzzleInRock = MuzzleInRock(cutter, out Vector2 muzzle);
        float muzzleDistance = Vector2.Distance(muzzle, Target.WorldPosition) / 100.0f;

        bool canFire = CanFire(cutter, muzzleInRock, out string? blockedBy, out bool lineBlocked);
        if (canFire)
        {
            character.SetInput(InputType.Shoot, hit: false, held: true);
            SetFiring(true, null);
            blockedTime = 0.0f;
        }
        else
        {
            SetFiring(false, blockedBy);
            // Only count a blocked line against this stand point once the bot is at it; on the way there it may clear.
            if (lineBlocked && distance < HoldDeadZone * 2.0f) { blockedTime += deltaTime; }
            if (blockedTime > MaxBlockedSeconds)
            {
                Respot(blockedBy ?? "line blocked");
                return;
            }
        }

        if (firing && muzzleInRock && !firedInRock)
        {
            MiningTrace.Log(character, $"fired with the muzzle in the rock ({muzzleDistance:0.00} m from {Target.Name})");
        }
        firedInRock = firing && muzzleInRock;

        tankLogTimer -= deltaTime;
        if (firing && tankLogTimer <= 0.0f)
        {
            tankLogTimer = TankLogInterval;
            MiningTrace.Log(character, $"cutting {Target.Name}, tank {PlasmaCutter.TankPercentage(cutter):0} %, "
                + $"muzzle {muzzleDistance:0.00} m from it{(muzzleInRock ? ", in the rock" : "")}");
        }
    }

    /// <summary>
    /// Where the beam starts (the cutter's barrel end, as RepairTool.Use computes it), and whether vanilla would find it
    /// blocked: a wall, level rock or blocking item between the bot's shoulder and the muzzle.
    /// </summary>
    private bool MuzzleInRock(Item cutter, out Vector2 muzzleWorld)
    {
        Vector2 barrel = Tool?.TransformedBarrelPos ?? Vector2.Zero;
        muzzleWorld = cutter.WorldPosition + barrel;
        Vector2 muzzleSim = cutter.SimPosition + ConvertUnits.ToSimUnits(barrel);
        return Submarine.PickBody(character.AnimController.AimSourceSimPos, muzzleSim,
            collisionCategory: Physics.CollisionWall | Physics.CollisionLevel | Physics.CollisionItemBlocking) != null;
    }

    private bool CanFire(Item cutter, bool inRock, out string? blockedBy) => CanFire(cutter, inRock, out blockedBy, out _);

    /// <summary>
    /// Fire only when the beam can hit the mineral and nothing it mustn't hit is on the line: the muzzle clear of the
    /// rock, the mineral between 0.3 and 0.9 of the beam's range and on its line, no friendly character (it burns and can sever limbs) and no sub wall (it cuts hull). The last two mirror
    /// RepairTool.CrewAIOperate. <paramref name="lineBlocked"/> says something that won't move blocks the beam from
    /// here (the muzzle in the rock, a sub wall in the way), so another stand point may be needed.
    /// </summary>
    private bool CanFire(Item cutter, bool inRock, out string? blockedBy, out bool lineBlocked)
    {
        blockedBy = null;
        lineBlocked = false;
        if (cutter.body == null) { return true; }
        if (inRock)
        {
            blockedBy = "muzzle in the rock";
            lineBlocked = true;
            return false;
        }
        Vector2 barrel = Tool?.TransformedBarrelPos ?? Vector2.Zero;
        Vector2 muzzleWorld = cutter.WorldPosition + barrel;
        Vector2 muzzleSim = cutter.SimPosition + ConvertUnits.ToSimUnits(barrel);
        Vector2 toTarget = Target.WorldPosition - muzzleWorld;
        float distance = toTarget.Length();
        if (distance > BeamRange * MaxMuzzleDistance)
        {
            blockedBy = "out of the beam's range";
            return false;
        }
        if (distance < BeamRange * MinMuzzleDistance)
        {
            blockedBy = "too close, backing off";
            return false;
        }

        // The beam runs straight along the cutter (RepairTool.Use; the vanilla cutter has no spread).
        Vector2 forward = VectorExtensions.Forward(cutter.body.TransformedRotation);
        float along = Vector2.Dot(toTarget, forward);
        float across = (toTarget - forward * along).Length();
        float radius = Math.Max(MinMineralRadius, Target.body == null ? 0.0f : ConvertUnits.ToDisplayUnits(Target.body.GetMaxExtent()) * 0.5f);
        if (along <= 0.0f || across > radius)
        {
            blockedBy = "turning towards it";
            return false;
        }

        // What would stop the beam before the mineral, or what it mustn't hit. Level rock doesn't stop it, and neither
        // does a neighbouring mineral: with repairmultiple (the vanilla cutter) the beam only ends where the kind of
        // body changes after an item or a structure (RepairTool.Repair), so it goes through rock and from one mineral
        // on to the next, cutting both. A sub wall does stop it (and gets cut).
        return IsBeamSafe(muzzleSim, Target.SimPosition, out blockedBy, out lineBlocked);
    }

    /// <summary>No friendly character (the beam burns and can sever limbs) and no sub wall (it cuts hull) on the beam's line.</summary>
    private bool IsBeamSafe(Vector2 fromSim, Vector2 toSim, out string? blockedBy, out bool lineBlocked)
    {
        blockedBy = null;
        lineBlocked = false;
        var hits = Submarine.PickBodies(fromSim, toSim,
            collisionCategory: Physics.CollisionCharacter | Physics.CollisionWall);
        foreach (var body in hits)
        {
            Character? other = body.UserData as Character ?? (body.UserData as Limb)?.character;
            if (other != null && other != character && HumanAIController.IsFriendly(character, other))
            {
                blockedBy = $"{other.Name} in the way";
                return false;
            }
            if (body.UserData is Structure structure && !structure.IsPlatform)
            {
                blockedBy = "a sub wall in the way";
                lineBlocked = true;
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
        ResetSwimProgress();
        ISpatialEntity destination;
        if (viaWaypoint is { } via)
        {
            // The leg out to the level waypoint doesn't count as one of the swims to the spot.
            destination = via;
            MiningTrace.Log(character, $"swim out to the sub's waypoint #{via.ID} ({Vector2.Distance(character.WorldPosition, via.WorldPosition) / 100.0f:0.0} m)");
        }
        else
        {
            swims++;
            destination = spot ?? (ISpatialEntity)Target;
            MiningTrace.Log(character, $"swim #{swims} to the spot ({Distance() / 100.0f:0.0} m){(levelPathOnly ? " on level waypoints" : "")}");
        }
        bool levelOnly = levelPathOnly && viaWaypoint == null;
        TryAddSubObjective(ref goTo,
            constructor: () => new AIObjectiveGoTo(destination, character, objectiveManager, repeat: false,
                getDivingGearIfNeeded: true, minimumCloseEnoughDistance: SwimCloseEnough)
            {
                AllowGoingOutside = true,
                SpeakIfFails = false,
                // The sub's outer waypoints aren't linked to the level's: a path that starts on one never reaches a cave.
                ExtraNodeFilter = levelOnly ? static node => node.Waypoint.Submarine == null : null,
            },
            // Arrived: the next update sees the distance and closes in (or swims again if still too far).
            onCompleted: () =>
            {
                if (viaWaypoint != null)
                {
                    MiningTrace.Log(character, $"out at the sub's waypoint ({Distance() / 100.0f:0.0} m from the spot)");
                    viaWaypoint = null;
                    levelPathOnly = true;
                }
                else
                {
                    MiningTrace.Log(character, $"swim arrived ({Distance() / 100.0f:0.0} m from the spot)");
                }
                StopSwimming();
            },
            onAbandon: () =>
            {
                StopSwimming();
                if (viaWaypoint == null && !triedViaWaypoint && !IsOutside() && FindExitWaypoint() is { } waypoint)
                {
                    // No path from inside the sub (e.g. into a cave): go out first, see FindExitWaypoint.
                    triedViaWaypoint = true;
                    viaWaypoint = waypoint;
                    MiningTrace.Log(character, $"no path from inside, going out via the sub's waypoint #{waypoint.ID}");
                    return;
                }
                viaWaypoint = null;
                // Outside, vanilla finds no path past intact ice in a cave: cut it if that is what seals the spot off.
                if (IsOutside() && TryStartIceCut()) { return; }
                GiveUp("no path");
            });
    }

    /// <summary>
    /// The outer waypoint of the bot's sub nearest to the spot, or null if the sub has none.
    /// </summary>
    /// <remarks>
    /// Vanilla links a sub's waypoints only to each other and the level's only to each other (WayPoint.linkedTo; the
    /// PathFinder knows no other connections). From inside, a path therefore always ends at one of the sub's own
    /// waypoints: the end node must lie within about 31.6 m of the target (PathFinder.FindPath skips nodes more than
    /// 100 m away and multiplies the squared distance of a level node by 10 from inside), and only a level waypoint
    /// is that close to a spot deep in a cave, which the sub's waypoints can't reach. A spot near the sub works, because
    /// one of the sub's outer waypoints is close enough. So the bot first swims out to the sub's outer waypoint nearest
    /// the spot, and from there on to the spot over the level's waypoints only (<see cref="levelPathOnly"/>).
    /// </remarks>
    private WayPoint? FindExitWaypoint()
    {
        if (character.Submarine is not { } sub) { return null; }
        Vector2 spotPosition = SpotPosition;
        WayPoint? best = null;
        float bestDistance = float.MaxValue;
        foreach (WayPoint waypoint in WayPoint.WayPointList)
        {
            if (waypoint.Submarine != sub || waypoint.CurrentHull != null || waypoint.SpawnType != SpawnType.Path || waypoint.linkedTo.Count == 0)
            {
                continue;
            }
            float distance = Vector2.DistanceSquared(spotPosition, waypoint.WorldPosition);
            if (distance >= bestDistance) { continue; }
            best = waypoint;
            bestDistance = distance;
        }
        return best;
    }

    // ---- Ice ----

    /// <summary>
    /// An intact ice chunk that seals the way to the spot, and where to cut it from: <see cref="Stand"/> is the free level
    /// waypoint in front of it on the route, <see cref="Surface"/> where the line from there into the ice meets it, and
    /// <see cref="Back"/> the direction from the surface back to the stand waypoint.
    /// </summary>
    private sealed class IceBlock(DestructibleLevelWall wall, WayPoint stand, Vector2 surface, Vector2 back)
    {
        public DestructibleLevelWall Wall { get; } = wall;
        public WayPoint Stand { get; } = stand;
        public Vector2 Surface { get; } = surface;
        public Vector2 Back { get; } = back;
        /// <summary>Just inside the ice, so the beam enters it.</summary>
        public Vector2 AimPoint => Surface - Back * IceAimDepth;
        public float LastHealth { get; set; } = wall.Health;
        /// <summary>How long the ice's health hasn't dropped while the bot was at its stand point.</summary>
        public float Stall { get; set; }
        public int GoTos { get; set; }
    }

    /// <summary>
    /// Looks for ice that seals the spot off: the cheapest route over the level's waypoints from the bot to the spot,
    /// with waypoints inside intact ice allowed but costly, and the first such waypoint on it. Null if there is no such
    /// route or it crosses no ice (then something else blocks the way).
    /// </summary>
    /// <remarks>
    /// Vanilla's pathfinder treats a cave waypoint inside an intact <see cref="DestructibleLevelWall"/> as blocked
    /// (PathNode.IsBlocked) and finds no path past it; level generation places such ice chunks (50 health) in cave cells
    /// at random (Level.CreateIceChunk). The plasma cutter damages them (RepairTool.FixBody, <c>levelwallfixamount</c>),
    /// and a destroyed wall no longer blocks its waypoints, so the next swim finds its path.
    /// </remarks>
    private IceBlock? FindBlockingIce()
    {
        if (Level.Loaded is not { } level) { return null; }
        var walls = level.ExtraWalls.OfType<DestructibleLevelWall>().Where(wall => !wall.Destroyed).ToList();
        if (walls.Count == 0) { return null; }

        var iceAt = new Dictionary<WayPoint, DestructibleLevelWall?>();
        DestructibleLevelWall? IceAt(WayPoint waypoint)
        {
            if (!iceAt.TryGetValue(waypoint, out var wall))
            {
                wall = waypoint.Tunnel?.Type == Level.TunnelType.Cave ? walls.FirstOrDefault(w => w.IsPointInside(waypoint.Position)) : null;
                iceAt[waypoint] = wall;
            }
            return wall;
        }
        bool IsUsable(WayPoint waypoint) => waypoint.Submarine == null && waypoint.SpawnType == SpawnType.Path && !waypoint.IsDisabled
            && Hull.FindHull(waypoint.WorldPosition) is not { Submarine: not null };

        WayPoint? Nearest(Vector2 position) => WayPoint.WayPointList
            .Where(w => IsUsable(w) && w.linkedTo.Count > 0 && IceAt(w) == null)
            .OrderBy(w => Vector2.DistanceSquared(position, w.WorldPosition))
            .Take(10)
            .FirstOrDefault(w => IsOpenWater(position, w.WorldPosition));
        if (Nearest(character.WorldPosition) is not { } start || Nearest(SpotPosition) is not { } goal) { return null; }

        // Dijkstra: a waypoint in ice costs a lot extra, so the route crosses as little ice as it can.
        var cost = new Dictionary<WayPoint, float> { [start] = 0.0f };
        var previous = new Dictionary<WayPoint, WayPoint>();
        var open = new PriorityQueue<WayPoint, float>();
        open.Enqueue(start, 0.0f);
        while (open.TryDequeue(out WayPoint? current, out float currentCost))
        {
            if (current == goal) { break; }
            if (currentCost > cost[current]) { continue; }
            foreach (MapEntity linked in current.linkedTo)
            {
                if (linked is not WayPoint next || !IsUsable(next)) { continue; }
                float nextCost = currentCost + Vector2.Distance(current.WorldPosition, next.WorldPosition) + (IceAt(next) != null ? IceRoutePenalty : 0.0f);
                if (cost.TryGetValue(next, out float known) && known <= nextCost) { continue; }
                cost[next] = nextCost;
                previous[next] = current;
                open.Enqueue(next, nextCost);
            }
        }
        if (!previous.ContainsKey(goal)) { return null; }

        var route = new List<WayPoint> { goal };
        while (route[^1] != start) { route.Add(previous[route[^1]]); }
        route.Reverse();
        for (int i = 1; i < route.Count; i++)
        {
            if (IceAt(route[i]) is not { } wall) { continue; }
            WayPoint stand = route[i - 1];
            // Where the line from the stand waypoint into the ice meets this chunk.
            Vector2 surface = route[i].WorldPosition;
            if (Submarine.PickBody(ConvertUnits.ToSimUnits(stand.WorldPosition), ConvertUnits.ToSimUnits(route[i].WorldPosition),
                    collisionCategory: Physics.CollisionLevel, customPredicate: fixture => fixture.Body == wall.Body, allowInsideFixture: true) != null)
            {
                surface = ConvertUnits.ToDisplayUnits(Submarine.LastPickedPosition);
            }
            Vector2 back = stand.WorldPosition - surface;
            back = back.LengthSquared() > 1.0f ? Vector2.Normalize(back) : Vector2.UnitY;
            return new IceBlock(wall, stand, surface, back);
        }
        return null;
    }

    /// <summary>
    /// After a swim outside found no path: if ice seals the spot off and the bot has a cutter, cut it (<see cref="Phase.Ice"/>).
    /// True if that is under way or the resource was given up because of the ice.
    /// </summary>
    private bool TryStartIceCut()
    {
        if (FindBlockingIce() is not { } block) { return false; }
        if (Cutter == null)
        {
            GiveUp("sealed off by ice, and no plasma cutter to cut it");
            return true;
        }
        if (iceCuts >= MaxIceCuts)
        {
            GiveUp($"still sealed off by ice after cutting through {iceCuts}");
            return true;
        }
        iceCuts++;
        ice = block;
        MiningTrace.Log(character, $"ice seals the way at {block.Surface.X:0},{block.Surface.Y:0} (health {block.Wall.Health:0}), "
            + $"cutting it from waypoint #{block.Stand.ID}");
        SetPhase(Phase.Ice);
        return true;
    }

    /// <summary>Where the bot steers to while cutting ice: the shoulder at the stand-off from the ice surface (as for a mineral).</summary>
    private Vector2 IceWorkPosition(IceBlock block)
    {
        Vector2 shoulder = block.Surface + block.Back * ShoulderStandOff();
        return shoulder - (character.AnimController.AimSourceWorldPos - character.WorldPosition);
    }

    /// <summary>
    /// The ice phase: swim to the stand point in front of the ice (over the level's waypoints if there's no open water to
    /// it), then aim and fire until the ice breaks, and swim on to the spot. Progress is judged by the ice's health, not
    /// by time: a low-skill bot misses many shots.
    /// </summary>
    private void CutIce(float deltaTime)
    {
        IceBlock block = ice!;
        Item cutter = Cutter!;
        if (block.Wall.Destroyed)
        {
            MiningTrace.Log(character, $"cut through ice ({iceCuts} so far), swimming on to the spot");
            ice = null;
            SetFiring(false, "the ice broke");
            StowCutter();
            // The swim that ran into the ice doesn't count against the resource.
            swims = Math.Max(0, swims - 1);
            SetPhase(Phase.Swim);
            return;
        }
        if (phaseTime > MaxIceSeconds)
        {
            GiveUp($"couldn't cut through the ice in {MaxIceSeconds:0} s (health {block.Wall.Health:0} left)");
            return;
        }

        Vector2 work = IceWorkPosition(block);
        float distance = Vector2.Distance(character.WorldPosition, work);
        if (distance > CloseInDistance)
        {
            SetFiring(false, "moving to the ice");
            StowCutter();
            if (IsOutside() && IsOpenWater(character.WorldPosition, work))
            {
                Steer(work, distance, MathHelper.Clamp(ConvertUnits.ToSimUnits(distance) * 2.0f, CloseInMinSpeed, StraightSwimSpeed));
                return;
            }
            if (block.GoTos >= MaxIceGoTos)
            {
                GiveUp("no open water to the ice");
                return;
            }
            block.GoTos++;
            MiningTrace.Log(character, $"swim to waypoint #{block.Stand.ID} in front of the ice ({Vector2.Distance(character.WorldPosition, block.Stand.WorldPosition) / 100.0f:0.0} m)");
            TryAddSubObjective(ref iceGoTo,
                constructor: () => new AIObjectiveGoTo(block.Stand, character, objectiveManager, repeat: false,
                    getDivingGearIfNeeded: true, minimumCloseEnoughDistance: SwimCloseEnough)
                {
                    AllowGoingOutside = true,
                    SpeakIfFails = false,
                    ExtraNodeFilter = static node => node.Waypoint.Submarine == null,
                },
                onCompleted: StopIceSwim,
                onAbandon: () =>
                {
                    StopIceSwim();
                    GiveUp("no path to the ice");
                });
            return;
        }

        if (!AimCutter(cutter, block.AimPoint)) { return; }
        Steer(work, distance, distance <= HoldDeadZone ? 0.0f : MathHelper.Clamp(ConvertUnits.ToSimUnits(distance) * 2.0f, CloseInMinSpeed, CloseInMaxSpeed));
        if (CanFireAtIce(cutter, block, out string? blockedBy))
        {
            character.SetInput(InputType.Shoot, hit: false, held: true);
            SetFiring(true, null);
        }
        else
        {
            SetFiring(false, blockedBy);
        }

        float health = block.Wall.Health;
        if (health < block.LastHealth - 0.01f)
        {
            block.LastHealth = health;
            block.Stall = 0.0f;
        }
        else if (distance < HoldDeadZone * 2.0f || firing)
        {
            block.Stall += deltaTime;
            if (block.Stall > IceStallSeconds)
            {
                GiveUp($"the ice took no damage for {IceStallSeconds:0} s ({blockedBy ?? "firing"}, health {health:0} left)");
                return;
            }
        }
        tankLogTimer -= deltaTime;
        if (firing && tankLogTimer <= 0.0f)
        {
            tankLogTimer = TankLogInterval;
            MiningTrace.Log(character, $"cutting ice, health {health:0}, tank {PlasmaCutter.TankPercentage(cutter):0} %");
        }
    }

    /// <summary>
    /// Fire at the ice when the beam's line runs into it within range and nothing it mustn't hit is in the way. Unlike a
    /// mineral, the muzzle may touch the ice: the beam then starts where the arm meets it (RepairTool.Use), on the ice.
    /// </summary>
    private bool CanFireAtIce(Item cutter, IceBlock block, out string? blockedBy)
    {
        blockedBy = null;
        if (cutter.body == null) { return true; }
        Vector2 barrel = Tool?.TransformedBarrelPos ?? Vector2.Zero;
        Vector2 muzzleWorld = cutter.WorldPosition + barrel;
        Vector2 toAim = block.AimPoint - muzzleWorld;
        if (toAim.Length() > BeamRange * MaxMuzzleDistance)
        {
            blockedBy = "out of the beam's range";
            return false;
        }
        Vector2 forward = VectorExtensions.Forward(cutter.body.TransformedRotation);
        float along = Vector2.Dot(toAim, forward);
        if (along <= 0.0f || (toAim - forward * along).Length() > IceAimRadius)
        {
            blockedBy = "turning towards the ice";
            return false;
        }
        Vector2 muzzleSim = cutter.SimPosition + ConvertUnits.ToSimUnits(barrel);
        return IsBeamSafe(muzzleSim, ConvertUnits.ToSimUnits(block.AimPoint), out blockedBy, out _);
    }

    private void StopIceSwim()
    {
        if (iceGoTo != null) { RemoveSubObjective(ref iceGoTo); }
        iceGoTo = null;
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
        firedInRock = false;
        muzzleInRock = false;
        blockedTime = 0.0f;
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
        iceGoTo = null;
        ice = null;
        phase = Phase.Swim;
        phaseTime = 0.0f;
        straightSwim = false;
        ResetSwimProgress();
    }

    public override string ToString() => $"{base.ToString()} ({Target.Name}, {phase})";
}
