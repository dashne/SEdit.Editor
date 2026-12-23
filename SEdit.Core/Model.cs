using System.Text.Json.Serialization;

namespace SEdit.Core;

public sealed record NodePos(double X, double Y);

public enum ParamDirection { In, Out }
public enum SASide { None = -1, Right, Left }

/// <summary>Grade is stored as a fraction, Slope as its X:1 ratio, and Boolean as 0/1. Enum types are numeric values with named choices.</summary>
public enum ParamType { Double, Integer, Grade, String, Enum, Boolean, Slope, Superelevation, SuperelevationAxisOfRotation, SlopeDirection, PotentialPivot }
public enum TargetParameterType { Offset, Elevation, Surface }
public enum DataType { Number, Boolean, String, Element }

/// <summary>One named value of an enum parameter. The name can be used in expressions: Side == Left.</summary>
public sealed record EnumChoice(string Name, double Value, string? Display = null);

public static class ParamTypeExtensions
{
    public static bool IsEnum(this ParamType type) => type is ParamType.Enum or ParamType.Superelevation or
        ParamType.SuperelevationAxisOfRotation or ParamType.SlopeDirection or ParamType.PotentialPivot;

    public static bool IsBuiltInEnum(this ParamType type) => type is ParamType.Superelevation or
        ParamType.SuperelevationAxisOfRotation or ParamType.SlopeDirection or ParamType.PotentialPivot;

    public static List<EnumChoice>? CreateChoices(this ParamType type) => type switch
    {
        ParamType.Enum => [new("Right", 0), new("Left", 1)],
        ParamType.Superelevation =>
        [
            new("LeftInsideLane", 20), new("LeftInsideShoulder", 21), new("LeftOutsideLane", 22),
            new("LeftOutsideShoulder", 23), new("RightInsideLane", 24), new("RightInsideShoulder", 25),
            new("RightOutsideLane", 26), new("RightOutsideShoulder", 27), new("None", -1)
        ],
        ParamType.SuperelevationAxisOfRotation => [new("Unsupported", 31), new("Supported", 30)],
        ParamType.SlopeDirection => [new("AwayFromCrown", 41), new("TowardsCrown", 40)],
        ParamType.PotentialPivot => [new("Yes", 10), new("No", 11)],
        _ => null
    };
}

public sealed record SurfaceVertex(Guid Id, double X, double Y);

public sealed record Parameter(string Name, double Default)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ParamDirection Direction { get; init; } = ParamDirection.In;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ParamType Type { get; init; } = ParamType.Double;

    /// <summary>Default of a String parameter.</summary>
    public string? Text { get; init; }

    /// <summary>Required for enum parameters, otherwise null.</summary>
    public List<EnumChoice>? Choices { get; init; }

    public string? Display { get; init; }

    public static Parameter CreateSide(SASide value = SASide.None) => new("Side", (int)value)
    {
        Type = ParamType.Enum,
        Direction = ParamDirection.In,
        Choices =
        [
            new(nameof(SASide.None), (int)SASide.None),
            new(nameof(SASide.Right), (int)SASide.Right),
            new(nameof(SASide.Left), (int)SASide.Left)
        ]
    };
}

public sealed record TargetParameter(string Name, TargetParameterType Type = TargetParameterType.Offset, double Value = 0)
{
    public bool IsEnabled { get; init; } = true;
    public ParamDirection Direction { get; init; } = ParamDirection.In;
    public string? DisplayName { get; init; }
    public string? Description { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<SurfaceVertex>? SurfaceVertices { get; init; }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(PointNode), "point")]
