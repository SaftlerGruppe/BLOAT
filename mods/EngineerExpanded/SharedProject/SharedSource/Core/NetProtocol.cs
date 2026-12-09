using Barotrauma;
using EngineerExpanded.Simulation;

namespace EngineerExpanded.Core;

/// <summary>
/// Reliable network headers and serialized payloads for multiplayer synchronization.
/// </summary>
public enum NetHeader
{
    DeviceStateUpdate = 0,
    ActionRequest = 1,
    ActionResult = 2,
    ElectricalEffect = 3,
}

/// <remarks>
/// Must keep the default <c>int</c> underlying type, like every enum in a packet: the game's packet serializer
/// (<c>NetSerializableProperties.GetEnumRange</c>) casts enum values to <c>int</c>, and a <c>byte</c> enum made a
/// server with players connected crash with an InvalidCastException on the first effect.
/// </remarks>
public enum ElectricalEffectKind
{
    Shock = 0,
    ArcFlash = 1,
    WetShort = 2,
    BreakerTrip = 3,
}

[NetworkSerialize]
public readonly record struct ElectricalEffectPacket(
    ushort ItemId,
    ushort CharacterId,
    ElectricalEffectKind Kind) : INetSerializableStruct;

[NetworkSerialize]
public readonly record struct DeviceStatePacket(
    ushort ItemId,
    byte Flags,
    byte Moisture,
    byte Corrosion,
    byte LooseTerminal,
    byte CapacitorDamage,
    byte InsulationDamage,
    byte FineTunedBonus,
    byte CutoutTenths,
    float TemperatureCelsius) : INetSerializableStruct
{
    public static DeviceStatePacket FromState(ElectricalDeviceState s)
    {
        byte flags = 0;
        if (s.HousingOpen) { flags |= 1 << 0; }
        if (s.BreakerOff) { flags |= 1 << 1; }
        if (s.FuseBlown) { flags |= 1 << 2; }
        if (s.FuseBypassed) { flags |= 1 << 3; }
        if (s.InsulationTaped) { flags |= 1 << 4; }
        if (s.ControlBoardFried) { flags |= 1 << 5; }

        return new DeviceStatePacket(
            s.ItemId,
            flags,
            Quantize(s.Moisture),
            Quantize(s.Corrosion),
            Quantize(s.LooseTerminal),
            Quantize(s.CapacitorDamage),
            Quantize(s.InsulationDamage),
            Quantize(s.FineTunedBonus),
            (byte)Math.Clamp(MathF.Ceiling(s.IntermittentCutoutTimer * 10.0f), 0f, 255f),
            s.TemperatureCelsius);
    }

    public void ApplyTo(ElectricalDeviceState s)
    {
        s.HousingOpen = (Flags & (1 << 0)) != 0;
        s.BreakerOff = (Flags & (1 << 1)) != 0;
        s.FuseBlown = (Flags & (1 << 2)) != 0;
        s.FuseBypassed = (Flags & (1 << 3)) != 0;
        s.InsulationTaped = (Flags & (1 << 4)) != 0;
        s.ControlBoardFried = (Flags & (1 << 5)) != 0;
        s.Moisture = Unquantize(Moisture);
        s.Corrosion = Unquantize(Corrosion);
        s.LooseTerminal = Unquantize(LooseTerminal);
        s.CapacitorDamage = Unquantize(CapacitorDamage);
        s.InsulationDamage = Unquantize(InsulationDamage);
        s.FineTunedBonus = Unquantize(FineTunedBonus);
        s.TemperatureCelsius = TemperatureCelsius;
        // The remaining time of a loose-terminal cutout; the client counts it down itself.
        s.IntermittentCutoutTimer = CutoutTenths / 10.0f;
        s.IsDirty = false;
    }

    private static byte Quantize(float value) => (byte)Math.Clamp(MathF.Round(value * 255.0f), 0f, 255f);
    private static float Unquantize(byte value) => value / 255.0f;
}

[NetworkSerialize]
public readonly record struct ActionRequestPacket(ushort ItemId, RepairActionKind Action) : INetSerializableStruct;

[NetworkSerialize]
public readonly record struct ActionResultPacket(
    ushort ItemId,
    RepairActionKind Action,
    ActionOutcome Outcome,
    string Detail,
    bool HasReadings,
    float VoltagePercent,
    float VoltageJitter,
    ContinuityState Continuity,
    float ResistanceOhms,
    float LeakageMilliamps,
    float TemperatureCelsius,
    bool HasControlBoard,
    bool ControlSignalOk) : INetSerializableStruct
{
    public static ActionResultPacket FromResult(ushort itemId, RepairActionKind action, RepairActionResult result)
    {
        if (result.Readings is MultimeterReadings r)
        {
            return new ActionResultPacket(
                itemId,
                action,
                result.Outcome,
                result.Detail,
                HasReadings: true,
                r.VoltagePercent,
                r.VoltageJitter,
                r.Continuity,
                r.ResistanceOhms,
                r.LeakageMilliamps,
                r.TemperatureCelsius,
                r.HasControlBoard,
                r.ControlSignalOk);
        }

        return new ActionResultPacket(
            itemId,
            action,
            result.Outcome,
            result.Detail,
            HasReadings: false,
            0f, 0f, ContinuityState.Closed, 0f, 0f, 0f, false, true);
    }

    public MultimeterReadings? ToReadings()
    {
        if (!HasReadings) { return null; }
        return new MultimeterReadings(
            VoltagePercent,
            VoltageJitter,
            Continuity,
            ResistanceOhms,
            LeakageMilliamps,
            TemperatureCelsius,
            HasControlBoard,
            ControlSignalOk,
            Timing.TotalTime);
    }
}
