using Barotrauma.Items.Components;
using FarseerPhysics;

namespace VCE_FCS;

/// <summary>
/// Fire Control System (FCS) ItemComponent built on top of Barotrauma's Sonar.
/// Provides tactical target selection, hardpoint munition control, datalink missile tracking/retargeting,
/// and a Cross-Outpost Strike planning interface.
/// </summary>
public partial class FireControlSystem : Sonar
{
    /// <summary>
    /// Optional global factory invoked when an FCS component initializes without an explicit <see cref="Backend" />.
    /// </summary>
    public static Func<FireControlSystem, IFcsBackend>? DefaultBackendFactory { get; set; }

    public IFcsBackend? Backend { get; set; }

    [Serialize("", IsPropertySaveable.No)]
    public string TextPrefix { get; set; } = "";

    public string? SelectedTargetId { get; private set; }
    public string? SelectedActiveMunitionId { get; private set; }

    public event Action<FireControlSystem, FcsTarget?>? TargetSelected;
    public event Action<FireControlSystem, FcsActiveMunition?>? ActiveMunitionSelected;
    public event Action<FireControlSystem, FcsAttackRequest, FcsActionResult>? AttackRequested;
    public event Action<FireControlSystem, FcsRetargetRequest, FcsActionResult>? RetargetRequested;
    public event Action<FireControlSystem, FcsCrossOutpostStrikeRequest, FcsActionResult>? CrossOutpostStrikeRequested;

    public FireControlSystem(Item item, ContentXElement element) : base(item, element)
    {
        Backend ??= DefaultBackendFactory?.Invoke(this);
        InitFcsClient();
    }

    partial void InitFcsClient();

    public IReadOnlyList<FcsHardpointEntry> QueryHardpoints() =>
        Backend?.GetHardpoints(this) ?? [];

    public IReadOnlyList<FcsActiveMunition> QueryActiveMunitions() =>
        Backend?.GetActiveMunitions(this) ?? [];

    public IReadOnlyList<FcsTarget> QueryTargets()
    {
        if (Backend?.GetTargets(this) is { } provided) { return provided; }
        return ScanDefaultSonarTargets();
    }

    public FcsTarget? ResolveSelectedTarget(IReadOnlyList<FcsTarget>? targets = null)
    {
        if (string.IsNullOrEmpty(SelectedTargetId)) { return null; }
        targets ??= QueryTargets();
        for (int i = 0; i < targets.Count; i++)
        {
            if (string.Equals(targets[i].Id, SelectedTargetId, StringComparison.Ordinal))
            {
                return targets[i];
            }
        }
        return null;
    }

    public FcsActiveMunition? ResolveSelectedActiveMunition(IReadOnlyList<FcsActiveMunition>? munitions = null)
    {
        if (string.IsNullOrEmpty(SelectedActiveMunitionId)) { return null; }
        munitions ??= QueryActiveMunitions();
        for (int i = 0; i < munitions.Count; i++)
        {
            if (string.Equals(munitions[i].Id, SelectedActiveMunitionId, StringComparison.Ordinal))
            {
                return munitions[i];
            }
        }
        return null;
    }

    public void SelectTarget(FcsTarget? target)
    {
        string? nextId = target?.Id;
        if (string.Equals(SelectedTargetId, nextId, StringComparison.Ordinal)) { return; }
        SelectedTargetId = nextId;
        TargetSelected?.Invoke(this, target);
    }

    public void SelectActiveMunition(FcsActiveMunition? munition)
    {
        if (munition != null && !munition.HasDatalink) { return; }
        string? nextId = munition?.Id;
        if (string.Equals(SelectedActiveMunitionId, nextId, StringComparison.Ordinal)) { return; }
        SelectedActiveMunitionId = nextId;
        ActiveMunitionSelected?.Invoke(this, munition);
    }

    public FcsActionResult RequestAttack(FcsHardpointEntry hardpoint, FcsMunitionEntry munition, FcsTarget target)
    {
        var request = new FcsAttackRequest(hardpoint.Id, munition.Id, target);
        FcsActionResult result = Backend != null
            ? Backend.TryAttack(this, request)
            : new FcsActionResult(false, "No FCS weapon backend connected.");
        AttackRequested?.Invoke(this, request, result);
        return result;
    }

    public FcsActionResult RequestRetarget(FcsActiveMunition activeMunition, FcsTarget newTarget)
    {
        if (!activeMunition.HasDatalink)
        {
            return new FcsActionResult(false, "Munition does not have datalink.");
        }
        var request = new FcsRetargetRequest(activeMunition.Id, newTarget);
        FcsActionResult result = Backend != null
            ? Backend.TryRetarget(this, request)
            : new FcsActionResult(false, "No FCS datalink backend connected.");
        RetargetRequested?.Invoke(this, request, result);
        return result;
    }

    public FcsActionResult RequestCrossOutpostStrike(FcsCrossOutpostStrikeRequest request)
    {
        FcsActionResult result = Backend != null
            ? Backend.TryCrossOutpostStrike(this, request)
            : new FcsActionResult(false, "No FCS cross-outpost strike backend connected.");
        CrossOutpostStrikeRequested?.Invoke(this, request, result);
        return result;
    }