[JsonDerivedType(typeof(IntersectionPointNode), "intersectionPoint")]
[JsonDerivedType(typeof(GetMarkPointNode), "getMarkPoint")]
[JsonDerivedType(typeof(AuxiliaryPointNode), "auxiliaryPoint")]
[JsonDerivedType(typeof(AuxiliaryMarkPointNode), "auxiliaryMarkPoint")]
[JsonDerivedType(typeof(AuxiliaryIntersectionNode), "auxiliaryIntersection")]
[JsonDerivedType(typeof(LinkNode), "link")]
[JsonDerivedType(typeof(SurfaceLinkNode), "surfaceLink")]
[JsonDerivedType(typeof(CurveNode), "curve")]
[JsonDerivedType(typeof(FilletArcNode), "filletArc")]
[JsonDerivedType(typeof(OffsetGeometryNode), "offsetGeometry")]
[JsonDerivedType(typeof(LoopGeometryNode), "loopGeometry")]
[JsonDerivedType(typeof(DaylightRoundingNode), "daylightRounding")]
[JsonDerivedType(typeof(AuxiliaryLinkNode), "auxiliaryLink")]
[JsonDerivedType(typeof(AuxiliaryCurveNode), "auxiliaryCurve")]
[JsonDerivedType(typeof(AuxiliarySurfaceLinkNode), "auxiliarySurfaceLink")]
[JsonDerivedType(typeof(SetNode), "set")]
[JsonDerivedType(typeof(BranchNode), "branch")]
[JsonDerivedType(typeof(LayoutModeNode), "layoutMode")]
[JsonDerivedType(typeof(BaselineNode), "baseline")]
[JsonDerivedType(typeof(SENode), "se")]
[JsonDerivedType(typeof(CantNode), "cant")]
[JsonDerivedType(typeof(LoopNode), "loop")]
[JsonDerivedType(typeof(CallNode), "call")]
[JsonDerivedType(typeof(ShapeNode), "shape")]
[JsonDerivedType(typeof(OutputNode), "output")]
[JsonDerivedType(typeof(PropertyNode), "property")]
[JsonDerivedType(typeof(MathNode), "math")]
[JsonDerivedType(typeof(LogicNode), "logic")]
[JsonDerivedType(typeof(GroupNode), "group")]

public abstract record Node
{
    public required string Id { get; init; }

    /// <summary>Position in the node graph view. Layout only; never affects execution.</summary>
    public NodePos? Pos { get; init; }

    /// <summary>Exec pin: node that runs after this one. Null ends the chain.</summary>
    public string? Next { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? DataInputs { get; init; }

    /// <summary>Non-default value output pin for each data input, such as a Point node's generated Link.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? DataInputPorts { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, List<DataInputConnection>>? DataInputConnections { get; init; }
}

public sealed record DataInputConnection(string SourceId, string? OutputPort = null);

public sealed record IntersectionPointNode : PointNode
{
    public string IntersectionType { get; init; } = "Intersection: Two Links";
    public string? Link1 { get; init; }
    public string? Link2 { get; init; }
    public bool ExtendLink1 { get; init; }
    public bool ExtendLink2 { get; init; }
    public string? Link { get; init; }
    public string? Point { get; init; } = "Origin";
    public string IntersectionSlope { get; init; } = "0";
    public bool ExtendLink { get; init; }
    public bool ExtendSlope { get; init; }
    public bool ReverseSlope { get; init; }
    public string? Point1 { get; init; } = "Origin";
    public string Slope1 { get; init; } = "0";
    public string? Point2 { get; init; } = "Origin";
    public string Slope2 { get; init; } = "0";
    public bool ExtendSlope1 { get; init; }
    public bool ExtendSlope2 { get; init; }
    public bool ReverseSlope1 { get; init; }
    public bool ReverseSlope2 { get; init; }
    public string? Comment { get; init; }
}

public sealed record GetMarkPointNode : PointNode
{
    public string MarkName { get; init; } = "Mark1";
    public string? Comment { get; init; }
}

public sealed record LayoutModeNode : Node
{
    public string? Layout { get; init; }
    public string? Normal { get; init; }
}

public sealed record BaselineNode : Node
{
    public static IReadOnlyList<string> Properties { get; } =
        ["Station", "Elevation", "RegionStart", "RegionEnd", "Grade", "TurnDirection"];

    public static string OutputPin(string property) => $"data:{property}";

    public static string? PropertyFromOutputPin(string? outputPin)
    {
        foreach (string property in Properties)
            if (outputPin == OutputPin(property)) return property;
        return null;
    }

