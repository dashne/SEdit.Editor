namespace SEdit.Core;

/// <summary>Immutable edits on the top-level nodes of a graph. Every method returns a new graph.</summary>
public static class GraphEditor
{
    private static readonly StringComparer IdComparer = StringComparer.OrdinalIgnoreCase;
    public sealed record AuxiliaryLinkOutput(string ProducerId, string Id);

    public static IReadOnlyList<string> NumericInputFields { get; } =
        ["Dx", "Dy", "Angle", "Distance", "Slope", "InterpolateParameter"];
    public static IReadOnlyList<string> Pins(Node node) => node switch
    {
        PropertyNode or MathNode or LogicNode or BaselineNode or SENode or CantNode => Array.Empty<string>(),
        BranchNode => new[] { "then", "else", "next" },
        LayoutModeNode => new[] { "layout", "normal", "next" },
        LoopNode => new[] { "body", "next" },
        _ => new[] { "next" }
    };

    public static string? GetPin(Node node, string pin) => (node, pin) switch
    {
        (BranchNode b, "then") => b.Then,
        (BranchNode b, "else") => b.Else,
        (LayoutModeNode n, "layout") => n.Layout,
        (LayoutModeNode n, "normal") => n.Normal,
        (LoopNode l, "body") => l.Body,
        (_, "next") => node.Next,
        _ => throw new ArgumentException($"{node.GetType().Name} has no pin '{pin}'")
    };

    private static Node WithPin(Node node, string pin, string? target)
    {
        GetPin(node, pin); // validates
        return (node, pin) switch
        {
            (BranchNode b, "then") => b with { Then = target },
            (BranchNode b, "else") => b with { Else = target },
            (LayoutModeNode n, "layout") => n with { Layout = target },
            (LayoutModeNode n, "normal") => n with { Normal = target },
            (LoopNode l, "body") => l with { Body = target ?? "" },
            (PointNode n, _) => n with { Next = target },
            (LinkNode n, _) => n with { Next = target },
            (SetNode n, _) => n with { Next = target },
            (BranchNode n, _) => n with { Next = target },
            (LayoutModeNode n, _) => n with { Next = target },
            (LoopNode n, _) => n with { Next = target },
            (CallNode n, _) => n with { Next = target },
            (ShapeNode n, _) => n with { Next = target },
            (OutputNode n, _) => n with { Next = target },
            (GroupNode n, _) => n with { Next = target },
            _ => throw new ArgumentException("unsupported node")
        };
    }

    private static Graph Replace(Graph graph, Node updated) =>
        graph with { Nodes = graph.Nodes.Select(n => IdComparer.Equals(n.Id, updated.Id) ? updated : n).ToList() };

    private static Node Get(Graph graph, int index) =>
        graph.Nodes[index < 0 ? graph.Nodes.Count + index : index];

    private static Node Get(Graph graph, string id) =>
        graph.Nodes.FirstOrDefault(n => IdComparer.Equals(n.Id, id)) ?? throw new KeyNotFoundException($"node '{id}' not found");

    private static List<string> SplitIds(string value) =>
        value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();

    public static Graph Connect(Graph graph, string fromId, string pin, string toId)
    {
        Node target = Get(graph, toId);
        return Replace(graph, WithPin(Get(graph, fromId), pin, target.Id));
    }

    public static Graph Disconnect(Graph graph, string fromId, string pin) =>
        Replace(graph, WithPin(Get(graph, fromId), pin, null));

    public static Graph ConnectValue(Graph graph, string fromId, string toId, string field, string? outputPin = null)
    {
        if (!NumericInputFields.Contains(field, StringComparer.Ordinal))
            throw new ArgumentException($"'{field}' is not a numeric Point field");
        Node source = Get(graph, fromId);
        if (OutputType(source, outputPin) != DataType.Number)
            throw new ArgumentException($"'{fromId}' does not output a number");
        if (Get(graph, toId) is not PointNode target)
            throw new ArgumentException($"'{toId}' is not a Point node");

        var inputs = target.ValueInputs is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(target.ValueInputs, StringComparer.Ordinal);
        inputs[field] = source.Id;
        var ports = target.ValueInputPorts is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(target.ValueInputPorts, StringComparer.Ordinal);
        if (source is (BaselineNode or SENode or CantNode) && outputPin != null)
            ports[field] = outputPin;
        else
            ports.Remove(field);
        return Replace(graph, target with
        {
            ValueInputs = inputs,
            ValueInputPorts = ports.Count == 0 ? null : ports
        });
    }

    public static DataType? OutputType(Node node) => node switch
    {
        AuxiliaryCurveNode => null,
        PointNode or LinkNode => DataType.Element,
        SetNode or MathNode => DataType.Number,
        LogicNode => DataType.Boolean,
        PropertyNode property when property.Property is "X" or "Y" or "Offset" or "Elevation" or "DistanceTo" or "SlopeTo"
            or "Slope" or "Length" or "XLength" or "YLength" or "MaxY" or "MinY"
            or "LinearRegressionSlope" or "LinearRegressionInterceptY" or "MaxInterceptY" or "MinInterceptY" => DataType.Number,
        PropertyNode { Property: "HasCode" or "IsValid" or "HasIntersection" } => DataType.Boolean,
        PropertyNode { Property: "StartPoint" or "EndPoint" } => DataType.Element,
        PropertyNode { Property: "Id" or "Code" or "Start" or "End" } => DataType.String,
        BaselineNode { Property: not null } => DataType.Number,
        _ => null
    };

    public static DataType? OutputType(Node node, string? outputPin)
    {
        if (outputPin == null) return OutputType(node);
        return node switch
        {
            AuxiliaryPointNode { AddLink: true } point when outputPin == PointNode.LinkOutputPin && HasPointFrom(point) => DataType.Element,
            AuxiliaryCurveNode when outputPin == PointNode.LinkOutputPin => DataType.Element,
            AuxiliaryCurveNode => null,
            OffsetGeometryNode when outputPin == OffsetGeometryNode.LinksOutputPin => DataType.Element,
            LoopGeometryNode when outputPin == LoopGeometryNode.LinksOutputPin => DataType.Element,
            LoopGeometryNode when outputPin == LoopGeometryNode.LastPointOutputPin => DataType.Element,
            PointNode when outputPin == PointNode.PointOutputPin => DataType.Element,
            PointNode point when outputPin == PointNode.LinkOutputPin && HasPointFrom(point) && point.LinkCode != null => DataType.Element,
            LinkNode when outputPin == PointNode.LinkOutputPin => DataType.Element,
            SetNode when outputPin == "value" => DataType.Number,
            BaselineNode baseline when baseline.PropertyForOutputPin(outputPin) != null => DataType.Number,
            SENode when SENode.TypeForOutputPin(outputPin) is { } type => type,
            CantNode when CantNode.TypeForOutputPin(outputPin) is { } type => type,
            PropertyNode or MathNode or LogicNode when outputPin == "data:Value" => OutputType(node),
            _ => null
        };
    }

    public static DataType? InputType(Node node, string input) => node switch
    {
        _ when IsGeometryReferenceInput(node, input) => DataType.Element,
        PointNode when NumericInputFields.Contains(input, StringComparer.Ordinal) => DataType.Number,
        PropertyNode when input == "Element" => DataType.Element,
        PropertyNode property when input == "OtherPoint" && (property.Property is "DistanceTo" or "SlopeTo") => DataType.Element,
        PropertyNode property when input == "OtherLink" && property.Property == "HasIntersection" => DataType.Element,
        PropertyNode property when input == "Slope" && (property.Property is "MaxInterceptY" or "MinInterceptY") => DataType.Number,
        MathNode when input is "A" or "B" => DataType.Number,
        LogicNode logic when (input == "A" || input == "B" && logic.Operation != "Not") =>
            logic.Operation is "And" or "Or" or "Not" ? DataType.Boolean : DataType.Number,
        BranchNode when input == "Condition" => DataType.Boolean,
        _ => null
    };

    public static bool IsGeometryReferenceInput(Node node, string input) =>
        IsPointReferenceInput(node, input) || IsLinkReferenceInput(node, input);

    public static bool IsMultiLinkInput(Node node, string input) =>
        (node is OffsetGeometryNode or LoopGeometryNode || node is ShapeNode && input == "Links") &&
        (input == "Links" || input.StartsWith("Links#", StringComparison.Ordinal) &&
         int.TryParse(input.AsSpan("Links#".Length), out int slot) && slot > 0);

    public static IReadOnlyList<string> LinkInputSlots(Node node) =>
        node is OffsetGeometryNode or LoopGeometryNode or ShapeNode ? ["Links"] : Array.Empty<string>();

    public static IReadOnlyList<string> OffsetOutputLinkIds(Graph graph, OffsetGeometryNode target)
    {
        Graph flattened = Flatten(graph);
        var reserved = new List<string>();
        foreach (Node candidate in flattened.Nodes)
        {
            if (candidate is LoopGeometryNode loop)
            {
                int repetitions = int.TryParse(loop.LoopRepetition, out int parsed) ? Math.Clamp(parsed, 1, 100) : 1;
                var loopIds = new List<string> { loop.LinkId ?? loop.Id };
                while (loopIds.Count < repetitions)
                    loopIds.Add(NewId(graph, "L", reserved.Concat(loopIds)));
                reserved.AddRange(loopIds.Skip(1));
                continue;
            }
            if (candidate is not OffsetGeometryNode offset) continue;
            int count = SplitIds(offset.Links).Distinct(IdComparer).Count();
            foreach (var edge in DataInputEdges(offset).Where(edge => IsMultiLinkInput(offset, edge.Input)))
            {
                Node? source = flattened.Nodes.FirstOrDefault(node => IdComparer.Equals(node.Id, edge.SourceId));
                count += source is OffsetGeometryNode offsetSource && edge.OutputPort == OffsetGeometryNode.LinksOutputPin
                    ? Math.Max(1, SplitIds(offsetSource.Links).Distinct(IdComparer).Count() +
                        DataInputEdges(offsetSource).Count(sourceEdge => IsMultiLinkInput(offsetSource, sourceEdge.Input)))
                    : source is LoopGeometryNode && edge.OutputPort == LoopGeometryNode.LinksOutputPin
                        ? Math.Max(1, int.TryParse(((LoopGeometryNode)source).LoopRepetition, out int repetitions) ? repetitions : 1)
                        : 1;
            }
            var outputs = new List<string> { offset.LinkId ?? offset.Id };
            while (outputs.Count < Math.Max(1, count))
            {
                string generatedId = NewId(graph, "L", reserved.Concat(outputs));
                outputs.Add(generatedId);
            }
            if (IdComparer.Equals(offset.Id, target.Id)) return outputs;
            reserved.AddRange(outputs);
        }
        return [target.LinkId ?? target.Id];
    }

    public static string DataInputConnectorKey(Node node, string input) =>
        IsMultiLinkInput(node, input) ? "Links" : input;

    public static IEnumerable<(string Input, string SourceId, string? OutputPort)> DataInputEdges(Node node)
    {
        if (node.DataInputs != null)
            foreach (var (input, sourceId) in node.DataInputs)
                yield return (input, sourceId, node.DataInputPorts?.GetValueOrDefault(input));
        if (node.DataInputConnections != null)
            foreach (var (input, connections) in node.DataInputConnections)
                foreach (DataInputConnection connection in connections)
                    yield return (input, connection.SourceId, connection.OutputPort);
    }

    public static bool HasDataInputConnection(Node node, string input)
    {
        string connectorKey = DataInputConnectorKey(node, input);
        return DataInputEdges(node).Any(edge => DataInputConnectorKey(node, edge.Input) == connectorKey);
    }

    public static bool IsPointReferenceInput(Node node, string input) =>
        Fields(node).Any(field => field.Name == input) && node switch
        {
            AuxiliaryIntersectionNode or IntersectionPointNode => input is "Point" or "Point1" or "Point2",
            AuxiliaryMarkPointNode => input == "From",
            AuxiliaryCurveNode or CurveNode => input is "StartPoint" or "CenterPoint" or "ArcPoint" or "EndPoint",
            PointNode => input is "From" or "ReferencePoint" or "DestinationPoint",
            LinkNode => input is "Start" or "End",
            CallNode => input == "At",
            _ => false
        };

    public static bool IsGeometryOutputAvailableBefore(Graph graph, string sourceId, string? outputPin, string targetId)
    {
        var earlier = PreviousNodes(graph, targetId).Select(node => node.Id).ToHashSet(IdComparer);
        return Resolve(sourceId, outputPin, new HashSet<string>(IdComparer));

        bool Resolve(string id, string? port, HashSet<string> visited)
        {
            if (!visited.Add(id)) return false;
            Node? source = AllNodes(graph.Nodes).FirstOrDefault(node => IdComparer.Equals(node.Id, id));
            if (source == null) return false;
            if (source is PointNode or LinkNode) return earlier.Contains(id);
            if (source is PropertyNode { Property: "StartPoint" or "EndPoint" } endpoint &&
                endpoint.DataInputs?.TryGetValue("Element", out string? elementId) == true && elementId != null)
                return Resolve(elementId, endpoint.DataInputPorts?.GetValueOrDefault("Element"), visited);
            return false;
        }
    }

    public static bool IsAuxiliaryLinkOutput(Node node, string? outputPin) =>
        node is AuxiliaryLinkNode ||
        node is AuxiliaryPointNode { AddLink: true } point && HasPointFrom(point) && outputPin == PointNode.LinkOutputPin;

    public static bool IsLinkReferenceInput(Node node, string input) =>
        IsMultiLinkInput(node, input) || Fields(node).Any(field => field.Name == input) && node switch
        {
            AuxiliaryIntersectionNode or IntersectionPointNode => input is "Link" or "Link1" or "Link2",
            FilletArcNode => input is "FirstLink" or "SecondLink",
            OffsetGeometryNode or LoopGeometryNode => false,
            DaylightRoundingNode => input == "DaylightLink",
            ShapeNode => input == "Links",
            _ => false
        };

    public static bool IsPointOutput(Node node, string? outputPin) => node switch
    {
        LoopGeometryNode when outputPin == LoopGeometryNode.LastPointOutputPin => true,
        PointNode when outputPin is null or PointNode.PointOutputPin => true,
        PropertyNode { Property: "StartPoint" or "EndPoint" } when outputPin is null or "data:Value" => true,
        _ => false
    };

    public static bool IsLinkOutput(Node node, string? outputPin) => node switch
    {
        LoopGeometryNode when outputPin == LoopGeometryNode.LinksOutputPin => true,
        OffsetGeometryNode when outputPin == OffsetGeometryNode.LinksOutputPin => true,
        PointNode point when outputPin == PointNode.LinkOutputPin &&
            (point is AuxiliaryPointNode { AddLink: true } && HasPointFrom(point) || point.LinkCode != null && HasPointFrom(point)) => true,
        LinkNode when outputPin is null or PointNode.LinkOutputPin => true,
        _ => false
    };

