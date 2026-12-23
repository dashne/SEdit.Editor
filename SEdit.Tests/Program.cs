using SEdit.Core;

int failed = 0, passed = 0;

void Test(string name, Action body)
{
    try { body(); passed++; }
    catch (Exception ex) { failed++; Console.WriteLine($"FAIL {name}: {ex.Message}"); }
}

void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"expected {expected}, got {actual}");
}

void Throws<T>(Action body) where T : Exception
{
    try { body(); }
    catch (T) { return; }
    throw new Exception($"expected {typeof(T).Name}");
}

double Eval(string text) => Expression.Compile(text)(n => n == "w" ? 3.6 : throw new Exception(n));

Graph Make(string entry, params Node[] nodes) => new() { Entry = entry, Nodes = nodes.ToList() };
Graph lane = new()
{
    Entry = "P1",
    Parameters = { new Parameter("Width", 3.6) },
    Targets = { "Edge" },
    Nodes =
    {
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Dx = "Edge.IsValid ? Edge.Offset : Width" }
    }
};

Test("precedence", () => Equal(7.0, Eval("1 + 2 * 3")));
Test("unary and parens", () => Equal(-9.0, Eval("-(1+2)*3")));
Test("logic", () => Equal(1.0, Eval("w > 3 && !(w != 3.6)")));
Test("ternary and calls", () => Equal(4.0, Eval("w > 1 ? max(4, abs(-2)) : 0")));
Test("short circuit", () => Equal(0.0, Eval("false && missing")));
Test("bad syntax", () => Throws<FormatException>(() => Eval("1 +")));
Test("trailing text", () => Throws<FormatException>(() => Eval("1 2")));
Test("deep input", () => Throws<FormatException>(() => Eval(new string('(', 100000))));
Test("graph migration adds the required Side parameter", () =>
{
    var document = System.Text.Json.Nodes.JsonNode.Parse(GraphJson.Save(Make("P1", new PointNode { Id = "P1" })))!.AsObject();
    document.Remove("parameters");
    var graph = GraphJson.Load(document.ToJsonString());
    var side = graph.Parameters.Single(parameter => parameter.Name == "Side");
    Equal(ParamType.Enum, side.Type);
    Equal(ParamDirection.In, side.Direction);
    Equal((double)SASide.None, side.Default);
    Equal("None,Right,Left", string.Join(',', side.Choices!.Select(choice => choice.Name)));
});
Test("Advanced Geometry nodes validate, preview, and export", () =>
{
    var markGraph = Make("P1",
        new PointNode { Id = "P1", Dx = "1", Next = "mark" },
        new GetMarkPointNode { Id = "mark", PointId = "P2", MarkName = "EdgeMark", From = "P1", Dx = "2", Dy = "1" });
    markGraph = GraphJson.Load(GraphJson.Save(markGraph));
    Equal(0, GraphValidator.Validate(markGraph).Count);
    var markResult = Executor.Run(markGraph);
    Equal("EdgeMark", markResult.Points.Single(point => point.Name == "P2").MarkName);
    Equal(0, PktWriter.Check(markGraph, "get_mark_point").Count);
    string markXaml = System.Text.Encoding.UTF8.GetString(PktWriter.Files(markGraph, "get_mark_point", PktWriter.StableIds("get_mark_point"))
        .Single(file => file.Name.EndsWith(".xaml")).Bytes).TrimStart('\uFEFF');
    var markActivity = System.Xml.Linq.XDocument.Parse(markXaml).Descendants().Single(element => element.Name.LocalName == "GetMarkPointActivity");
    Equal("EdgeMark", markActivity.Attribute("MarkName")?.Value);
    Equal("P2", markActivity.Attribute("PointNumber")?.Value);

    var filletGraph = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Dx = "10", Next = "P3" },
        new PointNode { Id = "P3", From = "P2", Dy = "10", Next = "L0" },
        new LinkNode { Id = "L0", Start = "P1", End = "P2", Next = "L1" },
        new LinkNode { Id = "L1", Start = "P2", End = "P3", Next = "fillet" },
        new FilletArcNode { Id = "fillet", LinkId = "L2", FirstLink = "L0", SecondLink = "L1", StartPointName = "P4", EndPointName = "P5" });
    filletGraph = GraphEditor.ConnectData(filletGraph, "L0", "fillet", "FirstLink", PointNode.LinkOutputPin);
    Equal(0, GraphValidator.Validate(filletGraph).Count);
    var filletResult = Executor.Run(filletGraph);
    Equal(0, filletResult.ExecutionIssues.Count);
    Equal(true, filletResult.LinkIds.Contains("L2"));
    Equal(0, PktWriter.Check(filletGraph, "fillet_arc").Count);
    string filletXaml = System.Text.Encoding.UTF8.GetString(PktWriter.Files(filletGraph, "fillet_arc", PktWriter.StableIds("fillet_arc"))
        .Single(file => file.Name.EndsWith(".xaml")).Bytes).TrimStart('\uFEFF');
    var filletActivity = System.Xml.Linq.XDocument.Parse(filletXaml).Descendants().Single(element => element.Name.LocalName == "FilletArcActivity");
    Equal("L0", filletActivity.Attribute("FirstLink")?.Value);
    Equal("L1", filletActivity.Attribute("SecondLink")?.Value);

    var offsetGraph = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Dx = "10", Next = "P3" },
        new PointNode { Id = "P3", From = "P2", Dy = "10", Next = "L0" },
        new LinkNode { Id = "L0", Start = "P1", End = "P2", Next = "L1" },
        new LinkNode { Id = "L1", Start = "P2", End = "P3", Next = "offset" },
        new OffsetGeometryNode { Id = "offset", LinkId = "L2", OffsetNumber = "O1", Links = "L0,L1", OffsetDistance = "1", StartPointName = "P4", EndPointName = "P5" });
    Equal(0, GraphValidator.Validate(offsetGraph).Count);
    var openOffsetResult = Executor.Run(offsetGraph);
    Equal(0, openOffsetResult.ExecutionIssues.Count);
    Point openOffsetStart = openOffsetResult.Points.Single(point => point.Name == "P4");
    Equal(0.0, openOffsetStart.X);
    Equal(1.0, openOffsetStart.Y);
    Equal(0, PktWriter.Check(offsetGraph, "offset_geometry").Count);
    string offsetXaml = System.Text.Encoding.UTF8.GetString(PktWriter.Files(offsetGraph, "offset_geometry", PktWriter.StableIds("offset_geometry"))
        .Single(file => file.Name.EndsWith(".xaml")).Bytes).TrimStart('\uFEFF');
    var offsetActivity = System.Xml.Linq.XDocument.Parse(offsetXaml).Descendants().Single(element => element.Name.LocalName == "CreateOffset");
    Equal("O1", offsetActivity.Attribute("OffsetNumber")?.Value);
    Equal("L0,L1", offsetActivity.Attribute("Links")?.Value);

    var loopGraph = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Dx = "10", Next = "P3" },
        new PointNode { Id = "P3", From = "P2", Dy = "10", Next = "L0" },
        new LinkNode { Id = "L0", Start = "P1", End = "P2", Next = "L1" },
        new LinkNode { Id = "L1", Start = "P2", End = "P3", Next = "loop" },
        new LoopGeometryNode { Id = "loop", LinkId = "L2", LoopNumber = "Loop1", LoopRepetition = "2", Links = "L0,L1", StartPointName = "P4", EndPointName = "P5" });
    Equal(0, GraphValidator.Validate(loopGraph).Count);
    Equal(0, Executor.Run(loopGraph).ExecutionIssues.Count);
    Equal(0, PktWriter.Check(loopGraph, "loop_geometry").Count);
    string loopXaml = System.Text.Encoding.UTF8.GetString(PktWriter.Files(loopGraph, "loop_geometry", PktWriter.StableIds("loop_geometry"))
        .Single(file => file.Name.EndsWith(".xaml")).Bytes).TrimStart('\uFEFF');
    var loopActivity = System.Xml.Linq.XDocument.Parse(loopXaml).Descendants().Single(element => element.Name.LocalName == "CreateLoop");
    Equal("Loop1", loopActivity.Attribute("LoopNumber")?.Value);
    Equal("2", loopActivity.Attribute("LoopDRepetition")?.Value);
    var reverseLinkOrder = GraphEditor.SetField(loopGraph, "loop", "Links", "L1,L0");
    Equal(30.0, Executor.Run(reverseLinkOrder).Points.Single(point => point.Name == "P5").Y);
    string reverseLoopXaml = System.Text.Encoding.UTF8.GetString(PktWriter.Files(reverseLinkOrder, "loop_geometry", PktWriter.StableIds("loop_geometry"))
        .Single(file => file.Name.EndsWith(".xaml")).Bytes).TrimStart('\uFEFF');
    var reverseLoopActivity = System.Xml.Linq.XDocument.Parse(reverseLoopXaml).Descendants().Single(element => element.Name.LocalName == "CreateLoop");
    Equal("L0,L1", reverseLoopActivity.Attribute("Links")?.Value);
});
Test("Loop Geometry stops at extrapolated surfaces and accepts multiple link inputs", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Dx = "10", Next = "P3" },
        new PointNode { Id = "P3", From = "P2", Dy = "10", Next = "L0" },
        new LinkNode { Id = "L0", Start = "P1", End = "P2", Next = "L1" },
        new LinkNode { Id = "L1", Start = "P2", End = "P3", Next = "loop" },
        new LoopGeometryNode
        {
            Id = "loop", LinkId = "L2", LoopNumber = "Loop1", LoopRepetition = "2",
            SurfaceTarget = "Ground", StartPointName = "P4", EndPointName = "P5"
        }) with
    {
        Targets = new() { "Ground" },
        TargetParameters = new() { new TargetParameter("Ground", TargetParameterType.Surface) }
    };
    graph = GraphEditor.ConnectData(graph, "L1", "loop", "Links", PointNode.LinkOutputPin);
    graph = GraphEditor.ConnectData(graph, "L0", "loop", "Links", PointNode.LinkOutputPin);
    var loopNode = graph.Nodes.OfType<LoopGeometryNode>().Single();
    Equal(2, loopNode.DataInputConnections!["Links"].Count);
    Equal("Links", string.Join(",", GraphEditor.LinkInputSlots(loopNode)));
    graph = GraphJson.Load(GraphJson.Save(graph));

    Equal(0, GraphValidator.Validate(graph).Count);
    var result = Executor.Run(graph, targets: new Dictionary<string, Target>
    {
        ["Ground"] = new(SurfaceVertices: [new SurfaceVertex(Guid.NewGuid(), -10, 25), new SurfaceVertex(Guid.NewGuid(), 10, 25)])
    });
    Equal(0, result.ExecutionIssues.Count);
    Equal(20.0, result.Points.Single(point => point.Name == "P5").Y);
    var beforeTarget = Executor.Run(graph, targets: new Dictionary<string, Target>
    {
        ["Ground"] = new(SurfaceVertices: [new SurfaceVertex(Guid.NewGuid(), -10, 100), new SurfaceVertex(Guid.NewGuid(), 10, 100)])
    });
    Equal(30.0, beforeTarget.Points.Single(point => point.Name == "P5").Y);
    Equal(0, PktWriter.Check(graph, "loop_geometry").Count);
    string loopXaml = System.Text.Encoding.UTF8.GetString(PktWriter.Files(graph, "loop_geometry", PktWriter.StableIds("loop_geometry"))
        .Single(file => file.Name.EndsWith(".xaml")).Bytes).TrimStart('\uFEFF');
    var loopActivity = System.Xml.Linq.XDocument.Parse(loopXaml).Descendants().Single(element => element.Name.LocalName == "CreateLoop");
    Equal("L0,L1", loopActivity.Attribute("Links")?.Value);
    var disconnected = GraphEditor.DisconnectDataConnection(graph, "loop", "Links", "L0", PointNode.LinkOutputPin);
    Equal(1, disconnected.Nodes.OfType<LoopGeometryNode>().Single().DataInputConnections!["Links"].Count);
});
Test("Loop Geometry exposes its repeated links and last point", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Dx = "10", Next = "L0" },
        new LinkNode { Id = "L0", Start = "P1", End = "P2", Next = "loop1" },
        new LoopGeometryNode
        {
            Id = "loop1", LinkId = "L1", LoopNumber = "Loop1", LoopRepetition = "3",
            Links = "L0", StartPointName = "P3", EndPointName = "P4", Next = "loop2"
        },
        new LoopGeometryNode
        {
            Id = "loop2", LinkId = "L2", LoopNumber = "Loop2", LoopRepetition = "1",
            StartPointName = "P5", EndPointName = "P6", Next = "P7"
        },
        new PointNode { Id = "P7", From = "Origin", Dx = "1" });
    graph = GraphEditor.ConnectData(graph, "loop1", "loop2", "Links", LoopGeometryNode.LinksOutputPin);
    graph = GraphEditor.ConnectData(graph, "loop1", "P7", "From", LoopGeometryNode.LastPointOutputPin);

    Equal(0, GraphValidator.Validate(graph).Count);
    Equal(LoopGeometryNode.LinksOutputPin,
        graph.Nodes.OfType<LoopGeometryNode>().Single(node => node.Id == "loop2").DataInputConnections!["Links"][0].OutputPort);
    var result = Executor.Run(graph);
    Equal(0, result.ExecutionIssues.Count);
    Equal(5, result.LinkIds.Count);
    Equal(3, result.LoopOutputLinkIds["loop1"].Count);
    Equal(1, result.LoopOutputLinkIds["loop2"].Count);
    Equal(41.0, result.Points.Single(point => point.Name == "P7").X);
    Equal(0, PktWriter.Check(graph, "loop_outputs").Count);
});
Test("Loop Geometry uses the input's final polyline point when the target blocks the first repeat", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Dx = "10", Next = "P3" },
        new PointNode { Id = "P3", From = "P2", Dy = "10", Next = "L0" },
        new LinkNode { Id = "L0", Start = "P1", End = "P2", Next = "L1" },
        new LinkNode { Id = "L1", Start = "P2", End = "P3", Next = "loop" },
        new LoopGeometryNode
        {
            Id = "loop", LinkId = "L2", LoopNumber = "Loop1", LoopRepetition = "3", Links = "L0,L1",
            SurfaceTarget = "Ground", StartPointName = "P4", EndPointName = "P5", Next = "P6"
        },
        new PointNode { Id = "P6", Dx = "1" }) with
    {
        Targets = new() { "Ground" },
        TargetParameters = new() { new TargetParameter("Ground", TargetParameterType.Surface) }
    };
    graph = GraphEditor.ConnectData(graph, "loop", "P6", "From", LoopGeometryNode.LastPointOutputPin);

    var result = Executor.Run(graph, targets: new Dictionary<string, Target>
    {
        ["Ground"] = new(SurfaceVertices: [new SurfaceVertex(Guid.NewGuid(), -10, 15), new SurfaceVertex(Guid.NewGuid(), 30, 15)])
    });

    Equal(0, result.ExecutionIssues.Count);
    Equal(11.0, result.Points.Single(point => point.Name == "P6").X);
    Equal(0, result.LoopOutputLinkIds["loop"].Count);
    Equal(false, result.Points.Any(point => point.Name is "P4" or "P5"));
    Equal(false, result.LinkIds.Contains("L2", StringComparer.OrdinalIgnoreCase));
});
Test("Offset Geometry emits a separate connected link for every input and supports Shape", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Dx = "10", Next = "P3" },
        new PointNode { Id = "P3", From = "P2", Dy = "10", Next = "P4" },
        new PointNode { Id = "P4", From = "P3", Dx = "-10", Next = "L0" },
        new LinkNode { Id = "L0", Start = "P1", End = "P2", Next = "L1" },
        new LinkNode { Id = "L1", Start = "P2", End = "P3", Next = "L2" },
        new LinkNode { Id = "L2", Start = "P3", End = "P4", Next = "L3" },
        new LinkNode { Id = "L3", Start = "P4", End = "P1", Next = "offset" },
        new OffsetGeometryNode
        {
            Id = "offset", LinkId = "L4", Links = "L0,L1,L2,L3", OffsetDistance = "1",
            StartPointName = "P5", EndPointName = "P6", Next = "shape"
        },
        new ShapeNode { Id = "shape", Links = "" });
    graph = GraphEditor.ConnectData(graph, "offset", "shape", "Links", OffsetGeometryNode.LinksOutputPin);

    Equal(0, GraphValidator.Validate(graph).Count);
    var outputIds = GraphEditor.OffsetOutputLinkIds(graph, graph.Nodes.OfType<OffsetGeometryNode>().Single());
    Equal(4, outputIds.Count);
    var result = Executor.Run(graph);
    Equal(0, result.ExecutionIssues.Count);
    Equal(4, result.OffsetOutputLinkIds["offset"].Count);
    var offsetLinks = result.OffsetOutputLinkIds["offset"].Select(id => result.Links[result.LinkIds.IndexOf(id)]).ToList();
    Equal(4, offsetLinks.Count);
    for (int i = 0; i < offsetLinks.Count; i++)
        Equal(offsetLinks[i].End, offsetLinks[(i + 1) % offsetLinks.Count].Start);
    var outwardPoints = offsetLinks.SelectMany(link => new[] { link.Start, link.End })
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Select(name => result.Points.Single(point => point.Name == name)).ToList();
    Equal(-1.0, outwardPoints.Min(point => point.X));
    Equal(11.0, outwardPoints.Max(point => point.X));
    Equal(-1.0, outwardPoints.Min(point => point.Y));
    Equal(11.0, outwardPoints.Max(point => point.Y));
    Equal(4, result.Shapes.Single().Links.Count);
    Equal(0, PktWriter.Check(graph, "offset_shape").Count);

    var inwardGraph = graph with
    {
        Nodes = graph.Nodes.Select(node => node is OffsetGeometryNode offset
            ? offset with { OffsetDistance = "-1" }
            : node).ToList()
    };
    var inwardResult = Executor.Run(inwardGraph);
    var inwardLinkIds = inwardResult.OffsetOutputLinkIds["offset"];
    var inwardPoints = inwardLinkIds
        .SelectMany(id =>
        {
            Link link = inwardResult.Links[inwardResult.LinkIds.IndexOf(id)];
            return new[] { link.Start, link.End };
        })
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Select(name => inwardResult.Points.Single(point => point.Name == name)).ToList();
    Equal(1.0, inwardPoints.Min(point => point.X));
    Equal(9.0, inwardPoints.Max(point => point.X));
    Equal(1.0, inwardPoints.Min(point => point.Y));
    Equal(9.0, inwardPoints.Max(point => point.Y));

    var clockwiseGraph = graph with
    {
        Nodes = graph.Nodes.Select(node => node switch
        {
            PointNode { Id: "P2" } point => point with { Dx = "0", Dy = "10" },
            PointNode { Id: "P3" } point => point with { Dx = "10", Dy = "0" },
            PointNode { Id: "P4" } point => point with { Dx = "0", Dy = "-10" },
            _ => node
        }).ToList()
    };
    var clockwiseResult = Executor.Run(clockwiseGraph);
    var clockwisePoints = clockwiseResult.OffsetOutputLinkIds["offset"]
        .SelectMany(id =>
        {
            Link link = clockwiseResult.Links[clockwiseResult.LinkIds.IndexOf(id)];
            return new[] { link.Start, link.End };
        })
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Select(name => clockwiseResult.Points.Single(point => point.Name == name)).ToList();
    Equal(-1.0, clockwisePoints.Min(point => point.X));
    Equal(11.0, clockwisePoints.Max(point => point.X));
    Equal(-1.0, clockwisePoints.Min(point => point.Y));
    Equal(11.0, clockwisePoints.Max(point => point.Y));
});
Test("Offset Geometry keeps positive open offsets outside their enclosing boundary", () =>
{
    Graph MakeOpenOffset(string inputLinks) => Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Dx = "10", Next = "P3" },
        new PointNode { Id = "P3", From = "P2", Dy = "10", Next = "P4" },
        new PointNode { Id = "P4", From = "P3", Dx = "-10", Next = "L0" },
        new LinkNode { Id = "L0", Start = "P1", End = "P2", Next = "L1" },
        new LinkNode { Id = "L1", Start = "P2", End = "P3", Next = "L2" },
        new LinkNode { Id = "L2", Start = "P3", End = "P4", Next = "L3" },
        new LinkNode { Id = "L3", Start = "P4", End = "P1", Next = "offset" },
        new OffsetGeometryNode
        {
            Id = "offset", LinkId = "L4", Links = inputLinks, OffsetDistance = "1",
            StartPointName = "P5", EndPointName = "P6"
        });

    void AssertOutside(string inputLinks, double minX, double maxX, double minY, double maxY)
    {
        var result = Executor.Run(MakeOpenOffset(inputLinks));
        Equal(0, result.ExecutionIssues.Count);
        var outputPoints = result.OffsetOutputLinkIds["offset"]
            .SelectMany(id =>
            {
                Link link = result.Links[result.LinkIds.IndexOf(id)];
                return new[] { link.Start, link.End };
            })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => result.Points.Single(point => point.Name == name)).ToList();
        Equal(minX, outputPoints.Min(point => point.X));
        Equal(maxX, outputPoints.Max(point => point.X));
        Equal(minY, outputPoints.Min(point => point.Y));
        Equal(maxY, outputPoints.Max(point => point.Y));
    }

    AssertOutside("L0,L1", 0, 11, -1, 10);
    AssertOutside("L0,L3", -1, 10, -1, 10);
});
Test("Shape area picking selects the smallest contour and only direct deductions", () =>
{
    var points = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase)
    {
        ["O1"] = new Point("O1", 0, 0, null),
        ["O2"] = new Point("O2", 10, 0, null),
        ["O3"] = new Point("O3", 10, 10, null),
        ["O4"] = new Point("O4", 0, 10, null),
        ["M1"] = new Point("M1", 2, 2, null),
        ["M2"] = new Point("M2", 8, 2, null),
        ["M3"] = new Point("M3", 8, 8, null),
        ["M4"] = new Point("M4", 2, 8, null),
        ["I1"] = new Point("I1", 4, 4, null),
        ["I2"] = new Point("I2", 6, 4, null),
        ["I3"] = new Point("I3", 6, 6, null),
        ["I4"] = new Point("I4", 4, 6, null),
        ["D1"] = new Point("D1", 0, 0, null),
        ["D2"] = new Point("D2", 10, 0, null),
        ["D3"] = new Point("D3", 10, 10, null),
        ["D4"] = new Point("D4", 0, 10, null)
    };
    var links = new List<(string Id, Link Link)>
    {
        ("O1L", new Link("O1", "O2", "")), ("O2L", new Link("O2", "O3", "")),
        ("O3L", new Link("O3", "O4", "")), ("O4L", new Link("O4", "O1", "")),
        ("M1L", new Link("M1", "M2", "")), ("M2L", new Link("M2", "M3", "")),
        ("M3L", new Link("M3", "M4", "")), ("M4L", new Link("M4", "M1", "")),
        ("I1L", new Link("I1", "I2", "")), ("I2L", new Link("I2", "I3", "")),
        ("I3L", new Link("I3", "I4", "")), ("I4L", new Link("I4", "I1", "")),
        ("D1L", new Link("D1", "D2", "")), ("D2L", new Link("D2", "D3", "")),
        ("D3L", new Link("D3", "D4", "")), ("D4L", new Link("D4", "D1", ""))
    };

    var closedBoundaries = ShapeAreaPicker.FindClosedBoundaries(links, points);
    Equal(3, closedBoundaries.Count);
    var center = ShapeAreaPicker.PickBoundary(links, points, 5, 5);
    Equal(ShapeAreaPicker.PickStatus.Found, center.Status);
    Equal(true, center.LinkIds.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(["I1L", "I2L", "I3L", "I4L"]));
    var outerRing = ShapeAreaPicker.PickBoundary(links, points, 1, 1);
    Equal(true, outerRing.LinkIds.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(
        ["O1L", "O2L", "O3L", "O4L", "M1L", "M2L", "M3L", "M4L"]));
    Equal(ShapeAreaPicker.PickStatus.PointOutside, ShapeAreaPicker.PickBoundary(links, points, 12, 12).Status);
    var openLinks = links.Take(2).ToList();
    Equal(ShapeAreaPicker.PickStatus.NoClosedArea, ShapeAreaPicker.PickBoundary(openLinks, points, 5, 5).Status);
});
Test("Shape area picking identifies intersecting contours for face selection", () =>
{
    var points = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase)
    {
        ["A1"] = new Point("A1", 0, 0, null), ["A2"] = new Point("A2", 6, 0, null),
        ["A3"] = new Point("A3", 6, 6, null), ["A4"] = new Point("A4", 0, 6, null),
        ["B1"] = new Point("B1", 4, 4, null), ["B2"] = new Point("B2", 10, 4, null),
        ["B3"] = new Point("B3", 10, 10, null), ["B4"] = new Point("B4", 4, 10, null)
    };
    var links = new List<(string Id, Link Link)>
    {
        ("A1L", new Link("A1", "A2", "")), ("A2L", new Link("A2", "A3", "")),
        ("A3L", new Link("A3", "A4", "")), ("A4L", new Link("A4", "A1", "")),
        ("B1L", new Link("B1", "B2", "")), ("B2L", new Link("B2", "B3", "")),
        ("B3L", new Link("B3", "B4", "")), ("B4L", new Link("B4", "B1", ""))
    };

    var boundaries = ShapeAreaPicker.FindClosedBoundaries(links, points);
    Equal(2, boundaries.Count);
    Equal(true, ShapeAreaPicker.HasIntersectingBoundaries(boundaries));
});
Test("Shape area picking keeps a closed contour when a dangling link shares its vertex", () =>
{
    var points = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase)
    {
        ["A"] = new Point("A", 0, 0, null), ["B"] = new Point("B", 10, 0, null),
        ["C"] = new Point("C", 10, 10, null), ["D"] = new Point("D", 0, 10, null),
        ["E"] = new Point("E", -5, 0, null)
    };
    var links = new List<(string Id, Link Link)>
    {
        ("AB", new Link("A", "B", "")), ("BC", new Link("B", "C", "")),
        ("CD", new Link("C", "D", "")), ("DA", new Link("D", "A", "")),
        ("AE", new Link("A", "E", ""))
    };

    var pick = ShapeAreaPicker.PickBoundary(links, points, 5, 5);
    Equal(ShapeAreaPicker.PickStatus.Found, pick.Status);
    Equal(true, pick.LinkIds.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(["AB", "BC", "CD", "DA"]));
});
Test("Daylight Rounding validates, previews, and exports as a native SAC activity", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Dy = "10", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Dx = "10", Dy = "-10", Next = "L0" },
        new LinkNode { Id = "L0", Start = "P1", End = "P2", Next = "round" },
        new DaylightRoundingNode
        {
            Id = "round", LinkId = "L1", DaylightLink = "L0", SurfaceTarget = "Ground",
            StartPointName = "P3", EndPointName = "P4", Tessellation = "4", Next = "P5"
        },
        new PointNode { Id = "P5", From = "P3", Dx = "1" }) with
    {
        Targets = new() { "Ground" },
        TargetParameters = new()
        {
            new TargetParameter("Ground", TargetParameterType.Surface)
            {
                SurfaceVertices = [new SurfaceVertex(Guid.NewGuid(), -10, 0), new SurfaceVertex(Guid.NewGuid(), 20, 0)]
            }
        }
    };
    graph = GraphEditor.ConnectData(graph, "L0", "round", "DaylightLink", PointNode.LinkOutputPin);

    string serialized = GraphJson.Save(graph);
    var loaded = GraphJson.Load(serialized);
    Equal(true, loaded.Nodes.OfType<DaylightRoundingNode>().Any());
    Equal(true, loaded.Nodes.OfType<DaylightRoundingNode>().Single().DataInputs?.ContainsKey("DaylightLink"));
    Equal(0, GraphValidator.Validate(loaded).Count);
    Equal(true, GraphEditor.IntersectionLinkOptions(loaded, "round").Contains("L0"));
    Equal(true, GraphEditor.PointReferenceOptions(loaded, "P5").Contains("P3"));

    var result = Executor.Run(loaded, targets: new Dictionary<string, Target>
    {
        ["Ground"] = new(SurfaceVertices: [new SurfaceVertex(Guid.NewGuid(), -10, 0), new SurfaceVertex(Guid.NewGuid(), 20, 0)])
    });
    Equal(0, result.ExecutionIssues.Count);
    Equal(true, result.Points.Any(point => point.Name == "P3"));
    Equal(true, result.Points.Any(point => point.Name == "P4"));
    Equal(true, result.Points.Any(point => point.Name == "P5"));
    Point radiusEnd = result.Points.Single(point => point.Name == "P4");
    double radiusTangent = radiusEnd.X - 10;
    double actualRadius = radiusTangent / Math.Tan(Math.PI / 8);
    if (Math.Abs(actualRadius - 3) > 1e-10)
        throw new Exception($"By Radius produced radius {actualRadius} instead of 3");

    var byLengthGraph = GraphEditor.SetField(loaded, "round", "RoundBy", "By Length");
    var byLengthResult = Executor.Run(byLengthGraph, targets: new Dictionary<string, Target>
    {
        ["Ground"] = new(SurfaceVertices: [new SurfaceVertex(Guid.NewGuid(), -10, 0), new SurfaceVertex(Guid.NewGuid(), 20, 0)])
    });
    Point lengthEnd = byLengthResult.Points.Single(point => point.Name == "P4");
    double lengthRadius = (lengthEnd.X - 10) / Math.Tan(Math.PI / 8);
    double actualArcLength = lengthRadius * Math.PI / 4;
    if (Math.Abs(actualArcLength - 3) > 1e-10)
        throw new Exception($"By Length produced arc length {actualArcLength} instead of 3");

    Link rounded = result.Links[result.LinkIds.IndexOf("L1")];
    Equal(true, rounded.IsCurve);
    Equal(3, rounded.PathPoints!.Count);
    Equal("L1", result.LinkIds.Single(linkId => linkId == "L1"));

    Equal(0, PktWriter.Check(loaded, "daylight_rounding").Count);
    string xaml = System.Text.Encoding.UTF8.GetString(PktWriter.Files(loaded, "daylight_rounding", PktWriter.StableIds("daylight_rounding"))
        .Single(file => file.Name.EndsWith(".xaml")).Bytes).TrimStart('\uFEFF');
    var document = System.Xml.Linq.XDocument.Parse(xaml);
    var activity = document.Descendants().Single(element => element.Name.LocalName == "RoundDayLightActivity");
    Equal("L0", activity.Attribute("DayLightLink")?.Value);
    Equal("L1", activity.Attribute("LinkNumber")?.Value);
    Equal("P3", activity.Attribute("StartPointName")?.Value);
    Equal("P4", activity.Attribute("EndPointName")?.Value);
    Equal("ArcRounding", activity.Attribute("RoundOption")?.Value);
    Equal("ByRadius", activity.Descendants().Single(element => element.Name.LocalName == "InArgument" &&
        element.Attribute(System.Xml.Linq.XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))?.Value == "RoundBy").Value);

    var parabolic = GraphEditor.SetField(GraphEditor.SetField(loaded, "round", "RoundOption", "Parabolic Rounding"),
        "round", "RoundBy", "By Length");
    string parabolicXaml = System.Text.Encoding.UTF8.GetString(PktWriter.Files(parabolic, "daylight_rounding_parabolic",
        PktWriter.StableIds("daylight_rounding_parabolic")).Single(file => file.Name.EndsWith(".xaml")).Bytes).TrimStart('\uFEFF');
    var parabolicActivity = System.Xml.Linq.XDocument.Parse(parabolicXaml).Descendants()
        .Single(element => element.Name.LocalName == "RoundDayLightActivity");
    Equal("ParabolicRounding", parabolicActivity.Attribute("RoundOption")?.Value);
    Equal("ByLength", parabolicActivity.Descendants().Single(element => element.Name.LocalName == "InArgument" &&
        element.Attribute(System.Xml.Linq.XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))?.Value == "RoundBy").Value);

    var invalid = Executor.Run(loaded);
    Equal(true, invalid.ExecutionIssues.Any(issue => issue.NodeId == "round"));
    Equal(false, invalid.LinkIds.Contains("L1"));
    Equal(false, invalid.Points.Any(point => point.Name is "P3" or "P4" or "P5"));
});
Test("Daylight Rounding follows the outward surface segment at a profile vertex", () =>
{
    var profile = new List<SurfaceVertex>
    {
        new SurfaceVertex(Guid.NewGuid(), -1, 0),
        new SurfaceVertex(Guid.NewGuid(), 0, 0),
        new SurfaceVertex(Guid.NewGuid(), 100, 10)
    };
    var graph = Make("P1",
        new PointNode { Id = "P1", Dx = "-10", Dy = "10", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Dx = "10", Dy = "-10", Next = "L0" },
        new LinkNode { Id = "L0", Start = "P1", End = "P2", Next = "round" },
        new DaylightRoundingNode
        {
            Id = "round", LinkId = "L1", DaylightLink = "L0", SurfaceTarget = "Ground",
            RoundBy = "By Length", RoundParameter = "0.1", Tessellation = "4",
            StartPointName = "P3", EndPointName = "P4"
        }) with
    {
        Targets = new() { "Ground" },
        TargetParameters = new() { new TargetParameter("Ground", TargetParameterType.Surface) { SurfaceVertices = profile } }
    };
    var result = Executor.Run(graph, targets: new Dictionary<string, Target> { ["Ground"] = new(SurfaceVertices: profile) });
    Point roundedEnd = result.Points.Single(point => point.Name == "P4");
    if (Math.Abs(roundedEnd.Y - roundedEnd.X * 0.1) > 1e-10)
        throw new Exception($"rounded endpoint ({roundedEnd.X}, {roundedEnd.Y}) is not on the target profile");
});
Test("Daylight Rounding does not overshoot the next surface-profile vertex", () =>
{
    var profile = new List<SurfaceVertex>
    {
        new(Guid.NewGuid(), -10, 0), new(Guid.NewGuid(), 0, 0),
        new(Guid.NewGuid(), 1, 1), new(Guid.NewGuid(), 20, 1)
    };
    var graph = Make("P1",
        new PointNode { Id = "P1", Dx = "-10", Dy = "10", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Dx = "10.9", Dy = "-9.1", Next = "L0" },
        new LinkNode { Id = "L0", Start = "P1", End = "P2", Next = "round" },
        new DaylightRoundingNode
        {
            Id = "round", LinkId = "L1", DaylightLink = "L0", SurfaceTarget = "Ground",
            RoundBy = "By Length", RoundParameter = "3", Tessellation = "4",
            StartPointName = "P3", EndPointName = "P4"
        }) with
    {
        Targets = new() { "Ground" },
        TargetParameters = new() { new TargetParameter("Ground", TargetParameterType.Surface) { SurfaceVertices = profile } }
    };
    var result = Executor.Run(graph, targets: new Dictionary<string, Target> { ["Ground"] = new(SurfaceVertices: profile) });
    Point roundedEnd = result.Points.Single(point => point.Name == "P4");
    double expectedElevation = roundedEnd.X < 1 ? roundedEnd.X : 1;
    if (Math.Abs(roundedEnd.Y - expectedElevation) > 1e-10)
        throw new Exception($"rounded endpoint ({roundedEnd.X}, {roundedEnd.Y}) overshot the target profile");
});
Test("Daylight Rounding preserves arc length when the target segment is short", () =>
{
    var profile = new List<SurfaceVertex>
    {
        new(Guid.NewGuid(), -10, -1), new(Guid.NewGuid(), 0, 0),
        new(Guid.NewGuid(), 0.6, 0.65), new(Guid.NewGuid(), 10, 0.65)
    };
    var graph = Make("P1",
        new PointNode { Id = "P1", Dx = "-5", Dy = "2.5", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Dx = "5", Dy = "-2.5", Next = "L0" },
        new LinkNode { Id = "L0", Start = "P1", End = "P2", Next = "round" },
        new DaylightRoundingNode
        {
            Id = "round", LinkId = "L1", DaylightLink = "L0", SurfaceTarget = "Ground",
            RoundBy = "By Length", RoundParameter = "3", Tessellation = "8",
            StartPointName = "P3", EndPointName = "P4"
        }) with
    {
        Targets = new() { "Ground" },
        TargetParameters = new() { new TargetParameter("Ground", TargetParameterType.Surface) { SurfaceVertices = profile } }
    };

    var result = Executor.Run(graph, targets: new Dictionary<string, Target>
    {
        ["Ground"] = new(SurfaceVertices: profile)
    });
    Equal(0, result.ExecutionIssues.Count);
    Point start = result.Points.Single(point => point.Name == "P3");
    Point end = result.Points.Single(point => point.Name == "P4");
    if (Math.Abs(start.Y + start.X * 0.5) > 1e-9 || start.X >= 0)
        throw new Exception("rounded start is not on the daylight link before the surface intersection");
    if (Math.Abs(end.Y - 0.65) > 1e-9 || end.X < 0.6)
        throw new Exception("rounded endpoint is not on the target profile");

    Link rounded = result.Links[result.LinkIds.IndexOf("L1")];
    Point through = rounded.PathPoints![0];
    static double Distance(Point a, Point b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
    static double CircleRadius(Point first, Point through, Point last)
    {
        double chord = Distance(first, last);
        double sideA = Distance(through, first);
        double sideB = Distance(last, through);
        double twiceArea = Math.Abs((through.X - first.X) * (last.Y - first.Y) -
            (through.Y - first.Y) * (last.X - first.X));
        return sideA * sideB * chord / (2 * twiceArea);
    }
    double radius = CircleRadius(start, through, end);
    double chord = Distance(start, end);
    double arcLength = radius * 2 * Math.Asin(chord / (2 * radius));
    if (Math.Abs(arcLength - 3) > 1e-8)
        throw new Exception($"By Length produced arc length {arcLength} instead of 3");

    var byRadiusGraph = GraphEditor.SetField(graph, "round", "RoundBy", "By Radius");
    var byRadiusResult = Executor.Run(byRadiusGraph, targets: new Dictionary<string, Target>
    {
        ["Ground"] = new(SurfaceVertices: profile)
    });
    Equal(0, byRadiusResult.ExecutionIssues.Count);
    Point radiusStart = byRadiusResult.Points.Single(point => point.Name == "P3");
    Point radiusEnd = byRadiusResult.Points.Single(point => point.Name == "P4");
    Link radiusLink = byRadiusResult.Links[byRadiusResult.LinkIds.IndexOf("L1")];
    double preservedRadius = CircleRadius(radiusStart, radiusLink.PathPoints![0], radiusEnd);
    if (Math.Abs(preservedRadius - 3) > 1e-8)
        throw new Exception($"By Radius produced radius {preservedRadius} instead of 3");
});
Test("auxiliary geometry round-trips and stays out of output geometry", () =>
{
    var graph = Make("origin",
        new PointNode { Id = "origin", Next = "auxPoint" },
        new AuxiliaryPointNode { Id = "auxPoint", From = "origin", Dx = "2", AddLink = true, Next = "auxLink" },
        new AuxiliaryLinkNode { Id = "auxLink", Start = "origin", End = "auxPoint", Next = "point" },
        new PointNode { Id = "point", From = "auxPoint", Dx = "1" });
    var legacyJson = System.Text.Json.Nodes.JsonNode.Parse(GraphJson.Save(graph))!.AsObject();
    var nodes = legacyJson["nodes"]!.AsArray();
    nodes[1]!.AsObject()["code"] = "legacy";
    nodes[1]!.AsObject()["linkCode"] = "legacy";
    nodes[2]!.AsObject()["code"] = "legacy";
    var loaded = GraphJson.Load(legacyJson.ToJsonString());
    Equal(true, loaded.Nodes[1] is AuxiliaryPointNode);
    Equal(true, loaded.Nodes[2] is AuxiliaryLinkNode);
    Equal(null, ((AuxiliaryPointNode)loaded.Nodes[1]).Code);
    Equal(null, ((AuxiliaryPointNode)loaded.Nodes[1]).LinkCode);
    Equal(null, ((AuxiliaryLinkNode)loaded.Nodes[2]).Code);
    Equal(false, GraphEditor.Fields(loaded.Nodes[1]).Any(field => field.Name is "Code" or "LinkCode"));
    Equal(true, GraphEditor.Fields(loaded.Nodes[1]).Any(field => field.Name == "AddLink" && field.Value == "True"));
    Equal(false, GraphEditor.Fields(loaded.Nodes[2]).Any(field => field.Name == "Code"));
    Throws<ArgumentException>(() => GraphEditor.SetField(loaded, "auxPoint", "Code", "test"));
    Throws<ArgumentException>(() => GraphEditor.SetField(loaded, "auxLink", "Code", "test"));
    string saved = GraphJson.Save(loaded);
    Equal(false, saved.Contains("\"code\"", StringComparison.OrdinalIgnoreCase));
    Equal(false, saved.Contains("\"linkCode\"", StringComparison.OrdinalIgnoreCase));
    Equal(0, GraphValidator.Validate(loaded).Count);

    var result = Executor.Run(loaded);
    Equal(2, result.Points.Count);
    Equal(1, result.AuxiliaryPoints.Count);
    Equal(null, result.AuxiliaryPoints.Single().Code);
    Equal(0, result.Links.Count);
    Equal(2, result.AuxiliaryLinks.Count);
    Equal("AL1,AL2", string.Join(",", result.AuxiliaryLinkIds));
    Equal("", result.AuxiliaryLinks[0].Start);
    Equal("auxPoint", result.AuxiliaryLinks[0].End);
    Equal(true, result.AuxiliaryLinks.All(link => link.Code == ""));
    Equal(DataType.Element, GraphEditor.OutputType(loaded.Nodes[1], PointNode.LinkOutputPin));
    Equal(3.0, result.Points.Single(point => point.Name == "point").X);
    Equal("auxiliary links cannot be used by a shape",
        GraphEditor.ShapeProblem(loaded, new ShapeNode { Id = "shape", Links = "auxLink" }));
    Equal("auxiliary links cannot be used by a shape",
        GraphEditor.ShapeProblem(loaded, new ShapeNode { Id = "shape", Links = "AL1" }));
    Equal("AL3", GraphEditor.NewId(loaded, "AL"));
    Equal(0, PktWriter.Check(loaded, "auxiliary_test").Count);
});
Test("new auxiliary node types round-trip without legacy codes", () =>
{
    var graph = Make("curve",
        new AuxiliaryCurveNode { Id = "curve" },
        new AuxiliarySurfaceLinkNode { Id = "surface" },
        new AuxiliaryIntersectionNode { Id = "intersection" },
        new AuxiliaryMarkPointNode { Id = "mark" });
    var document = System.Text.Json.Nodes.JsonNode.Parse(GraphJson.Save(graph))!.AsObject();
    foreach (var node in document["nodes"]!.AsArray().OfType<System.Text.Json.Nodes.JsonObject>())
    {
        node["code"] = "legacy";
        node["linkCode"] = "legacy";
        node["linkId"] = "legacy";
    }
    var loaded = GraphJson.Load(document.ToJsonString());
    Equal(true, loaded.Nodes[0] is AuxiliaryCurveNode);
    Equal(true, loaded.Nodes[1] is AuxiliarySurfaceLinkNode);
    Equal(true, loaded.Nodes[2] is AuxiliaryIntersectionNode);
    Equal(true, loaded.Nodes[3] is AuxiliaryMarkPointNode);
    Equal(false, loaded.Nodes.Any(node => GraphEditor.Fields(node).Any(field => field.Name is "Code" or "LinkCode")));
    string saved = GraphJson.Save(loaded);
    Equal(false, saved.Contains("\"code\"", StringComparison.OrdinalIgnoreCase));
    Equal(false, saved.Contains("\"linkCode\"", StringComparison.OrdinalIgnoreCase));
});
Test("surface-link endpoints use the next AP names and migrate generated legacy names", () =>
{
    var graph = Make("AP1", new AuxiliaryPointNode { Id = "AP1" });
    Equal(("AP2", "AP3"), GraphEditor.NewSurfaceLinkPointNames(graph));
    var legacy = Make("AP1",
        new AuxiliaryPointNode { Id = "AP1", Next = "ASL1" },
        new AuxiliarySurfaceLinkNode { Id = "ASL1", StartPointName = "ASL1_S", EndPointName = "ASL1_E" });
    var loaded = GraphJson.Load(GraphJson.Save(legacy));
    var surfaceLink = (AuxiliarySurfaceLinkNode)loaded.Nodes[1];
    Equal("AP2", surfaceLink.StartPointName);
    Equal("AP3", surfaceLink.EndPointName);
});
Test("advanced geometry nodes round-trip with their codes", () =>
{
    var graph = Make("intersection",
        new IntersectionPointNode { Id = "intersection", Code = "IP_CODE" },
        new SurfaceLinkNode { Id = "surface", StartPointName = "P1", EndPointName = "P2", Code = "SL_CODE", StartPointCode = "START", EndPointCode = "END" },
        new CurveNode { Id = "curve", StartPoint = "intersection", EndPoint = "P1", Code = "CURVE_CODE", PointCode = "CURVE_POINT" });
    var loaded = GraphJson.Load(GraphJson.Save(graph));
    Equal(true, loaded.Nodes[0] is IntersectionPointNode);
    Equal(true, loaded.Nodes[1] is SurfaceLinkNode);
    Equal(true, loaded.Nodes[2] is CurveNode);
    Equal("P3", ((IntersectionPointNode)loaded.Nodes[0]).PointId);
    Equal("P3", ((CurveNode)loaded.Nodes[2]).StartPoint);
    Equal("IP_CODE", ((IntersectionPointNode)loaded.Nodes[0]).Code);
    Equal("SL_CODE", ((SurfaceLinkNode)loaded.Nodes[1]).Code);
    Equal("START", ((SurfaceLinkNode)loaded.Nodes[1]).StartPointCode);
    Equal("CURVE_CODE", ((CurveNode)loaded.Nodes[2]).Code);
    Equal("L1", ((SurfaceLinkNode)loaded.Nodes[1]).LinkId);
    Equal("L2", ((CurveNode)loaded.Nodes[2]).LinkId);
    Equal(true, GraphEditor.Fields(loaded.Nodes[0]).Any(field => field.Name == "Code"));
    Equal(true, GraphEditor.Fields(loaded.Nodes[1]).Any(field => field.Name == "Code"));
    Equal(true, GraphEditor.Fields(loaded.Nodes[2]).Any(field => field.Name is "Code" or "PointCode"));
    Equal(("P3", "P4"), GraphEditor.NewSurfaceLinkPointNames(Make("P1", new PointNode { Id = "P1" }, new PointNode { Id = "P2" }), "P"));
});
Test("pkt exports auxiliary and advanced geometry with canonical output ids", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", Dx = "1", Next = "L1" },
        new LinkNode { Id = "L1", Start = "P1", End = "P2", Next = "P3" },
        new PointNode { Id = "P3", From = "P1", Next = "P4" },
        new PointNode { Id = "P4", From = "P3", Dx = "1", Next = "L2" },
        new LinkNode { Id = "L2", Start = "P3", End = "P4", Next = "intersection" },
        new IntersectionPointNode { Id = "intersection", PointId = "P5", Link1 = "L1", Link2 = "L2", Code = "IP", Next = "AP1" },
        new AuxiliaryPointNode { Id = "AP1", From = "P1", AddLink = true, Next = "auxLink" },
        new AuxiliaryLinkNode { Id = "auxLink", Start = "AP1", End = "P2", Next = "auxSurface" },
        new AuxiliarySurfaceLinkNode
        {
            Id = "auxSurface", SurfaceTarget = "Ground", StartPointName = "AP2", EndPointName = "AP3", Next = "auxCurve"
        },
        new AuxiliaryCurveNode
        {
            Id = "auxCurve", CreationType = "Arc: General", StartPoint = "AP2", CenterPoint = "AP1", EndPoint = "AP3", Next = "surface"
        },
        new SurfaceLinkNode
        {
            Id = "surface", SurfaceTarget = "Ground", StartPointName = "P6", EndPointName = "P7", Code = "STRIP", Next = "curve"
        },
        new CurveNode
        {
            Id = "curve", CreationType = "Arc: General", StartPoint = "P6", CenterPoint = "P1", EndPoint = "P7", Code = "CURVE", Next = "auxIntersection"
        },
        new AuxiliaryIntersectionNode { Id = "auxIntersection", PointId = "AP4", Link1 = "L1", Link2 = "L2", Next = "linkSlope" },
        new IntersectionPointNode
        {
            Id = "linkSlope", PointId = "P8", IntersectionType = "Intersection: Link and Point Slope", Link = "L1", Point = "P1",
            IntersectionSlope = "0.05", Next = "twoSlopes"
        },
        new IntersectionPointNode
        {
            Id = "twoSlopes", PointId = "P9", IntersectionType = "Intersection: Two Point Slopes", Point1 = "P1", Slope1 = "0.01",
            Point2 = "P2", Slope2 = "0.02", Next = "threePointCurve"
        },
        new CurveNode
        {
            Id = "threePointCurve", LinkId = "L5", CreationType = "Arc: Three Points", StartPoint = "P1", ArcPoint = "P2", EndPoint = "P3",
            Next = "parabola"
        },
        new CurveNode
        {
            Id = "parabola", LinkId = "L6", CreationType = "Parabola: General", StartPoint = "P1", EndPoint = "P2", MidOrdinate = "1"
        }) with
    {
        Targets = new() { "Ground" },
        TargetParameters = new()
        {
            new TargetParameter("Ground", TargetParameterType.Surface)
            {
                SurfaceVertices = [new SurfaceVertex(Guid.NewGuid(), 0, 0), new SurfaceVertex(Guid.NewGuid(), 1, 0)]
            }
        }
    };
    graph = GraphEditor.ConnectData(graph, "L1", "intersection", "Link1");
    graph = GraphEditor.ConnectData(graph, "AP1", "auxLink", "Start", PointNode.PointOutputPin);
    graph = GraphEditor.ConnectData(graph, "P1", "curve", "CenterPoint", PointNode.PointOutputPin);
    Equal(0, PktWriter.Check(graph, "geometry_export").Count);
    string xaml = System.Text.Encoding.UTF8.GetString(PktWriter.Files(graph, "geometry_export", PktWriter.StableIds("geometry_export"))
        .Single(file => file.Name.EndsWith(".xaml")).Bytes).TrimStart('\uFEFF');
    var document = System.Xml.Linq.XDocument.Parse(xaml);
    System.Xml.Linq.XElement Activity(string name, string attribute, string value) => document.Descendants().Single(element =>
        element.Name.LocalName == name && element.Attribute(attribute)?.Value == value);
    Equal("AL1", Activity("CreateAuxPoint", "PointNumber", "AP1").Attribute("AutoLinkGeometryName")?.Value);
    Equal("AL2", Activity("CreateAuxLink", "LinkNumber", "AL2").Attribute("LinkNumber")?.Value);
    Equal("AL3", Activity("StripSurfaceAuxActivity", "LinkNumber", "AL3").Attribute("LinkNumber")?.Value);
    Equal("AL4", Activity("CreateAuxCurve", "LinkNumber", "AL4").Attribute("LinkNumber")?.Value);
    Equal("AP4", Activity("AuxIntersection", "PointNumber", "AP4").Attribute("PointNumber")?.Value);
    Equal("P5", Activity("LinkIntersection", "PointNumber", "P5").Attribute("PointNumber")?.Value);
    Equal("L3", Activity("StripSurfaceActivity", "LinkNumber", "L3").Attribute("LinkNumber")?.Value);
    Equal("L4", Activity("CreateCurve", "LinkNumber", "L4").Attribute("LinkNumber")?.Value);
    Equal("IntersectionLinkPointSlope", Activity("LinkIntersection", "PointNumber", "P8").Attribute("CreationType")?.Value);
    Equal("IntersectionTwoPointsSlope", Activity("LinkIntersection", "PointNumber", "P9").Attribute("CreationType")?.Value);
    Equal("Arc3Points", Activity("CreateCurve", "LinkNumber", "L5").Attribute("CreationType")?.Value);
    Equal("ParabolaGeneral", Activity("CreateCurve", "LinkNumber", "L6").Attribute("CreationType")?.Value);
    Equal("L1", document.Descendants().First(element => element.Name.LocalName == "InArgument" &&
        element.Attribute(System.Xml.Linq.XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))?.Value == "FirstLink1").Value);
});
Test("auxiliary special-point outputs use AP identities", () =>
{
    var graph = GraphEditor.EnsureGeneratedPointIds(Make("AI1",
        new AuxiliaryIntersectionNode { Id = "AI1", Next = "AMP1" },
        new AuxiliaryMarkPointNode { Id = "AMP1" }));
    Equal("AP1", ((AuxiliaryIntersectionNode)graph.Nodes[0]).PointId);
    Equal("AP2", ((AuxiliaryMarkPointNode)graph.Nodes[1]).PointId);
});
Test("link and point choices follow the active execution branch", () =>
{
    var graph = Make("P2",
        new PointNode { Id = "P2", From = "Origin", LinkCode = "Datum", LinkId = "L3", Next = "branch" },
        new BranchNode { Id = "branch", Condition = "1", Then = "P3", Else = "P4", Next = "IP1" },
        new PointNode { Id = "P3", From = "P2", LinkCode = "Datum", LinkId = "L6", Next = "P5" },
        new PointNode { Id = "P5", From = "P3", LinkCode = "Datum", LinkId = "L7", Next = "L1" },
        new LinkNode { Id = "L1", Start = "P5", End = "P2", Next = "IP1" },
        new PointNode { Id = "P4", From = "P2", LinkCode = "Datum", LinkId = "L4", Next = "P6" },
        new PointNode { Id = "P6", From = "P4", LinkCode = "Datum", LinkId = "L5", Next = "L2" },
        new LinkNode { Id = "L2", Start = "P6", End = "P2", Next = "IP1" },
        new IntersectionPointNode { Id = "IP1" });
    IReadOnlyList<TraceStep> Trace(params string[] ids) => ids.Select(id => new TraceStep(id, new Dictionary<string, double>())).ToList();
    IReadOnlyList<string> trueLinks = GraphEditor.IntersectionLinkOptions(graph, "IP1", Trace("P2", "branch", "P3", "P5", "L1", "IP1"));
    IReadOnlyList<string> falseLinks = GraphEditor.IntersectionLinkOptions(graph, "IP1", Trace("P2", "branch", "P4", "P6", "L2", "IP1"));
    Equal("L3,L6,L7,L1", string.Join(",", trueLinks));
    Equal("L3,L4,L5,L2", string.Join(",", falseLinks));
    Equal("Origin,P2,P3,P5", string.Join(",", GraphEditor.PointReferenceOptions(graph, "IP1", Trace("P2", "branch", "P3", "P5", "L1", "IP1"))));
    Equal("Origin,P2,P4,P6", string.Join(",", GraphEditor.PointReferenceOptions(graph, "IP1", Trace("P2", "branch", "P4", "P6", "L2", "IP1"))));

    var intersectionGraph = GraphEditor.EnsureGeneratedPointIds(Make("P1",
        new PointNode { Id = "P1", Next = "IP1" },
        new IntersectionPointNode { Id = "IP1", Next = "CR1" },
        new CurveNode { Id = "CR1" }));
    Equal("Origin,P1,P2", string.Join(",", GraphEditor.PointReferenceOptions(intersectionGraph, "CR1",
        Trace("P1", "IP1", "CR1"))));
});
Test("failed preview keeps the trace needed for upstream point choices", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Next = "CR1" },
        new CurveNode { Id = "CR1" });
    try
    {
        Executor.Run(graph);
        throw new Exception("expected the incomplete curve to fail");
    }
    catch (GraphException ex)
    {
        Equal("P1,CR1", string.Join(",", ex.PartialResult!.Trace.Select(step => step.NodeId)));
        Equal("Origin,P1", string.Join(",", GraphEditor.PointReferenceOptions(graph, "CR1", ex.PartialResult.Trace)));
    }
});
Test("legacy generated links migrate to canonical L identities", () =>
{
    var graph = Make("P12",
        new PointNode { Id = "P12", From = "Origin", LinkCode = "Datum", Next = "SL1" },
        new SurfaceLinkNode { Id = "SL1", StartPointName = "P1", EndPointName = "P2", Next = "CR1" },
        new CurveNode { Id = "CR1" });
    var loaded = GraphJson.Load(GraphJson.Save(graph));
    Equal("L1", ((PointNode)loaded.Nodes[0]).LinkId);
    Equal("L2", ((SurfaceLinkNode)loaded.Nodes[1]).LinkId);
    Equal("L3", ((CurveNode)loaded.Nodes[2]).LinkId);
});
Test("advanced intersection, surface link, and curve create coded normal geometry", () =>
{
    var graph = Make("A",
        new PointNode { Id = "A", Next = "B" },
        new PointNode { Id = "B", Dx = "2", Dy = "2", Next = "C" },
        new PointNode { Id = "C", Dy = "2", Next = "D" },
        new PointNode { Id = "D", From = "C", Dx = "2", Dy = "-2", Next = "L1" },
        new LinkNode { Id = "L1", Start = "A", End = "B", Next = "L2" },
        new LinkNode { Id = "L2", Start = "C", End = "D", Next = "intersection" },
        new IntersectionPointNode { Id = "intersection", Link1 = "L1", Link2 = "L2", Code = "IP" , Next = "surface" },
        new SurfaceLinkNode
        {
            Id = "surface", LinkId = "L3", SurfaceTarget = "Ground", StartX = "0", EndX = "2", Depth = "1",
            StartPointName = "surfaceStart", EndPointName = "surfaceEnd", StartPointCode = "SP", EndPointCode = "EP",
            Code = "SL", Next = "H1"
        },
        new PointNode { Id = "H1", Dx = "0.5", Dy = "11", Next = "H2" },
        new PointNode { Id = "H2", From = "H1", Dx = "1", Next = "profileLine" },
        new LinkNode { Id = "profileLine", Start = "H1", End = "H2", Next = "surfaceIntersection" },
        new IntersectionPointNode { Id = "surfaceIntersection", Link1 = "L3", Link2 = "profileLine", Code = "SI", Next = "curve" },
        new CurveNode
        {
            Id = "curve", LinkId = "L4", CreationType = "Parabola: General", StartPoint = "surfaceStart", EndPoint = "surfaceEnd",
            ArcTessellation = "2", MidOrdinate = "1", PointCode = "CP", Code = "CR"
        }) with
    {
        Targets = new() { "Ground" },
        TargetParameters = new()
        {
            new TargetParameter("Ground", TargetParameterType.Surface)
            {
                SurfaceVertices = [new SurfaceVertex(Guid.NewGuid(), 0, 10), new SurfaceVertex(Guid.NewGuid(), 1, 12), new SurfaceVertex(Guid.NewGuid(), 2, 10)]
            }
        }
    };
    Equal(0, GraphValidator.Validate(graph).Count);
    var result = Executor.Run(graph, targets: new Dictionary<string, Target>
    {
        ["Ground"] = new(SurfaceVertices: [new SurfaceVertex(Guid.NewGuid(), 0, 10), new SurfaceVertex(Guid.NewGuid(), 1, 12), new SurfaceVertex(Guid.NewGuid(), 2, 10)])
    });
    Point intersectionPoint = result.Points.Single(point => point.Code == "IP");
    Equal("P1", intersectionPoint.Name);
    Equal(1.0, intersectionPoint.X);
    Equal("SP,EP", string.Join(',', result.Points.Where(point => point.Name is "surfaceStart" or "surfaceEnd").Select(point => point.Code)));
    Link surface = result.Links[result.LinkIds.IndexOf("L3")];
    Equal("SL", surface.Code);
    Equal(1, surface.PathPoints!.Count);
    Point surfaceIntersection = result.Points.Single(point => point.Code == "SI");
    Equal("P2", surfaceIntersection.Name);
    Equal(1.0, surfaceIntersection.X);
    Equal(11.0, surfaceIntersection.Y);
    Equal("SI", surfaceIntersection.Code);
    Equal(false, result.Points.Any(point => point.Code == "CP"));
    Equal("L4", result.LinkIds.Single(linkId => linkId == "L4"));
    Equal("CR", result.Links[result.LinkIds.IndexOf("L4")].Code);
    Equal("L1", GraphEditor.SetPointLinkEnabled(Make("P1", new PointNode { Id = "P1", From = "Origin" }), "P1", true)
        .Nodes.OfType<PointNode>().Single().LinkId);
});
Test("failed advanced intersection reports invalidity without drawing a coded point", () =>
{
    var graph = Make("A",
        new PointNode { Id = "A", Next = "B" },
        new PointNode { Id = "B", Dx = "1", Dy = "1", Next = "C" },
        new PointNode { Id = "C", Dy = "3", Next = "D" },
        new PointNode { Id = "D", From = "C", Dx = "1", Next = "L1" },
        new LinkNode { Id = "L1", Start = "A", End = "B", Next = "L2" },
        new LinkNode { Id = "L2", Start = "C", End = "D", Next = "intersection" },
        new IntersectionPointNode { Id = "intersection", Link1 = "L1", Link2 = "L2", Code = "FAILED" });
    var result = Executor.Run(graph);
    Equal(false, result.Points.Any(point => point.Code == "FAILED"));
    Equal(1, result.ExecutionIssues.Count);
});
Test("auxiliary curve tessellates into code-free construction links", () =>
{
    var graph = Make("start",
        new PointNode { Id = "start", Dx = "1", Next = "end" },
        new PointNode { Id = "end", Dx = "0", Dy = "1", Next = "center" },
        new PointNode { Id = "center", Next = "curve" },
        new AuxiliaryCurveNode { Id = "curve", StartPoint = "start", CenterPoint = "center", EndPoint = "end", ArcTessellation = "4" });
    var loaded = GraphJson.Load(GraphJson.Save(graph));
    Equal(true, loaded.Nodes.Single(node => node.Id == "curve") is AuxiliaryCurveNode);
    Equal(false, GraphEditor.Fields(loaded.Nodes.Single(node => node.Id == "curve")).Any(field => field.Name is "Code" or "LinkCode"));
    Equal(0, GraphValidator.Validate(loaded).Count);
    var result = Executor.Run(loaded);
    Equal(1, result.AuxiliaryLinks.Count);
    Equal(0, result.AuxiliaryPoints.Count);
    Equal(0, result.Links.Count);
    Equal(true, result.AuxiliaryLinks.All(link => link.Code == ""));
    Equal("AL1", result.AuxiliaryLinkIds.Single());
    Equal(3, result.AuxiliaryLinks.Single().PathPoints!.Count);
});
Test("auxiliary curve supports three-point arcs and parabolas", () =>
{
    var arc = Make("start",
        new PointNode { Id = "start", Dx = "1", Next = "through" },
        new PointNode { Id = "through", Dy = "1", Next = "end" },
        new PointNode { Id = "end", Dx = "-1", Next = "curve" },
        new AuxiliaryCurveNode
        {
            Id = "curve", CreationType = "Arc: Three Points", StartPoint = "start", ArcPoint = "through", EndPoint = "end", ArcTessellation = "4"
        });
    Equal(0, GraphValidator.Validate(arc).Count);
    var arcResult = Executor.Run(arc);
    Equal(1, arcResult.AuxiliaryLinks.Count);
    Equal("AL1", arcResult.AuxiliaryLinkIds.Single());
    Equal(3, arcResult.AuxiliaryLinks.Single().PathPoints!.Count);
    Equal(true, arcResult.AuxiliaryLinks.Single().PathPoints!.All(point => !point.Name.StartsWith("P", StringComparison.OrdinalIgnoreCase)));

    var parabola = Make("start",
        new PointNode { Id = "start", Next = "end" },
        new PointNode { Id = "end", Dx = "2", Next = "curve" },
        new AuxiliaryCurveNode
        {
            Id = "curve", CreationType = "Parabola: General", StartPoint = "start", EndPoint = "end", ArcTessellation = "2", MidOrdinate = "1"
        });
    Equal(0, GraphValidator.Validate(parabola).Count);
    var parabolaResult = Executor.Run(parabola);
    Equal(0, parabolaResult.AuxiliaryPoints.Count);
    Equal(1, parabolaResult.AuxiliaryLinks.Single().PathPoints!.Count);
});
Test("auxiliary surface link follows target elevations and exposes its endpoints", () =>
{
    var graph = Make("AP1",
        new AuxiliaryPointNode { Id = "AP1", From = "Origin", AddLink = true, Next = "surfaceLink" },
        new AuxiliarySurfaceLinkNode
        {
            Id = "surfaceLink", SurfaceTarget = "Ground", StartX = "1", EndX = "2", Depth = "1",
            StartPointName = "surfaceStart", EndPointName = "surfaceEnd", Next = "afterSurface"
        },
        new PointNode { Id = "afterSurface", From = "surfaceStart", Dx = "1", Next = "H1" },
        new PointNode { Id = "H1", Dx = "1", Dy = "14", Next = "H2" },
        new PointNode { Id = "H2", Dx = "2", Dy = "14", Next = "profileLine" },
        new LinkNode { Id = "profileLine", Start = "H1", End = "H2", Next = "H3" },
        new PointNode { Id = "H3", Dx = "1.6", Dy = "14.5", Next = "H4" },
        new PointNode { Id = "H4", Dx = "1.9", Dy = "14.5", Next = "profileLine2" },
        new LinkNode { Id = "profileLine2", Start = "H3", End = "H4", Next = "profileIntersection" },
        new AuxiliaryIntersectionNode { Id = "profileIntersection", Link1 = "AL2", Link2 = "profileLine", Next = "profileIntersection2" },
        new AuxiliaryIntersectionNode { Id = "profileIntersection2", Link1 = "AL2", Link2 = "profileLine2" }) with
    {
        Targets = new() { "Ground" },
        TargetParameters = new()
        {
            new TargetParameter("Ground", TargetParameterType.Surface)
            {
                SurfaceVertices = [new SurfaceVertex(Guid.NewGuid(), 0, 10), new SurfaceVertex(Guid.NewGuid(), 1.5, 16), new SurfaceVertex(Guid.NewGuid(), 2, 14)]
            }
        }
    };
    Equal(0, GraphValidator.Validate(graph).Count);
    Equal("AL3", GraphEditor.NewId(graph, "AL"));
    var result = Executor.Run(graph, targets: new Dictionary<string, Target>
    {
        ["Ground"] = new(SurfaceVertices: [new SurfaceVertex(Guid.NewGuid(), 0, 10), new SurfaceVertex(Guid.NewGuid(), 1.5, 16), new SurfaceVertex(Guid.NewGuid(), 2, 14)])
    });
    Equal(2, result.AuxiliaryLinks.Count);
    Equal("AL1,AL2", string.Join(",", result.AuxiliaryLinkIds));
    Equal(5, result.AuxiliaryPoints.Count);
    Equal(1, result.AuxiliaryLinkPoints.Count);
    Equal("surfaceStart", result.AuxiliaryLinks[1].Start);
    Equal("surfaceEnd", result.AuxiliaryLinks[1].End);
    Equal(result.AuxiliaryLinkPoints.Single().Name, result.AuxiliaryLinks[1].PathPoints!.Single().Name);
    Equal(13.0, result.AuxiliaryPoints.Single(point => point.Name == "surfaceStart").Y);
    Equal(13.0, result.AuxiliaryPoints.Single(point => point.Name == "surfaceEnd").Y);
    Equal(15.0, result.AuxiliaryLinkPoints.Single().Y);
    Equal(2.0, result.Points.Single(point => point.Name == "afterSurface").X);
    Equal(false, result.AuxiliaryPoints.Any(point => point.Name.Contains("profile_", StringComparison.Ordinal)));
    Equal(1.25, result.AuxiliaryPoints.Single(point => point.Name == "AP2").X);
    Equal(14.0, result.AuxiliaryPoints.Single(point => point.Name == "AP2").Y);
    Equal(1.625, result.AuxiliaryPoints.Single(point => point.Name == "AP3").X);
    Equal(14.5, result.AuxiliaryPoints.Single(point => point.Name == "AP3").Y);
    Equal(2, result.Links.Count);
});
Test("auxiliary point Add Link is selectable as its generated AL link", () =>
{
    var graph = Make("A",
        new PointNode { Id = "A", Next = "AP1" },
        new AuxiliaryPointNode { Id = "AP1", From = "A", Dx = "2", Dy = "2", AddLink = true, Next = "C" },
        new PointNode { Id = "C", Dy = "2", Next = "D" },
        new PointNode { Id = "D", From = "C", Dx = "2", Dy = "-2", Next = "L2" },
        new LinkNode { Id = "L2", Start = "C", End = "D", Next = "intersection" },
        new AuxiliaryIntersectionNode { Id = "intersection", Link1 = "AL1", Link2 = "L2" });
    Equal(0, GraphValidator.Validate(graph).Count);
    var result = Executor.Run(graph);
    Equal("AL1", result.AuxiliaryLinkIds.Single());
    Point intersection = result.AuxiliaryPoints.Single(point => point.X == 1 && point.Y == 1);
    Equal("AP2", intersection.Name);
    Equal(1.0, intersection.X);
    Equal(1.0, intersection.Y);
});
Test("failed auxiliary intersection reports invalidity and stops downstream geometry", () =>
{
    var graph = Make("A",
        new PointNode { Id = "A", Next = "B" },
        new PointNode { Id = "B", Dx = "1", Dy = "1", Next = "C" },
        new PointNode { Id = "C", Dy = "3", Next = "D" },
        new PointNode { Id = "D", From = "C", Dx = "1", Next = "L1" },
        new LinkNode { Id = "L1", Start = "A", End = "B", Next = "L2" },
        new LinkNode { Id = "L2", Start = "C", End = "D", Next = "intersection" },
        new AuxiliaryIntersectionNode { Id = "intersection", Link1 = "L1", Link2 = "L2", Next = "branch" },
        new PropertyNode { Id = "validity", Property = "IsValid", DataInputs = new() { ["Element"] = "intersection" } },
        new BranchNode { Id = "branch", Condition = "0", Then = "validPath", Else = "afterFailure" },
        new PointNode { Id = "validPath", From = "intersection", Dx = "1" },
        new PointNode { Id = "afterFailure", From = "intersection", Dx = "2" });
    graph = GraphEditor.ConnectData(graph, "validity", "branch", "Condition", "data:Value");
    Equal(0, GraphValidator.Validate(graph).Count);

    var result = Executor.Run(graph);
    Equal(false, result.AuxiliaryPoints.Any(point => point.Name == "AP1"));
    Equal("intersection", result.ExecutionIssues.Single().NodeId);
    Equal(false, result.Points.Any(point => point.Name == "afterFailure"));
    Equal(false, result.Points.Any(point => point.Name == "validPath"));
});
Test("auxiliary intersection finds the crossing of two links", () =>
{
    var graph = Make("A",
        new PointNode { Id = "A", Next = "B" },
        new PointNode { Id = "B", Dx = "2", Dy = "2", Next = "C" },
        new PointNode { Id = "C", Dy = "2", Next = "D" },
        new PointNode { Id = "D", From = "C", Dx = "2", Dy = "-2", Next = "L1" },
        new LinkNode { Id = "L1", Start = "A", End = "B", Next = "L2" },
        new LinkNode { Id = "L2", Start = "C", End = "D", Next = "intersection" },
        new AuxiliaryIntersectionNode { Id = "intersection", Link1 = "L1", Link2 = "L2" });
    Equal(0, GraphValidator.Validate(graph).Count);
    var result = Executor.Run(graph);
    Equal(1, result.AuxiliaryPoints.Count);
    Equal("AP1", result.AuxiliaryPoints[0].Name);
    Equal(1.0, result.AuxiliaryPoints[0].X);
    Equal(1.0, result.AuxiliaryPoints[0].Y);
    Equal(2, result.Links.Count);
    Equal(false, GraphEditor.Fields(graph.Nodes.Last()).Any(field => field.Name is "Code" or "LinkCode"));
});
Test("auxiliary intersection supports a link and point slope", () =>
{
    var graph = Make("A",
        new PointNode { Id = "A", Next = "B" },
        new PointNode { Id = "B", Dx = "2", Next = "C" },
        new PointNode { Id = "C", Dx = "1", Dy = "-1", Next = "L" },
        new LinkNode { Id = "L", Start = "A", End = "B", Next = "intersection" },
        new AuxiliaryIntersectionNode
        {
            Id = "intersection", IntersectionType = "Intersection: Link and Point Slope", Link = "L", Point = "C", IntersectionSlope = "1"
        });
    Equal(0, GraphValidator.Validate(graph).Count);
    var point = Executor.Run(graph).AuxiliaryPoints.Single();
    Equal("AP1", point.Name);
    Equal(2.0, point.X);
    Equal(0.0, point.Y);
});
Test("intersection reverse slope mirrors the ray across the selected point's vertical", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", Dx = "-2", Next = "P3" },
        new PointNode { Id = "P3", From = "P2", Dy = "4", Next = "L1" },
        new LinkNode { Id = "L1", Start = "P2", End = "P3", Next = "intersection" },
        new IntersectionPointNode
        {
            Id = "intersection", PointId = "P4", IntersectionType = "Intersection: Link and Point Slope",
            Link = "L1", Point = "P1", IntersectionSlope = "1", ReverseSlope = true
        });
    Equal(0, GraphValidator.Validate(graph).Count);

    Point intersection = Executor.Run(graph).Points.Single(point => point.Name == "P4");
    Equal(-2.0, intersection.X);
    Equal(2.0, intersection.Y);
});
Test("auxiliary intersection reverse slope mirrors the ray across the selected point's vertical", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", Dx = "-2", Next = "P3" },
        new PointNode { Id = "P3", From = "P2", Dy = "4", Next = "L1" },
        new LinkNode { Id = "L1", Start = "P2", End = "P3", Next = "intersection" },
        new AuxiliaryIntersectionNode
        {
            Id = "intersection", IntersectionType = "Intersection: Link and Point Slope",
            Link = "L1", Point = "P1", IntersectionSlope = "1", ReverseSlope = true
        });
    Equal(0, GraphValidator.Validate(graph).Count);

    Point intersection = Executor.Run(graph).AuxiliaryPoints.Single();
    Equal(-2.0, intersection.X);
    Equal(2.0, intersection.Y);
});
Test("profile link extension applies only at the polyline endpoints", () =>
{
    var profile = new List<SurfaceVertex>
    {
        new(Guid.NewGuid(), -3, 0),
        new(Guid.NewGuid(), 0, -1),
        new(Guid.NewGuid(), 3, 2)
    };
    var graph = Make("P1",
        new PointNode { Id = "P1", Next = "profileLink" },
        new SurfaceLinkNode
        {
            Id = "profileLink", LinkId = "L12", SurfaceTarget = "Ground", StartX = "-3", EndX = "3",
            Depth = "0", StartPointName = "P13", EndPointName = "P14", Next = "intersection"
        },
        new IntersectionPointNode
        {
            Id = "intersection", PointId = "P15", IntersectionType = "Intersection: Link and Point Slope",
            Link = "L12", Point = "P1", IntersectionSlope = "-1", ExtendLink = true
        }) with
    {
        Targets = ["Ground"],
        TargetParameters =
        [
            new TargetParameter("Ground", TargetParameterType.Surface) { SurfaceVertices = profile }
        ]
    };
    Equal(0, GraphValidator.Validate(graph).Count);

    var result = Executor.Run(graph, targets: new Dictionary<string, Target>
    {
        ["Ground"] = new(SurfaceVertices: profile)
    });
    Point intersection = result.Points.Single(point => point.Name == "P15");
    Equal(0.5, intersection.X);
    Equal(-0.5, intersection.Y);
});
Test("auxiliary intersection supports two point slopes", () =>
{
    var graph = Make("A",
        new PointNode { Id = "A", Next = "B" },
        new PointNode { Id = "B", Dx = "2", Dy = "2", Next = "intersection" },
        new AuxiliaryIntersectionNode
        {
            Id = "intersection", IntersectionType = "Intersection: Two Point Slopes", Point1 = "A", Slope1 = "1",
            Point2 = "B", Slope2 = "-1"
        });
    Equal(0, GraphValidator.Validate(graph).Count);
    var point = Executor.Run(graph).AuxiliaryPoints.Single();
    Equal("AP1", point.Name);
    Equal(2.0, point.X);
    Equal(2.0, point.Y);
});
Test("auxiliary mark point offsets its source without entering final output", () =>
{
    var graph = Make("source",
        new PointNode { Id = "source", Dx = "2", Dy = "3", Next = "mark" },
        new AuxiliaryMarkPointNode { Id = "mark", MarkName = "SlopeMarker", From = "source", DeltaX = "0.5", DeltaY = "-1", Next = "after" },
        new PointNode { Id = "after", From = "mark", Dx = "1" });
    var loaded = GraphJson.Load(GraphJson.Save(graph));
    Equal(true, loaded.Nodes.Single(node => node.Id == "mark") is AuxiliaryMarkPointNode);
    Equal(false, GraphEditor.Fields(loaded.Nodes.Single(node => node.Id == "mark")).Any(field => field.Name is "Code" or "LinkCode"));
    Equal(0, GraphValidator.Validate(loaded).Count);
    var result = Executor.Run(loaded);
    Equal(1, result.AuxiliaryPoints.Count);
    Equal("AP1", result.AuxiliaryPoints[0].Name);
    Equal(2.5, result.AuxiliaryPoints[0].X);
    Equal(2.0, result.AuxiliaryPoints[0].Y);
    Equal("SlopeMarker", result.AuxiliaryPoints[0].MarkName);
    Equal(3.5, result.Points.Single(point => point.Name == "after").X);
});
Test("Side preserves a valid value and protects its metadata", () =>
{
    var graph = GraphEditor.EnsureSideParameter(Make("P1", new PointNode { Id = "P1" }) with
    {
        Parameters = new() { new Parameter("side", (int)SASide.Left) { Type = ParamType.Double } }
    });
    Equal("Side", graph.Parameters[0].Name);
    Equal((double)SASide.Left, graph.Parameters[0].Default);
    Equal((double)SASide.Right, GraphEditor.SetParameter(graph, "Side", "Side", (int)SASide.Right).Parameters[0].Default);
    Equal((double)SASide.Left, GraphJson.Load(GraphJson.Save(graph)).Parameters[0].Default);
    Throws<ArgumentException>(() => GraphEditor.AddParameter(graph, "side"));
    Throws<ArgumentException>(() => GraphEditor.RemoveParameter(graph, "Side"));
    Throws<ArgumentException>(() => GraphEditor.EditParameter(graph, "Side", parameter => parameter with { Type = ParamType.Double }));
});
Test("preview identifies points fixed by an active offset target", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", OffsetTarget = "Edge", Dx = "12", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Dx = "3" }) with
    {
        Targets = new() { "Edge" }
    };
    var result = Executor.Run(graph, targets: new Dictionary<string, Target> { ["Edge"] = new Target(Offset: 5) });
    Equal(5.0, result.Points.Single(point => point.Name == "P1").X);
    Equal(true, result.Points.Single(point => point.Name == "P1").IsOffsetTargeted);
    Equal(false, result.Points.Single(point => point.Name == "P2").IsOffsetTargeted);
});
Test("PKT exports Side with None default and Right/Left choices", () =>
{
    var files = PktWriter.Files(Make("P1", new PointNode { Id = "P1" }), "side_parameter", PktWriter.StableIds("side_parameter"));
    string atc = System.Text.Encoding.UTF8.GetString(files.Single(file => file.Name.EndsWith(".atc", StringComparison.OrdinalIgnoreCase)).Bytes);
    Equal(true, atc.Contains("<Side DataType=\"long\"", StringComparison.Ordinal));
    Equal(true, atc.Contains("<Side DataType=\"long\" TypeInfo=\"16\"", StringComparison.Ordinal));
    Equal(true, atc.Contains(">-1<Enum><Left DisplayName=\"Left\">1</Left><Right DisplayName=\"Right\">0</Right></Enum>", StringComparison.Ordinal));
    string xaml = System.Text.Encoding.UTF8.GetString(files.Single(file => file.Name.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)).Bytes);
    Equal(true, xaml.Contains("this:Subassembly.Side=\"[new EnumType(-1, &quot;None&quot;, &quot;Side&quot;)]\"", StringComparison.Ordinal));

    var leftGraph = GraphEditor.SetParameter(GraphEditor.EnsureSideParameter(Make("P1", new PointNode { Id = "P1" })),
        "Side", "Side", (int)SASide.Left);
    var leftFiles = PktWriter.Files(leftGraph, "side_parameter", PktWriter.StableIds("side_parameter"));
    string leftAtc = System.Text.Encoding.UTF8.GetString(leftFiles.Single(file => file.Name.EndsWith(".atc", StringComparison.OrdinalIgnoreCase)).Bytes);
    Equal(true, leftAtc.Contains(">1<Enum><Left DisplayName=\"Left\">1</Left><Right DisplayName=\"Right\">0</Right></Enum>", StringComparison.Ordinal));
    string leftXaml = System.Text.Encoding.UTF8.GetString(leftFiles.Single(file => file.Name.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)).Bytes);
    Equal(true, leftXaml.Contains("this:Subassembly.Side=\"[new EnumType(1, &quot;Left&quot;, &quot;Side&quot;)]\"", StringComparison.Ordinal));
});
Test("SAC parameter types retain their values and export with native types", () =>
{
    var graph = Make("p",
        new PointNode { Id = "p", Dx = "Ratio", Next = "branch" },
        new BranchNode { Id = "branch", Condition = "Enabled", Then = "yes", Else = "no" },
        new PointNode { Id = "yes", Dx = "1" },
        new PointNode { Id = "no", Dx = "2" }) with
    {
        Parameters =
        [
            new("Enabled", 1) { Type = ParamType.Boolean },
            new("Ratio", 2.5) { Type = ParamType.Slope },
            new("CrossSegment", 20) { Type = ParamType.Superelevation, Choices = ParamType.Superelevation.CreateChoices() },
            new("Axis", 30) { Type = ParamType.SuperelevationAxisOfRotation, Choices = ParamType.SuperelevationAxisOfRotation.CreateChoices() },
            new("Direction", 40) { Type = ParamType.SlopeDirection, Choices = ParamType.SlopeDirection.CreateChoices() },
            new("Pivot", 10) { Type = ParamType.PotentialPivot, Choices = ParamType.PotentialPivot.CreateChoices() }
        ]
    };

    Equal(0, GraphValidator.Validate(graph).Count);
    var result = Executor.Run(graph);
    Equal(0, result.ExecutionIssues.Count);
    Equal(2.5, result.Points.Single(point => point.Name == "p").X);
    Equal(true, result.Points.Any(point => point.Name == "yes"));
    Equal(false, result.Points.Any(point => point.Name == "no"));
    Equal(true, GraphEditor.CheckParameter(new Parameter("InvalidBoolean", 2) { Type = ParamType.Boolean }).Count > 0);
    Equal(true, GraphEditor.CheckParameter(new Parameter("InvalidEnum", 20)
        { Type = ParamType.Superelevation, Choices = [new("WrongChoice", 20)] }).Count > 0);
    Equal("LeftInsideLane,LeftInsideShoulder,LeftOutsideLane,LeftOutsideShoulder,RightInsideLane,RightInsideShoulder,RightOutsideLane,RightOutsideShoulder,None",
        string.Join(',', ParamType.Superelevation.CreateChoices()!.Select(choice => choice.Name)));
    Equal("Unsupported,Supported", string.Join(',', ParamType.SuperelevationAxisOfRotation.CreateChoices()!.Select(choice => choice.Name)));
    Equal("AwayFromCrown,TowardsCrown", string.Join(',', ParamType.SlopeDirection.CreateChoices()!.Select(choice => choice.Name)));
    Equal("Yes,No", string.Join(',', ParamType.PotentialPivot.CreateChoices()!.Select(choice => choice.Name)));

    var roundTrip = GraphJson.Load(GraphJson.Save(graph));
    Equal(ParamType.Slope, roundTrip.Parameters.Single(parameter => parameter.Name == "Ratio").Type);

    var files = PktWriter.Files(graph, "sac_parameter_types", PktWriter.StableIds("sac_parameter_types"));
    string atc = System.Text.Encoding.UTF8.GetString(files.Single(file => file.Name.EndsWith(".atc", StringComparison.OrdinalIgnoreCase)).Bytes);
    Equal(true, atc.Contains("<Enabled DataType=\"boolean\" TypeInfo=\"16\"", StringComparison.Ordinal));
    Equal(true, atc.Contains(">True</Enabled>", StringComparison.Ordinal));
    Equal(true, atc.Contains("<Ratio DataType=\"double\" TypeInfo=\"10\"", StringComparison.Ordinal));
    Equal(true, atc.Contains("<CrossSegment DataType=\"long\"", StringComparison.Ordinal));
    Equal(true, atc.Contains("<LeftInsideLane DisplayName=\"LeftInsideLane\">20</LeftInsideLane>", StringComparison.Ordinal));

    string xaml = System.Text.Encoding.UTF8.GetString(files.Single(file => file.Name.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)).Bytes);
    Equal(true, xaml.Contains("this:Subassembly.Enabled=\"True\"", StringComparison.Ordinal));
    Equal(true, xaml.Contains("this:Subassembly.Ratio=\"[new Slope(2.5)]\"", StringComparison.Ordinal));
    Equal(true, xaml.Contains("InArgument(x:Boolean)", StringComparison.Ordinal));
    Equal(true, xaml.Contains("InArgument(asw:Slope)", StringComparison.Ordinal));
    Equal(true, xaml.Contains("CDbl(Ratio)", StringComparison.Ordinal));
    Equal(true, xaml.Contains("If(Enabled, 1, 0)", StringComparison.Ordinal));
});
Test("Point Property feeds Math and Logic into a Branch", () =>
{
    var graph = Make("p1",
        new PointNode { Id = "p1", Dx = "0", Next = "p2" },
        new PointNode { Id = "p2", Dx = "2", Next = "branch" },
        new BranchNode { Id = "branch", Condition = "false", Then = "yes", Else = "no" },
        new PointNode { Id = "yes", Dx = "5" },
        new PointNode { Id = "no", Dx = "9" },
        new PropertyNode { Id = "property", DataInputs = new() { ["Element"] = "p2" }, Property = "X" },
        new MathNode { Id = "math", DataInputs = new() { ["A"] = "property" }, B = "4" },
        new LogicNode { Id = "logic", Operation = "Greater", DataInputs = new() { ["A"] = "math" }, B = "5" });
    graph = GraphEditor.ConnectData(graph, "logic", "branch", "Condition");
    var result = Executor.Run(graph);
    Equal(true, result.Points.Any(point => point.Name == "yes"));
    Equal(false, result.Points.Any(point => point.Name == "no"));
    Equal(0, GraphValidator.Validate(graph).Count);

    var loaded = GraphJson.Load(GraphJson.Save(graph));
    Equal(DataType.Number, GraphEditor.OutputType(loaded.Nodes.Single(node => node.Id == "math")));
    Equal(true, Executor.Run(loaded).Points.Any(point => point.Name == "yes"));
});
Test("Baseline node exposes SAC baseline properties to preview and PKT export", () =>
{
    var values = new BaselineValues(Station: 101.5, Elevation: 12.25, RegionStart: 90, RegionEnd: 120,
        Grade: -0.035, TurnDirection: 1);
    var properties = new (string Name, double Value)[]
    {
        ("Station", values.Station),
        ("Elevation", values.Elevation),
        ("RegionStart", values.RegionStart),
        ("RegionEnd", values.RegionEnd),
        ("Grade", values.Grade),
        ("TurnDirection", values.TurnDirection)
    };

    var nodes = new List<Node> { new BaselineNode { Id = "baseline" } };
    for (int i = 0; i <= properties.Length; i++)
    {
        string id = $"P{i}";
        nodes.Add(new PointNode
        {
            Id = id,
            From = i == 0 ? null : $"P{i - 1}",
            Next = i < properties.Length ? $"P{i + 1}" : null
        });
    }

    var graph = Make("P0", nodes.ToArray());
    for (int i = 0; i < properties.Length; i++)
        graph = GraphEditor.ConnectData(graph, "baseline", $"P{i + 1}", "Dx", BaselineNode.OutputPin(properties[i].Name));

    Equal(0, GraphEditor.Fields(graph.Nodes.Single(node => node.Id == "baseline")).Count);
    Equal(0, GraphValidator.Validate(graph).Count);
    foreach (var (name, value) in properties)
        Equal(DataType.Number, GraphEditor.OutputType(graph.Nodes.Single(node => node.Id == "baseline"), BaselineNode.OutputPin(name)));
    Equal(null, GraphEditor.OutputType(graph.Nodes.Single(node => node.Id == "baseline")));

    var preview = Executor.Run(graph, baseline: values);
    double expectedX = 0;
    for (int i = 0; i < properties.Length; i++)
    {
        expectedX += properties[i].Value;
        Equal(expectedX, preview.Points.Single(point => point.Name == $"P{i + 1}").X);
    }

    var loaded = GraphJson.Load(GraphJson.Save(graph));
    var loadedBaseline = (BaselineNode)loaded.Nodes.Single(node => node.Id == "baseline");
    Equal(null, loadedBaseline.Property);
    Equal(true, loaded.Nodes.OfType<PointNode>().Where(point => point.Id != "P0")
        .All(point => point.ValueInputPorts?.Count == 1));
    Equal(0, GraphValidator.Validate(loaded).Count);
    Equal(0, PktWriter.Check(loaded, "baseline_properties").Count);

    string xaml = System.Text.Encoding.UTF8.GetString(PktWriter.Files(loaded, "baseline_properties", PktWriter.StableIds("baseline_properties"))
        .Single(file => file.Name.EndsWith(".xaml")).Bytes);
    foreach (var (name, _) in properties)
        Equal(true, xaml.Contains($">[Baseline.{name}]</InArgument>", StringComparison.Ordinal));

    var legacyGraph = Make("Old1",
        new PointNode { Id = "Old1", Next = "Old2" },
        new PointNode { Id = "Old2", From = "Old1" },
        new BaselineNode { Id = "oldBaseline", Property = "Grade" });
    legacyGraph = GraphEditor.ConnectData(legacyGraph, "oldBaseline", "Old2", "Dx");
    Equal(values.Grade, Executor.Run(legacyGraph, baseline: values).Points.Single(point => point.Name == "Old2").X);
});
Test("SE node exposes all public superelevation outputs with typed preview and PKT expressions", () =>
{
    var values = new SuperelevationValues(
        HasLeftLI: true, HasLeftLO: false, HasLeftSI: true, HasLeftSO: false,
        HasRightLI: true, HasRightLO: false, HasRightSI: true, HasRightSO: false,
        LeftLI: 0.011, LeftLO: 0.022, LeftSI: 0.033, LeftSO: 0.044,
        RightLI: 0.055, RightLO: 0.066, RightSI: 0.077, RightSO: 0.088);
    var outputs = SENode.OutputProperties;
    Equal(16, outputs.Count);

    var nodes = new List<Node> { new SENode { Id = "se" } };
    for (int i = 0; i <= 8; i++)
        nodes.Add(new PointNode
        {
            Id = $"P{i}",
            From = i == 0 ? null : $"P{i - 1}",
            Next = i < 8 ? $"P{i + 1}" : "branch"
        });
    foreach (string id in new[] { "or0", "or1", "or2", "or3", "mergeLeft", "mergeRight", "allDefined" })
        nodes.Add(new LogicNode { Id = id, Operation = id is "mergeLeft" or "mergeRight" ? "Or" : id == "allDefined" ? "And" : "Or" });
    nodes.Add(new BranchNode { Id = "branch", Condition = "0", Then = "yes", Else = "no" });
    nodes.Add(new PointNode { Id = "yes" });
    nodes.Add(new PointNode { Id = "no" });

    var graph = Make("P0", nodes.ToArray());
    for (int i = 0; i < 8; i++)
        graph = GraphEditor.ConnectData(graph, "se", $"P{i + 1}", "Dx", SENode.OutputPin(outputs[i + 8].Name));
    for (int i = 0; i < 4; i++)
    {
        graph = GraphEditor.ConnectData(graph, "se", $"or{i}", "A", SENode.OutputPin(outputs[i * 2].Name));
        graph = GraphEditor.ConnectData(graph, "se", $"or{i}", "B", SENode.OutputPin(outputs[i * 2 + 1].Name));
    }
    graph = GraphEditor.ConnectData(graph, "or0", "mergeLeft", "A", "data:Value");
    graph = GraphEditor.ConnectData(graph, "or1", "mergeLeft", "B", "data:Value");
    graph = GraphEditor.ConnectData(graph, "or2", "mergeRight", "A", "data:Value");
    graph = GraphEditor.ConnectData(graph, "or3", "mergeRight", "B", "data:Value");
    graph = GraphEditor.ConnectData(graph, "mergeLeft", "allDefined", "A", "data:Value");
    graph = GraphEditor.ConnectData(graph, "mergeRight", "allDefined", "B", "data:Value");
    graph = GraphEditor.ConnectData(graph, "allDefined", "branch", "Condition", "data:Value");

    foreach (var (property, type) in outputs)
        Equal(type, GraphEditor.OutputType(graph.Nodes.Single(node => node.Id == "se"), SENode.OutputPin(property)));
    Equal(null, GraphEditor.OutputType(graph.Nodes.Single(node => node.Id == "se")));
    Equal(0, GraphValidator.Validate(graph).Count);

    var preview = Executor.Run(graph, superelevation: values);
    double expectedX = 0;
    for (int i = 0; i < 8; i++)
    {
        expectedX += outputs[i + 8].Name switch
        {
            "LeftLI" => values.LeftLI,
            "LeftLO" => values.LeftLO,
            "LeftSI" => values.LeftSI,
            "LeftSO" => values.LeftSO,
            "RightLI" => values.RightLI,
            "RightLO" => values.RightLO,
            "RightSI" => values.RightSI,
            _ => values.RightSO
        };
        Equal(expectedX, preview.Points.Single(point => point.Name == $"P{i + 1}").X);
    }
    Equal(true, preview.Points.Any(point => point.Name == "yes"));
    Equal(false, preview.Points.Any(point => point.Name == "no"));

    var loaded = GraphJson.Load(GraphJson.Save(graph));
    Equal(0, GraphValidator.Validate(loaded).Count);
    Equal(0, PktWriter.Check(loaded, "se_outputs").Count);
    string xaml = System.Text.Encoding.UTF8.GetString(PktWriter.Files(loaded, "se_outputs", PktWriter.StableIds("se_outputs"))
        .Single(file => file.Name.EndsWith(".xaml")).Bytes);
    foreach (var (property, _) in outputs)
        Equal(true, xaml.Contains($"SE.{property}", StringComparison.Ordinal));
});
Test("Cant node exposes all public Cant properties with typed preview and PKT expressions", () =>
{
    var values = new CantValues(PivotType: 2, LeftRailDeltaElevation: 0.12,
        RightRailDeltaElevation: -0.08, TrackWidth: 1.435, IsDefined: true);
    var outputs = CantNode.OutputProperties;
    Equal(5, outputs.Count);

    var graph = Make("P0",
        new PointNode { Id = "P0", Next = "P1" },
        new PointNode { Id = "P1", From = "P0", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Next = "P3" },
        new PointNode { Id = "P3", From = "P2", Next = "P4" },
        new PointNode { Id = "P4", From = "P3", Next = "branch" },
        new BranchNode { Id = "branch", Condition = "0", Then = "yes", Else = "no" },
        new PointNode { Id = "yes" },
        new PointNode { Id = "no" },
        new CantNode { Id = "cant" });
    for (int i = 0; i < 4; i++)
        graph = GraphEditor.ConnectData(graph, "cant", $"P{i + 1}", "Dx", CantNode.OutputPin(outputs[i].Name));
    graph = GraphEditor.ConnectData(graph, "cant", "branch", "Condition", CantNode.OutputPin("IsDefined"));

    foreach (var (property, type) in outputs)
        Equal(type, GraphEditor.OutputType(graph.Nodes.Single(node => node.Id == "cant"), CantNode.OutputPin(property)));
    Equal(null, GraphEditor.OutputType(graph.Nodes.Single(node => node.Id == "cant")));
    Equal(0, GraphValidator.Validate(graph).Count);

    var preview = Executor.Run(graph, cant: values);
    Equal((double)values.PivotType, preview.Points.Single(point => point.Name == "P1").X);
    Equal(values.PivotType + values.LeftRailDeltaElevation, preview.Points.Single(point => point.Name == "P2").X);
    Equal(values.PivotType + values.LeftRailDeltaElevation + values.RightRailDeltaElevation,
        preview.Points.Single(point => point.Name == "P3").X);
    Equal(values.PivotType + values.LeftRailDeltaElevation + values.RightRailDeltaElevation + values.TrackWidth,
        preview.Points.Single(point => point.Name == "P4").X);
    Equal(true, preview.Points.Any(point => point.Name == "yes"));
    Equal(false, preview.Points.Any(point => point.Name == "no"));

    var loaded = GraphJson.Load(GraphJson.Save(graph));
    Equal(true, loaded.Nodes.Single(node => node.Id == "cant") is CantNode);
    Equal(0, GraphValidator.Validate(loaded).Count);
    Equal(0, PktWriter.Check(loaded, "cant_properties").Count);
    string xaml = System.Text.Encoding.UTF8.GetString(PktWriter.Files(loaded, "cant_properties", PktWriter.StableIds("cant_properties"))
        .Single(file => file.Name.EndsWith(".xaml")).Bytes);
    foreach (var (property, _) in outputs)
        Equal(true, xaml.Contains($"Cant.{property}", StringComparison.Ordinal));
});
Test("Point properties expose coordinates, validity, ID, distance and slope", () =>
{
    var graph = Make("p1",
        new PointNode { Id = "p1", Next = "p2" },
        new PointNode { Id = "p2", From = "p1", Dx = "3", Dy = "4", Next = "branch" },
        new BranchNode { Id = "branch", Condition = "false", Then = "p3", Else = "no" },
        new PointNode { Id = "p3", From = "p2", Dx = "0", Next = "p4" },
        new PointNode { Id = "p4", From = "p3", Dx = "0" },
        new PointNode { Id = "no" },
        new PropertyNode { Id = "offset", Property = "Offset", DataInputs = new() { ["Element"] = "p2" } },
        new PropertyNode { Id = "elevation", Property = "Elevation", DataInputs = new() { ["Element"] = "p2" } },
        new PropertyNode { Id = "valid", Property = "IsValid", DataInputs = new() { ["Element"] = "p2" } },
        new PropertyNode { Id = "id", Property = "Id", DataInputs = new() { ["Element"] = "p2" } },
        new PropertyNode { Id = "distance", Property = "DistanceTo", DataInputs = new() { ["Element"] = "p2", ["OtherPoint"] = "p1" } },
        new PropertyNode { Id = "slope", Property = "SlopeTo", DataInputs = new() { ["Element"] = "p2", ["OtherPoint"] = "p1" } },
        new MathNode { Id = "sum", DataInputs = new() { ["A"] = "offset" }, B = "1" },
        new LogicNode { Id = "compare", Operation = "Greater", DataInputs = new() { ["A"] = "sum" }, B = "3" },
        new LogicNode { Id = "condition", Operation = "And", DataInputs = new() { ["A"] = "valid", ["B"] = "compare" } });
    graph = GraphEditor.ConnectData(graph, "elevation", "sum", "B");
    graph = GraphEditor.ConnectData(graph, "condition", "branch", "Condition");
    graph = GraphEditor.ConnectData(graph, "distance", "p3", "Dx");
    graph = GraphEditor.ConnectData(graph, "slope", "p4", "Dx");

    var result = Executor.Run(graph);
    Equal(8.0, result.Points.Single(point => point.Name == "p3").X);
    Equal(9.333333333333334, result.Points.Single(point => point.Name == "p4").X);
    Equal(true, GraphEditor.OutputType(graph.Nodes.Single(node => node.Id == "valid")) == DataType.Boolean);
    Equal(DataType.String, GraphEditor.OutputType(graph.Nodes.Single(node => node.Id == "id")));
    Equal(0, GraphValidator.Validate(graph).Count);
});
Test("typed property output rejects incompatible Math input", () =>
{
    var graph = Make("p1",
        new PointNode { Id = "p1", Code = "datum" },
        new PropertyNode { Id = "property", Property = "Code", DataInputs = new() { ["Element"] = "p1" } },
        new MathNode { Id = "math" });
    Equal(DataType.String, GraphEditor.OutputType(graph.Nodes.Single(node => node.Id == "property")));
    Throws<ArgumentException>(() => GraphEditor.ConnectData(graph, "property", "math", "A"));
});
Test("Boolean property flows through Logic into Branch", () =>
{
    var graph = Make("p1",
        new PointNode { Id = "p1", Code = "datum", Next = "branch" },
        new BranchNode { Id = "branch", Condition = "false", Then = "yes", Else = "no" },
        new PointNode { Id = "yes", Dx = "5" },
        new PointNode { Id = "no", Dx = "9" },
        new PropertyNode { Id = "property", Property = "HasCode", DataInputs = new() { ["Element"] = "p1" } },
        new LogicNode { Id = "logic", Operation = "And", DataInputs = new() { ["A"] = "property" }, B = "true" });
    graph = GraphEditor.ConnectData(graph, "logic", "branch", "Condition");
    var result = Executor.Run(graph);
    Equal(true, result.Points.Any(point => point.Name == "yes"));
    Equal(false, result.Points.Any(point => point.Name == "no"));
    Equal(0, GraphValidator.Validate(graph).Count);
});
Test("Link Property exposes its string and Boolean properties", () =>
{
    var graph = Make("p1",
        new PointNode { Id = "p1", Next = "p2" },
        new PointNode { Id = "p2", From = "p1", Next = "link" },
        new LinkNode { Id = "link", Start = "p1", End = "p2", Code = "Datum", Next = "branch" },
        new BranchNode { Id = "branch", Condition = "false", Then = "yes", Else = "no" },
        new PointNode { Id = "yes", Dx = "5" },
        new PointNode { Id = "no", Dx = "9" },
        new PropertyNode { Id = "property", Property = "HasCode", DataInputs = new() { ["Element"] = "link" } },
        new LogicNode { Id = "logic", Operation = "And", DataInputs = new() { ["A"] = "property" }, B = "true" });
    graph = GraphEditor.ConnectData(graph, "logic", "branch", "Condition");
    Equal(DataType.Boolean, GraphEditor.OutputType(graph.Nodes.Single(node => node.Id == "property")));
    var result = Executor.Run(graph);
    Equal(true, result.Points.Any(point => point.Name == "yes"));
    Equal(false, result.Points.Any(point => point.Name == "no"));
    Equal(0, GraphValidator.Validate(graph).Count);
});
Test("geometry point and link references accept typed socket connections", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", Dx = "4", Dy = "4", Next = "P3" },
        new PointNode { Id = "P3", Dx = "0", Dy = "4", Next = "P4" },
        new PointNode { Id = "P4", Dx = "4", Next = "L1" },
        new LinkNode { Id = "L1", Next = "L2" },
        new LinkNode { Id = "L2", Next = "intersection" },
        new AuxiliaryIntersectionNode { Id = "intersection", Next = "P5" },
        new PointNode { Id = "P5", Dx = "1", Next = "mark" },
        new AuxiliaryMarkPointNode { Id = "mark", DeltaX = "2", Next = "shape" },
        new ShapeNode { Id = "shape", Links = "L1" });
    graph = GraphEditor.ConnectData(graph, "P1", "P2", "From", PointNode.PointOutputPin);
    graph = GraphEditor.ConnectData(graph, "P1", "P3", "From", PointNode.PointOutputPin);
    graph = GraphEditor.ConnectData(graph, "P1", "P4", "From", PointNode.PointOutputPin);
    graph = GraphEditor.ConnectData(graph, "P1", "L1", "Start", PointNode.PointOutputPin);
    graph = GraphEditor.ConnectData(graph, "P2", "L1", "End", PointNode.PointOutputPin);
    graph = GraphEditor.ConnectData(graph, "P3", "L2", "Start", PointNode.PointOutputPin);
    graph = GraphEditor.ConnectData(graph, "P4", "L2", "End", PointNode.PointOutputPin);
    graph = GraphEditor.ConnectData(graph, "L1", "intersection", "Link1", PointNode.LinkOutputPin);
    graph = GraphEditor.ConnectData(graph, "L2", "intersection", "Link2", PointNode.LinkOutputPin);
    graph = GraphEditor.ConnectData(graph, "intersection", "P5", "From", PointNode.PointOutputPin);
    graph = GraphEditor.ConnectData(graph, "P5", "mark", "From", PointNode.PointOutputPin);
    graph = GraphEditor.ConnectData(graph, "L2", "shape", "Links", PointNode.LinkOutputPin);

    Equal(true, GraphEditor.IsGeometryReferenceInput(new LinkNode { Id = "link" }, "Start"));
    Equal(true, GraphEditor.IsGeometryReferenceInput(new AuxiliaryIntersectionNode { Id = "intersection" }, "Link1"));
    Equal(true, GraphEditor.IsGeometryReferenceInput(new ShapeNode { Id = "shape", Links = "" }, "Links"));
    Equal(false, GraphEditor.IsPointOutput(graph.Nodes.Single(node => node.Id == "L1"), PointNode.LinkOutputPin));
    Equal(0, GraphValidator.Validate(graph).Count);
    var futureSource = Make("link", new LinkNode { Id = "link", Next = "later" }, new PointNode { Id = "later" });
    Throws<ArgumentException>(() => GraphEditor.ConnectData(futureSource, "later", "link", "Start", PointNode.PointOutputPin));

    var result = Executor.Run(graph);
    Point intersection = result.AuxiliaryPoints.Single(point => point.Name == "AP1");
    Equal(2.0, intersection.X);
    Equal(2.0, intersection.Y);
    Equal(3.0, result.Points.Single(point => point.Name == "P5").X);
    Equal(1, result.Shapes.Count);
    Equal(2, result.Shapes.Single().Links.Count);
});
Test("SALink properties, endpoints, and intersection feed Point fields", () =>
{
    var nodes = new List<Node>
    {
        new PointNode { Id = "p1", Next = "p2" },
        new PointNode { Id = "p2", From = "p1", Dx = "4", Dy = "3", Next = "p3" },
        new PointNode { Id = "p3", From = "p1", Dx = "0", Dy = "3", Next = "p4" },
        new PointNode { Id = "p4", From = "p1", Dx = "4", Dy = "0", Next = "link1" },
        new LinkNode { Id = "link1", Start = "p1", End = "p2", Code = "A", Next = "link2" },
        new LinkNode { Id = "link2", Start = "p3", End = "p4", Code = "B", Next = "crosses" },
        new BranchNode { Id = "crosses", Condition = "false", Then = "out1", Else = "no" },
        new PointNode { Id = "no" },
        new PointNode { Id = "out1", From = "p2", Next = "out2" },
        new PointNode { Id = "out2", From = "out1", Next = "out3" },
        new PointNode { Id = "out3", From = "out2", Next = "out4" },
        new PointNode { Id = "out4", From = "out3", Next = "out5" },
        new PointNode { Id = "out5", From = "out4", Next = "out6" },
        new PointNode { Id = "out6", From = "out5", Next = "out7" },
        new PointNode { Id = "out7", From = "out6", Next = "out8" },
        new PointNode { Id = "out8", From = "out7", Next = "out9" },
        new PointNode { Id = "out9", From = "out8", Next = "out10" },
        new PointNode { Id = "out10", From = "out9", Next = "out11" },
        new PointNode { Id = "out11", From = "out10" },
        new PropertyNode { Id = "length", Property = "Length", DataInputs = new() { ["Element"] = "link1" } },
        new PropertyNode { Id = "slope", Property = "Slope", DataInputs = new() { ["Element"] = "link1" } },
        new PropertyNode { Id = "xLength", Property = "XLength", DataInputs = new() { ["Element"] = "link1" } },
        new PropertyNode { Id = "yLength", Property = "YLength", DataInputs = new() { ["Element"] = "link1" } },
        new PropertyNode { Id = "maxY", Property = "MaxY", DataInputs = new() { ["Element"] = "link1" } },
        new PropertyNode { Id = "minY", Property = "MinY", DataInputs = new() { ["Element"] = "link1" } },
        new PropertyNode { Id = "regressionSlope", Property = "LinearRegressionSlope", DataInputs = new() { ["Element"] = "link1" } },
        new PropertyNode { Id = "regressionIntercept", Property = "LinearRegressionInterceptY", DataInputs = new() { ["Element"] = "link1" } },
        new PropertyNode { Id = "maxIntercept", Property = "MaxInterceptY", Slope = "0.5", DataInputs = new() { ["Element"] = "link1" } },
        new PropertyNode { Id = "minIntercept", Property = "MinInterceptY", Slope = "0.5", DataInputs = new() { ["Element"] = "link1" } },
        new PropertyNode { Id = "intersection", Property = "HasIntersection", DataInputs = new() { ["Element"] = "link1", ["OtherLink"] = "link2" } },
        new PropertyNode { Id = "startPoint", Property = "StartPoint", DataInputs = new() { ["Element"] = "link1" } },
        new PropertyNode { Id = "startX", Property = "X", DataInputs = new() { ["Element"] = "startPoint" } },
        new MathNode { Id = "slopeInput", A = "0.5" }
    };
    var graph = Make("p1", nodes.ToArray());
    graph = GraphEditor.ConnectData(graph, "intersection", "crosses", "Condition");
    graph = GraphEditor.ConnectData(graph, "slopeInput", "maxIntercept", "Slope");
    string[] properties = ["length", "slope", "xLength", "yLength", "maxY", "minY", "regressionSlope", "regressionIntercept", "maxIntercept", "minIntercept", "startX"];
    for (int i = 0; i < properties.Length; i++)
        graph = GraphEditor.ConnectData(graph, properties[i], $"out{i + 1}", "Dx");

    var result = Executor.Run(graph);
    Equal(false, result.Points.Any(point => point.Name == "no"));
    Equal(21.5, result.Points.Single(point => point.Name == "out11").X);
    Equal(DataType.Number, GraphEditor.OutputType(graph.Nodes.Single(node => node.Id == "length")));
    Equal(DataType.Element, GraphEditor.OutputType(graph.Nodes.Single(node => node.Id == "startPoint")));
    Equal(0, GraphValidator.Validate(graph).Count);
});
Test("PKT exports Link properties and chained endpoint expressions", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Dx = "4", Dy = "3", Next = "link" },
        new LinkNode { Id = "link", Start = "P1", End = "P2", Code = "Datum", Next = "P3" },
        new PointNode { Id = "P3", From = "P2", Next = "P4" },
        new PointNode { Id = "P4", From = "P3", Next = "P5" },
        new PointNode { Id = "P5", From = "P4" },
        new PropertyNode { Id = "length", Property = "Length", DataInputs = new() { ["Element"] = "link" } },
        new PropertyNode { Id = "maxIntercept", Property = "MaxInterceptY", Slope = "0.5", DataInputs = new() { ["Element"] = "link" } },
        new PropertyNode { Id = "startPoint", Property = "StartPoint", DataInputs = new() { ["Element"] = "link" } },
        new PropertyNode { Id = "startX", Property = "X", DataInputs = new() { ["Element"] = "startPoint" } });
    graph = GraphEditor.ConnectData(graph, "startX", "P3", "Dx");
    graph = GraphEditor.ConnectData(graph, "length", "P4", "Dx");
    graph = GraphEditor.ConnectData(graph, "maxIntercept", "P5", "Dx");

    Equal(0, PktWriter.Check(graph, "link_property").Count);
    var bytes = PktWriter.Write(graph, "link_property");
    using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes));
    using var reader = new StreamReader(zip.Entries.Single(entry => entry.Name.EndsWith(".xaml")).Open());
    string xaml = reader.ReadToEnd();
    Equal(true, xaml.Contains("link.StartPoint.X", StringComparison.Ordinal));
    Equal(true, xaml.Contains("link.Length", StringComparison.Ordinal));
    Equal(true, xaml.Contains("link.MaxInterceptY(0.5)", StringComparison.Ordinal));
});