    public (IReadOnlyList<FcsMapNode> Nodes, IReadOnlyList<FcsMapEdge> Edges, Dictionary<string, string> Parents, string? OriginId)
        BuildStrikeMapGraph()
    {
        if (Backend != null && Backend.TryGetCustomStrikeMap(this, out var customNodes, out var customEdges))
        {
            string? originId = customNodes.FirstOrDefault(n => n.IsCurrent)?.Id;
            if (originId == null)
            {
                return (customNodes, customEdges, new Dictionary<string, string>(StringComparer.Ordinal), null);
            }
            var (distances, parents) = FcsCrossOutpostMath.ComputeShortestPassages(originId, customEdges);
            var normalized = customNodes.Select(n => n with
            {
                PassagesFromCurrent = distances.TryGetValue(n.Id, out int d) ? d : -1
            }).ToArray();
            return (normalized, customEdges, parents, originId);
        }

        var map = GameMain.GameSession?.Map;
        if (map == null || map.Locations.Count == 0)
        {
            return ([], [], new Dictionary<string, string>(StringComparer.Ordinal), null);
        }

        var origin = map.CurrentLocation;
        var indexByLoc = new Dictionary<Location, string>();
        for (int i = 0; i < map.Locations.Count; i++)
        {
            indexByLoc[map.Locations[i]] = $"loc:{i}";
        }

        var edges = new List<FcsMapEdge>(map.Connections.Count);
        foreach (var conn in map.Connections)
        {
            if (conn.Locations.Length < 2) { continue; }
            if (indexByLoc.TryGetValue(conn.Locations[0], out string? a) &&
                indexByLoc.TryGetValue(conn.Locations[1], out string? b))
            {
                edges.Add(new FcsMapEdge(a, b, conn.Passed, conn.Locked));
            }
        }

        string? originKey = origin != null && indexByLoc.TryGetValue(origin, out string? ok) ? ok : null;
        Dictionary<string, int> distMap = new(StringComparer.Ordinal);
        Dictionary<string, string> parentMap = new(StringComparer.Ordinal);
        if (originKey != null)
        {
            (distMap, parentMap) = FcsCrossOutpostMath.ComputeShortestPassages(originKey, edges);
        }

        var nodes = new List<FcsMapNode>(map.Locations.Count);
        for (int i = 0; i < map.Locations.Count; i++)
        {
            var loc = map.Locations[i];
            string key = indexByLoc[loc];
            int hops = distMap.TryGetValue(key, out int d) ? d : -1;
            nodes.Add(new FcsMapNode(
                Id: key,
                Name: loc.DisplayName.Value,
                MapPosition: loc.MapPosition,
                IsCurrent: loc == origin,
                IsDiscovered: loc.Discovered,
                IsOutpost: loc.HasOutpost(),
                TypeLabel: loc.Type?.Name.Value,
                PassagesFromCurrent: hops,
                Location: loc));
        }

        return (nodes, edges, parentMap, originKey);
    }

    public Vector2 GetSensorOriginWorld()
    {
        if (!UseTransducers || !ConnectedTransducers.Any())
        {
            return item.Submarine != null && item.body == null ? item.Submarine.WorldPosition : item.WorldPosition;
        }
        Vector2 sum = Vector2.Zero;
        int count = 0;
        foreach (var t in ConnectedTransducers)
        {
            if (t.Item.Submarine != null && !CenterOnTransducers)
            {
                return t.Item.Submarine.WorldPosition;
            }
            sum += t.Item.WorldPosition;
            count++;
        }
        return count > 0 ? sum / count : item.WorldPosition;
    }

    private IReadOnlyList<FcsTarget> ScanDefaultSonarTargets()
    {
        var results = new List<FcsTarget>();
        Vector2 origin = GetSensorOriginWorld();
        float maxDistSqr = Range * Range;
        var ownSub = item.Submarine;

        foreach (Submarine sub in Submarine.Loaded)
        {
            if (sub == null || sub == ownSub || sub.Removed) { continue; }
            if (ownSub != null && ownSub.GetConnectedSubs().Contains(sub)) { continue; }
            if (Vector2.DistanceSquared(sub.WorldPosition, origin) > maxDistSqr) { continue; }
            bool hostile = ownSub == null || sub.TeamID != ownSub.TeamID;
            FcsTargetKind kind = sub.Info.IsOutpost ? FcsTargetKind.Outpost : FcsTargetKind.Submarine;
            results.Add(new FcsTarget(
                Id: $"sub:{sub.ID}",
                Name: sub.Info.DisplayName.Value,
                Kind: kind,
                WorldPosition: sub.WorldPosition,
                Velocity: sub.Velocity,
                Entity: sub,
                IsHostile: hostile,
                Details: sub.Info.Type.ToString()));
        }

        foreach (Character c in Character.CharacterList)
        {
            if (c == null || c.Removed || !c.Enabled || c.IsDead) { continue; }
            if (c.AnimController.CurrentHull != null) { continue; }
            if (!c.IsUnconscious && c.Params.HideInSonar) { continue; }
            if (c.InDetectable) { continue; }
            if (Vector2.DistanceSquared(c.WorldPosition, origin) > maxDistSqr) { continue; }
            bool hostile = ownSub == null || c.TeamID != ownSub.TeamID;
            results.Add(new FcsTarget(
                Id: $"char:{c.ID}",
                Name: c.DisplayName,
                Kind: FcsTargetKind.Creature,
                WorldPosition: c.WorldPosition,
                Velocity: ConvertUnits.ToDisplayUnits(c.AnimController.Collider.LinearVelocity),
                Entity: c,
                IsHostile: hostile,
                Details: c.SpeciesName.Value));
        }

        results.Sort((a, b) =>
            Vector2.DistanceSquared(a.WorldPosition, origin).CompareTo(Vector2.DistanceSquared(b.WorldPosition, origin)));
        return results;
    }
}