    public static Graph ConnectData(Graph graph, string fromId, string toId, string input, string? outputPin = null)
    {
        Node target = Get(graph, toId);
        DataType expected = InputType(target, input)
            ?? throw new ArgumentException($"'{input}' is not a data input on '{toId}'");
        Node source = Get(graph, fromId);
        DataType actual = OutputType(source, outputPin)
            ?? throw new ArgumentException($"'{fromId}' has no compatible data output");
        if (actual != expected)
            throw new ArgumentException($"Cannot connect {actual} output to {expected} input");
        if (source is LoopGeometryNode && outputPin == LoopGeometryNode.LinksOutputPin && !IsMultiLinkInput(target, input))
            throw new ArgumentException($"'{LoopGeometryNode.LinksOutputPin}' must connect to a multi-link input");
        if (source is OffsetGeometryNode && outputPin == OffsetGeometryNode.LinksOutputPin && !IsMultiLinkInput(target, input))
            throw new ArgumentException($"'{OffsetGeometryNode.LinksOutputPin}' must connect to a multi-link input");
        if (target is PropertyNode property)
        {
            if (input == "Element" && !PropertyNode.PropertiesFor(source, outputPin).Contains(property.Property, StringComparer.Ordinal))
                throw new ArgumentException($"'{property.Property}' is not available on '{source.Id}'");
            if (input == "OtherPoint" && !IsPointOutput(source, outputPin))
                throw new ArgumentException($"'{source.Id}' does not output a Point");
            if (input == "OtherLink" && !IsLinkOutput(source, outputPin))
                throw new ArgumentException($"'{source.Id}' does not output a Link");
        }
        if (IsPointReferenceInput(target, input) && !IsPointOutput(source, outputPin))
            throw new ArgumentException($"'{source.Id}' does not output a Point");
        if (IsLinkReferenceInput(target, input) && !IsLinkOutput(source, outputPin))
            throw new ArgumentException($"'{source.Id}' does not output a Link");
        if (IsGeometryReferenceInput(target, input) &&
            !IsGeometryOutputAvailableBefore(graph, source.Id, outputPin, target.Id))
            throw new ArgumentException($"'{source.Id}' is not available before '{target.Id}' on its execution path");
        if (target is PointNode && NumericInputFields.Contains(input, StringComparer.Ordinal))
            return ConnectValue(graph, source.Id, target.Id, input, outputPin);
        if (IsMultiLinkInput(target, input))
            return ConnectMultiLinkData(graph, target, source, outputPin);
        var inputs = target.DataInputs is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(target.DataInputs, StringComparer.Ordinal);
        inputs[input] = source.Id;
        var ports = target.DataInputPorts is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(target.DataInputPorts, StringComparer.Ordinal);
        if (source is PointNode && outputPin == PointNode.LinkOutputPin)
            ports[input] = PointNode.LinkOutputPin;
        else if (source is LoopGeometryNode && outputPin == LoopGeometryNode.LinksOutputPin)
            ports[input] = LoopGeometryNode.LinksOutputPin;
        else if (source is OffsetGeometryNode && outputPin == OffsetGeometryNode.LinksOutputPin)
            ports[input] = OffsetGeometryNode.LinksOutputPin;
        else if (source is LoopGeometryNode && outputPin == LoopGeometryNode.LastPointOutputPin)
            ports[input] = LoopGeometryNode.LastPointOutputPin;
        else if (source is (BaselineNode or SENode or CantNode) && outputPin != null)
            ports[input] = outputPin;
        else
            ports.Remove(input);
        return Replace(graph, target with
        {
            DataInputs = inputs,
            DataInputPorts = ports.Count == 0 ? null : ports
        });
    }

    private static Graph ConnectMultiLinkData(Graph graph, Node target, Node source, string? outputPort)
    {
        var connections = target.DataInputConnections is null
            ? new Dictionary<string, List<DataInputConnection>>(StringComparer.Ordinal)
            : target.DataInputConnections.ToDictionary(entry => entry.Key, entry => entry.Value.ToList(), StringComparer.Ordinal);
        var links = connections.GetValueOrDefault("Links") ?? new List<DataInputConnection>();

        void Add(string sourceId, string? port)
        {
            if (!links.Any(connection => IdComparer.Equals(connection.SourceId, sourceId) && connection.OutputPort == port))
                links.Add(new DataInputConnection(sourceId, port));
        }

        if (target.DataInputs != null)
            foreach (var (input, sourceId) in target.DataInputs.Where(entry => IsMultiLinkInput(target, entry.Key)))
                Add(sourceId, target.DataInputPorts?.GetValueOrDefault(input));
        Add(source.Id, outputPort);
        connections["Links"] = links;

        var remainingInputs = target.DataInputs?.Where(entry => !IsMultiLinkInput(target, entry.Key))
            .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        var remainingPorts = target.DataInputPorts?.Where(entry => remainingInputs?.ContainsKey(entry.Key) == true)
            .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        return Replace(graph, target with
        {
            DataInputs = remainingInputs is { Count: > 0 } ? remainingInputs : null,
            DataInputPorts = remainingPorts is { Count: > 0 } ? remainingPorts : null,
            DataInputConnections = connections
        });
    }

    public static Graph DisconnectData(Graph graph, string toId, string input)
    {
        Node target = Get(graph, toId);
        if (target is PointNode point && point.ValueInputs?.ContainsKey(input) == true)
            return DisconnectValue(graph, toId, input);
        if (IsMultiLinkInput(target, input))
        {
            Node updated = WithoutMultiLinkInputs(target);
            return updated == target ? graph : Replace(graph, updated);
        }
        if (target.DataInputs is null || !target.DataInputs.ContainsKey(input)) return graph;
        var inputs = new Dictionary<string, string>(target.DataInputs, StringComparer.Ordinal);
        inputs.Remove(input);
        var ports = target.DataInputPorts is null
            ? null
            : target.DataInputPorts.Where(port => port.Key != input)
                .ToDictionary(port => port.Key, port => port.Value, StringComparer.Ordinal);
        return Replace(graph, target with
        {
            DataInputs = inputs.Count == 0 ? null : inputs,
            DataInputPorts = ports is { Count: > 0 } ? ports : null
        });
    }

    public static Graph DisconnectDataConnection(Graph graph, string toId, string input, string sourceId, string? outputPort)
    {
        Node target = Get(graph, toId);
        if (!IsMultiLinkInput(target, input)) return DisconnectData(graph, toId, input);
        Node updated = WithoutMultiLinkSource(target, sourceId, outputPort);
        return updated == target ? graph : Replace(graph, updated);
    }

    private static Node WithoutMultiLinkInputs(Node target)
    {
        var connections = target.DataInputConnections?.Where(entry => !IsMultiLinkInput(target, entry.Key))
            .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        var inputs = target.DataInputs?.Where(entry => !IsMultiLinkInput(target, entry.Key))
            .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        var ports = target.DataInputPorts?.Where(entry => inputs?.ContainsKey(entry.Key) == true)
            .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        return target with
        {
            DataInputs = inputs is { Count: > 0 } ? inputs : null,
            DataInputPorts = ports is { Count: > 0 } ? ports : null,
            DataInputConnections = connections is { Count: > 0 } ? connections : null
        };
    }

    private static Node WithoutMultiLinkSource(Node target, string sourceId, string? outputPort)
    {
        var connections = target.DataInputConnections?.ToDictionary(entry => entry.Key, entry => entry.Value.ToList(), StringComparer.Ordinal);
        if (connections != null)
            foreach (string input in connections.Keys.Where(input => IsMultiLinkInput(target, input)).ToList())
            {
                connections[input].RemoveAll(connection => IdComparer.Equals(connection.SourceId, sourceId) &&
                    (outputPort == null || connection.OutputPort == null || connection.OutputPort == outputPort));
                if (connections[input].Count == 0) connections.Remove(input);
            }
        var inputs = target.DataInputs?.ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        var ports = target.DataInputPorts?.ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        if (inputs != null)
            foreach (string input in inputs.Keys.Where(input => IsMultiLinkInput(target, input) && IdComparer.Equals(inputs[input], sourceId)).ToList())
            {
                inputs.Remove(input);
                ports?.Remove(input);
            }
        return target with
        {
            DataInputs = inputs is { Count: > 0 } ? inputs : null,
            DataInputPorts = ports is { Count: > 0 } ? ports : null,
            DataInputConnections = connections is { Count: > 0 } ? connections : null
        };
    }

    public static Graph DisconnectValue(Graph graph, string toId, string field)
    {
        if (!NumericInputFields.Contains(field, StringComparer.Ordinal))
            throw new ArgumentException($"'{field}' is not a numeric Point field");
        if (Get(graph, toId) is not PointNode target)
            throw new ArgumentException($"'{toId}' is not a Point node");
        if (target.ValueInputs is null || !target.ValueInputs.ContainsKey(field)) return graph;

        var inputs = new Dictionary<string, string>(target.ValueInputs, StringComparer.Ordinal);
        inputs.Remove(field);
        var ports = target.ValueInputPorts?.Where(port => port.Key != field)
            .ToDictionary(port => port.Key, port => port.Value, StringComparer.Ordinal);
        return Replace(graph, target with
        {
            ValueInputs = inputs.Count == 0 ? null : inputs,
            ValueInputPorts = ports is { Count: > 0 } ? ports : null
        });
    }

    public static string NewId(Graph graph, string prefix, IEnumerable<string>? reservedIds = null)
    {
        prefix = prefix.ToLowerInvariant() switch
        {
            "p" or "point" => "P",
            "l" or "link" => "L",
            "s" or "shape" => "S",
            _ => prefix
        };
        var reserved = new HashSet<string>(reservedIds ?? Enumerable.Empty<string>(), IdComparer);
        if (string.Equals(prefix, "AL", StringComparison.OrdinalIgnoreCase))
            reserved.UnionWith(AuxiliaryLinkOutputs(graph).Select(output => output.Id));
        for (int n = 1; ; n++)
        {
            string id = $"{prefix}{n}";
            var all = AllNodes(graph.Nodes).ToList();
            if (all.All(x => !IdComparer.Equals(x.Id, id)) &&
                all.OfType<PointNode>().All(point => !IdComparer.Equals(point.LinkId, id)) &&
                all.OfType<PointNode>().All(point => !IdComparer.Equals(point.PointId, id)) &&
                all.OfType<AuxiliarySurfaceLinkNode>().All(link =>
                    !IdComparer.Equals(link.StartPointName, id) && !IdComparer.Equals(link.EndPointName, id)) &&
                all.OfType<SurfaceLinkNode>().All(link =>
                    !IdComparer.Equals(link.StartPointName, id) && !IdComparer.Equals(link.EndPointName, id) &&
                    !IdComparer.Equals(link.LinkId, id)) &&
                all.OfType<DaylightRoundingNode>().All(link =>
                    !IdComparer.Equals(link.StartPointName, id) && !IdComparer.Equals(link.EndPointName, id) && !IdComparer.Equals(link.LinkId, id)) &&
                all.OfType<CurveNode>().All(curve => !IdComparer.Equals(curve.LinkId, id)) &&
                all.OfType<FilletArcNode>().All(fillet => !IdComparer.Equals(fillet.LinkId, id) &&
                    !IdComparer.Equals(fillet.StartPointName, id) && !IdComparer.Equals(fillet.EndPointName, id)) &&
                all.OfType<OffsetGeometryNode>().All(offset => !IdComparer.Equals(offset.LinkId, id) &&
                    !IdComparer.Equals(offset.StartPointName, id) && !IdComparer.Equals(offset.EndPointName, id)) &&
                all.OfType<LoopGeometryNode>().All(loop => !IdComparer.Equals(loop.LinkId, id) &&
                    !IdComparer.Equals(loop.StartPointName, id) && !IdComparer.Equals(loop.EndPointName, id)) &&
                !reserved.Contains(id)) return id;
        }
    }

    public static (string Start, string End) NewSurfaceLinkPointNames(Graph graph, string prefix = "AP")
    {
        string start = NewId(graph, prefix);
        return (start, NewId(graph, prefix, [start]));
    }

    public static string PointOutputId(PointNode point) => point.PointId ?? point.Id;
    public static bool HasPointFrom(PointNode point) => point.From != null || point.DataInputs?.ContainsKey("From") == true;

    public static Graph EnsureGeneratedPointIds(Graph graph)
    {
        static DaylightRoundingNode EnsureDaylightRoundingIds(Graph current, DaylightRoundingNode node)
        {
            string linkId = string.IsNullOrWhiteSpace(node.LinkId) ? NewId(current, "L") : node.LinkId;
            string start = string.IsNullOrWhiteSpace(node.StartPointName) ? NewId(current, "P") : node.StartPointName;
            string end = string.IsNullOrWhiteSpace(node.EndPointName) ? NewId(current, "P", [start]) : node.EndPointName;
            return node with { LinkId = linkId, StartPointName = start, EndPointName = end, Start = start, End = end };
        }

        static List<Node> EnsureNodes(string entry, List<Node> source)
        {
            var current = new Graph { Entry = entry, Nodes = source };
            foreach (Node node in Flatten(current).Nodes.ToList())
            {
                Node? updated = node switch
                {
                    IntersectionPointNode point when string.IsNullOrWhiteSpace(point.PointId) => point with { PointId = NewId(current, "P") },
                    GetMarkPointNode point when string.IsNullOrWhiteSpace(point.PointId) => point with { PointId = NewId(current, "P") },
                    AuxiliaryIntersectionNode point when string.IsNullOrWhiteSpace(point.PointId) => point with { PointId = NewId(current, "AP") },
                    AuxiliaryMarkPointNode point when string.IsNullOrWhiteSpace(point.PointId) => point with { PointId = NewId(current, "AP") },
                    DaylightRoundingNode daylight => EnsureDaylightRoundingIds(current, daylight),
                    FilletArcNode fillet => EnsureFilletArcIds(current, fillet),
                    OffsetGeometryNode offset => EnsureOffsetGeometryIds(current, offset),
                    LoopGeometryNode loop => EnsureLoopGeometryIds(current, loop),
                    _ => null
                };
                if (updated != null) current = ReplaceDeep(current, updated);
            }
            return current.Nodes;
        }

        var functions = graph.Functions.ToDictionary(pair => pair.Key,
            pair => pair.Value with { Nodes = EnsureNodes(pair.Value.Entry, pair.Value.Nodes) });
        return graph with { Nodes = EnsureNodes(graph.Entry, graph.Nodes), Functions = functions };
    }

    private static FilletArcNode EnsureFilletArcIds(Graph graph, FilletArcNode node)
    {
        string linkId = string.IsNullOrWhiteSpace(node.LinkId) ? NewId(graph, "L") : node.LinkId;
        string start = string.IsNullOrWhiteSpace(node.StartPointName) ? NewId(graph, "P") : node.StartPointName;
        string end = string.IsNullOrWhiteSpace(node.EndPointName) ? NewId(graph, "P", [start]) : node.EndPointName;
        return node with { LinkId = linkId, StartPointName = start, EndPointName = end, Start = start, End = end };
    }

    private static OffsetGeometryNode EnsureOffsetGeometryIds(Graph graph, OffsetGeometryNode node)
    {
        string linkId = string.IsNullOrWhiteSpace(node.LinkId) ? NewId(graph, "L") : node.LinkId;
        string start = string.IsNullOrWhiteSpace(node.StartPointName) ? NewId(graph, "P") : node.StartPointName;
        string end = string.IsNullOrWhiteSpace(node.EndPointName) ? NewId(graph, "P", [start]) : node.EndPointName;
        return node with { LinkId = linkId, StartPointName = start, EndPointName = end, Start = start, End = end };
    }