var slopeLane = new Graph
{
    Parameters = { new("Width", 3.6), new("Slope", -0.02) },
    Targets = { "Edge" },
    Entry = "P1",
    Nodes =
    {
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Dx = "Edge.IsValid ? Edge.Offset - P1.X : Width",
                        Slope = "Slope", LinkCode = "Top" }
    }
};

Test("point and link", () =>
{
    var r = Executor.Run(slopeLane);
    Equal(3.6, r.Points[1].X);
    Equal(-0.072, Math.Round(r.Points[1].Y, 6));
    Equal(new Link("P1", "P2", "Top"), r.Links[0]);
});
Test("Set Variable output feeds a numeric Point field", () =>
{
    var graph = Make("set",
        new SetNode { Id = "set", Variable = "offset", Value = "2 + 3", Next = "point" },
        new PointNode { Id = "point", Dx = "99" });
    var connected = GraphEditor.ConnectValue(graph, "set", "point", "Dx");
    Equal(5.0, Executor.Run(connected).Points.Single().X);
    Equal(0, GraphValidator.Validate(connected).Count);

    var loaded = GraphJson.Load(GraphJson.Save(connected));
    Equal("set", ((PointNode)loaded.Nodes.Single(node => node.Id == "point")).ValueInputs!["Dx"]);
    Equal(5.0, Executor.Run(loaded).Points.Single().X);

    var disconnected = GraphEditor.DisconnectData(loaded, "point", "Dx");
    Equal(99.0, Executor.Run(disconnected).Points.Single().X);
});
Test("numeric field input evaluates a standalone Set Variable", () =>
{
    var graph = Make("point",
        new PointNode { Id = "point", Dx = "0", ValueInputs = new() { ["Dx"] = "set" } },
        new SetNode { Id = "set", Variable = "offset", Value = "5" });
    Equal(5.0, Executor.Run(graph).Points.Single().X);
    Equal(0, GraphValidator.Validate(graph).Count);
});
Test("PKT inlines chained Set calculations connected to Delta X", () =>
{
    var graph = new Graph
    {
        Parameters = { new("Width", 3) },
        Entry = "point",
        Nodes =
        {
            new SetNode { Id = "set1", Variable = "offset", Value = "Width * 2" },
            new SetNode { Id = "set2", Variable = "result", Value = "offset + 3" },
            new PointNode { Id = "point", Dx = "0", ValueInputs = new() { ["Dx"] = "set2" } }
        }
    };
    Equal(9.0, Executor.Run(graph).Points.Single().X);
    var bytes = PktWriter.Write(graph, "connected_value");
    using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes));
    using var reader = new StreamReader(zip.Entries.Single(entry => entry.Name.EndsWith(".xaml")).Open());
    Equal(true, reader.ReadToEnd().Contains("[(Width*2)+3]", StringComparison.Ordinal));
});
Test("PKT exports Property and Math chains connected to Point fields", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Dx = "2", Next = "P2" },
        new PointNode { Id = "P2", Dx = "0" },
        new PropertyNode { Id = "property", Property = "X", DataInputs = new() { ["Element"] = "P1" } },
        new MathNode { Id = "math", DataInputs = new() { ["A"] = "property" }, B = "3" });
    graph = GraphEditor.ConnectData(graph, "math", "P2", "Dx");

    Equal(0, PktWriter.Check(graph, "property_math").Count);
    var bytes = PktWriter.Write(graph, "property_math");
    using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes));
    using var reader = new StreamReader(zip.Entries.Single(entry => entry.Name.EndsWith(".xaml")).Open());
    Equal(true, reader.ReadToEnd().Contains("P1.X+3", StringComparison.Ordinal));
});
Test("removing a numeric value source clears field inputs", () =>
{
    var graph = Make("set",
        new SetNode { Id = "set", Variable = "offset", Value = "5", Next = "point" },
        new PointNode { Id = "point", ValueInputs = new() { ["Dx"] = "set" } });
    var removed = GraphEditor.Remove(graph, "set");
    Equal(null, ((PointNode)removed.Nodes.Single()).ValueInputs);
});
Test("link node uses Origin and retains its graph id", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Dx = "1", Next = "L1" },
        new LinkNode { Id = "L1", Start = "", End = "P1" });
    var result = Executor.Run(graph);
    Equal(new Link("Origin", "P1", ""), result.Links[0]);
    Equal("L1", result.LinkIds[0]);
});
Test("empty shape remains editable without stopping preview", () =>
{
    var graph = Make("S1", new ShapeNode { Id = "S1", Links = "" });
    Equal(0, Executor.Run(graph).Shapes.Count);
    Equal("no links selected", GraphValidator.Validate(graph).Single(issue => issue.NodeId == "S1").Message);
    Equal(true, PktWriter.Check(graph, "empty_shape").Count > 0);
});
Test("shape boundary assigns stable link ids without adding nodes", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", LinkCode = "Datum", Next = "P3" },
        new PointNode { Id = "P3", From = "P2", LinkCode = "Datum", Next = "L1" },
        new LinkNode { Id = "L1", Start = "P3", End = "P1", Next = "S1" },
        new ShapeNode { Id = "S1", Links = "" });
    var converted = GraphEditor.SetShapeBoundary(graph, "S1", new[] { "P2", "P3", "L1" });
    Equal("L2,L3,L1", ((ShapeNode)converted.Nodes.Single(node => node.Id == "S1")).Links);
    Equal("Datum", converted.Nodes.OfType<PointNode>().Single(point => point.Id == "P2").LinkCode);
    Equal("L2", converted.Nodes.OfType<PointNode>().Single(point => point.Id == "P2").LinkId);
    Equal(graph.Nodes.Count, converted.Nodes.Count);
    var result = Executor.Run(converted);
    Equal("L2,L3,L1", string.Join(",", result.LinkIds));
    Equal(3, result.Shapes.Single().Links.Count);
});
Test("parameter override", () =>
    Equal(6.0, Executor.Run(lane, new Dictionary<string, double> { ["Width"] = 6 }).Points[1].X));