    public string? PropertyForOutputPin(string? outputPin) =>
        outputPin is null or "data:Value" ? Property : PropertyFromOutputPin(outputPin);

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Property { get; init; }
}

public sealed record SENode : Node
{
    public static IReadOnlyList<(string Name, DataType Type)> OutputProperties { get; } =
    [
        ("HasLeftLI", DataType.Boolean),
        ("HasLeftLO", DataType.Boolean),
        ("HasLeftSI", DataType.Boolean),
        ("HasLeftSO", DataType.Boolean),
        ("HasRightLI", DataType.Boolean),
        ("HasRightLO", DataType.Boolean),
        ("HasRightSI", DataType.Boolean),
        ("HasRightSO", DataType.Boolean),
        ("LeftLI", DataType.Number),
        ("LeftLO", DataType.Number),
        ("LeftSI", DataType.Number),
        ("LeftSO", DataType.Number),
        ("RightLI", DataType.Number),
        ("RightLO", DataType.Number),
        ("RightSI", DataType.Number),
        ("RightSO", DataType.Number)
    ];

    public static string OutputPin(string property) => $"data:{property}";

    public static string? PropertyForOutputPin(string? outputPin)
    {
        foreach (var output in OutputProperties)
            if (outputPin == OutputPin(output.Name)) return output.Name;
        return null;
    }

    public static DataType? TypeForOutputPin(string? outputPin)
    {
        foreach (var output in OutputProperties)
            if (outputPin == OutputPin(output.Name)) return output.Type;
        return null;
    }
}

public sealed record CantNode : Node
{
    public static IReadOnlyList<(string Name, DataType Type)> OutputProperties { get; } =
    [
        ("PivotType", DataType.Number),
        ("LeftRailDeltaElevation", DataType.Number),
        ("RightRailDeltaElevation", DataType.Number),
        ("TrackWidth", DataType.Number),
        ("IsDefined", DataType.Boolean)
    ];

    public static string OutputPin(string property) => $"data:{property}";

    public static string? PropertyForOutputPin(string? outputPin)
    {
        foreach (var output in OutputProperties)
            if (outputPin == OutputPin(output.Name)) return output.Name;
        return null;
    }

    public static DataType? TypeForOutputPin(string? outputPin)
    {
        foreach (var output in OutputProperties)
            if (outputPin == OutputPin(output.Name)) return output.Type;
        return null;
    }
}

/// <summary>Offset from From (or the attachment point). An offset target replaces the horizontal displacement with its absolute X value. Slope, if set, replaces Dy.</summary>
public record PointNode : Node
{
    public const string PointOutputPin = "data:Point";
    public const string LinkOutputPin = "data:Link";

    public static IReadOnlyList<string> GeometryTypes { get; } =
    [
        "Angle and Delta X",
        "Angle and Delta Y",
        "Angle and Distance",
        "Delta X and Delta Y",
        "Delta X on Surface",
        "Interpolate Point",
        "Slope and Delta X",
        "Slope and Delta Y",
        "Slope to Surface"
    ];
    public static IReadOnlyList<string> SuperelevationTypes { get; } =
    [
        "None",
        "Left Inside Lane Slope",
        "Left Inside Shoulder Slope",
        "Left Outside Lane Slope",
        "Left Outside Shoulder Slope",
        "Right Inside Lane Slope",
        "Right Inside Shoulder Slope",
        "Right Outside Lane Slope",
        "Right Outside Shoulder Slope"
    ];