    private static LoopGeometryNode EnsureLoopGeometryIds(Graph graph, LoopGeometryNode node)
    {
        string linkId = string.IsNullOrWhiteSpace(node.LinkId) ? NewId(graph, "L") : node.LinkId;
        string start = string.IsNullOrWhiteSpace(node.StartPointName) ? NewId(graph, "P") : node.StartPointName;
        string end = string.IsNullOrWhiteSpace(node.EndPointName) ? NewId(graph, "P", [start]) : node.EndPointName;
        return node with { LinkId = linkId, StartPointName = start, EndPointName = end, Start = start, End = end };
    }

    /// <summary>Generated AL IDs in graph order; Surface Link profile segments remain internal to one output.</summary>
    public static IReadOnlyList<AuxiliaryLinkOutput> AuxiliaryLinkOutputs(Graph graph)
    {
        Graph flattened = Flatten(graph);
        var outputs = new List<AuxiliaryLinkOutput>();
        int nextId = 1;
        foreach (Node node in flattened.Nodes)
        {
            int count = node switch
            {
                AuxiliaryPointNode point when point is not AuxiliaryIntersectionNode and not AuxiliaryMarkPointNode &&
                    point.AddLink && HasPointFrom(point) => 1,
                AuxiliarySurfaceLinkNode => 1,
                AuxiliaryCurveNode => 1,
                AuxiliaryLinkNode link when link is not AuxiliaryCurveNode => 1,
                _ => 0
            };
            for (int segment = 0; segment < count; segment++)
                outputs.Add(new AuxiliaryLinkOutput(node.Id, $"AL{nextId++}"));
        }
        return outputs;
    }

    /// <summary>Adds the node; the first node added becomes the entry.</summary>
    public static Graph Add(Graph graph, Node node)
    {
        if (graph.Nodes.Any(n => IdComparer.Equals(n.Id, node.Id))) throw new ArgumentException($"duplicate id '{node.Id}'");
        var nodes = graph.Nodes.Append(node).ToList();
        string entry = string.IsNullOrEmpty(graph.Entry) ? node.Id : graph.Entry;
        return EnsureGeneratedPointIds(graph with { Nodes = nodes, Entry = entry });
    }

    public static Graph Remove(Graph graph, string id)
    {
        var removed = Get(graph, id);
        var removedNodes = removed is GroupNode removedGroup
            ? AllNodes(removedGroup.Nodes).Append(removed).ToList()
            : new List<Node> { removed };
        var gonePoints = removedNodes.OfType<PointNode>()
            .SelectMany(node => new[] { node.Id, node.PointId }.Where(name => !string.IsNullOrWhiteSpace(name)))
            .ToHashSet(IdComparer);
        var gone = removedNodes.SelectMany(node => node is PointNode { LinkId: { } linkId }
                ? new[] { node.Id, linkId }
                : new[] { node.Id })
            .ToHashSet(IdComparer);
        //var gone = new HashSet<string>(IdComparer) { id };
        var result = graph with { Nodes = graph.Nodes.Where(n => n.Id != id).ToList() };
        foreach (var node in result.Nodes)
            foreach (var pin in Pins(node))
                if (IdComparer.Equals(GetPin(node, pin), id)) result = Replace(result, WithPin(Get(result, node.Id), pin, null));

        foreach (var node in result.Nodes.ToList())
        {
            if (node.DataInputs is { } dataInputs && dataInputs.Values.Any(sourceId => gone.Contains(sourceId)))
            {
                var remaining = dataInputs.Where(input => !gone.Contains(input.Value))
                    .ToDictionary(input => input.Key, input => input.Value, StringComparer.Ordinal);
                var ports = node.DataInputPorts?.Where(port => remaining.ContainsKey(port.Key))
                    .ToDictionary(port => port.Key, port => port.Value, StringComparer.Ordinal);
                result = Replace(result, node with
                {
                    DataInputs = remaining.Count == 0 ? null : remaining,
                    DataInputPorts = ports is { Count: > 0 } ? ports : null
                });
            }
            Node currentNode = Get(result, node.Id);
            if (currentNode.DataInputConnections is { } dataInputConnections &&
                dataInputConnections.Values.SelectMany(connections => connections).Any(connection => gone.Contains(connection.SourceId)))
            {
                var remainingConnections = dataInputConnections.ToDictionary(entry => entry.Key,
                    entry => entry.Value.Where(connection => !gone.Contains(connection.SourceId)).ToList(), StringComparer.Ordinal);
                remainingConnections = remainingConnections.Where(entry => entry.Value.Count > 0)
                    .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
                result = Replace(result, currentNode with
                {
                    DataInputConnections = remainingConnections.Count > 0 ? remainingConnections : null
                });
            }
            if (node is PointNode point && point.ValueInputs is { } inputs &&
                inputs.Values.Any(sourceId => gone.Contains(sourceId)))
            {
                var remaining = inputs.Where(input => !gone.Contains(input.Value))
                    .ToDictionary(input => input.Key, input => input.Value, StringComparer.Ordinal);
                var ports = point.ValueInputPorts?.Where(port => remaining.ContainsKey(port.Key))
                    .ToDictionary(port => port.Key, port => port.Value, StringComparer.Ordinal);
                result = Replace(result, point with
                {
                    ValueInputs = remaining.Count == 0 ? null : remaining,
                    ValueInputPorts = ports is { Count: > 0 } ? ports : null
                });
            }

            if (Get(result, node.Id) is PointNode referencedPoint &&
                (gonePoints.Contains(referencedPoint.From ?? "") ||
                 gonePoints.Contains(referencedPoint.ReferencePoint ?? "") ||
                 gonePoints.Contains(referencedPoint.DestinationPoint ?? "")))
            {
                bool removeFrom = gonePoints.Contains(referencedPoint.From ?? "");
                result = Replace(result, referencedPoint with
                {
                    From = removeFrom ? null : referencedPoint.From,
                    LinkCode = removeFrom ? null : referencedPoint.LinkCode,
                    ReferencePoint = gonePoints.Contains(referencedPoint.ReferencePoint ?? "") ? null : referencedPoint.ReferencePoint,
                    DestinationPoint = gonePoints.Contains(referencedPoint.DestinationPoint ?? "") ? null : referencedPoint.DestinationPoint
                });
            }
            else if (node is LinkNode link &&
                     (gonePoints.Contains(link.Start) || gonePoints.Contains(link.End)))
            {
                result = Replace(result, link with
                {
                    Start = gonePoints.Contains(link.Start) ? "" : link.Start,
                    End = gonePoints.Contains(link.End) ? "" : link.End
                });
            }
            else if (node is CallNode call && gonePoints.Contains(call.At ?? ""))
            {
                result = Replace(result, call with { At = null });
            }
            else if (node is ShapeNode shape)
            {
                string[] shapeLinkIds = shape.Links.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                if (shapeLinkIds.Any(linkId => gone.Contains(linkId)))
                {
                    string remaining = string.Join(",", shapeLinkIds.Where(linkId => !gone.Contains(linkId)));
                    result = Replace(result, shape with { Links = remaining });
                }
            }
        }

        if (IdComparer.Equals(result.Entry, id)) result = result with { Entry = removed.Next ?? "" };
        return result;
    }

    // ---- groups ----