Test("target", () =>
    Equal(5.0, Executor.Run(lane, targets: new Dictionary<string, Target> { ["Edge"] = new(5) }).Points[1].X));
Test("offset target overrides point delta X and positions on target guide", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Dx = "2", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", GeometryType = "Slope and Delta X", Dx = "unavailable", Slope = "0.5", OffsetTarget = "Edge" })
        with { Targets = new() { "Edge" } };
    var point = Executor.Run(graph, targets: new Dictionary<string, Target> { ["Edge"] = new(5) }).Points[1];
    Equal(5.0, point.X);
    Equal(1.5, point.Y);
});
Test("negative offset target positions point left of origin", () =>
{
    var graph = Make("P1", new PointNode { Id = "P1", OffsetTarget = "Edge", Dx = "unavailable" })
        with { Targets = new() { "Edge" } };
    Equal(-3.0, Executor.Run(graph, targets: new Dictionary<string, Target> { ["Edge"] = new(-3) }).Points.Single().X);
});
Test("five targets are distinct persisted parameters", () =>
{
    var graph = Make("P1", new PointNode { Id = "P1" });
    for (int i = 0; i < 5; i++) graph = GraphEditor.AddTarget(graph);
    Equal("Target,Target2,Target3,Target4,Target5", string.Join(",", graph.TargetParameters.Select(target => target.Name)));
    var loaded = GraphJson.Load(GraphJson.Save(graph));
    Equal(5, loaded.TargetParameters.Count);
    Equal("Target5", loaded.TargetParameters[^1].Name);
});
Test("surface target profile vertices persist", () =>
{
    var vertices = new List<SurfaceVertex>
    {
        new(Guid.NewGuid(), -2.5, 1.25),
        new(Guid.NewGuid(), 3.75, 2.5)
    };
    var graph = Make("P1", new PointNode { Id = "P1" }) with
    {
        TargetParameters =
        [
            new TargetParameter("Topo", TargetParameterType.Surface, 1.25)
            {
                SurfaceVertices = vertices
            }
        ],
        Targets = ["Topo"]
    };

    var loaded = GraphJson.Load(GraphJson.Save(graph));
    var loadedVertices = loaded.TargetParameters[0].SurfaceVertices
        ?? throw new Exception("surface profile was not loaded");
    Equal(2, loadedVertices.Count);
    Equal(vertices[0], loadedVertices[0]);
    Equal(vertices[1], loadedVertices[1]);
});
Test("surface target value edits shift the preview profile", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", GeometryType = "Delta X on Surface", Dx = "10", SurfaceTarget = "Ground" }) with
    {
        Targets = ["Ground"],
        TargetParameters =
        [
            new TargetParameter("Ground", TargetParameterType.Surface, 1)
            {
                SurfaceVertices = [new SurfaceVertex(Guid.NewGuid(), -10, 1), new SurfaceVertex(Guid.NewGuid(), 10, 1)]
            }
        ]
    };
    TargetParameter updated = GraphEditor.SetTargetValue(graph.TargetParameters.Single(), 4);
    graph = GraphEditor.EditTarget(graph, "Ground", _ => updated);
    var result = Executor.Run(graph, targets: new Dictionary<string, Target>
    {
        ["Ground"] = new(SurfaceVertices: updated.SurfaceVertices, SurfaceElevation: updated.Value)
    });

    Equal(4.0, result.Points.Single(point => point.Name == "P2").Y);
    Equal(4.0, updated.SurfaceVertices!.First().Y);
});
Test("elevation target overrides the calculated vertical position", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode
        {
            Id = "P2", From = "P1", GeometryType = "Slope and Delta X",
            Slope = "0.5", Dx = "2", ElevationTarget = "Level"
        }) with
    {
        Targets = ["Level"],
        TargetParameters = [new TargetParameter("Level", TargetParameterType.Elevation, 3)]
    };

    var result = Executor.Run(graph, targets: new Dictionary<string, Target> { ["Level"] = new(Elevation: 3) });
    Equal(2.0, result.Points[1].X);
    Equal(3.0, result.Points[1].Y);
    Equal(0, GraphValidator.Validate(graph).Count);

    var verticalGeometry = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode
        {
            Id = "P2", From = "P1", GeometryType = "Slope and Delta Y",
            Slope = "0.5", Dy = "1", ElevationTarget = "Level"
        }) with
    {
        Targets = ["Level"],
        TargetParameters = [new TargetParameter("Level", TargetParameterType.Elevation, 3)]
    };
    var elevationPoint = Executor.Run(verticalGeometry,
        targets: new Dictionary<string, Target> { ["Level"] = new(Elevation: 3) }).Points[1];
    Equal(6.0, elevationPoint.X);
    Equal(3.0, elevationPoint.Y);
});
Test("delta X on surface projects to the extended surface profile", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", GeometryType = "Delta X on Surface", Dx = "3", SurfaceTarget = "Topo" }) with
    {
        Targets = ["Topo"],
        TargetParameters = [new TargetParameter("Topo", TargetParameterType.Surface, 0)
        {
            SurfaceVertices = [new(Guid.NewGuid(), 0, 0), new(Guid.NewGuid(), 2, 2)]
        }]
    };

    var target = new Target(SurfaceVertices: graph.TargetParameters[0].SurfaceVertices, SurfaceElevation: 0);
    var point = Executor.Run(graph, targets: new Dictionary<string, Target> { ["Topo"] = target }).Points[1];
    Equal(3.0, point.X);
    Equal(3.0, point.Y);
    Equal(0, GraphValidator.Validate(graph).Count);
});
Test("slope to surface intersects the profile in the selected direction", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Dx = "0", Dy = "5", Next = "P2" },
        new PointNode
        {
            Id = "P2", From = "P1", GeometryType = "Slope to Surface",
            Slope = "-1", SurfaceTarget = "Topo"
        }) with
    {
        Targets = ["Topo"],
        TargetParameters = [new TargetParameter("Topo", TargetParameterType.Surface, 0)
        {
            SurfaceVertices = [new(Guid.NewGuid(), 0, 0), new(Guid.NewGuid(), 2, 2)]
        }]
    };

    var target = new Target(SurfaceVertices: graph.TargetParameters[0].SurfaceVertices, SurfaceElevation: 0);
    var point = Executor.Run(graph, targets: new Dictionary<string, Target> { ["Topo"] = target }).Points[1];
    Equal(2.5, point.X);
    Equal(2.5, point.Y);
    Equal(0, GraphValidator.Validate(graph).Count);

    var reverseGraph = Make("P1",
        new PointNode { Id = "P1", Dx = "5", Dy = "0", Next = "P2" },
        new PointNode
        {
            Id = "P2", From = "P1", GeometryType = "Slope to Surface",
            Slope = "1", ReverseSlopeDirection = true, SurfaceTarget = "Topo"
        }) with
    {
        Targets = ["Topo"],
        TargetParameters = [new TargetParameter("Topo", TargetParameterType.Surface, 0)
        {
            SurfaceVertices = [new(Guid.NewGuid(), 0, 0), new(Guid.NewGuid(), 2, 2)]
        }]
    };
    var reverseTarget = new Target(SurfaceVertices: reverseGraph.TargetParameters[0].SurfaceVertices, SurfaceElevation: 0);
    var reversePoint = Executor.Run(reverseGraph,
        targets: new Dictionary<string, Target> { ["Topo"] = reverseTarget }).Points[1];
    Equal(2.5, reversePoint.X);
    Equal(2.5, reversePoint.Y);
});
Test("layout mode node selects the matching execution leg and persists", () =>
{
    var graph = Make("mode",
        new LayoutModeNode { Id = "mode", Layout = "layoutPoint", Normal = "normalPoint" },
        new PointNode { Id = "layoutPoint", Dx = "1" },
        new PointNode { Id = "normalPoint", Dx = "2" });

    var layout = GraphJson.Load(GraphJson.Save(graph));
    Equal(true, layout.Nodes[0] is LayoutModeNode);
    Equal("layoutPoint", ((LayoutModeNode)layout.Nodes[0]).Layout);
    Equal("normalPoint", ((LayoutModeNode)layout.Nodes[0]).Normal);
    Equal("layoutPoint", Executor.Run(layout, isLayoutMode: true).Points.Single().Name);
    Equal("normalPoint", Executor.Run(layout, isLayoutMode: false).Points.Single().Name);
    Equal(0, GraphValidator.Validate(layout).Count);
    Equal(0, PktWriter.Check(layout, "layout_mode").Count);
    string xaml = System.Text.Encoding.UTF8.GetString(PktWriter.Files(layout, "layout_mode", PktWriter.StableIds("layout_mode"))
        .Single(file => file.Name.EndsWith(".xaml")).Bytes);
    System.Xml.Linq.XDocument.Parse(xaml.TrimStart('\uFEFF'));
    Equal(true, xaml.Contains("Condition=\"[SA.IsLayout]\"", StringComparison.Ordinal));
    Equal(true, xaml.Contains("DisplayName=\"mode\"", StringComparison.Ordinal));
});
Test("layout mode ignores offset and elevation targets and uses point fields", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode
        {
            Id = "P2", From = "P1", GeometryType = "Slope and Delta X",
            Dx = "2", Slope = "0.5", OffsetTarget = "Edge", ElevationTarget = "Level"
        }) with
    {
        Targets = ["Edge", "Level"],
        TargetParameters =
        [
            new TargetParameter("Edge", TargetParameterType.Offset, 5),
            new TargetParameter("Level", TargetParameterType.Elevation, 8)
        ]
    };
    var targets = new Dictionary<string, Target>
    {
        ["Edge"] = new(Offset: 5),
        ["Level"] = new(Elevation: 8)
    };

    var normal = Executor.Run(graph, targets: targets).Points[1];
    var layout = Executor.Run(graph, targets: targets, isLayoutMode: true).Points[1];
    Equal(5.0, normal.X);
    Equal(8.0, normal.Y);
    Equal(2.0, layout.X);
    Equal(1.0, layout.Y);
});
Test("layout mode uses point fields instead of surface target geometry", () =>
{
    var deltaGraph = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode
        {
            Id = "P2", From = "P1", GeometryType = "Delta X on Surface",
            Dx = "3", Dy = "4", SurfaceTarget = "Topo"
        }) with { Targets = ["Topo"] };
    var deltaPoint = Executor.Run(deltaGraph, isLayoutMode: true).Points[1];
    Equal(3.0, deltaPoint.X);
    Equal(4.0, deltaPoint.Y);

    var slopeGraph = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode
        {
            Id = "P2", From = "P1", GeometryType = "Slope to Surface",
            Dx = "2", Slope = "0.5", SurfaceTarget = "Topo"
        }) with { Targets = ["Topo"] };
    var slopePoint = Executor.Run(slopeGraph, isLayoutMode: true).Points[1];
    Equal(2.0, slopePoint.X);
    Equal(1.0, slopePoint.Y);
});
Test("legacy offset target parameters migrate to typed target definitions", () =>
{
    const string json = "{\"entry\":\"\",\"nodes\":[],\"targets\":[\"Edge\"],\"offsetTargets\":[{\"name\":\"Edge\",\"value\":2.5,\"isEnabled\":false}]}";
    var graph = GraphJson.Load(json);
    Equal(1, graph.TargetParameters.Count);
    Equal(TargetParameterType.Offset, graph.TargetParameters[0].Type);
    Equal(2.5, graph.TargetParameters[0].Value);
    Equal(false, graph.TargetParameters[0].IsEnabled);
});
Test("trace", () => Equal("P1,P2", string.Join(",", Executor.Run(lane).Trace.Select(t => t.NodeId))));

