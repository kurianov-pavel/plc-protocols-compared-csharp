using Org.Eclipse.Tahu.Protobuf;

namespace Bench;

public enum Kind { Bool, Float, Count, State }

/// <summary>
/// One tag of Line 3 and its address in each of the four protocols.
/// Register is the first of the tag's holding registers: one for a flag or the state, two for a float or a count.
/// </summary>
public sealed record LineTag(string Name, Kind Kind, string NodeId, ulong Alias, int Register, string LogixTag)
{
    public int Registers => Kind is Kind.Float or Kind.Count ? 2 : 1;

    public DataType SparkplugType => Kind switch
    {
        Kind.Bool => DataType.Boolean,
        Kind.Float => DataType.Float,
        Kind.Count => DataType.Uint32,
        _ => DataType.String
    };
}

/// <summary>The ten tags of Line 3, the same line as in articles 1 to 4 of the series.</summary>
public static class Line3
{
    public static readonly IReadOnlyList<LineTag> Tags =
    [
        new("Conveyor/Running",          Kind.Bool,  "ns=3;s=Line3.Conveyor.Running",           1,  0, "Conveyor_Running"),
        new("Conveyor/Speed",            Kind.Float, "ns=3;s=Line3.Conveyor.Speed",             2,  1, "Conveyor_Speed"),
        new("Conveyor/MotorTemperature", Kind.Float, "ns=3;s=Line3.Conveyor.MotorTemperature",  3,  3, "Conveyor_MotorTemperature"),
        new("Filler/BottlesFilled",      Kind.Count, "ns=3;s=Line3.Filler.BottlesFilled",       4,  5, "Filler_BottlesFilled"),
        new("Filler/Pressure",           Kind.Float, "ns=3;s=Line3.Filler.Pressure",            5,  7, "Filler_Pressure"),
        new("Filler/TankTemperature",    Kind.Float, "ns=3;s=Line3.Filler.TankTemperature",     6,  9, "Filler_TankTemperature"),
        new("Capper/Torque",             Kind.Float, "ns=3;s=Line3.Capper.Torque",              7, 11, "Capper_Torque"),
        new("Capper/Rejects",            Kind.Count, "ns=3;s=Line3.Capper.Rejects",             8, 13, "Capper_Rejects"),
        new("Capper/AlarmActive",        Kind.Bool,  "ns=3;s=Line3.Capper.AlarmActive",         9, 15, "Capper_AlarmActive"),
        new("State",                     Kind.State, "ns=3;s=Line3.State",                     10, 16, "Line_State"),
    ];

    public const int RegisterCount = 17;

    /// <summary>
    /// The counter that every test follows. Each step of the driver writes the next number into it,
    /// so a reader can tell a late value from a lost one.
    /// </summary>
    public static readonly LineTag Sequence = Tags[3];

    public static readonly string[] States = ["Stopped", "Starting", "Running"];

    /// <summary>The value of a tag at step n. Every tag moves a little, the way a running line does.</summary>
    public static object ValueAt(LineTag tag, uint n) => tag.Name switch
    {
        "Conveyor/Running" => true,
        "Conveyor/Speed" => 1.2f + n % 5 * 0.01f,
        "Conveyor/MotorTemperature" => 61.5f + n % 7 * 0.1f,
        "Filler/BottlesFilled" => n,
        "Filler/Pressure" => 2.4f + n % 3 * 0.01f,
        "Filler/TankTemperature" => 4.8f + n % 4 * 0.1f,
        "Capper/Torque" => 1.9f + n % 6 * 0.01f,
        "Capper/Rejects" => 37u + n / 100,
        "Capper/AlarmActive" => n % 50 == 25,
        "State" => "Running",
        _ => throw new ArgumentOutOfRangeException(nameof(tag))
    };

    public static int StateCode(string state) => Array.IndexOf(States, state);
}
