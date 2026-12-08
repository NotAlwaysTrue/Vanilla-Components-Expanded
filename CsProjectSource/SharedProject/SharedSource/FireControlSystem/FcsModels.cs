namespace VCE_FCS;

public enum FcsTargetKind
{
    Unknown,
    Creature,
    Submarine,
    Structure,
    Outpost,
    Beacon,
    Munition,
    Coordinate
}

public sealed record FcsTarget(
    string Id,
    string Name,
    FcsTargetKind Kind,
    Vector2 WorldPosition,
    Vector2 Velocity = default,
    Entity? Entity = null,
    bool IsHostile = true,
    string? Details = null);

public sealed record FcsMunitionEntry(
    string Id,
    string HardpointId,
    string Name,
    int Count,
    int MaxCount,
    bool IsReady,
    bool HasDatalink = false,
    bool SupportsCrossOutpostStrike = false,
    int MaxStrikePassages = 0,
    float PassagesPerWorkshift = 0f,
    float MaxRangeMeters = 0f,
    string? StatusText = null);

public sealed record FcsHardpointEntry(
    string Id,
    string Name,
    bool IsOnline,
    IReadOnlyList<FcsMunitionEntry> Munitions);

public sealed record FcsActiveMunition(
    string Id,
    string Name,
    string HardpointId,
    Vector2 WorldPosition,
    Vector2 Velocity,
    bool HasDatalink,
    string? AssignedTargetId = null,
    Vector2? AssignedTargetWorldPosition = null);

public sealed record FcsMapNode(
    string Id,
    string Name,
    Vector2 MapPosition,
    bool IsCurrent,
    bool IsDiscovered,
    bool IsOutpost,
    string? TypeLabel,
    int PassagesFromCurrent,
    Location? Location = null);

public sealed record FcsMapEdge(
    string FromId,
    string ToId,
    bool IsPassed = false,
    bool IsLocked = false);

public sealed record FcsAttackRequest(
    string HardpointId,
    string MunitionId,
    FcsTarget Target);

public sealed record FcsRetargetRequest(
    string ActiveMunitionId,
    FcsTarget NewTarget);

public sealed record FcsCrossOutpostStrikeRequest(
    string HardpointId,
    string MunitionId,
    FcsMapNode Destination,
    int TargetPassages,
    float EstimatedWorkshifts);

public sealed record FcsActionResult(bool Success, string Message = "");

public readonly record struct FcsCrossOutpostEstimate(
    bool IsReachable,
    bool WithinRangeLimit,
    int TargetPassages,
    int MaxStrikePassages,
    float PassagesPerWorkshift,
    float EstimatedWorkshifts)
{
    public bool CanLaunch => IsReachable && WithinRangeLimit && TargetPassages > 0 && PassagesPerWorkshift > 0f;
}

/// <summary>
/// Passage-distance pathfinding and ETA math for the Cross-Outpost Strike panel.
/// </summary>
public static class FcsCrossOutpostMath
{
    public static FcsCrossOutpostEstimate Evaluate(int targetPassages, int maxStrikePassages, float passagesPerWorkshift)
    {
        bool reachable = targetPassages > 0;
        bool withinRange = reachable && maxStrikePassages > 0 && targetPassages <= maxStrikePassages;
        float eta = reachable && passagesPerWorkshift > 0f
            ? targetPassages / passagesPerWorkshift
            : float.PositiveInfinity;
        return new FcsCrossOutpostEstimate(reachable, withinRange, targetPassages, maxStrikePassages, passagesPerWorkshift, eta);
    }

    /// <summary>
    /// Computes the shortest hop count (passages) and parent links from <paramref name="originId" /> via BFS.
    /// </summary>
    public static (Dictionary<string, int> Distances, Dictionary<string, string> Parents) ComputeShortestPassages(
        string originId,
        IEnumerable<FcsMapEdge> edges)
    {
        var adjacency = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var edge in edges)
        {
            if (edge.IsLocked) { continue; }
            if (!adjacency.TryGetValue(edge.FromId, out var fromList))
            {
                fromList = [];
                adjacency[edge.FromId] = fromList;
            }
            fromList.Add(edge.ToId);

            if (!adjacency.TryGetValue(edge.ToId, out var toList))
            {
                toList = [];
                adjacency[edge.ToId] = toList;
            }
            toList.Add(edge.FromId);
        }

        var distances = new Dictionary<string, int>(StringComparer.Ordinal) { [originId] = 0 };
        var parents = new Dictionary<string, string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        queue.Enqueue(originId);

        while (queue.Count > 0)
        {
            string current = queue.Dequeue();
            int nextDist = distances[current] + 1;
            if (!adjacency.TryGetValue(current, out var neighbors)) { continue; }
            foreach (string neighbor in neighbors)
            {
                if (distances.ContainsKey(neighbor)) { continue; }
                distances[neighbor] = nextDist;
                parents[neighbor] = current;
                queue.Enqueue(neighbor);
            }
        }

        return (distances, parents);
    }

    public static List<string> ReconstructPath(string originId, string destinationId, IReadOnlyDictionary<string, string> parents)
    {
        var path = new List<string>();
        if (string.Equals(originId, destinationId, StringComparison.Ordinal))
        {
            path.Add(originId);
            return path;
        }
        if (!parents.ContainsKey(destinationId)) { return path; }

        string cursor = destinationId;
        path.Add(cursor);
        while (parents.TryGetValue(cursor, out string? prev))
        {
            path.Add(prev);
            if (string.Equals(prev, originId, StringComparison.Ordinal)) { break; }
            cursor = prev;
        }
        path.Reverse();
        return path;
    }
}