    public string? From { get; init; }
    public string GeometryType { get; init; } = "Delta X and Delta Y";
    public string? ReferencePoint { get; init; }
    public bool ReverseAngleReference { get; init; }
    public string? Angle { get; init; }
    public string Dx { get; init; } = "0";
    public string Dy { get; init; } = "0";
    public string? Distance { get; init; }
    public string? OffsetTarget { get; init; }
    public string? ElevationTarget { get; init; }
    public string? SurfaceTarget { get; init; }
    public string? Slope { get; init; }
    public string? Surface { get; init; }
    public string? DestinationPoint { get; init; }
    public string? InterpolateParameter { get; init; }
    public string? Superelevation { get; init; }
    public bool ReverseSlopeDirection { get; init; }
    public string? Code { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PointId { get; init; }
    public string? LinkCode { get; init; } // non-null: also link From -> this point
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LinkId { get; init; }
    /// <summary>Numeric Point field to data-output node ID; a connected result overrides that field's expression.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? ValueInputs { get; init; }

    /// <summary>Non-default numeric output pin for each connected value input.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? ValueInputPorts { get; init; }
}

public record AuxiliaryPointNode : PointNode
{
    public bool AddLink { get; init; }
}

public sealed record AuxiliaryMarkPointNode : AuxiliaryPointNode
{
    public string MarkName { get; init; } = "Mark1";
    public string DeltaX { get; init; } = "0";
    public string DeltaY { get; init; } = "0";
    public string? Comment { get; init; }
}

public sealed record AuxiliaryIntersectionNode : AuxiliaryPointNode
{
    public static IReadOnlyList<string> IntersectionTypes { get; } =
        ["Intersection: Two Links", "Intersection: Link and Point Slope", "Intersection: Two Point Slopes"];

    public string IntersectionType { get; init; } = "Intersection: Two Links";
    public string? Link1 { get; init; }
    public string? Link2 { get; init; }
    public bool ExtendLink1 { get; init; }
    public bool ExtendLink2 { get; init; }
    public string? Link { get; init; }
    public string? Point { get; init; } = "Origin";
    public string IntersectionSlope { get; init; } = "0";
    public bool ExtendLink { get; init; }
    public bool ExtendSlope { get; init; }
    public bool ReverseSlope { get; init; }
    public string? Point1 { get; init; } = "Origin";
    public string Slope1 { get; init; } = "0";
    public string? Point2 { get; init; } = "Origin";
    public string Slope2 { get; init; } = "0";
    public bool ExtendSlope1 { get; init; }
    public bool ExtendSlope2 { get; init; }
    public bool ReverseSlope1 { get; init; }
    public bool ReverseSlope2 { get; init; }
    public string? Comment { get; init; }
}

public record LinkNode : Node
{
    public string Start { get; init; } = "";
    public string End { get; init; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Code { get; init; } = "";
}

public sealed record SurfaceLinkNode : LinkNode
{
    public string? LinkId { get; init; }
    public string SurfaceTarget { get; init; } = "";
    public string StartX { get; init; } = "0";
    public string EndX { get; init; } = "0";
    public string? StartOffsetTarget { get; init; }
    public string? EndOffsetTarget { get; init; }
    public string Depth { get; init; } = "0";
    public string StartPointName { get; init; } = "";
    public string EndPointName { get; init; } = "";
    public string? StartPointCode { get; init; }
    public string? EndPointCode { get; init; }
    public string DepthForLayoutMode { get; init; } = "0";
    public string? Comment { get; init; }
}

public sealed record CurveNode : LinkNode
{
    public string? LinkId { get; init; }
    public string CreationType { get; init; } = "Arc: General";
    public string StartPoint { get; init; } = "";
    public string CenterPoint { get; init; } = "";
    public string ArcPoint { get; init; } = "";
    public string EndPoint { get; init; } = "";
    public string ArcTessellation { get; init; } = "12";
    public string MidOrdinate { get; init; } = "0";
    public string? PointCode { get; init; }
    public string? Comment { get; init; }
}

public sealed record DaylightRoundingNode : LinkNode
{
    public string? LinkId { get; init; }
    public string DaylightLink { get; init; } = "";
    public string SurfaceTarget { get; init; } = "";
    public string RoundOption { get; init; } = "Arc Rounding";
    public string RoundBy { get; init; } = "By Radius";
    public string RoundParameter { get; init; } = "3";
    public string Tessellation { get; init; } = "8";
    public string StartPointName { get; init; } = "";
    public string EndPointName { get; init; } = "";
    public string? StartPointCode { get; init; }
    public string? EndPointCode { get; init; }
    public string? Comment { get; init; }