Test("branch continues with next", () =>
{
    var g = Make("b",
        new BranchNode { Id = "b", Condition = "1 > 2", Then = "a", Else = "c", Next = "d" },
        new PointNode { Id = "a" }, new PointNode { Id = "c" }, new PointNode { Id = "d" });
    Equal("c,d", string.Join(",", Executor.Run(g).Points.Select(p => p.Name)));
});
Test("loop chains points", () =>
{
    var g = Make("s",
        new PointNode { Id = "s", Next = "set" },
        new SetNode { Id = "set", Variable = "last", Value = "0", Next = "loop" },
        new LoopNode { Id = "loop", Count = "3", Body = "step" },
        new PointNode { Id = "step", Dx = "i + 1" });
    var r = Executor.Run(g);
    Equal("s,step,P1,P2", string.Join(",", r.Points.Select(p => p.Name)));
    Equal(3.0, r.Points[^1].X);
});

Test("function", () =>
{
    var g = new Graph
    {
        Entry = "o",
        Nodes =
        {
            new PointNode { Id = "o", Dx = "1", Next = "f" },
            new CallNode { Id = "f", Function = "kerb", At = "o", Args = { ["h"] = "0.15" }, Next = "end" },
            new PointNode { Id = "end", From = "f.top", Dx = "2" }
        },
        Functions =
        {
            ["kerb"] = new Function
            {
                Parameters = { new("h", 0.1) }, Entry = "top",
                Nodes = { new PointNode { Id = "top", Dy = "h" } }
            }
        }
    };
    var end = Executor.Run(g).Points[^1];
    Equal(3.0, end.X);
    Equal(0.15, end.Y);
});