    public static IEnumerable<Node> AllNodes(IEnumerable<Node> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            if (node is GroupNode group)
                foreach (var inner in AllNodes(group.Nodes)) yield return inner;
        }
    }

    public static IEnumerable<GroupNode> AllGroups(IEnumerable<Node> nodes) => AllNodes(nodes).OfType<GroupNode>();

    /// <summary>The graph without groups: inner nodes are inlined and the execution pins rewired. Same instance when there are none.</summary>
    public static Graph Flatten(Graph graph)
    {
        if (!AllGroups(graph.Nodes).Any() && !graph.Functions.Values.Any(f => AllGroups(f.Nodes).Any())) return graph;
        var (nodes, entry) = Inline(graph.Nodes, graph.Entry, null);
        var functions = graph.Functions.ToDictionary(f => f.Key, f =>
        {
            var (fn, fe) = Inline(f.Value.Nodes, f.Value.Entry, null);
            return f.Value with { Nodes = fn, Entry = fe };
        });
        return graph with { Nodes = nodes, Entry = entry, Functions = functions };
    }

    /// <summary>Replaces the groups in <paramref name="only"/> (all when null) by their nodes. The last node of a group's
    /// main chain continues with the group's Next; pins that pointed at the group point at its entry.</summary>
    private static (List<Node> Nodes, string Entry) Inline(List<Node> nodes, string entry, HashSet<string>? only)
    {
        var groups = new Dictionary<string, GroupNode>(IdComparer);
        foreach (var g in nodes.OfType<GroupNode>())
            if (only == null || only.Contains(g.Id)) groups.TryAdd(g.Id, g);
        if (groups.Count == 0) return (nodes, entry);

        var inner = new Dictionary<string, (List<Node> Nodes, string Entry)>(IdComparer);
        foreach (var g in groups.Values)
        {
            var (list, e) = only == null ? Inline(g.Nodes, g.Entry, null) : (g.Nodes, g.Entry);
            if (!list.Any(n => IdComparer.Equals(n.Id, e))) e = ""; // empty group or bad entry: acts as a pass-through
            inner[g.Id] = (list.ToList(), e);
        }

        string? Resolve(string? id)
        {
            var seen = new HashSet<string>(IdComparer);
            while (!string.IsNullOrEmpty(id) && groups.TryGetValue(id, out var g))
            {
                if (!seen.Add(id)) return null;
                string e = inner[id].Entry;
                id = e.Length > 0 ? e : g.Next;
            }
            return string.IsNullOrEmpty(id) ? null : id;
        }

        foreach (var g in groups.Values)
        {
            var (list, e) = inner[g.Id];
            if (e.Length == 0) continue;
            var byId = new Dictionary<string, int>(IdComparer);
            for (int i = 0; i < list.Count; i++) byId.TryAdd(list[i].Id, i);
            var seen = new HashSet<string>(IdComparer);
            int tail = byId[e];
            while (seen.Add(list[tail].Id) && !string.IsNullOrEmpty(list[tail].Next) && byId.TryGetValue(list[tail].Next!, out int next))
                tail = next;
            if (string.IsNullOrEmpty(list[tail].Next))
                list[tail] = WithPin(list[tail], "next", Resolve(g.Next));
        }

        var result = new List<Node>();
        foreach (var node in nodes)
        {
            if (node is GroupNode g && groups.ContainsKey(g.Id)) { result.AddRange(inner[g.Id].Nodes); continue; }
            var current = node;
            foreach (string pin in Pins(node))
            {
                string? target = GetPin(node, pin);
                if (!string.IsNullOrEmpty(target) && groups.ContainsKey(target)) current = WithPin(current, pin, Resolve(target));
            }
            result.Add(current);
        }
        return (result, Resolve(entry) ?? "");
    }

    /// <summary>Moves the selected top-level nodes into a new group. The selection must be one chain: entered at its first
    /// node only, and left only through the next pin of its last node.</summary>
    public static Graph GroupSelected(Graph graph, IReadOnlyList<string> ids, string? title = null)
    {
        var set = new HashSet<string>(ids, IdComparer);
        if (set.Count == 0) throw new ArgumentException("select at least one node");
        var selected = graph.Nodes.Where(n => set.Contains(n.Id)).ToList();
        if (selected.Count != set.Count) throw new KeyNotFoundException("a selected node is not at this level");

        static bool IsExec(Node n) => n is not (PropertyNode or MathNode or LogicNode or BaselineNode or SENode or CantNode);
        var execs = selected.Where(IsExec).ToList();
        var outside = graph.Nodes.Where(n => !set.Contains(n.Id)).ToList();

        var entries = execs.Where(n => IdComparer.Equals(graph.Entry, n.Id) ||
            outside.Any(o => Pins(o).Any(p => IdComparer.Equals(GetPin(o, p), n.Id)))).Select(n => n.Id).ToList();
        if (entries.Count > 1)
            throw new ArgumentException($"the selection is entered at more than one node ({string.Join(", ", entries)}); select one connected chain");
        string entry = entries.Count == 1 ? entries[0] : "";

        var byId = selected.ToDictionary(n => n.Id, IdComparer);
        string tailId = "";
        if (entry.Length > 0)
        {
            var seen = new HashSet<string>(IdComparer);
            Node current = byId[entry];
            tailId = current.Id;
            while (seen.Add(current.Id) && !string.IsNullOrEmpty(current.Next) && byId.TryGetValue(current.Next!, out var next))
                tailId = (current = next).Id;
        }

        // The last node of the main chain continues with the group's Next. Any other pin that points outside keeps its
        // target: the ids are unique over the whole graph, so the pointer still resolves (it is shown as an extra exit pin).
        string? exit = null;
        var last = tailId.Length > 0 ? byId[tailId] : null;
        if (last != null && GetPin(last, "next") is { Length: > 0 } lastNext && !set.Contains(lastNext)) exit = lastNext;

        string groupId = NewId(graph, "Group");
        var members = selected.Select(n => IdComparer.Equals(n.Id, tailId) && exit != null ? WithPin(n, "next", null) : n).ToList();
        var positions = selected.Where(n => n.Pos != null).Select(n => n.Pos!).ToList();
        var group = new GroupNode
        {
            Id = groupId,
            Title = title ?? "Group",
            Entry = entry,
            Next = exit,
            Nodes = members,
            Pos = positions.Count == 0 ? null : new NodePos(positions.Min(p => p.X), positions.Min(p => p.Y))
        };

        var nodes = new List<Node>();
        bool placed = false;
        foreach (var node in graph.Nodes)
        {
            if (set.Contains(node.Id))
            {
                if (!placed) { nodes.Add(group); placed = true; }
                continue;
            }
            var current = node;
            foreach (string pin in Pins(node))
                if (entry.Length > 0 && IdComparer.Equals(GetPin(node, pin), entry)) current = WithPin(current, pin, groupId);
            nodes.Add(current);
        }
        return graph with { Nodes = nodes, Entry = entry.Length > 0 && IdComparer.Equals(graph.Entry, entry) ? groupId : graph.Entry };
    }

    /// <summary>Disconnect for a node that may sit inside a group.</summary>
    public static Graph DisconnectDeep(Graph graph, string fromId, string pin)
    {
        var node = AllNodes(graph.Nodes).FirstOrDefault(n => IdComparer.Equals(n.Id, fromId))
            ?? throw new KeyNotFoundException($"node '{fromId}' not found");
        return ReplaceDeep(graph, WithPin(node, pin, null));
    }

    /// <summary>Puts a group's nodes back at this level.</summary>
    public static Graph Ungroup(Graph graph, string groupId)
    {
        if (Get(graph, groupId) is not GroupNode) throw new ArgumentException($"'{groupId}' is not a group");
        var (nodes, entry) = Inline(graph.Nodes, graph.Entry, new HashSet<string>(IdComparer) { groupId });
        return graph with { Nodes = nodes, Entry = entry };
    }

    /// <summary>Replaces the node with the same id wherever it is, groups included.</summary>
    public static Graph ReplaceDeep(Graph graph, Node updated)
    {
        List<Node> In(List<Node> nodes) => nodes.Select(n =>
            IdComparer.Equals(n.Id, updated.Id) ? updated : n is GroupNode g ? g with { Nodes = In(g.Nodes) } : n).ToList();
        return graph with { Nodes = In(graph.Nodes) };
    }

    /// <summary>DisconnectData for a node that may sit inside a group.</summary>
    public static Graph DisconnectDataDeep(Graph graph, string toId, string input)
    {
        var node = AllNodes(graph.Nodes).FirstOrDefault(n => IdComparer.Equals(n.Id, toId))
            ?? throw new KeyNotFoundException($"node '{toId}' not found");
        if (IsMultiLinkInput(node, input))
        {
            Node updated = WithoutMultiLinkInputs(node);
            return updated == node ? graph : ReplaceDeep(graph, updated);
        }
        if (node is PointNode point)
        {
            if (point.ValueInputs is null || !point.ValueInputs.ContainsKey(input)) return graph;
            var left = point.ValueInputs.Where(i => i.Key != input).ToDictionary(i => i.Key, i => i.Value, StringComparer.Ordinal);
            var pointPorts = point.ValueInputPorts?.Where(port => port.Key != input)
                .ToDictionary(port => port.Key, port => port.Value, StringComparer.Ordinal);
            return ReplaceDeep(graph, point with
            {
                ValueInputs = left.Count == 0 ? null : left,
                ValueInputPorts = pointPorts is { Count: > 0 } ? pointPorts : null
            });
        }

        if (node.DataInputs is null || !node.DataInputs.ContainsKey(input)) return graph;
        var inputs = node.DataInputs.Where(i => i.Key != input).ToDictionary(i => i.Key, i => i.Value, StringComparer.Ordinal);
        var ports = node.DataInputPorts?.Where(p => p.Key != input).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        return ReplaceDeep(graph, node with
        {
            DataInputs = inputs.Count == 0 ? null : inputs,
            DataInputPorts = ports is { Count: > 0 } ? ports : null
        });
    }

    public static Graph DisconnectDataConnectionDeep(Graph graph, string toId, string input, string sourceId, string? outputPort)
    {
        var node = AllNodes(graph.Nodes).FirstOrDefault(candidate => IdComparer.Equals(candidate.Id, toId))
            ?? throw new KeyNotFoundException($"node '{toId}' not found");
        if (!IsMultiLinkInput(node, input)) return DisconnectDataDeep(graph, toId, input);
        Node updated = WithoutMultiLinkSource(node, sourceId, outputPort);
        return updated == node ? graph : ReplaceDeep(graph, updated);
    }

    /// <summary>The graph as seen inside the groups named by <paramref name="path"/> (outermost first).</summary>
    public static Graph Scope(Graph root, IReadOnlyList<string> path)
    {
        var current = root;
        foreach (string id in path)
        {
            if (Get(current, id) is not GroupNode group) throw new ArgumentException($"'{id}' is not a group");
            current = current with { Nodes = group.Nodes, Entry = group.Entry };
        }
        return current;
    }

    /// <summary>Writes an edited scope back. Parameters, targets and functions come from the scope.</summary>
    public static Graph WithScope(Graph root, IReadOnlyList<string> path, Graph scoped)
    {
        if (path.Count == 0) return scoped;
        if (Get(root, path[0]) is not GroupNode group) throw new ArgumentException($"'{path[0]}' is not a group");
        var updated = WithScope(root with { Nodes = group.Nodes, Entry = group.Entry }, path.Skip(1).ToList(), scoped);
        return Replace(root, group with { Nodes = updated.Nodes, Entry = updated.Entry })
            with
        { Parameters = updated.Parameters, TargetParameters = updated.TargetParameters, Targets = updated.Targets, Functions = updated.Functions };
    }

    /// <summary>Nodes that can execute before the specified node on any connected path.</summary>
    public static IReadOnlyList<Node> PreviousNodes(Graph graph, string nodeId)
    {
        Get(graph, nodeId);
        var reverse = new Dictionary<string, List<string>>(IdComparer);
        foreach (var node in graph.Nodes)
            foreach (var pin in Pins(node))
            {
                string? target = GetPin(node, pin);
                if (string.IsNullOrEmpty(target)) continue;
                if (!reverse.TryGetValue(target, out var predecessors))
                    reverse[target] = predecessors = new();
                predecessors.Add(node.Id);
            }

        var visited = new HashSet<string>(IdComparer) { nodeId };
        var pending = new Queue<string>();
        pending.Enqueue(nodeId);
        while (pending.Count > 0)
            foreach (string predecessor in reverse.GetValueOrDefault(pending.Dequeue(), new()))
                if (visited.Add(predecessor)) pending.Enqueue(predecessor);

        return graph.Nodes.Where(n => visited.Contains(n.Id) && !IdComparer.Equals(n.Id, nodeId)).ToList();
    }

    public static Graph SetEntry(Graph graph, string id)
    {
        return graph with { Entry = Get(graph, id).Id };
    }

    public static Graph Move(Graph graph, string id, double x, double y) =>
        Replace(graph, Get(graph, id) with { Pos = new NodePos(x, y) });

    public static IReadOnlyList<(string Name, string Value)> Fields(Node node) => node switch
    {
        GetMarkPointNode p => new[] { ("MarkName", p.MarkName), ("From", p.From ?? ""), ("Dx", p.Dx), ("Dy", p.Dy), ("Code", p.Code ?? ""), ("Comment", p.Comment ?? "") },
        IntersectionPointNode p => IntersectionPointFields(p),
        FilletArcNode f => FilletArcFields(f),
        OffsetGeometryNode o => new[] { ("OffsetNumber", o.OffsetNumber), ("Links", o.Links), ("OffsetDistance", o.OffsetDistance), ("OffsetCodes", o.OffsetCodes), ("Comment", o.Comment ?? "") },
        LoopGeometryNode l => new[] { ("LoopNumber", l.LoopNumber), ("LoopRepetition", l.LoopRepetition), ("Links", l.Links), ("SurfaceTarget", l.SurfaceTarget ?? ""), ("Comment", l.Comment ?? "") },
        DaylightRoundingNode d => DaylightRoundingFields(d),
        CurveNode c => CurveFields(c),
        SurfaceLinkNode l => SurfaceLinkFields(l),
        AuxiliaryMarkPointNode p => new[] { ("MarkName", p.MarkName), ("From", p.From ?? ""), ("DeltaX", p.DeltaX), ("DeltaY", p.DeltaY), ("Comment", p.Comment ?? "") },
        AuxiliaryIntersectionNode p => IntersectionFields(p),
        AuxiliaryCurveNode c => CurveFields(c),
        AuxiliarySurfaceLinkNode l => SurfaceLinkFields(l),
        AuxiliaryPointNode p => PointFields(p),
        AuxiliaryLinkNode l => new[] { ("Start", l.Start), ("End", l.End) },
        PointNode p => PointFields(p),
        LinkNode l => new[] { ("Start", l.Start), ("End", l.End), ("Code", l.Code ?? "") },
        SetNode s => new[] { ("Variable", s.Variable), ("Value", s.Value) },
        BranchNode b => new[] { ("Condition", b.Condition) },
        LayoutModeNode => Array.Empty<(string, string)>(),
        BaselineNode => Array.Empty<(string, string)>(),
        LoopNode l => new[] { ("Count", l.Count), ("Index", l.Index) },
        CallNode c => new[] { ("Function", c.Function), ("At", c.At ?? "") },
        ShapeNode sh => new[] { ("Links", sh.Links), ("Code", sh.Code), ("InternalShapes", string.Join(",", sh.InternalShapes)) },
        OutputNode o => new[] { ("Parameter", o.Parameter), ("Value", o.Value) },
        PropertyNode property => PropertyFields(property),
        GroupNode group => new[] { ("Name", group.Title) },
        MathNode math => new[] { ("Operation", math.Operation), ("A", math.A), ("B", math.B) },
        LogicNode logic => LogicFields(logic),
        _ => Array.Empty<(string, string)>()
    };

    private static IReadOnlyList<(string Name, string Value)> CurveFields(AuxiliaryCurveNode curve)
    {
        var fields = new List<(string, string)> { ("CreationType", curve.CreationType), ("ArcTessellation", curve.ArcTessellation), ("StartPoint", curve.StartPoint) };
        if (curve.CreationType == "Arc: General") fields.Add(("CenterPoint", curve.CenterPoint));
        if (curve.CreationType == "Arc: Three Points") fields.Add(("ArcPoint", curve.ArcPoint));
        fields.Add(("EndPoint", curve.EndPoint));
        if (curve.CreationType == "Parabola: General") fields.Add(("MidOrdinate", curve.MidOrdinate));
        fields.Add(("Comment", curve.Comment ?? ""));
        return fields;
    }

    private static IReadOnlyList<(string Name, string Value)> FilletArcFields(FilletArcNode fillet) =>
    [
        ("FirstLink", fillet.FirstLink), ("SecondLink", fillet.SecondLink), ("Tessellation", fillet.Tessellation),
        ("RoundBy", fillet.RoundBy), ("RoundParameter", fillet.RoundParameter),
        ("StartPointName", fillet.StartPointName), ("StartPointCode", fillet.StartPointCode ?? ""),
        ("EndPointName", fillet.EndPointName), ("EndPointCode", fillet.EndPointCode ?? ""),
        ("Code", fillet.Code ?? ""), ("Comment", fillet.Comment ?? "")
    ];

    private static IReadOnlyList<(string, string)> DaylightRoundingFields(DaylightRoundingNode node) =>
    [
        ("DaylightLink", node.DaylightLink), ("SurfaceTarget", node.SurfaceTarget), ("RoundOption", node.RoundOption),
        ("RoundBy", node.RoundBy), ("RoundParameter", node.RoundParameter), ("Tessellation", node.Tessellation),
        ("StartPointName", node.StartPointName), ("StartPointCode", node.StartPointCode ?? ""),
        ("EndPointName", node.EndPointName), ("EndPointCode", node.EndPointCode ?? ""),
        ("Code", node.Code ?? ""), ("Comment", node.Comment ?? "")
    ];

    private static SurfaceLinkNode SetSurfaceLinkPointName(Graph graph, SurfaceLinkNode node, string value, bool start)
    {
        string name = string.IsNullOrWhiteSpace(value) ? NewId(graph, "P") : value;
        return start
            ? node with { StartPointName = name, Start = name }
            : node with { EndPointName = name, End = name };
    }

    private static DaylightRoundingNode SetDaylightRoundingPointName(Graph graph, DaylightRoundingNode node, string value, bool start)
    {
        string name = string.IsNullOrWhiteSpace(value) ? NewId(graph, "P") : value;
        return start
            ? node with { StartPointName = name, Start = name }
            : node with { EndPointName = name, End = name };
    }

    private static FilletArcNode SetFilletArcPointName(Graph graph, FilletArcNode node, string value, bool start)
    {
        string name = string.IsNullOrWhiteSpace(value) ? NewId(graph, "P") : value;
        return start
            ? node with { StartPointName = name, Start = name }
            : node with { EndPointName = name, End = name };
    }

    private static IReadOnlyList<(string Name, string Value)> SurfaceLinkFields(AuxiliarySurfaceLinkNode link) =>
    [
        ("SurfaceTarget", link.SurfaceTarget), ("StartX", link.StartX), ("EndX", link.EndX),
        ("StartOffsetTarget", link.StartOffsetTarget ?? ""), ("EndOffsetTarget", link.EndOffsetTarget ?? ""),
        ("Depth", link.Depth), ("StartPointName", link.StartPointName), ("EndPointName", link.EndPointName),
        ("DepthForLayoutMode", link.DepthForLayoutMode), ("Comment", link.Comment ?? "")
    ];

    private static IReadOnlyList<(string Name, string Value)> SurfaceLinkFields(SurfaceLinkNode link) =>
    [
        ("SurfaceTarget", link.SurfaceTarget), ("StartX", link.StartX), ("EndX", link.EndX),
        ("StartOffsetTarget", link.StartOffsetTarget ?? ""), ("EndOffsetTarget", link.EndOffsetTarget ?? ""),
        ("Depth", link.Depth), ("StartPointName", link.StartPointName), ("StartPointCode", link.StartPointCode ?? ""),
        ("EndPointName", link.EndPointName), ("EndPointCode", link.EndPointCode ?? ""), ("DepthForLayoutMode", link.DepthForLayoutMode),
        ("Code", link.Code ?? ""), ("Comment", link.Comment ?? "")
    ];

    private static IReadOnlyList<(string Name, string Value)> CurveFields(CurveNode curve)
    {
        var fields = new List<(string, string)> { ("CreationType", curve.CreationType), ("ArcTessellation", curve.ArcTessellation), ("StartPoint", curve.StartPoint) };
        if (curve.CreationType == "Arc: General") fields.Add(("CenterPoint", curve.CenterPoint));
        if (curve.CreationType == "Arc: Three Points") fields.Add(("ArcPoint", curve.ArcPoint));
        fields.Add(("EndPoint", curve.EndPoint));
        if (curve.CreationType == "Parabola: General") fields.Add(("MidOrdinate", curve.MidOrdinate));
        fields.Add(("PointCode", curve.PointCode ?? ""));
        fields.Add(("Code", curve.Code ?? ""));
        fields.Add(("Comment", curve.Comment ?? ""));
        return fields;
    }

    private static IReadOnlyList<(string Name, string Value)> IntersectionPointFields(IntersectionPointNode point)
    {
        var fields = new List<(string, string)> { ("IntersectionType", point.IntersectionType) };
        switch (point.IntersectionType)
        {
            case "Intersection: Two Links":
                fields.AddRange([("Link1", point.Link1 ?? ""), ("Link2", point.Link2 ?? ""),
                    ("ExtendLink1", point.ExtendLink1.ToString()), ("ExtendLink2", point.ExtendLink2.ToString())]);
                break;
            case "Intersection: Link and Point Slope":
                fields.AddRange([("Link", point.Link ?? ""), ("Point", point.Point ?? ""), ("ExtendLink", point.ExtendLink.ToString()),
                    ("Slope", point.IntersectionSlope), ("ExtendSlope", point.ExtendSlope.ToString()), ("ReverseSlope", point.ReverseSlope.ToString())]);
                break;
            case "Intersection: Two Point Slopes":
                fields.AddRange([("Point1", point.Point1 ?? ""), ("Slope1", point.Slope1), ("Point2", point.Point2 ?? ""),
                    ("Slope2", point.Slope2), ("ExtendSlope1", point.ExtendSlope1.ToString()), ("ExtendSlope2", point.ExtendSlope2.ToString()),
                    ("ReverseSlope1", point.ReverseSlope1.ToString()), ("ReverseSlope2", point.ReverseSlope2.ToString())]);
                break;
        }
        fields.Add(("Code", point.Code ?? ""));
        fields.Add(("Comment", point.Comment ?? ""));
        return fields;
    }

    private static IReadOnlyList<(string Name, string Value)> IntersectionFields(AuxiliaryIntersectionNode point)
    {
        var fields = new List<(string, string)> { ("IntersectionType", point.IntersectionType) };
        switch (point.IntersectionType)
        {
            case "Intersection: Two Links":
                fields.AddRange([("Link1", point.Link1 ?? ""), ("Link2", point.Link2 ?? ""),
                    ("ExtendLink1", point.ExtendLink1.ToString()), ("ExtendLink2", point.ExtendLink2.ToString())]);
                break;
            case "Intersection: Link and Point Slope":
                fields.AddRange([("Link", point.Link ?? ""), ("Point", point.Point ?? ""), ("ExtendLink", point.ExtendLink.ToString()),
                    ("Slope", point.IntersectionSlope), ("ExtendSlope", point.ExtendSlope.ToString()), ("ReverseSlope", point.ReverseSlope.ToString())]);
                break;
            case "Intersection: Two Point Slopes":
                fields.AddRange([("Point1", point.Point1 ?? ""), ("Slope1", point.Slope1), ("Point2", point.Point2 ?? ""),
                    ("Slope2", point.Slope2), ("ExtendSlope1", point.ExtendSlope1.ToString()), ("ExtendSlope2", point.ExtendSlope2.ToString()),
                    ("ReverseSlope1", point.ReverseSlope1.ToString()), ("ReverseSlope2", point.ReverseSlope2.ToString())]);
                break;
        }
        fields.Add(("Comment", point.Comment ?? ""));
        return fields;
    }

    private static IReadOnlyList<(string Name, string Value)> PointFields(PointNode p)
    {
        var fields = new List<(string, string)> { ("GeometryType", p.GeometryType), ("From", p.From ?? "") };
        string geometry = p.GeometryType == "Delta X and Delta Y" && p.Slope != null ? "Slope and Delta X" : p.GeometryType;
        switch (geometry)
        {
            case "Angle and Delta X":
                fields.Add(("ReferencePoint", p.ReferencePoint ?? ""));
                fields.Add(("ReverseAngleReference", p.ReverseAngleReference.ToString()));
                fields.Add(("Angle", p.Angle ?? ""));
                fields.Add(("Dx", p.Dx));
                fields.Add(("OffsetTarget", p.OffsetTarget ?? ""));
                break;
            case "Angle and Delta Y":
                fields.Add(("ReferencePoint", p.ReferencePoint ?? ""));
                fields.Add(("ReverseAngleReference", p.ReverseAngleReference.ToString()));
                fields.Add(("Angle", p.Angle ?? ""));
                fields.Add(("Dy", p.Dy));
                fields.Add(("ElevationTarget", p.ElevationTarget ?? ""));
                break;
            case "Angle and Distance":
                fields.Add(("ReferencePoint", p.ReferencePoint ?? ""));
                fields.Add(("ReverseAngleReference", p.ReverseAngleReference.ToString()));
                fields.Add(("Angle", p.Angle ?? ""));
                fields.Add(("Distance", p.Distance ?? ""));
                break;
            case "Delta X on Surface":
                fields.Add(("Dx", p.Dx));
                fields.Add(("Dy", p.Dy));
                fields.Add(("SurfaceTarget", p.SurfaceTarget ?? ""));
                fields.Add(("OffsetTarget", p.OffsetTarget ?? ""));
                break;
            case "Interpolate Point":
                fields.Add(("DestinationPoint", p.DestinationPoint ?? ""));
                fields.Add(("InterpolateParameter", p.InterpolateParameter ?? "0.5"));
                break;
            case "Slope and Delta X":
                fields.Add(("Slope", p.Slope ?? ""));
                fields.Add(("Dx", p.Dx));
                fields.Add(("OffsetTarget", p.OffsetTarget ?? ""));
                fields.Add(("ElevationTarget", p.ElevationTarget ?? ""));
                fields.Add(("Superelevation", p.Superelevation ?? "None"));
                break;
            case "Slope and Delta Y":
                fields.Add(("Slope", p.Slope ?? ""));
                fields.Add(("Dy", p.Dy));
                fields.Add(("ReverseSlopeDirection", p.ReverseSlopeDirection.ToString()));
                fields.Add(("OffsetTarget", p.OffsetTarget ?? ""));
                fields.Add(("ElevationTarget", p.ElevationTarget ?? ""));
                fields.Add(("Superelevation", p.Superelevation ?? "None"));
                break;
            case "Slope to Surface":
                fields.Add(("Slope", p.Slope ?? ""));
                fields.Add(("Dx", p.Dx));
                fields.Add(("ReverseSlopeDirection", p.ReverseSlopeDirection.ToString()));
                fields.Add(("SurfaceTarget", p.SurfaceTarget ?? ""));
                break;
            default:
                fields.Add(("Dx", p.Dx));
                fields.Add(("Dy", p.Dy));
                break;
        }
        if (p is AuxiliaryPointNode auxiliaryPoint)
            fields.Add(("AddLink", auxiliaryPoint.AddLink.ToString()));
        else
        {
            fields.Add(("Code", p.Code ?? ""));
            fields.Add(("LinkCode", p.LinkCode ?? ""));
        }
        return fields;
    }

    private static IReadOnlyList<(string Name, string Value)> LogicFields(LogicNode logic) =>
        logic.Operation == "Not"
            ? new[] { ("Operation", logic.Operation), ("A", logic.A) }
            : new[] { ("Operation", logic.Operation), ("A", logic.A), ("B", logic.B) };

    private static IReadOnlyList<(string Name, string Value)> PropertyFields(PropertyNode property)
    {
        var fields = new List<(string, string)> { ("Property", property.Property) };
        if (property.Property is "MaxInterceptY" or "MinInterceptY") fields.Add(("Slope", property.Slope));
        if (property.Property == "HasIntersection")
        {
            fields.Add(("ExtendLink1", property.ExtendLink1.ToString()));
            fields.Add(("ExtendLink2", property.ExtendLink2.ToString()));
        }
        return fields;
    }

    /// <summary>Empty text clears optional fields.</summary>
    public static Graph SetField(Graph graph, string id, string field, string value)
    {
        string? optional = value.Length == 0 ? null : value;
        Node original = Get(graph, id);
        Node updated = (original, field) switch
        {
            (IntersectionPointNode n, "IntersectionType") => AuxiliaryIntersectionNode.IntersectionTypes.Contains(value) ? n with { IntersectionType = value } : throw new ArgumentException($"unknown intersection type '{value}'"),
            (IntersectionPointNode n, "Link1") => n with { Link1 = optional },
            (IntersectionPointNode n, "Link2") => n with { Link2 = optional },
            (IntersectionPointNode n, "ExtendLink1") => n with { ExtendLink1 = bool.Parse(value) },
            (IntersectionPointNode n, "ExtendLink2") => n with { ExtendLink2 = bool.Parse(value) },
            (IntersectionPointNode n, "Link") => n with { Link = optional },
            (IntersectionPointNode n, "Point") => n with { Point = optional },
            (IntersectionPointNode n, "Slope") => n with { IntersectionSlope = value },
            (IntersectionPointNode n, "ExtendLink") => n with { ExtendLink = bool.Parse(value) },
            (IntersectionPointNode n, "ExtendSlope") => n with { ExtendSlope = bool.Parse(value) },
            (IntersectionPointNode n, "ReverseSlope") => n with { ReverseSlope = bool.Parse(value) },
            (IntersectionPointNode n, "Point1") => n with { Point1 = optional },
            (IntersectionPointNode n, "Slope1") => n with { Slope1 = value },
            (IntersectionPointNode n, "Point2") => n with { Point2 = optional },
            (IntersectionPointNode n, "Slope2") => n with { Slope2 = value },
            (IntersectionPointNode n, "ExtendSlope1") => n with { ExtendSlope1 = bool.Parse(value) },
            (IntersectionPointNode n, "ExtendSlope2") => n with { ExtendSlope2 = bool.Parse(value) },
            (IntersectionPointNode n, "ReverseSlope1") => n with { ReverseSlope1 = bool.Parse(value) },
            (IntersectionPointNode n, "ReverseSlope2") => n with { ReverseSlope2 = bool.Parse(value) },
            (IntersectionPointNode n, "Code") => n with { Code = optional },
            (IntersectionPointNode n, "Comment") => n with { Comment = optional },
            (GetMarkPointNode n, "MarkName") => n with { MarkName = value },
            (GetMarkPointNode n, "Dx") => n with { Dx = value },
            (GetMarkPointNode n, "Dy") => n with { Dy = value },
            (GetMarkPointNode n, "Code") => n with { Code = optional },
            (GetMarkPointNode n, "Comment") => n with { Comment = optional },
            (FilletArcNode n, "FirstLink") => n with { FirstLink = optional ?? "" },
            (FilletArcNode n, "SecondLink") => n with { SecondLink = optional ?? "" },
            (FilletArcNode n, "Tessellation") => n with { Tessellation = value },
            (FilletArcNode n, "RoundBy") => FilletArcNode.RoundByOptions.Contains(value, StringComparer.Ordinal) ? n with { RoundBy = value } : throw new ArgumentException($"unknown fillet rounding type '{value}'"),
            (FilletArcNode n, "RoundParameter") => n with { RoundParameter = value },
            (FilletArcNode n, "StartPointName") => SetFilletArcPointName(graph, n, value, start: true),
            (FilletArcNode n, "StartPointCode") => n with { StartPointCode = optional },
            (FilletArcNode n, "EndPointName") => SetFilletArcPointName(graph, n, value, start: false),
            (FilletArcNode n, "EndPointCode") => n with { EndPointCode = optional },
            (FilletArcNode n, "Code") => n with { Code = optional },
            (FilletArcNode n, "Comment") => n with { Comment = optional },
            (OffsetGeometryNode n, "OffsetNumber") => n with { OffsetNumber = value },
            (OffsetGeometryNode n, "Links") => n with { Links = value },
            (OffsetGeometryNode n, "OffsetDistance") => n with { OffsetDistance = value },
            (OffsetGeometryNode n, "OffsetCodes") => n with { OffsetCodes = value },
            (OffsetGeometryNode n, "Comment") => n with { Comment = optional },
            (LoopGeometryNode n, "LoopNumber") => n with { LoopNumber = value },
            (LoopGeometryNode n, "LoopRepetition") => n with { LoopRepetition = value },
            (LoopGeometryNode n, "Links") => n with { Links = value },
            (LoopGeometryNode n, "SurfaceTarget") => n with { SurfaceTarget = optional },
            (LoopGeometryNode n, "Comment") => n with { Comment = optional },
            (SurfaceLinkNode n, "SurfaceTarget") => n with { SurfaceTarget = value },
            (SurfaceLinkNode n, "StartX") => n with { StartX = value },
            (SurfaceLinkNode n, "EndX") => n with { EndX = value },
            (SurfaceLinkNode n, "StartOffsetTarget") => n with { StartOffsetTarget = optional },
            (SurfaceLinkNode n, "EndOffsetTarget") => n with { EndOffsetTarget = optional },
            (SurfaceLinkNode n, "Depth") => n with { Depth = value },
            (SurfaceLinkNode n, "StartPointName") => SetSurfaceLinkPointName(graph, n, value, start: true),
            (SurfaceLinkNode n, "EndPointName") => SetSurfaceLinkPointName(graph, n, value, start: false),
            (SurfaceLinkNode n, "StartPointCode") => n with { StartPointCode = optional },
            (SurfaceLinkNode n, "EndPointCode") => n with { EndPointCode = optional },
            (SurfaceLinkNode n, "DepthForLayoutMode") => n with { DepthForLayoutMode = value },
            (SurfaceLinkNode n, "Code") => n with { Code = value },
            (SurfaceLinkNode n, "Comment") => n with { Comment = optional },
            (CurveNode n, "CreationType") => AuxiliaryCurveNode.CreationTypes.Contains(value) ? n with { CreationType = value } : throw new ArgumentException($"unknown curve creation type '{value}'"),
            (CurveNode n, "StartPoint") => n with { StartPoint = value, Start = value },
            (CurveNode n, "CenterPoint") => n with { CenterPoint = value },
            (CurveNode n, "ArcPoint") => n with { ArcPoint = value },
            (CurveNode n, "EndPoint") => n with { EndPoint = value, End = value },
            (CurveNode n, "ArcTessellation") => n with { ArcTessellation = value },
            (CurveNode n, "MidOrdinate") => n with { MidOrdinate = value },
            (CurveNode n, "PointCode") => n with { PointCode = optional },
            (CurveNode n, "Code") => n with { Code = value },
            (CurveNode n, "Comment") => n with { Comment = optional },
            (DaylightRoundingNode n, "DaylightLink") => n with { DaylightLink = optional ?? "" },
            (DaylightRoundingNode n, "SurfaceTarget") => n with { SurfaceTarget = value },
            (DaylightRoundingNode n, "RoundOption") => DaylightRoundingNode.RoundOptions.Contains(value, StringComparer.Ordinal) ? n with { RoundOption = value } : throw new ArgumentException($"unknown daylight rounding option '{value}'"),
            (DaylightRoundingNode n, "RoundBy") => DaylightRoundingNode.RoundByOptions.Contains(value, StringComparer.Ordinal) ? n with { RoundBy = value } : throw new ArgumentException($"unknown daylight rounding parameter type '{value}'"),
            (DaylightRoundingNode n, "RoundParameter") => n with { RoundParameter = value },
            (DaylightRoundingNode n, "Tessellation") => n with { Tessellation = value },
            (DaylightRoundingNode n, "StartPointName") => SetDaylightRoundingPointName(graph, n, value, start: true),
            (DaylightRoundingNode n, "StartPointCode") => n with { StartPointCode = optional },
            (DaylightRoundingNode n, "EndPointName") => SetDaylightRoundingPointName(graph, n, value, start: false),
            (DaylightRoundingNode n, "EndPointCode") => n with { EndPointCode = optional },
            (DaylightRoundingNode n, "Code") => n with { Code = value },
            (DaylightRoundingNode n, "Comment") => n with { Comment = optional },
            (AuxiliaryMarkPointNode n, "MarkName") => n with { MarkName = value },
            (AuxiliaryMarkPointNode n, "DeltaX") => n with { DeltaX = value },
            (AuxiliaryMarkPointNode n, "DeltaY") => n with { DeltaY = value },
            (AuxiliaryMarkPointNode n, "Comment") => n with { Comment = optional },
            (AuxiliaryIntersectionNode n, "IntersectionType") => AuxiliaryIntersectionNode.IntersectionTypes.Contains(value) ? n with { IntersectionType = value } : throw new ArgumentException($"unknown intersection type '{value}'"),
            (AuxiliaryIntersectionNode n, "Link1") => n with { Link1 = optional },
            (AuxiliaryIntersectionNode n, "Link2") => n with { Link2 = optional },
            (AuxiliaryIntersectionNode n, "ExtendLink1") => n with { ExtendLink1 = bool.Parse(value) },
            (AuxiliaryIntersectionNode n, "ExtendLink2") => n with { ExtendLink2 = bool.Parse(value) },
            (AuxiliaryIntersectionNode n, "Link") => n with { Link = optional },
            (AuxiliaryIntersectionNode n, "Point") => n with { Point = optional },
            (AuxiliaryIntersectionNode n, "Slope") => n with { IntersectionSlope = value },
            (AuxiliaryIntersectionNode n, "ExtendLink") => n with { ExtendLink = bool.Parse(value) },
            (AuxiliaryIntersectionNode n, "ExtendSlope") => n with { ExtendSlope = bool.Parse(value) },
            (AuxiliaryIntersectionNode n, "ReverseSlope") => n with { ReverseSlope = bool.Parse(value) },
            (AuxiliaryIntersectionNode n, "Point1") => n with { Point1 = optional },
            (AuxiliaryIntersectionNode n, "Slope1") => n with { Slope1 = value },
            (AuxiliaryIntersectionNode n, "Point2") => n with { Point2 = optional },
            (AuxiliaryIntersectionNode n, "Slope2") => n with { Slope2 = value },
            (AuxiliaryIntersectionNode n, "ExtendSlope1") => n with { ExtendSlope1 = bool.Parse(value) },
            (AuxiliaryIntersectionNode n, "ExtendSlope2") => n with { ExtendSlope2 = bool.Parse(value) },
            (AuxiliaryIntersectionNode n, "ReverseSlope1") => n with { ReverseSlope1 = bool.Parse(value) },
            (AuxiliaryIntersectionNode n, "ReverseSlope2") => n with { ReverseSlope2 = bool.Parse(value) },
            (AuxiliaryIntersectionNode n, "Comment") => n with { Comment = optional },
            (AuxiliaryCurveNode n, "CreationType") => AuxiliaryCurveNode.CreationTypes.Contains(value) ? n with { CreationType = value } : throw new ArgumentException($"unknown curve creation type '{value}'"),
            (AuxiliaryCurveNode n, "StartPoint") => n with { StartPoint = value },
            (AuxiliaryCurveNode n, "CenterPoint") => n with { CenterPoint = value },
            (AuxiliaryCurveNode n, "ArcPoint") => n with { ArcPoint = value },
            (AuxiliaryCurveNode n, "EndPoint") => n with { EndPoint = value },
            (AuxiliaryCurveNode n, "ArcTessellation") => n with { ArcTessellation = value },
            (AuxiliaryCurveNode n, "MidOrdinate") => n with { MidOrdinate = value },
            (AuxiliaryCurveNode n, "Comment") => n with { Comment = optional },
            (AuxiliarySurfaceLinkNode n, "SurfaceTarget") => n with { SurfaceTarget = value },
            (AuxiliarySurfaceLinkNode n, "StartX") => n with { StartX = value },
            (AuxiliarySurfaceLinkNode n, "EndX") => n with { EndX = value },
            (AuxiliarySurfaceLinkNode n, "StartOffsetTarget") => n with { StartOffsetTarget = optional },
            (AuxiliarySurfaceLinkNode n, "EndOffsetTarget") => n with { EndOffsetTarget = optional },
            (AuxiliarySurfaceLinkNode n, "Depth") => n with { Depth = value },
            (AuxiliarySurfaceLinkNode n, "StartPointName") => n with { StartPointName = string.IsNullOrWhiteSpace(value) ? NewId(graph, "AP") : value },
            (AuxiliarySurfaceLinkNode n, "EndPointName") => n with { EndPointName = string.IsNullOrWhiteSpace(value) ? NewId(graph, "AP") : value },
            (AuxiliarySurfaceLinkNode n, "DepthForLayoutMode") => n with { DepthForLayoutMode = value },
            (AuxiliarySurfaceLinkNode n, "Comment") => n with { Comment = optional },
            (AuxiliaryPointNode, "Code" or "LinkCode") => throw new ArgumentException("Auxiliary points do not have codes"),
            (AuxiliaryLinkNode, "Code") => throw new ArgumentException("Auxiliary links do not have codes"),
            (AuxiliaryPointNode n, "From") => optional == null
                ? n with { From = null, AddLink = false }
                : n with { From = optional },
            (AuxiliaryPointNode n, "AddLink") => n with { AddLink = bool.Parse(value) },
            (PointNode n, "From") => optional == null
                ? n with { From = null, LinkCode = null }
                : n with { From = optional },
            (PointNode n, "GeometryType") => PointNode.GeometryTypes.Contains(value) ? n with { GeometryType = value } : throw new ArgumentException($"unknown geometry type '{value}'"),
            (PointNode n, "ReferencePoint") => n with { ReferencePoint = optional },
            (PointNode n, "ReverseAngleReference") => n with { ReverseAngleReference = bool.Parse(value) },
            (PointNode n, "Angle") => n with { Angle = optional },
            (PointNode n, "Dx") => n with { Dx = value },
            (PointNode n, "Dy") => n with { Dy = value },
            (PointNode n, "Distance") => n with { Distance = optional },
            (PointNode n, "OffsetTarget") => n with { OffsetTarget = optional },
            (PointNode n, "ElevationTarget") => n with { ElevationTarget = optional },
            (PointNode n, "SurfaceTarget") => n with { SurfaceTarget = optional },
            (PointNode n, "Slope") => n with { Slope = optional },
            (PointNode n, "Surface") => n with { Surface = optional },
            (PointNode n, "DestinationPoint") => n with { DestinationPoint = optional },
            (PointNode n, "InterpolateParameter") => n with { InterpolateParameter = value },
            (PointNode n, "Superelevation") => PointNode.SuperelevationTypes.Contains(value) ? n with { Superelevation = value } : throw new ArgumentException($"unknown superelevation '{value}'"),
            (PointNode n, "ReverseSlopeDirection") => n with { ReverseSlopeDirection = bool.Parse(value) },
            (PointNode n, "Code") => n with { Code = optional },
            (PointNode n, "LinkCode") => n with
            {
                LinkCode = value,
                LinkId = value.Length == 0 ? n.LinkId : n.LinkId ?? NewId(graph, "L")
            },
            (LinkNode n, "Start") => n with { Start = value },
            (LinkNode n, "End") => n with { End = value },
            (LinkNode n, "Code") => n with { Code = value },
            (SetNode n, "Variable") => n with { Variable = value },
            (SetNode n, "Value") => n with { Value = value },
            (BranchNode n, "Condition") => n with { Condition = value },
            (LoopNode n, "Count") => n with { Count = value },
            (LoopNode n, "Index") => n with { Index = value },
            (CallNode n, "Function") => n with { Function = value },
            (CallNode n, "At") => n with { At = optional },
            (ShapeNode n, "Links") => n with { Links = value },
            (ShapeNode n, "Code") => n with { Code = value },
            (ShapeNode n, "InternalShapes") => n with { InternalShapes = SplitIds(value) },
            (GroupNode n, "Name") => n with { Title = value },
            (OutputNode n, "Parameter") => n with { Parameter = value },
            (OutputNode n, "Value") => n with { Value = value },
            (PropertyNode n, "Property") => SetProperty(graph, n, value),
            (PropertyNode n, "Slope") => n with { Slope = value },
            (PropertyNode n, "ExtendLink1") => n with { ExtendLink1 = bool.Parse(value) },
            (PropertyNode n, "ExtendLink2") => n with { ExtendLink2 = bool.Parse(value) },
            (MathNode n, "Operation") => MathNode.Operations.Contains(value, StringComparer.Ordinal)
                ? n with { Operation = value }
                : throw new ArgumentException($"unknown Math operation '{value}'"),
            (MathNode n, "A") => n with { A = value },
            (MathNode n, "B") => n with { B = value },
            (LogicNode n, "Operation") => LogicNode.Operations.Contains(value, StringComparer.Ordinal)
                ? n with
                {
                    Operation = value,
                    DataInputs = value == "Not" && n.DataInputs != null
                        ? n.DataInputs.Where(input => input.Key != "B").ToDictionary(input => input.Key, input => input.Value, StringComparer.Ordinal)
                        : n.DataInputs
                }
                : throw new ArgumentException($"unknown Logic operation '{value}'"),
            (LogicNode n, "A") => n with { A = value },
            (LogicNode n, "B") => n with { B = value },
            _ => throw new ArgumentException($"unknown field '{field}'")
        };
        if (field == "From" && updated is PointNode { From: null } clearedPoint)
        {
            graph = SetPointLinkEnabled(graph, id, false);
            var current = (PointNode)Get(graph, id);
            updated = current with { From = clearedPoint.From, LinkCode = clearedPoint.LinkCode };
        }
        if (field is "IntersectionType" or "CreationType" or "GeometryType")
            updated = PruneInactiveDataInputs(updated);
        return Replace(graph, updated);
    }

    private static Node PruneInactiveDataInputs(Node node)
    {
        if (node.DataInputs is not { } inputs) return node;
        var retained = inputs.Where(input => InputType(node, input.Key) != null)
            .ToDictionary(input => input.Key, input => input.Value, StringComparer.Ordinal);
        var ports = node.DataInputPorts?.Where(port => retained.ContainsKey(port.Key))
            .ToDictionary(port => port.Key, port => port.Value, StringComparer.Ordinal);
        return node with
        {
            DataInputs = retained.Count == 0 ? null : retained,
            DataInputPorts = ports is { Count: > 0 } ? ports : null
        };
    }

    private static PropertyNode SetProperty(Graph graph, PropertyNode node, string value)
    {
        string? sourceId = node.DataInputs?.GetValueOrDefault("Element");
        Node? source = graph.Nodes.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, sourceId, StringComparison.OrdinalIgnoreCase));
        string? sourcePort = node.DataInputPorts?.GetValueOrDefault("Element");
        if (!PropertyNode.PropertiesFor(source, sourcePort).Contains(value, StringComparer.Ordinal))
            throw new ArgumentException($"unknown element property '{value}'");

        Dictionary<string, string>? inputs = node.DataInputs;
        var retainedInputs = inputs?.Where(input => input.Key switch
        {
            "OtherPoint" => value is "DistanceTo" or "SlopeTo",
            "OtherLink" => value == "HasIntersection",
            "Slope" => value is "MaxInterceptY" or "MinInterceptY",
            _ => true
        }).ToDictionary(input => input.Key, input => input.Value, StringComparer.Ordinal);
        if (retainedInputs?.Count == 0) retainedInputs = null;
        var retainedPorts = node.DataInputPorts?.Where(port => retainedInputs?.ContainsKey(port.Key) == true)
            .ToDictionary(port => port.Key, port => port.Value, StringComparer.Ordinal);
        return node with
        {
            Property = value,
            DataInputs = retainedInputs,
            DataInputPorts = retainedPorts is { Count: > 0 } ? retainedPorts : null
        };
    }

    public static Graph SetPointLinkEnabled(Graph graph, string id, bool enabled)
    {
        if (Get(graph, id) is not PointNode point) throw new ArgumentException($"'{id}' is not a point");
        if (enabled && !HasPointFrom(point)) throw new ArgumentException("a point link needs a From point");
        if (enabled) return Replace(graph, point with
        {
            LinkCode = point.LinkCode ?? "Datum",
            LinkId = point.LinkId ?? NewId(graph, "L")
        });

        Graph disconnected = DisconnectPointLinkConnections(graph, id);
        string[] linkIds = new[] { point.Id, point.LinkId }
            .Where(linkId => !string.IsNullOrWhiteSpace(linkId))
            .Select(linkId => linkId!)
            .ToArray();
        foreach (var shape in disconnected.Nodes.OfType<ShapeNode>().ToList())
        {
            string[] shapeLinkIds = shape.Links.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (!shapeLinkIds.Any(linkId => linkIds.Contains(linkId, IdComparer))) continue;
            string remaining = string.Join(",", shapeLinkIds.Where(linkId => !linkIds.Contains(linkId, IdComparer)));
            if (!string.Equals(remaining, shape.Links, StringComparison.Ordinal))
                disconnected = Replace(disconnected, shape with { Links = remaining });
        }
        var currentPoint = (PointNode)Get(disconnected, id);
        return Replace(disconnected, currentPoint with { LinkCode = null });
    }

    private static Graph DisconnectPointLinkConnections(Graph graph, string pointId)
    {
        Graph result = graph;
        foreach (var node in result.Nodes.ToList())
        {
            Node current = Get(result, node.Id);
            if (current.DataInputs is { } inputs && current.DataInputPorts is { } ports)
            {
                string[] remove = ports.Where(port => port.Value == PointNode.LinkOutputPin &&
                        inputs.TryGetValue(port.Key, out string? sourceId) && IdComparer.Equals(sourceId, pointId))
                    .Select(port => port.Key)
                    .ToArray();
                if (remove.Length > 0)
                {
                    var remainingInputs = inputs.Where(input => !remove.Contains(input.Key, StringComparer.Ordinal))
                        .ToDictionary(input => input.Key, input => input.Value, StringComparer.Ordinal);
                    var remainingPorts = ports.Where(port => !remove.Contains(port.Key, StringComparer.Ordinal))
                        .ToDictionary(port => port.Key, port => port.Value, StringComparer.Ordinal);
                    current = current with
                    {
                        DataInputs = remainingInputs.Count == 0 ? null : remainingInputs,
                        DataInputPorts = remainingPorts.Count == 0 ? null : remainingPorts
                    };
                    result = Replace(result, current);
                }
            }
            if (current.DataInputConnections is { } connections)
            {
                var remaining = connections.ToDictionary(entry => entry.Key,
                    entry => entry.Value.Where(connection => !IdComparer.Equals(connection.SourceId, pointId) ||
                        connection.OutputPort != PointNode.LinkOutputPin).ToList(), StringComparer.Ordinal);
                remaining = remaining.Where(entry => entry.Value.Count > 0)
                    .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
                if (remaining.Count != connections.Count || remaining.Any(entry => !connections[entry.Key].SequenceEqual(entry.Value)))
                    result = Replace(result, current with { DataInputConnections = remaining.Count > 0 ? remaining : null });
            }
        }
        return result;
    }

    /// <summary>Ids of the links that exist when <paramref name="nodeId"/> runs, on at least one path to it. A link made on
    /// another branch, or after the node, is not in the set. A Point's own id is included next to its LinkId.</summary>
    private static HashSet<string> LinkIdsBeforeUnflattened(Graph graph, string nodeId)
    {
        var ids = new HashSet<string>(IdComparer);
        foreach (var node in PreviousNodes(graph, nodeId))
        {
            if (node is SurfaceLinkNode surfaceLink) ids.Add(surfaceLink.LinkId ?? surfaceLink.Id);
            else if (node is CurveNode curve) ids.Add(curve.LinkId ?? curve.Id);
            else if (node is DaylightRoundingNode daylightRounding) ids.Add(daylightRounding.LinkId ?? daylightRounding.Id);
            else if (node is FilletArcNode fillet) ids.Add(fillet.LinkId ?? fillet.Id);
            else if (node is OffsetGeometryNode offset) ids.UnionWith(OffsetOutputLinkIds(graph, offset));
            else if (node is LoopGeometryNode loop) ids.Add(loop.LinkId ?? loop.Id);
            else if (node is LinkNode and not AuxiliaryLinkNode) ids.Add(node.Id);
            else if (node is PointNode { LinkCode: not null } point && point is not AuxiliaryPointNode && HasPointFrom(point))
            {
                ids.Add(point.Id);
                if (!string.IsNullOrWhiteSpace(point.LinkId)) ids.Add(point.LinkId!);
            }
        }
        return ids;
    }

    /// <summary>Links an intersection can select, including generated point links and auxiliary link outputs.</summary>
    public static IReadOnlyList<string> IntersectionLinkOptions(Graph graph, string nodeId, IReadOnlyList<TraceStep>? executionTrace = null)
    {
        Graph flattened = Flatten(graph);
        var previous = NodesBefore(flattened, nodeId, executionTrace);
        var auxiliaryOutputs = AuxiliaryLinkOutputs(flattened).GroupBy(output => output.ProducerId, IdComparer)
            .ToDictionary(group => group.Key, group => group.Select(output => output.Id), IdComparer);
        return previous.SelectMany(node => node switch
            {
                SurfaceLinkNode surfaceLink => [surfaceLink.LinkId ?? surfaceLink.Id],
                CurveNode curve => [curve.LinkId ?? curve.Id],
                DaylightRoundingNode daylightRounding => [daylightRounding.LinkId ?? daylightRounding.Id],
                FilletArcNode fillet => [fillet.LinkId ?? fillet.Id],
                OffsetGeometryNode offset => OffsetOutputLinkIds(flattened, offset),
                LoopGeometryNode loop => [loop.LinkId ?? loop.Id],
                LinkNode link when link is not AuxiliaryLinkNode => [link.Id],
                PointNode { LinkCode: not null } point when point is not AuxiliaryPointNode && HasPointFrom(point) => [point.LinkId ?? point.Id],
                _ when auxiliaryOutputs.TryGetValue(node.Id, out var outputs) => outputs,
                _ => Array.Empty<string>()
            })
            .Distinct(IdComparer)
            .ToList();
    }

    /// <summary>Points available to a point reference, including named surface-link endpoints.</summary>
    public static IReadOnlyList<string> PointReferenceOptions(Graph graph, string nodeId, IReadOnlyList<TraceStep>? executionTrace = null, bool includeOrigin = true)
    {
        graph = EnsureGeneratedPointIds(graph);
        Graph flattened = Flatten(graph);
        var previous = NodesBefore(flattened, nodeId, executionTrace);
        IEnumerable<string> options = previous.OfType<PointNode>().Select(PointOutputId)
            .Concat(previous.OfType<AuxiliarySurfaceLinkNode>().SelectMany(link => new[] { link.StartPointName, link.EndPointName }))
            .Concat(previous.OfType<SurfaceLinkNode>().SelectMany(link => new[] { link.StartPointName, link.EndPointName }))
            .Concat(previous.OfType<DaylightRoundingNode>().SelectMany(link => new[] { link.StartPointName, link.EndPointName }))
            .Concat(previous.OfType<FilletArcNode>().SelectMany(link => new[] { link.StartPointName, link.EndPointName }))
            .Concat(previous.OfType<OffsetGeometryNode>().SelectMany(link => new[] { link.StartPointName, link.EndPointName }))
            .Concat(previous.OfType<LoopGeometryNode>().SelectMany(link => new[] { link.StartPointName, link.EndPointName }))
            .Where(name => !string.IsNullOrWhiteSpace(name) && !IdComparer.Equals(name, nodeId));
        if (includeOrigin) options = options.Prepend("Origin");
        return options.Distinct(IdComparer).ToList();
    }

    private static List<Node> NodesBefore(Graph graph, string nodeId, IReadOnlyList<TraceStep>? executionTrace)
    {
        if (executionTrace == null) return PreviousNodes(graph, nodeId).ToList();
        int targetIndex = -1;
        for (int index = 0; index < executionTrace.Count; index++)
            if (IdComparer.Equals(executionTrace[index].NodeId, nodeId))
            {
                targetIndex = index;
                break;
            }
        if (targetIndex < 0) return new List<Node>();
        return executionTrace.Take(targetIndex)
            .Select(step => graph.Nodes.FirstOrDefault(node => IdComparer.Equals(node.Id, step.NodeId)))
            .Where(node => node != null).Cast<Node>()
            .DistinctBy(node => node.Id, IdComparer).ToList();
    }

    /// <summary>A link a shape could use: made before it on one of its paths.</summary>
    private sealed record UnflattenedLinkChoice(string Id, string Start, string End, string Code);

    private static List<UnflattenedLinkChoice> LinksBeforeUnflattened(Graph graph, string nodeId)
    {
        var result = new List<UnflattenedLinkChoice>();
        foreach (var node in PreviousNodes(graph, nodeId))
            if (node is SurfaceLinkNode surfaceLink)
                result.Add(new UnflattenedLinkChoice(surfaceLink.LinkId ?? surfaceLink.Id, surfaceLink.StartPointName, surfaceLink.EndPointName, surfaceLink.Code ?? ""));
            else if (node is CurveNode curve)
                result.Add(new UnflattenedLinkChoice(curve.LinkId ?? curve.Id, curve.StartPoint, curve.EndPoint, curve.Code ?? ""));
            else if (node is DaylightRoundingNode daylightRounding)
                result.Add(new UnflattenedLinkChoice(daylightRounding.LinkId ?? daylightRounding.Id,
                    daylightRounding.StartPointName, daylightRounding.EndPointName, daylightRounding.Code ?? ""));
            else if (node is LinkNode link and not AuxiliaryLinkNode)
                result.Add(new UnflattenedLinkChoice(link.Id, link.Start.Length == 0 ? "Origin" : link.Start, link.End, link.Code ?? ""));
            else if (node is PointNode { LinkCode: not null } point and not AuxiliaryPointNode && HasPointFrom(point))
                result.Add(new UnflattenedLinkChoice(point.LinkId ?? point.Id, point.From ?? "", point.Id, point.LinkCode!));
        return result;
    }

    /// <summary>Why the shape's links are not one closed boundary (null when they are, or when it cannot be known yet).
    /// Every point must be used by exactly two of the links, and all links must be connected.</summary>
    private static string? ShapeProblemUnflattened(Graph graph, ShapeNode shape)
    {
        var ids = SplitIds(shape.Links);
        if (ids.Count == 0) return "no links selected";
        var edges = new List<(string A, string B)>();
        foreach (string id in ids)
        {
            if (id.Contains('.')) return null; // made by a function: known at run time only
            if (IsAuxiliaryLinkId(graph, id)) return "auxiliary links cannot be used by a shape";
            var link = graph.Nodes.OfType<SurfaceLinkNode>().FirstOrDefault(n => IdComparer.Equals(n.LinkId, id));
            if (link != null)
            {
                edges.Add((link.StartPointName, link.EndPointName));
                continue;
            }
            var curve = graph.Nodes.OfType<CurveNode>().FirstOrDefault(n => IdComparer.Equals(n.LinkId, id));
            if (curve != null)
            {
                edges.Add((curve.StartPoint, curve.EndPoint));
                continue;
            }
            var normalLink = graph.Nodes.OfType<LinkNode>()
                .FirstOrDefault(n => n is not (SurfaceLinkNode or CurveNode or DaylightRoundingNode or AuxiliaryLinkNode) && IdComparer.Equals(n.Id, id));
            if (normalLink != null)
            {
                edges.Add((normalLink.Start.Length == 0 ? "Origin" : normalLink.Start, normalLink.End.Length == 0 ? "Origin" : normalLink.End));
                continue;
            }
            var point = graph.Nodes.OfType<PointNode>().FirstOrDefault(n => n.LinkCode != null && n.From != null &&
                (IdComparer.Equals(n.Id, id) || IdComparer.Equals(n.LinkId, id)));
            if (point == null) return null; // reported separately as not found
            edges.Add((point.From!, point.Id));
        }

        var degree = new Dictionary<string, int>(IdComparer);
        foreach (var (a, b) in edges)
        {
            degree[a] = degree.GetValueOrDefault(a) + 1;
            degree[b] = degree.GetValueOrDefault(b) + 1;
        }
        var open = degree.Where(d => d.Value != 2).Select(d => d.Key).ToList();
        if (open.Count > 0)
            return $"the selected links are not closed (check point {string.Join(", ", open.Take(3))})";

        var reached = new HashSet<string>(IdComparer) { edges[0].A };
        for (bool grew = true; grew;)
        {
            grew = false;
            foreach (var (a, b) in edges)
                if (reached.Contains(a) != reached.Contains(b)) { reached.Add(a); reached.Add(b); grew = true; }
        }
        return reached.Count == degree.Count ? null : "the selected links form more than one separate boundary";
    }

    /// <summary>Ids of the links that exist when <paramref name="nodeId"/> runs, on at least one path to it. A link made on
    /// another branch, or after the node, is not in the set. A Point's own id is included next to its LinkId.</summary>
    public static HashSet<string> LinkIdsBefore(Graph graph, string nodeId)
    {
        var ids = new HashSet<string>(IdComparer);
        foreach (var node in PreviousNodes(Flatten(graph), nodeId))
        {
            if (node is SurfaceLinkNode surfaceLink) ids.Add(surfaceLink.LinkId ?? surfaceLink.Id);
            else if (node is CurveNode curve) ids.Add(curve.LinkId ?? curve.Id);
            else if (node is DaylightRoundingNode daylight) ids.Add(daylight.LinkId ?? daylight.Id);
            else if (node is FilletArcNode fillet) ids.Add(fillet.LinkId ?? fillet.Id);
            else if (node is OffsetGeometryNode offset) ids.UnionWith(OffsetOutputLinkIds(graph, offset));
            else if (node is LoopGeometryNode loop) ids.Add(loop.LinkId ?? loop.Id);
            else if (node is LinkNode and not AuxiliaryLinkNode) ids.Add(node.Id);
            else if (node is PointNode { LinkCode: not null } point && point is not AuxiliaryPointNode && HasPointFrom(point))
            {
                ids.Add(point.Id);
                if (!string.IsNullOrWhiteSpace(point.LinkId)) ids.Add(point.LinkId!);
            }
        }
        return ids;
    }

    /// <summary>A link a shape could use: made before it on one of its paths.</summary>
    public sealed record LinkChoice(string Id, string Start, string End, string Code, bool IsPointLink = false);

    public static List<LinkChoice> LinksBefore(Graph graph, string nodeId)
    {
        var result = new List<LinkChoice>();
        foreach (var node in PreviousNodes(Flatten(graph), nodeId))
            if (node is SurfaceLinkNode surfaceLink)
                result.Add(new LinkChoice(surfaceLink.LinkId ?? surfaceLink.Id, surfaceLink.StartPointName, surfaceLink.EndPointName, surfaceLink.Code ?? ""));
            else if (node is CurveNode curve)
                result.Add(new LinkChoice(curve.LinkId ?? curve.Id, curve.StartPoint, curve.EndPoint, curve.Code ?? ""));
            else if (node is DaylightRoundingNode daylightRounding)
                result.Add(new LinkChoice(daylightRounding.LinkId ?? daylightRounding.Id, daylightRounding.StartPointName,
                    daylightRounding.EndPointName, daylightRounding.Code ?? ""));
            else if (node is FilletArcNode fillet)
                result.Add(new LinkChoice(fillet.LinkId ?? fillet.Id, fillet.StartPointName, fillet.EndPointName, fillet.Code ?? ""));
            else if (node is OffsetGeometryNode offset)
                result.AddRange(OffsetOutputLinkIds(graph, offset).Select(id =>
                    new LinkChoice(id, offset.StartPointName, offset.EndPointName, offset.OffsetCodes)));
            else if (node is LoopGeometryNode loop)
                result.Add(new LinkChoice(loop.LinkId ?? loop.Id, loop.StartPointName, loop.EndPointName, loop.Code ?? ""));
            else if (node is LinkNode link and not AuxiliaryLinkNode)
                result.Add(new LinkChoice(link.Id, link.Start.Length == 0 ? "Origin" : link.Start, link.End, link.Code ?? ""));
            else if (node is PointNode { LinkCode: not null } point and not AuxiliaryPointNode && HasPointFrom(point))
                result.Add(new LinkChoice(point.LinkId ?? point.Id, point.From ?? "", point.Id, point.LinkCode!, IsPointLink: true));
        return result;
    }

    /// <summary>Why the shape's links are not one closed boundary (null when they are, or when it cannot be known yet).
    /// Every point must be used by exactly two of the links, and all links must be connected.</summary>
    public static string? ShapeProblem(Graph graph, ShapeNode shape)
    {
        var ids = SplitIds(shape.Links);
        if (ids.Count == 0) return "no links selected";
        if (ids.Any(id => IsOffsetGeometryOutput(graph, id))) return null;
        var edges = new List<(string A, string B)>();
        foreach (string id in ids)
        {
            if (id.Contains('.')) return null; // made by a function: known at run time only
            if (IsAuxiliaryLinkId(graph, id)) return "auxiliary links cannot be used by a shape";
            var surfaceLink = graph.Nodes.OfType<SurfaceLinkNode>().FirstOrDefault(n => IdComparer.Equals(n.LinkId, id));
            if (surfaceLink != null)
            {
                edges.Add((surfaceLink.StartPointName, surfaceLink.EndPointName));
                continue;
            }

            var curve = graph.Nodes.OfType<CurveNode>().FirstOrDefault(n => IdComparer.Equals(n.LinkId, id));
            if (curve != null)
            {
                edges.Add((curve.StartPoint, curve.EndPoint));
                continue;
            }
            var daylightRounding = graph.Nodes.OfType<DaylightRoundingNode>().FirstOrDefault(n => IdComparer.Equals(n.LinkId, id));
            if (daylightRounding != null)
            {
                edges.Add((daylightRounding.StartPointName, daylightRounding.EndPointName));
                continue;
            }
            var fillet = graph.Nodes.OfType<FilletArcNode>().FirstOrDefault(n => IdComparer.Equals(n.LinkId, id));
            if (fillet != null)
            {
                edges.Add((fillet.StartPointName, fillet.EndPointName));
                continue;
            }
            var offset = graph.Nodes.OfType<OffsetGeometryNode>().FirstOrDefault(n => IdComparer.Equals(n.LinkId, id));
            if (offset != null)
            {
                edges.Add((offset.StartPointName, offset.EndPointName));
                continue;
            }
            var loop = graph.Nodes.OfType<LoopGeometryNode>().FirstOrDefault(n => IdComparer.Equals(n.LinkId, id));
            if (loop != null)
            {
                edges.Add((loop.StartPointName, loop.EndPointName));
                continue;
            }
            var link = graph.Nodes.OfType<LinkNode>()
                .FirstOrDefault(n => n is not (SurfaceLinkNode or CurveNode or DaylightRoundingNode or FilletArcNode or OffsetGeometryNode or LoopGeometryNode or AuxiliaryLinkNode) && IdComparer.Equals(n.Id, id));
            if (link != null)
            {
                edges.Add((link.Start.Length == 0 ? "Origin" : link.Start, link.End.Length == 0 ? "Origin" : link.End));
                continue;
            }
            var point = graph.Nodes.OfType<PointNode>().FirstOrDefault(n => n.LinkCode != null && n.From != null &&
                (IdComparer.Equals(n.Id, id) || IdComparer.Equals(n.LinkId, id)));
            if (point == null) return null; // reported separately as not found
            edges.Add((point.From!, point.Id));
        }

        var degree = new Dictionary<string, int>(IdComparer);
        foreach (var (a, b) in edges)
        {
            degree[a] = degree.GetValueOrDefault(a) + 1;
            degree[b] = degree.GetValueOrDefault(b) + 1;
        }
        var open = degree.Where(d => d.Value != 2).Select(d => d.Key).ToList();
        if (open.Count > 0)
            return $"the selected links are not closed (check point {string.Join(", ", open.Take(3))})";

        var reached = new HashSet<string>(IdComparer) { edges[0].A };
        for (bool grew = true; grew;)
        {
            grew = false;
            foreach (var (a, b) in edges)
                if (reached.Contains(a) != reached.Contains(b)) { reached.Add(a); reached.Add(b); grew = true; }
        }
        return reached.Count == degree.Count ? null : "the selected links form more than one separate boundary";
    }

    private static bool IsOffsetGeometryOutput(Graph graph, string id) =>
        Flatten(graph).Nodes.OfType<OffsetGeometryNode>()
            .Any(offset => OffsetOutputLinkIds(graph, offset).Contains(id, IdComparer));

    private static bool IsAuxiliaryLinkId(Graph graph, string id) =>
        graph.Nodes.OfType<AuxiliaryLinkNode>().Any(link => IdComparer.Equals(link.Id, id)) ||
        graph.Nodes.OfType<AuxiliaryPointNode>().Any(point => point.AddLink && IdComparer.Equals(point.Id, id)) ||
        graph.Nodes.OfType<PointNode>().Any(point => point is AuxiliaryPointNode && point.LinkCode != null &&
            (IdComparer.Equals(point.Id, id) || IdComparer.Equals(point.LinkId, id))) ||
        AuxiliaryLinkOutputs(graph).Any(output => IdComparer.Equals(output.Id, id));

    /// <summary>Sets the links of a shape. Links and the shape may be anywhere in the graph, groups included.</summary>
    public static Graph SetShapeBoundary(Graph graph, string shapeId, IReadOnlyList<string> selectedIds)
    {
        if (selectedIds.Count < 2) throw new ArgumentException("a shape needs at least 2 links");
        if (!graph.Nodes.Any(n => n is ShapeNode && IdComparer.Equals(n.Id, shapeId)))
            throw new ArgumentException($"'{shapeId}' is not a shape");

        var before = LinkIdsBefore(graph, shapeId);
        var current = graph;
        var shapeLinks = new List<string>();
        foreach (string selectedId in selectedIds)
        {
            if (!before.Contains(selectedId))
                throw new ArgumentException($"link '{selectedId}' is not created before shape '{shapeId}' on its path (it may be on another branch)");
            LinkNode? linkNode = (LinkNode?)current.Nodes.OfType<SurfaceLinkNode>().FirstOrDefault(link => IdComparer.Equals(link.LinkId, selectedId))
                ?? current.Nodes.OfType<CurveNode>().FirstOrDefault(link => IdComparer.Equals(link.LinkId, selectedId));
            if (linkNode != null)
            {
                shapeLinks.Add(selectedId);
                continue;
            }
            var normalLinkNode = current.Nodes.OfType<LinkNode>()
                .FirstOrDefault(link => link is not (SurfaceLinkNode or CurveNode or DaylightRoundingNode or AuxiliaryLinkNode) && IdComparer.Equals(link.Id, selectedId));
            if (normalLinkNode != null)
            {
                shapeLinks.Add(normalLinkNode.Id);
                continue;
            }

            if (current.Nodes.OfType<OffsetGeometryNode>().Any(offset =>
                    OffsetOutputLinkIds(current, offset).Contains(selectedId, IdComparer)))
            {
                shapeLinks.Add(selectedId);
                continue;
            }

            var pointNode = current.Nodes.OfType<PointNode>().FirstOrDefault(point => point.LinkCode != null &&
                (IdComparer.Equals(point.Id, selectedId) || IdComparer.Equals(point.LinkId, selectedId)))
                ?? throw new ArgumentException($"link '{selectedId}' is not defined");

            string linkId = pointNode.LinkId ?? "";
            if (string.IsNullOrWhiteSpace(linkId)) linkId = NewId(current, "link");
            if (!IdComparer.Equals(pointNode.LinkId, linkId))
                current = Replace(current, pointNode with { LinkId = linkId });
            shapeLinks.Add(linkId);
        }

        var shape = (ShapeNode)current.Nodes.First(n => n is ShapeNode && IdComparer.Equals(n.Id, shapeId));
        return Replace(current, shape with { Links = string.Join(",", shapeLinks) });
    }

    // ---- parameters ----

    public static string NewParameterName(Graph graph)
    {
        for (int n = 1; ; n++)
        {
            string name = $"Param{n}";
            if (graph.Parameters.All(p => !IdComparer.Equals(p.Name, name)) &&
                graph.TargetParameters.All(target => !IdComparer.Equals(target.Name, name))) return name;
        }
    }

    /// <summary>Problems with one parameter on its own (empty list = fine).</summary>
    public static List<string> CheckParameter(Parameter p)
    {
        var issues = new List<string>();
        if (!System.Text.RegularExpressions.Regex.IsMatch(p.Name, "^[A-Za-z_][A-Za-z0-9_]*$") || p.Name is "true" or "false")
            issues.Add($"'{p.Name}' is not a valid name (letters, digits, underscore)");
        if (!double.IsFinite(p.Default)) issues.Add("default must be a number");
        if (p.Type == ParamType.Integer && p.Default != Math.Floor(p.Default)) issues.Add("default must be a whole number");
        if (p.Type == ParamType.Boolean && p.Default is not (0 or 1)) issues.Add("a Yes/No default must be 0 (No) or 1 (Yes)");
        if (p.Direction == ParamDirection.Out && (p.Type is ParamType.String or ParamType.Boolean or ParamType.Slope || p.Type.IsEnum()))
            issues.Add("an Out parameter must be Double, Integer or Grade");
        if (p.Type != ParamType.String && p.Text != null) issues.Add("only a String parameter has text");

        if (!p.Type.IsEnum())
        {
            if (p.Choices != null) issues.Add("only an Enum or built-in enum parameter has choices");
        }
        else if (p.Choices == null || p.Choices.Count == 0) issues.Add("an Enum needs at least one choice");
        else
        {
            if (p.Type.IsBuiltInEnum())
            {
                var expected = p.Type.CreateChoices()!;
                if (!p.Choices.Select(choice => (choice.Name, choice.Value))
                        .SequenceEqual(expected.Select(choice => (choice.Name, choice.Value))))
                    issues.Add($"{p.Type} choices must match the SAC definition");
            }
            foreach (var c in p.Choices)
                if (!System.Text.RegularExpressions.Regex.IsMatch(c.Name, "^[A-Za-z_][A-Za-z0-9_]*$") || c.Name is "true" or "false")
                    issues.Add($"choice '{c.Name}' is not a valid name");
            if (p.Choices.Select(c => c.Name).Distinct().Count() != p.Choices.Count) issues.Add("duplicate choice name");
            if (p.Choices.Select(c => c.Value).Distinct().Count() != p.Choices.Count) issues.Add("duplicate choice value");
            if (p.Choices.All(c => c.Value != p.Default)) issues.Add("default must be one of the choices");
        }
        return issues;
    }

    public static Graph AddParameter(Graph graph, string? name = null, double value = 0)
    {
        name ??= NewParameterName(graph);
        return AddParameter(graph, new Parameter(name, value));
    }

    public static Graph AddParameter(Graph graph, Parameter parameter)
    {
        if (IdComparer.Equals(parameter.Name, "Side")) throw new ArgumentException("'Side' is a required built-in parameter");
        if (graph.Parameters.Any(p => p.Name == parameter.Name)) throw new ArgumentException($"parameter '{parameter.Name}' already exists");
        if (graph.TargetParameters.Any(target => IdComparer.Equals(target.Name, parameter.Name)))
            throw new ArgumentException($"parameter '{parameter.Name}' conflicts with a target");
        Require(parameter);
        return graph with { Parameters = graph.Parameters.Append(parameter).ToList() };
    }

    private static void Require(Parameter p)
    {
        var issues = CheckParameter(p);
        if (issues.Count > 0) throw new ArgumentException(issues[0]);
    }

    public static Graph RemoveParameter(Graph graph, string name)
    {
        if (IdComparer.Equals(name, "Side")) throw new ArgumentException("'Side' is a required built-in parameter");
        if (graph.Parameters.All(p => p.Name != name)) throw new KeyNotFoundException($"parameter '{name}' not found");
        return graph with { Parameters = graph.Parameters.Where(p => p.Name != name).ToList() };
    }

    /// <summary>Changes one parameter (name, type, direction, choices...). The result must be valid.
    /// Renaming does not rewrite expressions; the validator flags any that still use the old name.</summary>
    public static Graph EditParameter(Graph graph, string name, Func<Parameter, Parameter> change)
    {
        var old = graph.Parameters.FirstOrDefault(p => p.Name == name) ?? throw new KeyNotFoundException($"parameter '{name}' not found");
        var updated = change(old);
        if (IdComparer.Equals(name, "Side") &&
            (updated.Name != "Side" || updated.Direction != ParamDirection.In || updated.Type != ParamType.Enum ||
             updated.Text != null || updated.Display != old.Display || !IsSideChoices(updated.Choices)))
            throw new ArgumentException("Only the value of the required 'Side' parameter can be changed");
        if (updated.Name != name && graph.Parameters.Any(p => p.Name == updated.Name))
            throw new ArgumentException($"parameter '{updated.Name}' already exists");
        if (graph.TargetParameters.Any(target => IdComparer.Equals(target.Name, updated.Name)))
            throw new ArgumentException($"parameter '{updated.Name}' conflicts with a target");
        Require(updated);
        return graph with { Parameters = graph.Parameters.Select(p => p.Name == name ? updated : p).ToList() };
    }

    public static Graph SetParameter(Graph graph, string name, string newName, double value) =>
        EditParameter(graph, name, p => p with { Name = newName, Default = value });

    public static Graph EnsureSideParameter(Graph graph)
    {
        Parameter? existing = graph.Parameters.FirstOrDefault(parameter => IdComparer.Equals(parameter.Name, "Side"));
        double existingValue = existing?.Default ?? double.NaN;
        SASide value = existingValue == (int)SASide.Right ? SASide.Right
            : existingValue == (int)SASide.Left ? SASide.Left
            : SASide.None;
        var parameters = graph.Parameters.Where(parameter => !IdComparer.Equals(parameter.Name, "Side")).ToList();
        parameters.Insert(0, Parameter.CreateSide(value));
        return graph with { Parameters = parameters };
    }

    private static bool IsSideChoices(List<EnumChoice>? choices) =>
        choices != null && choices.SequenceEqual(Parameter.CreateSide().Choices!);

    public static string NewTargetName(Graph graph)
    {
        for (int n = 1; ; n++)
        {
            string name = n == 1 ? "Target" : $"Target{n}";
            if (graph.Parameters.All(parameter => !IdComparer.Equals(parameter.Name, name)) &&
                graph.Targets.All(target => !IdComparer.Equals(target, name)) &&
                graph.TargetParameters.All(target => !IdComparer.Equals(target.Name, name))) return name;
        }
    }

    public static Graph AddTarget(Graph graph, string? name = null)
    {
        name ??= NewTargetName(graph);
        var target = new TargetParameter(name);
        Require(target);
        if (graph.Parameters.Any(parameter => IdComparer.Equals(parameter.Name, name)) ||
            graph.Targets.Any(existing => IdComparer.Equals(existing, name)) ||
            graph.TargetParameters.Any(existing => IdComparer.Equals(existing.Name, name)))
            throw new ArgumentException($"target '{name}' already exists");
        return graph with
        {
            TargetParameters = graph.TargetParameters.Append(target).ToList(),
            Targets = graph.Targets.Append(name).ToList()
        };
    }

    public static Graph RemoveTarget(Graph graph, string name)
    {
        if (graph.TargetParameters.All(target => !IdComparer.Equals(target.Name, name)))
            throw new KeyNotFoundException($"target '{name}' not found");
        return graph with
        {
            TargetParameters = graph.TargetParameters.Where(target => !IdComparer.Equals(target.Name, name)).ToList(),
            Targets = graph.Targets.Where(target => !IdComparer.Equals(target, name)).ToList()
        };
    }

    public static TargetParameter SetTargetValue(TargetParameter target, double value)
    {
        double newValue = Math.Round(value, 3);
        if (newValue == target.Value) return target;
        double delta = newValue - target.Value;
        return target.Type == TargetParameterType.Surface
            ? target with
            {
                Value = newValue,
                SurfaceVertices = target.SurfaceVertices?.Select(vertex => vertex with { Y = vertex.Y + delta }).ToList()
            }
            : target with { Value = newValue };
    }

    public static Graph EditTarget(Graph graph, string name, Func<TargetParameter, TargetParameter> change)
    {
        var old = graph.TargetParameters.FirstOrDefault(target => IdComparer.Equals(target.Name, name))
            ?? throw new KeyNotFoundException($"target '{name}' not found");
        var updated = change(old);
        updated = updated with { Value = Math.Round(updated.Value, 3) };
        Require(updated);
        if (graph.Parameters.Any(parameter => IdComparer.Equals(parameter.Name, updated.Name)) ||
            graph.TargetParameters.Any(target => !IdComparer.Equals(target.Name, name) && IdComparer.Equals(target.Name, updated.Name)) ||
            graph.Targets.Any(target => !IdComparer.Equals(target, name) && IdComparer.Equals(target, updated.Name)))
            throw new ArgumentException($"target '{updated.Name}' already exists");

        Graph result = graph with
        {
            TargetParameters = graph.TargetParameters.Select(target => IdComparer.Equals(target.Name, name) ? updated : target).ToList(),
            Targets = graph.Targets.Select(target => IdComparer.Equals(target, name) ? updated.Name : target).ToList()
        };
        if (IdComparer.Equals(old.Name, updated.Name)) return result;

        List<Node> RenameReferences(List<Node> nodes) => nodes.Select(node => node switch
        {
            PointNode point => point with
            {
                OffsetTarget = IdComparer.Equals(point.OffsetTarget, old.Name) ? updated.Name : point.OffsetTarget,
                ElevationTarget = IdComparer.Equals(point.ElevationTarget, old.Name) ? updated.Name : point.ElevationTarget,
                SurfaceTarget = IdComparer.Equals(point.SurfaceTarget, old.Name) ? updated.Name : point.SurfaceTarget
            },
            GroupNode group => group with { Nodes = RenameReferences(group.Nodes) },
            _ => node
        }).ToList();

        var functions = result.Functions.ToDictionary(pair => pair.Key,
            pair => pair.Value with { Nodes = RenameReferences(pair.Value.Nodes) }, StringComparer.Ordinal);
        return result with { Nodes = RenameReferences(result.Nodes), Functions = functions };
    }

    public static List<string> CheckTargetParameter(TargetParameter target)
    {
        var issues = new List<string>();
        if (!System.Text.RegularExpressions.Regex.IsMatch(target.Name, "^[A-Za-z_][A-Za-z0-9_]*$") || target.Name is "true" or "false")
            issues.Add($"'{target.Name}' is not a valid name (letters, digits, underscore)");
        if (!double.IsFinite(target.Value)) issues.Add("value must be a number");
        if (target.Direction != ParamDirection.In) issues.Add("a target must be an In parameter");
        if (!Enum.IsDefined(target.Type)) issues.Add($"'{target.Type}' is not a supported target type");
        if (target.SurfaceVertices is { } vertices)
        {
            if (vertices.Any(vertex => vertex.Id == Guid.Empty || !double.IsFinite(vertex.X) || !double.IsFinite(vertex.Y)))
                issues.Add("surface profile points must have finite coordinates and ids");
            if (vertices.Select(vertex => vertex.Id).Distinct().Count() != vertices.Count)
                issues.Add("surface profile point ids must be unique");
        }
        return issues;
    }

    private static void Require(TargetParameter target)
    {
        var issues = CheckTargetParameter(target);
        if (issues.Count > 0) throw new ArgumentException(issues[0]);
    }
}