    public static IReadOnlyList<string> RoundOptions { get; } = ["Arc Rounding", "Parabolic Rounding"];
    public static IReadOnlyList<string> RoundByOptions { get; } = ["By Radius", "By Length"];
}

public sealed record FilletArcNode : LinkNode
{
    public string? LinkId { get; init; }
    public string FirstLink { get; init; } = "";
    public string SecondLink { get; init; } = "";
    public string Tessellation { get; init; } = "8";
    public string RoundBy { get; init; } = "By Radius";
    public string RoundParameter { get; init; } = "3";
    public string StartPointName { get; init; } = "";
    public string EndPointName { get; init; } = "";
    public string? StartPointCode { get; init; }
    public string? EndPointCode { get; init; }
    public string? Comment { get; init; }

    public static IReadOnlyList<string> RoundByOptions { get; } = ["By Radius", "By Length"];
}

public sealed record OffsetGeometryNode : LinkNode
{
    public const string LinksOutputPin = "data:OffsetLinks";

    public string? LinkId { get; init; }
    public string OffsetNumber { get; init; } = "1";
    public string Links { get; init; } = "";
    public string OffsetDistance { get; init; } = "0";
    public string OffsetCodes { get; init; } = "";
    public string StartPointName { get; init; } = "";
    public string EndPointName { get; init; } = "";
    public string? Comment { get; init; }
}

public sealed record LoopGeometryNode : LinkNode
{
    public const string LinksOutputPin = "data:Links";
    public const string LastPointOutputPin = "data:LastPoint";

    public string? LinkId { get; init; }
    public string LoopNumber { get; init; } = "1";
    public string LoopRepetition { get; init; } = "1";
    public string Links { get; init; } = "";
    public string? SurfaceTarget { get; init; }
    public string StartPointName { get; init; } = "";
    public string EndPointName { get; init; } = "";
    public string? Comment { get; init; }
}

public record AuxiliaryLinkNode : LinkNode
{
    public AuxiliaryLinkNode() => Code = null;
}

public sealed record AuxiliaryCurveNode : AuxiliaryLinkNode
{
    public static IReadOnlyList<string> CreationTypes { get; } =
        ["Arc: General", "Arc: Three Points", "Parabola: General"];

    public string CreationType { get; init; } = "Arc: General";
    public string StartPoint { get; init; } = "";
    public string CenterPoint { get; init; } = "";
    public string ArcPoint { get; init; } = "";
    public string EndPoint { get; init; } = "";
    public string ArcTessellation { get; init; } = "12";
    public string MidOrdinate { get; init; } = "0";
    public string? Comment { get; init; }
}

public sealed record AuxiliarySurfaceLinkNode : AuxiliaryLinkNode
{
    public string SurfaceTarget { get; init; } = "";
    public string StartX { get; init; } = "0";
    public string EndX { get; init; } = "0";
    public string? StartOffsetTarget { get; init; }
    public string? EndOffsetTarget { get; init; }
    public string Depth { get; init; } = "0";
    public string StartPointName { get; init; } = "";
    public string EndPointName { get; init; } = "";
    public string DepthForLayoutMode { get; init; } = "0";
    public string? Comment { get; init; }
}

public sealed record SetNode : Node
{
    public required string Variable { get; init; }
    public required string Value { get; init; }
}

/// <summary>Runs Then or Else, then continues with Next.</summary>
public sealed record BranchNode : Node
{
    public required string Condition { get; init; }
    public string? Then { get; init; }
    public string? Else { get; init; }
}

public sealed record LoopNode : Node
{
    public required string Count { get; init; }
    public string Index { get; init; } = "i";
    public required string Body { get; init; }
}

/// <summary>Runs a function. Its points are visible afterwards as "callId.pointId".</summary>
public sealed record CallNode : Node
{
    public required string Function { get; init; }
    public Dictionary<string, string> Args { get; init; } = new();
    public string? At { get; init; }
}

/// <summary>Closed area made of links. Links is a comma separated list of link ids:
/// a Link node's id, or the LinkId of a Point node that has a LinkCode.
/// Code is literal text or the name of a String parameter.</summary>
public sealed record ShapeNode : Node
{
    public required string Links { get; init; }
    public string Code { get; init; } = "";
    public List<string> InternalShapes { get; init; } = new();
}

/// <summary>Sets an Out parameter.</summary>
public sealed record OutputNode : Node
{
    public required string Parameter { get; init; }
    public required string Value { get; init; }
}

public sealed record PropertyNode : Node
{
    public static IReadOnlyList<string> Properties { get; } =
        ["X", "Y", "Offset", "Elevation", "IsValid", "Id", "Code", "HasCode", "DistanceTo", "SlopeTo",
         "Slope", "Length", "XLength", "YLength", "StartPoint", "EndPoint", "MaxY", "MinY",
         "LinearRegressionSlope", "LinearRegressionInterceptY", "MaxInterceptY", "MinInterceptY", "HasIntersection",
         "Start", "End"];
    public string Property { get; init; } = "Code";
    public string Slope { get; init; } = "0";
    public bool ExtendLink1 { get; init; }
    public bool ExtendLink2 { get; init; }