Test("cycle stops", () =>
    Throws<GraphException>(() => Executor.Run(Make("a", new SetNode { Id = "a", Variable = "v", Value = "1", Next = "a" }))));
Test("recursion stops", () =>
{
    var g = Make("c", new CallNode { Id = "c", Function = "f" });
    g.Functions["f"] = new Function { Entry = "c", Nodes = { new CallNode { Id = "c", Function = "f" } } };
    Throws<GraphException>(() => Executor.Run(g));
});
Test("error names node", () =>
{
    try { Executor.Run(Make("p", new PointNode { Id = "p", Dx = "nope" })); }
    catch (GraphException ex) { Equal("p", ex.NodeId); return; }
    throw new Exception("no error");
});
Test("divide by zero", () =>
    Throws<GraphException>(() => Executor.Run(Make("p", new PointNode { Id = "p", Dx = "1/0" }))));

Test("json round trip", () =>
{
    var loaded = GraphJson.Load(GraphJson.Save(lane));
    Equal(string.Join(";", Executor.Run(lane).Points), string.Join(";", Executor.Run(loaded).Points));
});
Test("legacy group JSON loads as flat nodes", () =>
{
    const string json = """
        {
          "entry": "P1",
          "nodes": [
            { "type": "point", "id": "P1", "next": "Group1" },
            { "type": "group", "id": "Group1", "entry": "P2", "next": "P4", "nodes": [
              { "type": "point", "id": "P2", "dx": "1", "next": "P3" },
              { "type": "point", "id": "P3", "from": "P2", "dx": "1" }
            ] },
            { "type": "point", "id": "P4", "from": "P3", "dx": "1" }
          ]
        }
        """;
    var graph = GraphJson.Load(json);
    Equal(4, graph.Nodes.Count);
    Equal("P2", graph.Nodes.Single(node => node.Id == "P1").Next);
    Equal("P4", graph.Nodes.Single(node => node.Id == "P3").Next);
    Equal(3.0, Executor.Run(graph).Points[^1].X);
});
Test("json type after id", () => Equal(1, GraphJson.Load(
    """{"entry":"p","nodes":[{"id":"p","type":"point"}]}""").Nodes.Count));
