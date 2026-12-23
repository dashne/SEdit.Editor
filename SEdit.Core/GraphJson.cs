using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace SEdit.Core;

public static class GraphJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        AllowOutOfOrderMetadataProperties = true, // "type" may follow "id"
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, // catch typos
        RespectNullableAnnotations = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string Save(Graph graph)
    {
        JsonNode document = JsonSerializer.SerializeToNode(GraphEditor.EnsureSideParameter(graph), Options)
            ?? throw new JsonException("Empty graph.");
        RemoveAuxiliaryCodes(document);
        return document.ToJsonString(Options);
    }

    public static Graph Load(string json)
    {
        JsonNode? document = JsonNode.Parse(json);
        if (document is not JsonObject root) throw new JsonException("Empty graph.");

        MigrateLegacyOffsetTargets(root);
        FlattenLegacyGroups(root);
        if (root["functions"] is JsonObject functions)
            foreach (var function in functions.Select(pair => pair.Value).OfType<JsonObject>())
                FlattenLegacyGroups(function);
        RemoveAuxiliaryCodes(root);

        Graph graph = GraphEditor.EnsureSideParameter(JsonSerializer.Deserialize<Graph>(root.ToJsonString(), Options)
            ?? throw new JsonException("Empty graph."));
        graph = GraphEditor.EnsureGeneratedPointIds(MigrateGeneratedLinkIds(MigrateAuxiliarySurfaceLinkPointNames(graph)));
        return MigratePointReferences(graph);
    }

    private static Graph MigratePointReferences(Graph graph)
    {
        static List<Node> MigrateNodes(string entry, List<Node> source)
        {
            var current = new Graph { Entry = entry, Nodes = source };
            var outputNames = GraphEditor.Flatten(current).Nodes.OfType<PointNode>()
                .Where(point => !string.Equals(point.Id, GraphEditor.PointOutputId(point), StringComparison.OrdinalIgnoreCase))
                .GroupBy(point => point.Id, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => GraphEditor.PointOutputId(group.First()), StringComparer.OrdinalIgnoreCase);
            string? Rename(string? name) => name != null && outputNames.TryGetValue(name, out string? outputName) ? outputName : name;

            foreach (Node node in GraphEditor.Flatten(current).Nodes.ToList())
            {
                Node? updated = node switch
                {
                    AuxiliaryIntersectionNode point => point with
                    {
                        From = Rename(point.From), Point = Rename(point.Point), Point1 = Rename(point.Point1), Point2 = Rename(point.Point2)
                    },
                    IntersectionPointNode point => point with
                    {
                        From = Rename(point.From), Point = Rename(point.Point), Point1 = Rename(point.Point1), Point2 = Rename(point.Point2)
                    },
                    AuxiliaryMarkPointNode point => point with { From = Rename(point.From) },
                    AuxiliaryCurveNode curve => curve with
                    {
                        StartPoint = Rename(curve.StartPoint)!, CenterPoint = Rename(curve.CenterPoint)!,
                        ArcPoint = Rename(curve.ArcPoint)!, EndPoint = Rename(curve.EndPoint)!
                    },
                    CurveNode curve => curve with
                    {
                        StartPoint = Rename(curve.StartPoint)!, CenterPoint = Rename(curve.CenterPoint)!,
                        ArcPoint = Rename(curve.ArcPoint)!, EndPoint = Rename(curve.EndPoint)!
                    },
                    AuxiliaryPointNode point => point with
                    {
                        From = Rename(point.From), ReferencePoint = Rename(point.ReferencePoint), DestinationPoint = Rename(point.DestinationPoint)
                    },
                    PointNode point => point with
                    {
                        From = Rename(point.From), ReferencePoint = Rename(point.ReferencePoint), DestinationPoint = Rename(point.DestinationPoint)
                    },
                    LinkNode link when link is not (SurfaceLinkNode or CurveNode) => link with
                    {
                        Start = Rename(link.Start)!, End = Rename(link.End)!
                    },
                    CallNode call => call with { At = Rename(call.At) },
                    _ => null
                };
                if (updated != null) current = GraphEditor.ReplaceDeep(current, updated);
            }
            return current.Nodes;
        }

        var functions = graph.Functions.ToDictionary(pair => pair.Key,
            pair => pair.Value with { Nodes = MigrateNodes(pair.Value.Entry, pair.Value.Nodes) });
        return graph with { Nodes = MigrateNodes(graph.Entry, graph.Nodes), Functions = functions };
    }

    internal static Graph MigrateGeneratedLinkIds(Graph graph)
    {
        static List<Node> MigrateNodes(string entry, List<Node> source)
        {
            var current = new Graph { Entry = entry, Nodes = source };
            foreach (Node node in GraphEditor.Flatten(current).Nodes)
            {
                Node? updated = node switch
                {
                    PointNode point when point is not AuxiliaryPointNode && point.LinkCode != null && string.IsNullOrWhiteSpace(point.LinkId)
                        => point with { LinkId = GraphEditor.NewId(current, "L") },
                    SurfaceLinkNode link when string.IsNullOrWhiteSpace(link.LinkId)
                        => link with { LinkId = GraphEditor.NewId(current, "L") },
                    CurveNode curve when string.IsNullOrWhiteSpace(curve.LinkId)
                        => curve with { LinkId = GraphEditor.NewId(current, "L") },
                    _ => null
                };
                if (updated != null) current = GraphEditor.ReplaceDeep(current, updated);
            }
            return current.Nodes;
        }

        var functions = graph.Functions.ToDictionary(pair => pair.Key,
            pair => pair.Value with { Nodes = MigrateNodes(pair.Value.Entry, pair.Value.Nodes) });
        return graph with
        {
            Nodes = MigrateNodes(graph.Entry, graph.Nodes),
            Functions = functions
        };
    }

    private static Graph MigrateAuxiliarySurfaceLinkPointNames(Graph graph)
    {
        List<Node> MigrateNodes(List<Node> source, string entry)
        {
            var nodes = source.ToList();
            for (int i = 0; i < nodes.Count; i++)
            {
                if (nodes[i] is not AuxiliarySurfaceLinkNode link) continue;
                bool oldStart = string.Equals(link.StartPointName, $"{link.Id}_S", StringComparison.OrdinalIgnoreCase);
                bool oldEnd = string.Equals(link.EndPointName, $"{link.Id}_E", StringComparison.OrdinalIgnoreCase);
                if (!oldStart && !oldEnd) continue;

                var names = GraphEditor.NewSurfaceLinkPointNames(new Graph { Entry = entry, Nodes = nodes });
                nodes[i] = link with
                {
                    StartPointName = oldStart ? names.Start : link.StartPointName,
                    EndPointName = oldEnd ? oldStart ? names.End : names.Start : link.EndPointName
                };
            }
            return nodes;
        }

        var functions = graph.Functions.ToDictionary(pair => pair.Key,
            pair => pair.Value with { Nodes = MigrateNodes(pair.Value.Nodes, pair.Value.Entry) });
        return graph with { Nodes = MigrateNodes(graph.Nodes, graph.Entry), Functions = functions };
    }

    private static void RemoveAuxiliaryCodes(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            string? type = ReadString(obj, "type");
            if (string.Equals(type, "auxiliaryPoint", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(type, "auxiliaryMarkPoint", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(type, "auxiliaryIntersection", StringComparison.OrdinalIgnoreCase))
                RemoveProperties(obj, "code", "linkCode", "linkId");
            else if (string.Equals(type, "auxiliaryLink", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(type, "auxiliaryCurve", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(type, "auxiliarySurfaceLink", StringComparison.OrdinalIgnoreCase))
                RemoveProperties(obj, "code", "linkCode", "linkId");

            foreach (JsonNode? child in obj.Select(property => property.Value).ToList())
                RemoveAuxiliaryCodes(child);
        }
        else if (node is JsonArray array)
            foreach (JsonNode? child in array)
                RemoveAuxiliaryCodes(child);
    }

    private static void RemoveProperties(JsonObject obj, params string[] names)
    {
        string[] keys = obj.Select(property => property.Key)
            .Where(key => names.Contains(key, StringComparer.OrdinalIgnoreCase)).ToArray();
        foreach (string key in keys) obj.Remove(key);
    }

    private static void MigrateLegacyOffsetTargets(JsonObject root)
    {
        if (!root.TryGetPropertyValue("offsetTargets", out JsonNode? legacyNode)) return;
        root.Remove("offsetTargets");
        if (legacyNode is not JsonArray legacyTargets) return;

        var targetParameters = root["targetParameters"] as JsonArray ?? new JsonArray();
        var existingNames = targetParameters.OfType<JsonObject>()
            .Select(target => ReadString(target, "name"))
            .Where(name => name != null)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var legacy in legacyTargets.OfType<JsonObject>())
        {
            string? name = ReadString(legacy, "name");
            if (string.IsNullOrWhiteSpace(name) || !existingNames.Add(name)) continue;
            targetParameters.Add(new JsonObject
            {
                ["name"] = name,
                ["type"] = "Offset",
                ["value"] = ReadNode(legacy, "value") ?? JsonValue.Create(0),
                ["isEnabled"] = ReadNode(legacy, "isEnabled") ?? JsonValue.Create(true),
                ["direction"] = ReadNode(legacy, "direction") ?? JsonValue.Create("In"),
                ["displayName"] = ReadNode(legacy, "displayName"),
                ["description"] = ReadNode(legacy, "description")
            });
        }
        root["targetParameters"] = targetParameters;
    }

    private sealed record LegacyGroup(string Id, string? Next, List<JsonNode?> Nodes, string Entry);

    private static void FlattenLegacyGroups(JsonObject container)
    {
        if (container["nodes"] is not JsonArray nodes) return;
        var (flattened, entry) = FlattenLegacyNodes(nodes, container["entry"]?.GetValue<string>() ?? "");
        container["nodes"] = flattened;
        container["entry"] = entry;
    }

    private static (JsonArray Nodes, string Entry) FlattenLegacyNodes(JsonArray source, string entry)
    {
        var nodes = source.Select(node => node?.DeepClone()).ToList();
        var groups = new Dictionary<string, LegacyGroup>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in nodes.OfType<JsonObject>().Where(IsLegacyGroup))
        {
            string id = ReadString(group, "id") ?? throw new JsonException("Legacy group has no id.");
            if (group["nodes"] is not JsonArray children) throw new JsonException($"Legacy group '{id}' has no nodes array.");
            var (innerNodes, innerEntry) = FlattenLegacyNodes(children, ReadString(group, "entry") ?? "");
            if (!innerNodes.OfType<JsonObject>().Any(node =>
                    string.Equals(ReadString(node, "id"), innerEntry, StringComparison.OrdinalIgnoreCase)))
                innerEntry = "";
            if (!groups.TryAdd(id, new LegacyGroup(id, ReadString(group, "next"), innerNodes.ToList(), innerEntry)))
                throw new JsonException($"Duplicate legacy group id '{id}'.");
        }

        string? Resolve(string? id)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (!string.IsNullOrEmpty(id) && groups.TryGetValue(id, out var group))
            {
                if (!seen.Add(id)) return null;
                id = group.Entry.Length > 0 ? group.Entry : group.Next;
            }
            return string.IsNullOrEmpty(id) ? null : id;
        }

        foreach (var group in groups.Values)
        {
            if (group.Entry.Length == 0) continue;
            var indexes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < group.Nodes.Count; i++)
                if (group.Nodes[i] is JsonObject node && ReadString(node, "id") is { } id)
                    indexes.TryAdd(id, i);
            if (!indexes.TryGetValue(group.Entry, out int tail)) continue;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (group.Nodes[tail] is JsonObject node && ReadString(node, "id") is { } nodeId && seen.Add(nodeId) &&
                   ReadString(node, "next") is { Length: > 0 } next && indexes.TryGetValue(next, out int nextIndex))
                tail = nextIndex;

            if (group.Nodes[tail] is JsonObject last && string.IsNullOrEmpty(ReadString(last, "next")))
                SetString(last, "next", Resolve(group.Next));
        }

        var result = new JsonArray();
        foreach (var node in nodes)
        {
            if (node is JsonObject group && IsLegacyGroup(group) && groups.TryGetValue(ReadString(group, "id") ?? "", out var legacy))
            {
                foreach (var inner in legacy.Nodes) result.Add(inner?.DeepClone());
                continue;
            }

            if (node is JsonObject ordinary)
                foreach (string pin in new[] { "next", "then", "else", "body" })
                {
                    string? target = ReadString(ordinary, pin);
                    if (target != null && groups.ContainsKey(target))
                        SetString(ordinary, pin, pin == "body" ? Resolve(target) ?? "" : Resolve(target));
                }
            result.Add(node?.DeepClone());
        }

        return (result, Resolve(entry) ?? "");
    }

    private static bool IsLegacyGroup(JsonObject node) =>
        string.Equals(ReadString(node, "type"), "group", StringComparison.OrdinalIgnoreCase);

    private static string? ReadString(JsonObject node, string name) =>
        node.FirstOrDefault(property => string.Equals(property.Key, name, StringComparison.OrdinalIgnoreCase)).Value?.GetValue<string>();

    private static JsonNode? ReadNode(JsonObject node, string name) =>
        node.FirstOrDefault(property => string.Equals(property.Key, name, StringComparison.OrdinalIgnoreCase)).Value?.DeepClone();

    private static void SetString(JsonObject node, string name, string? value)
    {
        string? key = node.Select(property => property.Key)
            .FirstOrDefault(property => string.Equals(property, name, StringComparison.OrdinalIgnoreCase));
        node[key ?? name] = value;
    }
}