    public static IReadOnlyList<string> PropertiesFor(Node? source, string? outputPin = null) => source switch
    {
        AuxiliaryPointNode { AddLink: true, From: not null } when outputPin == PointNode.LinkOutputPin => LinkProperties,
        AuxiliaryPointNode when outputPin == PointNode.LinkOutputPin => Array.Empty<string>(),
        PointNode { LinkCode: not null, From: not null } when outputPin == PointNode.LinkOutputPin => LinkProperties,
        PointNode when outputPin == PointNode.LinkOutputPin => Array.Empty<string>(),
        LoopGeometryNode when outputPin == LoopGeometryNode.LastPointOutputPin =>
            ["X", "Y", "Offset", "Elevation", "IsValid", "Id", "Code", "HasCode", "DistanceTo", "SlopeTo"],
        PointNode => ["X", "Y", "Offset", "Elevation", "IsValid", "Id", "Code", "HasCode", "DistanceTo", "SlopeTo"],
        LinkNode => LinkProperties,
        PropertyNode { Property: "StartPoint" or "EndPoint" } => ["X", "Y", "Offset", "Elevation", "IsValid", "Id", "Code", "HasCode", "DistanceTo", "SlopeTo"],
        _ => Properties
    };

    private static IReadOnlyList<string> LinkProperties { get; } =
        ["Slope", "Length", "XLength", "YLength", "StartPoint", "EndPoint", "MaxY", "MinY",
         "LinearRegressionSlope", "LinearRegressionInterceptY", "IsValid", "MaxInterceptY", "MinInterceptY",
         "HasIntersection", "Start", "End", "Code", "HasCode"];
}

public sealed record MathNode : Node
{
    public static IReadOnlyList<string> Operations { get; } = ["Add", "Subtract", "Multiply", "Divide", "Modulo", "Min", "Max"];
    public string Operation { get; init; } = "Add";
    public string A { get; init; } = "0";
    public string B { get; init; } = "0";
}

public sealed record LogicNode : Node
{
    public static IReadOnlyList<string> Operations { get; } =
        ["Greater", "GreaterOrEqual", "Equal", "NotEqual", "LessOrEqual", "Less", "And", "Or", "Not"];
    public string Operation { get; init; } = "Greater";
    public string A { get; init; } = "0";
    public string B { get; init; } = "0";
}

/// <summary>Container for a chain of nodes. It is transparent: the inner nodes run in the same scope as the outer ones,
/// so data connections and point names work across the border. Ids stay unique over the whole graph.
/// Entry is the first inner node; Next is what runs after the inner chain ends.</summary>
public sealed record GroupNode : Node
{
    public string Title { get; init; } = "Group";
    public string Entry { get; init; } = "";
    public List<Node> Nodes { get; init; } = new();
}


public sealed record Function
{
    public List<Parameter> Parameters { get; init; } = new();
    public required string Entry { get; init; }
    public List<Node> Nodes { get; init; } = new();
}

public sealed record Graph
{
    public List<Parameter> Parameters { get; init; } = new();
    public List<TargetParameter> TargetParameters { get; init; } = new();
    public List<string> Targets { get; init; } = new();
    public required string Entry { get; init; }
    public List<Node> Nodes { get; init; } = new();
    public Dictionary<string, Function> Functions { get; init; } = new();
}