Test("json typo rejected", () => Throws<System.Text.Json.JsonException>(() => GraphJson.Load(
    """{"entry":"p","nodes":[{"type":"point","id":"p","dxx":"1"}]}""")));


Result Plain(Graph g) => Executor.Run(g);

Test("drag plain numbers", () =>
{
    var g = Make("a", new PointNode { Id = "a", Next = "b" }, new PointNode { Id = "b", From = "a", Dx = "1", Dy = "2" });
    var m = PointEditor.Move(g, Plain(g), "b", 4.25, -1);
    var b = (PointNode)m.Graph!.Nodes[1];
    Equal("4.25", b.Dx); Equal("-1", b.Dy); Equal(true, m.MovedX && m.MovedY);
});
Test("drag is relative to From", () =>
{
    var g = Make("a", new PointNode { Id = "a", Dx = "2", Dy = "1", Next = "b" }, new PointNode { Id = "b", From = "a", Dx = "1", Dy = "0" });
    var m = PointEditor.Move(g, Plain(g), "b", 5, 1);
    Equal("3", ((PointNode)m.Graph!.Nodes[1]).Dx);
});
Test("drag keeps expression", () =>
{
    var g = new Graph { Parameters = { new("W", 3) }, Entry = "a", Nodes = { new PointNode { Id = "a", Dx = "W * 2", Dy = "0" } } };
    var m = PointEditor.Move(g, Plain(g), "a", 9, 4);
    var a = (PointNode)m.Graph!.Nodes[0];
    Equal("W * 2", a.Dx); Equal("4", a.Dy); Equal(false, m.MovedX); Equal(true, m.MovedY);
});
Test("drag all expressions refused", () =>
{
    var g = Make("a", new PointNode { Id = "a", Dx = "1+1", Dy = "2*1" });
    Equal(true, PointEditor.Move(g, Plain(g), "a", 1, 1).Graph == null);
});
Test("drag slope locks y", () =>
{
    var g = Make("a", new PointNode { Id = "a", Dx = "2", Slope = "-0.02" });
    var m = PointEditor.Move(g, Plain(g), "a", 3, 5);
    Equal("3", ((PointNode)m.Graph!.Nodes[0]).Dx); Equal(false, m.MovedY);
});
Test("drag loop point refused", () =>
{
    var g = Make("loop", new LoopNode { Id = "loop", Count = "2", Body = "s" }, new PointNode { Id = "s", Dx = "1" });
    Equal(true, PointEditor.Move(g, Plain(g), "s", 1, 1).Graph == null);
});
Test("drag unknown point", () =>
{
    var g = Make("a", new PointNode { Id = "a" });
    Equal(true, PointEditor.Move(g, Plain(g), "zz", 1, 1).Graph == null);
});

Test("sample lane.json", () =>
{
    string path = Path.Combine(AppContext.BaseDirectory, "../../../../samples/lane.json");
    if (!File.Exists(path)) return;
    var r = Executor.Run(GraphJson.Load(File.ReadAllText(path)));
    Equal(3, r.Points.Count); Equal(2, r.Links.Count);
});

Graph Three() => Make("a",
    new PointNode { Id = "a", Next = "b" },
    new BranchNode { Id = "b", Condition = "1", Then = "c", Else = "c", Next = "c" },
    new PointNode { Id = "c" });

Test("connect and disconnect", () =>
{
    var g = GraphEditor.Connect(Three(), "c", "next", "a");
    Equal("a", g.Nodes[2].Next);
    Equal(true, GraphEditor.Disconnect(g, "c", "next").Nodes[2].Next == null);
});
Test("connect branch pins", () =>
{
    var g = GraphEditor.Connect(GraphEditor.Disconnect(Three(), "b", "then"), "b", "then", "a");
    Equal("a", ((BranchNode)g.Nodes[1]).Then); Equal("c", ((BranchNode)g.Nodes[1]).Else);
});
Test("bad pin and node", () =>
{
    Throws<ArgumentException>(() => GraphEditor.Connect(Three(), "a", "then", "c"));
    Throws<KeyNotFoundException>(() => GraphEditor.Connect(Three(), "a", "next", "zz"));
});
Test("remove clears references", () =>
{
    var g = GraphEditor.Remove(Three(), "c");
    Equal(2, g.Nodes.Count);
    var b = (BranchNode)g.Nodes[1];
    Equal(true, b.Then == null && b.Else == null && b.Next == null);
});
Test("remove entry moves entry", () => Equal("b", GraphEditor.Remove(Three(), "a").Entry));
Test("remove point clears dependent point reference", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", LinkCode = "Top", Dx = "3" });
    var removed = GraphEditor.Remove(graph, "P1");
    var point = (PointNode)removed.Nodes.Single();
    Equal(null, point.From);
    Equal(null, point.LinkCode);
    Equal(0, GraphValidator.Validate(removed).Count);
    Equal(1, Executor.Run(removed).Points.Count);
});
Test("remove linked point clears its shape boundary reference", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P0", Next = "P1" },
        new PointNode { Id = "P1", From = "P0", LinkCode = "Datum", LinkId = "L3" },
        new ShapeNode { Id = "S2", Links = "L3,L4" });
    var removed = GraphEditor.Remove(graph, "P1");
    Equal("L4", ((ShapeNode)removed.Nodes.Single(node => node.Id == "S2")).Links);
});
Test("remove loop body clears to empty", () =>
{
    var g = Make("l", new LoopNode { Id = "l", Count = "2", Body = "p" }, new PointNode { Id = "p" });
    var r = GraphEditor.Remove(g, "p");
    Equal("", ((LoopNode)r.Nodes[0]).Body);
    Equal(0, Executor.Run(r).Points.Count);
});
Test("remove last node runs empty", () =>
    Equal(0, Executor.Run(GraphEditor.Remove(Make("a", new PointNode { Id = "a" }), "a")).Points.Count));
Test("add first becomes entry", () =>
{
    var g = GraphEditor.Add(new Graph { Entry = "" }, new PointNode { Id = "x" });
    Equal("x", g.Entry);
    Throws<ArgumentException>(() => GraphEditor.Add(g, new PointNode { Id = "x" }));
});
Test("new id skips used", () => Equal("a2", GraphEditor.NewId(GraphEditor.Add(Three(), new PointNode { Id = "a1" }), "a")));
Test("new point ids are serial and case-insensitive", () =>
{
    var g = Make("p1", new PointNode { Id = "p1" }, new PointNode { Id = "P2" });
    Equal("P3", GraphEditor.NewId(g, "point"));
    Throws<ArgumentException>(() => GraphEditor.Add(g, new PointNode { Id = "P1" }));
});
Test("previous nodes follow every execution pin", () =>
{
    var g = Make("b",
        new BranchNode { Id = "b", Condition = "1", Then = "p1", Else = "p2" },
        new PointNode { Id = "p1", Next = "l" },
        new PointNode { Id = "p2", Next = "l" },
        new LinkNode { Id = "l", Start = "p1", End = "p2" });
    Equal("b,p1,p2", string.Join(",", GraphEditor.PreviousNodes(g, "l").Select(n => n.Id)));
});
Test("move stores position", () =>
    Equal(new NodePos(10, 20), GraphEditor.Move(Three(), "a", 10, 20).Nodes[0].Pos));
Test("position json round trip", () =>
    Equal(new NodePos(1, 2), GraphJson.Load(GraphJson.Save(GraphEditor.Move(Three(), "a", 1, 2))).Nodes[0].Pos));
Test("set field", () =>
{
    var g = GraphEditor.SetField(Three(), "a", "Dx", "2.5");
    Equal("2.5", ((PointNode)g.Nodes[0]).Dx);
    Equal(true, ((PointNode)GraphEditor.SetField(g, "a", "Slope", "").Nodes[0]).Slope == null);
    Throws<ArgumentException>(() => GraphEditor.SetField(g, "a", "Nope", "1"));
});
Test("empty point link code keeps link enabled", () =>
{
    var g = Make("p1", new PointNode { Id = "p1", Next = "p2" },
        new PointNode { Id = "p2", From = "p1", LinkCode = "Top" });
    var emptyCode = GraphEditor.SetField(g, "p2", "LinkCode", "");
    Equal("", ((PointNode)emptyCode.Nodes[1]).LinkCode);
    var disabled = GraphEditor.SetPointLinkEnabled(emptyCode, "p2", false);
    Equal(null, ((PointNode)disabled.Nodes[1]).LinkCode);
    var enabled = GraphEditor.SetPointLinkEnabled(disabled, "p2", true);
    Equal("Datum", ((PointNode)enabled.Nodes[1]).LinkCode);
});
Test("disabling a Point link removes its output and disconnects consumers", () =>
{
    var graph = Make("p1",
        new PointNode { Id = "p1", Next = "p2" },
        new PointNode { Id = "p2", From = "p1", Dx = "3", Dy = "4", LinkCode = "Top", Next = "p3" },
        new PointNode { Id = "p3", From = "p2" },
        new PropertyNode { Id = "length", Property = "Length" });
    graph = GraphEditor.ConnectData(graph, "p2", "length", "Element", PointNode.LinkOutputPin);
    graph = GraphEditor.ConnectData(graph, "length", "p3", "Dx", "data:Value");
    Equal(PointNode.LinkOutputPin, graph.Nodes.Single(node => node.Id == "length").DataInputPorts!["Element"]);
    var issues = GraphValidator.Validate(graph);
    if (issues.Count != 0) throw new Exception(string.Join("; ", issues.Select(issue => $"{issue.NodeId}.{issue.Field}: {issue.Message}")));
    Equal(8.0, Executor.Run(graph).Points.Single(point => point.Name == "p3").X);

    var loaded = GraphJson.Load(GraphJson.Save(graph));
    Equal(PointNode.LinkOutputPin, loaded.Nodes.Single(node => node.Id == "length").DataInputPorts!["Element"]);
    Equal(8.0, Executor.Run(loaded).Points.Single(point => point.Name == "p3").X);
    var exportIssues = PktWriter.Check(graph, "point_link_output");
    if (exportIssues.Count != 0) throw new Exception(string.Join("; ", exportIssues));
    var bytes = PktWriter.Write(graph, "point_link_output");
    using (var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes)))
    using (var reader = new StreamReader(zip.Entries.Single(entry => entry.Name.EndsWith(".xaml")).Open()))
        Equal(true, reader.ReadToEnd().Contains("L1.Length", StringComparison.Ordinal));

    var disabled = GraphEditor.SetPointLinkEnabled(loaded, "p2", false);
    var point = (PointNode)disabled.Nodes.Single(node => node.Id == "p2");
    var length = (PropertyNode)disabled.Nodes.Single(node => node.Id == "length");
    Equal(null, point.LinkCode);
    Equal(null, GraphEditor.OutputType(point, PointNode.LinkOutputPin));
    Equal(null, length.DataInputs);
    Equal(null, length.DataInputPorts);
    Equal(0, Executor.Run(GraphEditor.DisconnectValue(disabled, "p3", "Dx")).Links.Count);

    var reenabled = GraphEditor.SetPointLinkEnabled(disabled, "p2", true);
    Equal(DataType.Element, GraphEditor.OutputType(reenabled.Nodes.Single(node => node.Id == "p2"), PointNode.LinkOutputPin));
});
Test("fields cover every editable name", () =>
{
    var g = Three();
    foreach (var node in g.Nodes)
        foreach (var (name, value) in GraphEditor.Fields(node))
            GraphEditor.SetField(g, node.Id, name, value); // must not throw
});

Graph Rich() => new()
{
    Parameters = { new("Width", 3), new("Slope", -0.02) },
    Targets = { "Edge" },
    Entry = "P1",
    Nodes =
    {
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Next = "s" },
        new SetNode { Id = "s", Variable = "extra", Value = "1", Next = "f" },
        new CallNode { Id = "f", Function = "kerb" }
    },
    Functions = { ["kerb"] = new Function { Entry = "top", Nodes = { new PointNode { Id = "top" } } } }
};

string[] Labels(string field, string text, int? caret = null, bool force = false, string node = "P2") =>
    Completion.Suggest(Rich(), node, field, text, caret ?? text.Length, force).Select(x => x.Label).ToArray();

Test("complete parameter", () => Equal("Width", string.Join(",", Labels("Dx", "Wi"))));
Test("complete is case-insensitive", () => Equal("Width", string.Join(",", Labels("Dx", "wID"))));
Test("complete after operator", () => Equal("Slope", string.Join(",", Labels("Dx", "2 * Sl"))));
Test("complete function adds paren", () =>
{
    var s = Completion.Suggest(Rich(), "P2", "Dx", "ma", 2).Single();
    Equal("max(", s.Insert); Equal(0, s.ReplaceStart); Equal(2, s.ReplaceLength);
});
Test("complete point members both", () => Equal("X,Y", string.Join(",", Labels("Dx", "P1."))));
Test("complete target members", () => Equal("IsValid,Offset,Elevation".Split(',').Order().Count(), Labels("Dx", "Edge.").Length));
Test("complete replaces only member part", () =>
{
    var s = Completion.Suggest(Rich(), "P2", "Dx", "2*P1.", 5).First(x => x.Label == "X");
    Equal(5, s.ReplaceStart); Equal(0, s.ReplaceLength);
    var t = Completion.Suggest(Rich(), "P2", "Dx", "Edge.Of", 7).Single();
    Equal("Offset", t.Insert); Equal(5, t.ReplaceStart); Equal(2, t.ReplaceLength);
});
Test("complete call points", () => Equal("top", string.Join(",", Labels("Dx", "f."))));
Test("complete call point members", () => Equal("X,Y", string.Join(",", Labels("Dx", "f.top."))));
Test("complete variables and loop index", () => Equal(true, Labels("Dx", "ext").Contains("extra")));
Test("complete excludes self", () => Equal(false, Labels("Dx", "P", force: false).Contains("P2")));
Test("complete from field offers points only", () =>
{
    var l = Labels("From", "P");
    Equal(true, l.Contains("P1")); Equal(false, l.Contains("Width"));
});
Test("complete function field", () => Equal("kerb", string.Join(",", Labels("Function", "k"))));
Test("complete code field none", () => Equal(0, Labels("Code", "W").Length));
Test("complete empty needs force", () =>
{
    Equal(0, Labels("Dx", "").Length);
    Equal(true, Labels("Dx", "", force: true).Length > 5);
});
Test("complete number none", () => Equal(0, Labels("Dx", "12", force: true).Length));
Test("complete mid text uses caret", () => Equal("Width", string.Join(",", Labels("Dx", "Wi + 1", caret: 2))));
Test("complete exact match hidden", () => Equal(0, Labels("Dx", "Width").Length));
Test("complete unknown owner", () => Equal(0, Labels("Dx", "nope.").Length));

List<Issue> Check(Graph g) => GraphValidator.Validate(g);

Test("validate clean graph", () => Equal(0, Check(Rich()).Count));
Test("validate lane sample", () => Equal(0, Check(lane).Count));
Test("validate syntax error", () =>
{
    var g = GraphEditor.SetField(Rich(), "P2", "Dx", "1 +");
    var i = Check(g).Single();
    Equal("P2", i.NodeId); Equal("Dx", i.Field);
});
Test("validate unknown name", () =>
    Equal("unknown name 'Wdth'", Check(GraphEditor.SetField(Rich(), "P2", "Dx", "Wdth * 2")).Single().Message));
Test("validate known members", () =>
    Equal(0, Check(GraphEditor.SetField(Rich(), "P2", "Dx", "P1.X + Edge.Offset + f.top.Y + extra")).Count));
Test("validate bad member", () => Equal(1, Check(GraphEditor.SetField(Rich(), "P2", "Dx", "Edge.Nope")).Count));
Test("validate dangling pin", () =>
{
    var g = GraphEditor.Connect(Rich(), "P1", "next", "P2") with { };
    g = g with { Nodes = g.Nodes.Select(n => n.Id == "P1" ? n with { Next = "ghost" } : n).ToList() };
    Equal("next", Check(g).Single().Field);
});
Test("validate missing point ref", () =>
    Equal("From", Check(GraphEditor.SetField(Rich(), "P2", "From", "P9")).Single().Field));
Test("validate function missing", () =>
    Equal("Function", Check(GraphEditor.SetField(Rich(), "f", "Function", "nope")).Single().Field));
Test("validate bad entry", () => Equal("Entry", Check(Rich() with { Entry = "zz" }).Single().Field));
Test("validate empty graph", () => Equal(0, Check(new Graph { Entry = "" }).Count));
Test("validate agrees with run", () =>
{
    // Anything the validator accepts must not fail on names at run time.
    var r = Executor.Run(lane);
    Equal(0, Check(lane).Count); Equal(2, r.Points.Count);
});

// ---- PKT writer against real SAC files ----
byte[] Entry(string pkt, string suffix)
{
    using var zip = System.IO.Compression.ZipFile.OpenRead(Path.Combine(AppContext.BaseDirectory, "fixtures", pkt));
    var e = zip.Entries.First(x => x.FullName.EndsWith(suffix));
    using var m = new MemoryStream(); using var s = e.Open(); s.CopyTo(m); return m.ToArray();
}

PktWriter.Ids IdsOf(string pkt)
{
    string atc = System.Text.Encoding.UTF8.GetString(Entry(pkt, ".atc"));
    var guids = System.Text.RegularExpressions.Regex.Matches(atc, "idValue=\"\\{([0-9a-f-]+)\\}\"").Select(m => Guid.Parse(m.Groups[1].Value)).ToList();
    return new PktWriter.Ids(guids[0], guids[1], "6939be827fa84c2c88f667420432a9d7");
}

Graph TwoPoints(string dx) => new()
{
    Entry = "P1",
    Nodes =
    {
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Dx = dx, LinkCode = "", LinkId = "L1" }
    }
};

foreach (var (fixture, width) in new[] { ("width3.6.pkt", "3.6"), ("width6.pkt", "6") })
    Test("pkt reproduces SAC file " + fixture, () =>
    {
        var files = PktWriter.Files(TwoPoints(width), "test", IdsOf(fixture));
        foreach (var (name, bytes) in files)
        {
            string suffix = name.StartsWith("[") ? name : name[name.IndexOf('.')..];
            var expected = suffix.StartsWith("[") ? ReadEntry(fixture, "[Content_Types].xml") : Entry(fixture, suffix);
            if (!bytes.AsSpan().SequenceEqual(expected))
                throw new Exception($"{name} differs from SAC output at byte {FirstDiff(bytes, expected)}");
        }
    });

byte[] ReadEntry(string pkt, string name) => Entry(pkt, name);

Graph SimpleLinkGraph() => new()
{
    Parameters =
    {
        new("Side", 0) { Type = ParamType.Enum, Choices = new() { new("Left", 1), new("Right", 0) } },
        new("width", 0.15),
        new("slope", 0) { Type = ParamType.Grade },
        new("StartPointCode", 0) { Type = ParamType.String, Text = "SWS" },
        new("EndPointCode", 0) { Type = ParamType.String, Text = "SWE" },
        new("TopLinkCode", 0) { Type = ParamType.String, Text = "Top,Datum" }
    },
    Targets = { "Profile", "Offset" },
    Entry = "P1",
    Nodes =
    {
        new PointNode { Id = "P1", Code = "StartPointCode", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Slope = "slope", Dx = "width", Code = "EndPointCode", LinkCode = "TopLinkCode",
                        OffsetTarget = "Offset", ElevationTarget = "Profile" }
    }
};

Test("pkt reproduces SAC file SimpleLink.pkt (offset and elevation targets)", () =>
{
    var files = PktWriter.Files(SimpleLinkGraph(), "SimpleLink", IdsOf("SimpleLink.pkt"));
    foreach (var (name, bytes) in files)
    {
        string suffix = name.StartsWith("[") ? name : name[name.IndexOf('.')..];
        var expected = suffix.StartsWith("[") ? ReadEntry("SimpleLink.pkt", "[Content_Types].xml") : Entry("SimpleLink.pkt", suffix);
        if (suffix == ".atc") // the sample's category was renamed to Category2 in SAC; the template says Category1
            expected = System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(expected).Replace("Category2", "Category1"));
        if (suffix == ".xaml")
        {
            // SAC nests a simple chain in FlowStep.Next; the writer lists steps in Flowchart.Nodes (same activities),
            // so compare root attributes, members, namespaces and the P2 activity, ignoring layout numbers.
            string Parts(byte[] b)
            {
                string t = System.Text.Encoding.UTF8.GetString(b).Replace("[CDbl(slope)]", "[slope]");
                string root = t[..t.IndexOf("<x:Members>", StringComparison.Ordinal)];
                string members = t[t.IndexOf("<x:Members>", StringComparison.Ordinal)..(t.IndexOf("</x:Members>", StringComparison.Ordinal) + 12)];
                int p2 = t.IndexOf("<asa1:CreatePoint ActivityId=\"2\"", StringComparison.Ordinal);
                string act = t[p2..(t.IndexOf("</asa1:CreatePoint>", p2, StringComparison.Ordinal) + 19)];
                return System.Text.RegularExpressions.Regex.Replace(
                    System.Text.RegularExpressions.Regex.Replace(root + members + act, "(HintSize=\")[^\"]*", "$1#"), "(?m)^\\s+", "");
            }
            if (Parts(bytes) != Parts(expected))
            {
                throw new Exception($"{name} differs from SAC output (root, members or P2)");
            }
            continue;
        }
        if (suffix == ".cfg") // SAC build number of the sample differs from the template
            expected = System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(expected).Replace("13.7.145.0", "13.9.1308.0"));
        if (!bytes.AsSpan().SequenceEqual(expected))
            throw new Exception($"{name} differs from SAC output at byte {FirstDiff(bytes, expected)}");
    }
});
Test("pkt writes each offset target parameter independently", () =>
{
    var targets = Enumerable.Range(1, 5)
        .Select(index => new TargetParameter($"Edge{index}", TargetParameterType.Offset, index * 1.25) { IsEnabled = index != 3 })
        .ToList();
    var nodes = new List<Node> { new PointNode { Id = "P0", Next = "P1" } };
    for (int i = 1; i <= targets.Count; i++)
        nodes.Add(new PointNode
        {
            Id = $"P{i}",
            From = $"P{i - 1}",
            GeometryType = "Slope and Delta X",
            Slope = "0",
            Dx = "1",
            OffsetTarget = targets[i - 1].Name,
            Next = i < targets.Count ? $"P{i + 1}" : null
        });
    var graph = new Graph
    {
        Entry = "P0",
        Nodes = nodes,
        Targets = targets.Select(target => target.Name).ToList(),
        TargetParameters = targets
    };

    Equal(0, PktWriter.Check(graph, "multi_offset").Count);
    var files = PktWriter.Files(graph, "multi_offset", PktWriter.StableIds("multi_offset"));
    string xaml = System.Text.Encoding.UTF8.GetString(files.Single(file => file.Name.EndsWith(".xaml")).Bytes);
    for (int i = 1; i <= targets.Count; i++)
    {
        string enabled = i == 3 ? "False" : "True";
        string value = (i * 1.25).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        Equal(true, xaml.Contains($"new PreviewOffsetTarget(&quot;Edge{i}&quot;, {enabled}, {value})", StringComparison.Ordinal));
    }
});
Test("pkt serializes mixed offset and elevation target parameter types", () =>
{
    var graph = new Graph
    {
        Entry = "P0",
        Nodes = new List<Node>
        {
            new PointNode { Id = "P0", Next = "P1" },
            new PointNode { Id = "P1", From = "P0", GeometryType = "Slope and Delta X", Slope = "0", Dx = "1", OffsetTarget = "Edge", Next = "P2" },
            new PointNode { Id = "P2", From = "P1", GeometryType = "Slope and Delta X", Slope = "0", Dx = "1", ElevationTarget = "Level" }
        },
        Targets = new() { "Edge", "Level" },
        TargetParameters = new()
        {
            new TargetParameter("Edge", TargetParameterType.Offset, 3) { DisplayName = "Road edge & curb" },
            new TargetParameter("Level", TargetParameterType.Elevation, -0.75) { DisplayName = " " }
        }
    };
    Equal(0, PktWriter.Check(graph, "mixed_targets").Count);
    string xaml = System.Text.Encoding.UTF8.GetString(PktWriter.Files(graph, "mixed_targets", PktWriter.StableIds("mixed_targets"))
        .Single(file => file.Name.EndsWith(".xaml")).Bytes);
    Equal(true, xaml.Contains("new PreviewOffsetTarget(&quot;Edge&quot;, True, 3)", StringComparison.Ordinal));
    Equal(true, xaml.Contains("new PreviewElevationTarget(&quot;Level&quot;, True, -0.75)", StringComparison.Ordinal));
    Equal(true, xaml.Contains("<asw:DisplayName2Attribute DisplayName=\"Road edge &amp; curb\" />", StringComparison.Ordinal));
    Equal(true, xaml.Contains("<asw:DisplayName2Attribute DisplayName=\"Level\" />", StringComparison.Ordinal));
    Equal("Road edge & curb", GraphJson.Load(GraphJson.Save(graph)).TargetParameters[0].DisplayName);
});
Test("pkt serializes surface targets and surface point positioning", () =>
{
    var graph = new Graph
    {
        Entry = "P0",
        Nodes = new List<Node>
        {
            new PointNode { Id = "P0", Next = "P1" },
            new PointNode
            {
                Id = "P1", From = "P0", GeometryType = "Delta X on Surface",
                Dx = "3", SurfaceTarget = "Topo", Next = "P2"
            },
            new PointNode
            {
                Id = "P2", From = "P1", GeometryType = "Slope to Surface",
                Dx = "4", Slope = "-0.5", ReverseSlopeDirection = true, SurfaceTarget = "Topo"
            }
        },
        Targets = new() { "Topo" },
        TargetParameters = new()
        {
            new TargetParameter("Topo", TargetParameterType.Surface, 0) { IsEnabled = false,
                SurfaceVertices = [new(Guid.NewGuid(), -2, 1), new(Guid.NewGuid(), 0, 2), new(Guid.NewGuid(), 4, 3)] }
        }
    };

    Equal(0, PktWriter.Check(graph, "surface_targets").Count);
    string xaml = System.Text.Encoding.UTF8.GetString(PktWriter.Files(graph, "surface_targets", PktWriter.StableIds("surface_targets"))
        .Single(file => file.Name.EndsWith(".xaml")).Bytes);
    System.Xml.Linq.XDocument.Parse(xaml.TrimStart('\uFEFF'));
    Equal(true, xaml.Contains("new PreviewSurfaceTarget(&quot;Topo&quot;, False, -2, 1, 4, 3)", StringComparison.Ordinal));
    Equal(true, xaml.Contains("Name=\"Topo\" Type=\"InArgument(asw:SurfaceTarget)\"", StringComparison.Ordinal));
    Equal(true, xaml.Contains("x:Key=\"DeltaX4\">3</InArgument>", StringComparison.Ordinal));
    Equal(true, xaml.Contains("x:Key=\"SurfaceTarget4\">[Topo]</InArgument>", StringComparison.Ordinal));
    Equal(true, xaml.Contains("<x:Null x:Key=\"OffsetTarget4\" />", StringComparison.Ordinal));
    Equal(true, xaml.Contains("x:Key=\"Slope3\">-0.5</InArgument>", StringComparison.Ordinal));
    Equal(true, xaml.Contains("x:Key=\"ReverseSlopeDirection3\">True</InArgument>", StringComparison.Ordinal));
    Equal(true, xaml.Contains("x:Key=\"SurfaceTarget3\">[Topo]</InArgument>", StringComparison.Ordinal));
    Equal(true, xaml.Contains("x:Key=\"DeltaXForLayout3\">4</InArgument>", StringComparison.Ordinal));
});
Test("pkt rejects a target that is not used, used twice, or used with another geometry", () =>
{
    var g = SimpleLinkGraph();
    var unused = g with { Targets = new List<string> { "Extra" } };
    Equal(true, PktWriter.Check(unused, "t").Any(i => i.Contains("'Extra' is not used")));
    var both = g with { Nodes = g.Nodes.Select(n => n is PointNode { Id: "P2" } p ? p with { ElevationTarget = "Offset" } : n).ToList() };
    Equal(true, PktWriter.Check(both, "t").Any(i => i.Contains("offset and as elevation")));
    var other = g with { Nodes = g.Nodes.Select(n => n is PointNode { Id: "P2" } p ? p with { Slope = null } : n).ToList() };
    Equal(true, PktWriter.Check(other, "t").Any(i => i.Contains("only Slope and Delta X")));
});


int FirstDiff(byte[] a, byte[] b) { int i = 0; while (i < a.Length && i < b.Length && a[i] == b[i]) i++; return i; }

Test("pkt is a valid zip with seven files", () =>
{
    var bytes = PktWriter.Write(TwoPoints("3.6"), "test");
    using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes));
    Equal(7, zip.Entries.Count);
});
Test("pkt ids are stable per name", () =>
    Equal(PktWriter.StableIds("a"), PktWriter.StableIds("a")));
Test("pkt ids differ per name", () =>
    Equal(false, PktWriter.StableIds("a").Tool == PktWriter.StableIds("b").Tool));
Test("pkt xaml is well-formed for three points", () =>
{
    var g = new Graph
    {
        Entry = "A",
        Nodes =
    {
        new PointNode { Id = "A", Next = "B" },
        new PointNode { Id = "B", From = "A", Dx = "1.5", Dy = "-0.2", LinkCode = "", Next = "C" },
        new PointNode { Id = "C", From = "B", Dx = "0", Dy = "-1", LinkCode = "" }
    }
    };
    var xaml = PktWriter.Files(g, "t", PktWriter.StableIds("t")).First(f => f.Name.EndsWith(".xaml")).Bytes;
    var doc = System.Xml.Linq.XDocument.Parse(System.Text.Encoding.UTF8.GetString(xaml).TrimStart('\uFEFF'));
    Equal(3, doc.Descendants().Count(e => e.Name.LocalName == "CreatePoint"));
    Equal(3, doc.Descendants().Count(e => e.Name.LocalName == "Reference"));
});
Test("pkt allows a shape without code", () =>
{
    var graph = Make("origin",
        new PointNode { Id = "origin", Next = "north" },
        new PointNode { Id = "north", From = "origin", LinkCode = "Datum", LinkId = "north_edge", Next = "east" },
        new PointNode { Id = "east", From = "north", LinkCode = "Datum", LinkId = "east_edge", Next = "closing" },
        new LinkNode { Id = "closing", Start = "east", End = "origin", Next = "parcel" },
        new ShapeNode { Id = "parcel", Links = "north_edge,east_edge,closing" });
    var bytes = PktWriter.Write(graph, "optional_shape_code");
    using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes));
    using var reader = new StreamReader(zip.Entries.Single(entry => entry.Name.EndsWith(".xaml")).Open());
    string xaml = reader.ReadToEnd();
    Equal(false, xaml.Contains("CreateShape.ShapeCodes", StringComparison.Ordinal));
    Equal(true, xaml.Contains("ShapeNumber=\"parcel\"", StringComparison.Ordinal));
});
Test("pkt allows a link without code", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Next = "L1" },
        new LinkNode { Id = "L1", Start = "P1", End = "P2" });
    var xaml = PktWriter.Files(graph, "link_without_code", PktWriter.StableIds("link_without_code"))
        .First(file => file.Name.EndsWith(".xaml")).Bytes;
    var document = System.Xml.Linq.XDocument.Parse(System.Text.Encoding.UTF8.GetString(xaml).TrimStart('\uFEFF'));
    Equal(1, document.Descendants().Count(element => element.Name.LocalName == "CreateLink"));
    Equal(false, document.Descendants().Any(element => element.Name.LocalName == "CreateLink.LinkCodes"));
});
Test("pkt refuses unconfirmed features", () =>
{
    var g = Make("a", new PointNode { Id = "a", Dx = "W * 2", Slope = "0.02", Code = "Crown", LinkCode = "Top" });
    var ex = Throws2<PktNotSupportedException>(() => PktWriter.Write(g, "t"));
    Equal(true, ex.Issues.Count >= 4);
});
Test("pkt exports branches and preserves a shared continuation", () =>
{
    var graph = Make("p1",
        new PointNode { Id = "p1", Next = "b" },
        new BranchNode { Id = "b", Condition = "false", Then = "yes", Else = "no", Next = "join" },
        new PointNode { Id = "yes", Dx = "5" },
        new PointNode { Id = "no", Dx = "9" },
        new PointNode { Id = "join", From = "p1" });
    var xaml = PktWriter.Files(graph, "branch", PktWriter.StableIds("branch"))
        .First(file => file.Name.EndsWith(".xaml")).Bytes;
    var document = System.Xml.Linq.XDocument.Parse(System.Text.Encoding.UTF8.GetString(xaml).TrimStart('\uFEFF'));
    Equal(1, document.Descendants().Count(element => element.Name.LocalName == "FlowDecision"));
    Equal(4, document.Descendants().Count(element => element.Name.LocalName == "CreatePoint"));
    Equal(true, document.Descendants().Where(element => element.Name.LocalName == "FlowStep.Next")
        .Any(element => element.Descendants().Any(child => child.Name.LocalName == "Reference" && child.Value == "__ReferenceID4")));
});
Test("pkt preserves graph link ids across branch paths", () =>
{
    var graph = Make("P0",
        new PointNode { Id = "P0", Next = "B1" },
        new BranchNode { Id = "B1", Condition = "1", Then = "P1", Else = "P2" },
        new PointNode { Id = "P1", From = "P0", LinkCode = "A", Next = "L1" },
        new LinkNode { Id = "L1", Start = "P0", End = "P1" },
        new PointNode { Id = "P2", From = "P0", LinkCode = "B", Next = "L2" },
        new LinkNode { Id = "L2", Start = "P0", End = "P2" });

    Equal(0, PktWriter.Check(graph, "branch_links").Count);
    string xaml = System.Text.Encoding.UTF8.GetString(PktWriter.Files(graph, "branch_links", PktWriter.StableIds("branch_links"))
        .Single(file => file.Name.EndsWith(".xaml")).Bytes);
    var document = System.Xml.Linq.XDocument.Parse(xaml.TrimStart('\uFEFF'));
    var linkNames = document.Descendants()
        .SelectMany(element => new[]
        {
            element.Attribute("AutoLinkGeometryName")?.Value,
            element.Attribute("LinkNumber")?.Value
        })
        .OfType<string>()
        .Where(name => name != "{x:Null}")
        .ToList();
    Equal(4, linkNames.Count);
    Equal(true, new HashSet<string>(linkNames).SetEquals(new[] { "L1", "L2", "L3", "L4" }));
});
Test("pkt preserves point ids and references", () =>
{
    var graph = Make("X8",
        new PointNode { Id = "X8", Next = "X9" },
        new PointNode { Id = "X9", From = "X8", Next = "L1" },
        new LinkNode { Id = "L1", Start = "X8", End = "X9", Next = "X2" },
        new PointNode { Id = "X2", From = "X9", Dx = "X8.X + 2" });

    Equal(0, PktWriter.Check(graph, "graph_named_points").Count);
    string xaml = System.Text.Encoding.UTF8.GetString(PktWriter.Files(graph, "graph_named_points", PktWriter.StableIds("graph_named_points"))
        .Single(file => file.Name.EndsWith(".xaml")).Bytes);
    var document = System.Xml.Linq.XDocument.Parse(xaml.TrimStart('\uFEFF'));
    var points = document.Descendants().Where(element => element.Name.LocalName == "CreatePoint").ToList();
    Equal("X8", points[0].Attribute("PointNumber")?.Value);
    Equal("X9", points[1].Attribute("PointNumber")?.Value);
    Equal("X2", points[2].Attribute("PointNumber")?.Value);
    Equal("X8", points[1].Attribute("FromPoint")?.Value);
    Equal("X9", points[2].Attribute("FromPoint")?.Value);
    var link = document.Descendants().Single(element => element.Name.LocalName == "CreateLink");
    Equal("X8", link.Attribute("StartPoint")?.Value);
    Equal("X9", link.Attribute("EndPoint")?.Value);
    Equal(true, xaml.Contains("x:Key=\"DeltaX1\">[X8.X+2]</InArgument>", StringComparison.Ordinal));
});
Test("pkt preserves graph ids for points, links, and shapes", () =>
{
    var graph = Make("origin",
        new PointNode { Id = "origin", Next = "north" },
        new PointNode { Id = "north", From = "origin", LinkCode = "Datum", LinkId = "north_edge", Next = "east" },
        new PointNode { Id = "east", From = "north", LinkCode = "Datum", LinkId = "east_edge", Next = "closing" },
        new LinkNode { Id = "closing", Start = "east", End = "origin", Next = "parcel" },
        new ShapeNode { Id = "parcel", Links = "north_edge,east_edge,closing" });

    Equal(0, PktWriter.Check(graph, "graph_geometry_ids").Count);
    string xaml = System.Text.Encoding.UTF8.GetString(PktWriter.Files(graph, "graph_geometry_ids", PktWriter.StableIds("graph_geometry_ids"))
        .Single(file => file.Name.EndsWith(".xaml")).Bytes);
    var document = System.Xml.Linq.XDocument.Parse(xaml.TrimStart('\uFEFF'));
    var points = document.Descendants().Where(element => element.Name.LocalName == "CreatePoint").ToList();
    Equal("origin", points[0].Attribute("PointNumber")?.Value);
    Equal("north", points[1].Attribute("PointNumber")?.Value);
    Equal("north_edge", points[1].Attribute("AutoLinkGeometryName")?.Value);
    Equal("east", points[2].Attribute("PointNumber")?.Value);
    Equal("east_edge", points[2].Attribute("AutoLinkGeometryName")?.Value);
    var link = document.Descendants().Single(element => element.Name.LocalName == "CreateLink");
    Equal("closing", link.Attribute("LinkNumber")?.Value);
    var shape = document.Descendants().Single(element => element.Name.LocalName == "CreateShape");
    Equal("parcel", shape.Attribute("ShapeNumber")?.Value);
    Equal("north_edge,east_edge,closing", shape.Attribute("Links")?.Value);
});
Test("pkt exports connected Logic conditions", () =>
{
    var graph = Make("p1",
        new PointNode { Id = "p1", Next = "branch" },
        new BranchNode { Id = "branch", Condition = "0", Then = "yes", Else = "no" },
        new PointNode { Id = "yes", Dx = "5" },
        new PointNode { Id = "no", Dx = "9" },
        new LogicNode { Id = "logic", Operation = "Greater", A = "2", B = "1" });
    graph = GraphEditor.ConnectData(graph, "logic", "branch", "Condition");
    var files = PktWriter.Files(graph, "branch_logic", PktWriter.StableIds("branch_logic"));
    string xaml = System.Text.Encoding.UTF8.GetString(files.First(file => file.Name.EndsWith(".xaml")).Bytes);
    var document = System.Xml.Linq.XDocument.Parse(xaml.TrimStart('\uFEFF'));
    Equal("[(2 > 1)]", document.Descendants().Single(element => element.Name.LocalName == "FlowDecision")
        .Attribute("Condition")?.Value);
});
Test("pkt refuses bad names and empty graph", () =>
{
    Throws<PktNotSupportedException>(() => PktWriter.Write(TwoPoints("1"), "bad name"));
    Throws<PktNotSupportedException>(() => PktWriter.Write(new Graph { Entry = "" }, "t"));
});

T Throws2<T>(Action body) where T : Exception
{
    try { body(); }
    catch (T ex) { return ex; }
    throw new Exception($"expected {typeof(T).Name}");
}

Test("sample two_points.json exports", () =>
{
    string path = Path.Combine(AppContext.BaseDirectory, "../../../../samples/two_points.json");
    if (!File.Exists(path)) return;
    PktWriter.Write(GraphJson.Load(File.ReadAllText(path)), "two_points");
});

// ---- groups ----
Graph Chain() => Make("P1",
    new PointNode { Id = "P1", Next = "P2" },
    new PointNode { Id = "P2", From = "P1", Dx = "1", Next = "P3" },
    new PointNode { Id = "P3", From = "P2", Dx = "2", LinkCode = "Datum", Next = "P4" },
    new PointNode { Id = "P4", From = "P3", Dx = "3", LinkCode = "Datum" });
string Pts(Graph g) => string.Join(";", Executor.Run(g).Points.Select(p => $"{p.Name}:{p.X}:{p.Y}")) + "|" + string.Join(";", Executor.Run(g).Links);
byte[] XamlOf(Graph g) => PktWriter.Files(g, "grp", PktWriter.StableIds("grp")).First(f => f.Name.EndsWith(".xaml")).Bytes;

Test("group middle of a chain keeps result, pkt and validity", () =>
{
    var g = Chain();
    var grouped = GraphEditor.GroupSelected(g, new[] { "P2", "P3" }, "Lane");
    Equal(3, grouped.Nodes.Count);
    var group = grouped.Nodes.OfType<GroupNode>().Single();
    Equal("P2", group.Entry); Equal("P4", group.Next); Equal(null, group.Nodes.Single(n => n.Id == "P3").Next);
    Equal("Group1", group.Id); Equal(group.Id, grouped.Nodes[0].Next);
    Equal(Pts(g), Pts(grouped));
    Equal(0, GraphValidator.Validate(grouped).Count);
    Equal(true, XamlOf(g).AsSpan().SequenceEqual(XamlOf(grouped)));
    var loaded = GraphJson.Load(GraphJson.Save(grouped));
    Equal(Pts(g), Pts(loaded));
    var back = GraphEditor.Ungroup(grouped, group.Id);
    Equal(string.Join(",", g.Nodes.Select(n => n.Id + ">" + n.Next)), string.Join(",", back.Nodes.Select(n => n.Id + ">" + n.Next)));
});
Test("group the entry and the tail", () =>
{
    var g = Chain();
    var a = GraphEditor.GroupSelected(g, new[] { "P1", "P2" });
    Equal("Group1", a.Entry); Equal(Pts(g), Pts(a));
    var b = GraphEditor.GroupSelected(g, new[] { "P3", "P4" });
    Equal(null, b.Nodes.OfType<GroupNode>().Single().Next); Equal(Pts(g), Pts(b));
    var all = GraphEditor.GroupSelected(g, g.Nodes.Select(n => n.Id).ToList());
    Equal(1, all.Nodes.Count); Equal(Pts(g), Pts(all));
});
Test("nested groups flatten and ungroup one level", () =>
{
    var g = Chain();
    var inner = GraphEditor.GroupSelected(g, new[] { "P2", "P3" });
    var outer = GraphEditor.GroupSelected(inner, new[] { "P1", "Group1" });
    Equal(2, outer.Nodes.Count);
    Equal(Pts(g), Pts(outer));
    Equal(0, GraphValidator.Validate(outer).Count);
    Equal(true, XamlOf(g).AsSpan().SequenceEqual(XamlOf(outer)));
    var one = GraphEditor.Ungroup(outer, "Group2");
    Equal(3, one.Nodes.Count); Equal(true, one.Nodes.Any(n => n is GroupNode)); Equal(Pts(g), Pts(one));
    Equal("Group3", GraphEditor.NewId(outer, "Group"));
});
Test("group with a branch inside and data crossing the border", () =>
{
    var g = Make("P1",
        new PointNode { Id = "P1", Next = "B" },
        new BranchNode { Id = "B", Condition = "0", Then = "Y", Else = "N", Next = "J" },
        new PointNode { Id = "Y", From = "P1", Dx = "5" },
        new PointNode { Id = "N", From = "P1", Dx = "9" },
        new PointNode { Id = "J", From = "P1", Dx = "1" },
        new PropertyNode { Id = "R", Property = "X", DataInputs = new() { ["Element"] = "P1" } },
        new MathNode { Id = "M", DataInputs = new() { ["A"] = "R" }, B = "7" });
    g = GraphEditor.ConnectData(g, "M", "J", "Dx");
    var grouped = GraphEditor.GroupSelected(g, new[] { "B", "Y", "N", "J" });
    Equal(Pts(g), Pts(grouped));
    Equal(0, GraphValidator.Validate(grouped).Count);
    Equal(true, XamlOf(g).AsSpan().SequenceEqual(XamlOf(grouped)));
    var withData = GraphEditor.GroupSelected(g, new[] { "B", "Y", "N", "J", "M" });
    Equal(Pts(g), Pts(withData));
});
Test("group refuses selections that are not one chain", () =>
{
    var g = Make("P1",
        new PointNode { Id = "P1", Next = "B" },
        new BranchNode { Id = "B", Condition = "1", Then = "Y", Else = "N" },
        new PointNode { Id = "Y", Next = "Z" },
        new PointNode { Id = "N", Next = "Z" },
        new PointNode { Id = "Z" });
    Equal(Pts(g), Pts(GraphEditor.GroupSelected(g, new[] { "B", "Y" })));   // the else arm keeps pointing outside
    Throws<ArgumentException>(() => GraphEditor.GroupSelected(g, new[] { "Y", "N" }));   // two entries
    Throws<ArgumentException>(() => GraphEditor.GroupSelected(g, new[] { "P1", "Z" }));  // two entries
    Throws<ArgumentException>(() => GraphEditor.GroupSelected(g, Array.Empty<string>()));
});
Test("group inside a loop body and a function", () =>
{
    var g = Make("s",
        new PointNode { Id = "s", Next = "loop" },
        new LoopNode { Id = "loop", Count = "3", Body = "step" },
        new PointNode { Id = "step", Dx = "i + 1", Next = "step2" },
        new PointNode { Id = "step2", Dx = "1" });
    var grouped = GraphEditor.GroupSelected(g, new[] { "step", "step2" });
    Equal("Group1", ((LoopNode)grouped.Nodes.Single(n => n.Id == "loop")).Body);
    Equal(Pts(g), Pts(grouped));
    var fg = new Graph
    {
        Entry = "o",
        Nodes = { new PointNode { Id = "o", Next = "f" }, new CallNode { Id = "f", Function = "k" } },
        Functions = { ["k"] = new Function { Entry = "G1", Nodes = { new GroupNode { Id = "G1", Entry = "a", Nodes = { new PointNode { Id = "a", Dy = "2" } } } } } }
    };
    Equal(2.0, Executor.Run(fg).Points.Single(p => p.Name == "a").Y);
});
Test("empty group passes through", () =>
{
    var g = Make("P1", new PointNode { Id = "P1", Next = "G1" }, new GroupNode { Id = "G1", Next = "P2" }, new PointNode { Id = "P2", From = "P1", Dx = "4" });
    Equal(4.0, Executor.Run(g).Points.Single(p => p.Name == "P2").X);
});
Test("scope edit writes back into the group", () =>
{
    var grouped = GraphEditor.GroupSelected(Chain(), new[] { "P2", "P3" });
    var scope = GraphEditor.Scope(grouped, new[] { "Group1" });
    Equal("P2", scope.Entry); Equal(2, scope.Nodes.Count);
    scope = GraphEditor.SetField(scope, "P3", "Dx", "10");
    scope = GraphEditor.AddParameter(scope, "W", 2);
    var back = GraphEditor.WithScope(grouped, new[] { "Group1" }, scope);
    Equal(14.0, Executor.Run(back).Points.Single(p => p.Name == "P4").X);
    Equal(1, back.Parameters.Count);
    Equal("P4", back.Nodes.OfType<GroupNode>().Single().Next);
});
Test("validator reports bad group entry and duplicate ids across levels", () =>
{
    var g = Make("G1", new GroupNode { Id = "G1", Entry = "zz", Nodes = { new PointNode { Id = "a" } } });
    Equal(true, GraphValidator.Validate(g).Any(i => i.NodeId == "G1" && i.Field == "Entry"));
    var d = Make("a", new PointNode { Id = "a", Next = "G1" }, new GroupNode { Id = "G1", Entry = "a", Nodes = { new PointNode { Id = "a" } } });
    Equal(true, GraphValidator.Validate(d).Any(i => i.Field == "Id"));
});
Test("removing a group clears data inputs that read its nodes", () =>
{
    var g = Make("P1", new PointNode { Id = "P1", Next = "G1" },
        new GroupNode { Id = "G1", Entry = "S", Next = "P2", Nodes = { new SetNode { Id = "S", Variable = "v", Value = "5" } } },
        new PointNode { Id = "P2", ValueInputs = new() { ["Dx"] = "S" } });
    var r = GraphEditor.Remove(g, "G1");
    Equal(null, ((PointNode)r.Nodes.Single(n => n.Id == "P2")).ValueInputs);
    Equal(null, r.Nodes[0].Next);
});
Test("sample new_subassembly.json groups a branch region", () =>
{
    string path = Path.Combine(AppContext.BaseDirectory, "../../../../samples/new_subassembly.json");
    if (!File.Exists(path)) return;
    var g = GraphJson.Load(File.ReadAllText(path));
    var screenshot = GraphEditor.GroupSelected(g, new[] { "R2", "G1", "B1", "P3", "P4", "R3", "M2" });
    Equal(Pts(g), Pts(screenshot));
    Equal(0, GraphValidator.Validate(screenshot).Count);
    Equal(true, XamlOf(g).AsSpan().SequenceEqual(XamlOf(screenshot)));
    var grouped = GraphEditor.GroupSelected(g, new[] { "B1", "P3", "P4", "P5", "P6", "L1", "L2" });
    Equal(Pts(g), Pts(grouped));
    Equal(0, GraphValidator.Validate(grouped).Count);
    Equal(true, XamlOf(g).AsSpan().SequenceEqual(XamlOf(grouped)));
});
Test("dragging a point inside a group edits it in place", () =>
{
    var g = GraphEditor.GroupSelected(Chain(), new[] { "P2", "P3" });
    var m = PointEditor.Move(g, Executor.Run(g), "P3", 6, 0);
    Equal(true, m.Graph != null);
    Equal("5", ((PointNode)GraphEditor.AllNodes(m.Graph!.Nodes).Single(n => n.Id == "P3")).Dx);
    Equal(3, m.Graph.Nodes.Count);
});
Test("DisconnectDataDeep clears a wire into a grouped node", () =>
{
    var g = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Dx = "0", Next = "P3" },
        new PointNode { Id = "P3", From = "P2" },
        new PropertyNode { Id = "R", Property = "X", DataInputs = new() { ["Element"] = "P1" } });
    g = GraphEditor.ConnectData(g, "R", "P3", "Dx");
    var grouped = GraphEditor.GroupSelected(g, new[] { "P3" });
    Equal("R", ((PointNode)GraphEditor.AllNodes(grouped.Nodes).Single(n => n.Id == "P3")).ValueInputs!["Dx"]);
    var cut = GraphEditor.DisconnectDataDeep(grouped, "P3", "Dx");
    Equal(null, ((PointNode)GraphEditor.AllNodes(cut.Nodes).Single(n => n.Id == "P3")).ValueInputs);
    var cutR = GraphEditor.DisconnectDataDeep(grouped, "R", "Element");
    Equal(null, GraphEditor.AllNodes(cutR.Nodes).Single(n => n.Id == "R").DataInputs);
});
Test("group lets branch arms continue into different outside nodes", () =>
{
    var g = Make("P1",
        new PointNode { Id = "P1", Next = "B" },
        new BranchNode { Id = "B", Condition = "0", Then = "Y", Else = "N" },
        new PointNode { Id = "Y", From = "P1", Dx = "5", Next = "A" },
        new PointNode { Id = "N", From = "P1", Dx = "9", Next = "C" },
        new PointNode { Id = "A", From = "P1", Dx = "1" },
        new PointNode { Id = "C", From = "P1", Dx = "2" });
    var grouped = GraphEditor.GroupSelected(g, new[] { "B", "Y", "N" });
    var group = grouped.Nodes.OfType<GroupNode>().Single();
    Equal(null, group.Next);
    Equal("A", group.Nodes.Single(n => n.Id == "Y").Next);
    Equal(Pts(g), Pts(grouped));
    Equal(0, GraphValidator.Validate(grouped).Count);
    Equal(true, XamlOf(g).AsSpan().SequenceEqual(XamlOf(grouped)));
    var back = GraphEditor.Ungroup(grouped, group.Id);
    Equal(Pts(g), Pts(back));
    var cut = GraphEditor.DisconnectDeep(grouped, "Y", "next");
    Equal(null, GraphEditor.AllNodes(cut.Nodes).Single(n => n.Id == "Y").Next);
});
Test("shape inside a group can use links outside it", () =>
{
    var g = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Dx = "4", LinkCode = "Datum", Next = "P3" },
        new PointNode { Id = "P3", From = "P2", Dy = "-1", LinkCode = "Datum", Next = "L1" },
        new LinkNode { Id = "L1", Start = "P3", End = "P1", Next = "S1" },
        new ShapeNode { Id = "S1", Links = "" });
    var grouped = GraphEditor.GroupSelected(g, new[] { "L1", "S1" });
    var set = GraphEditor.SetShapeBoundary(grouped, "S1", new[] { "P2", "P3", "L1" });
    Equal("L2,L3,L1", ((ShapeNode)GraphEditor.AllNodes(set.Nodes).Single(n => n.Id == "S1")).Links);
    Equal("L2", ((PointNode)set.Nodes.OfType<PointNode>().Single(p => p.Id == "P2")).LinkId);
    Equal(3, Executor.Run(set).Shapes.Single().Links.Count);
    Equal(0, GraphValidator.Validate(set).Count);
});

// ---- shape boundary tests ----
Test("a shape can only use links created before it on its own branch", () =>
{
    var g = Make("P1",
        new PointNode { Id = "P1", Next = "B" },
        new BranchNode { Id = "B", Condition = "1", Then = "A", Else = "C" },
        new PointNode { Id = "A", From = "P1", Dx = "1", LinkCode = "x", Next = "A2" },
        new PointNode { Id = "A2", From = "A", Dx = "1", LinkCode = "x", Next = "LX" },
        new LinkNode { Id = "LX", Start = "A2", End = "P1", Next = "S1" },
        new ShapeNode { Id = "S1", Links = "" },
        new PointNode { Id = "C", From = "P1", Dx = "2", LinkCode = "y" });
    var before = GraphEditor.LinkIdsBefore(g, "S1");
    Equal(true, before.Contains("A") && before.Contains("A2")); Equal(false, before.Contains("C"));
    Equal(1, Executor.Run(GraphEditor.SetShapeBoundary(g, "S1", new[] { "A", "A2", "LX" })).Shapes.Count);
    Throws<ArgumentException>(() => GraphEditor.SetShapeBoundary(g, "S1", new[] { "A", "C" }));
    var bad = g with { Nodes = g.Nodes.Select(n => n.Id == "S1" ? ((ShapeNode)n) with { Links = "A,C" } : n).ToList() };
    Equal(true, GraphValidator.Validate(bad).Any(i => i.NodeId == "S1" && i.Field == "Links" && i.Message.Contains("before this shape")));
    Equal(0, GraphValidator.Validate(GraphEditor.SetShapeBoundary(g, "S1", new[] { "A", "A2", "LX" })).Count);
});
Test("shape link picker identifies point-generated links by point ID", () =>
{
    var graph = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", LinkCode = "Datum", Next = "S1" },
        new ShapeNode { Id = "S1", Links = "" });
    var choice = GraphEditor.LinksBefore(graph, "S1").Single();
    Equal("P2", choice.Id);
    Equal(true, choice.IsPointLink);
});
Test("shape links must be closed", () =>
{
    var g = Make("P1",
        new PointNode { Id = "P1", Next = "P2" },
        new PointNode { Id = "P2", From = "P1", Dx = "4", LinkCode = "d", Next = "P3" },
        new PointNode { Id = "P3", From = "P2", Dy = "-1", LinkCode = "d", Next = "L1" },
        new LinkNode { Id = "L1", Start = "P3", End = "P1", Next = "S1" },
        new ShapeNode { Id = "S1", Links = "P2,P3" });
    Equal(true, GraphValidator.Validate(g).Any(i => i.NodeId == "S1" && i.Message.Contains("not closed")));
    var ex = Throws2<PktNotSupportedException>(() => PktWriter.Write(g, "open_shape"));
    Equal(true, ex.Issues.Any(i => i.Contains("not closed")));
    var closed = GraphEditor.SetField(g, "S1", "Links", "P2,P3,L1");
    Equal(0, GraphValidator.Validate(closed).Count);
});
Console.WriteLine($"{passed} passed, {failed} failed");
if (failed > 0) Environment.ExitCode = 1;
