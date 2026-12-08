namespace VCE_FCS;

/// <summary>
/// Reserved integration contract for Fire Control System weapon hardpoints, munitions,
/// datalink retargeting, and cross-outpost strategic strikes.
/// </summary>
public interface IFcsBackend
{
    IReadOnlyList<FcsHardpointEntry> GetHardpoints(FireControlSystem fcs);

    /// <summary>
    /// Return null to fall back to the FCS's built-in live sonar target detection.
    /// </summary>
    IReadOnlyList<FcsTarget>? GetTargets(FireControlSystem fcs) => null;

    IReadOnlyList<FcsActiveMunition> GetActiveMunitions(FireControlSystem fcs);

    FcsActionResult TryAttack(FireControlSystem fcs, FcsAttackRequest request);

    FcsActionResult TryRetarget(FireControlSystem fcs, FcsRetargetRequest request);

    FcsActionResult TryCrossOutpostStrike(FireControlSystem fcs, FcsCrossOutpostStrikeRequest request);

    /// <summary>
    /// Optional custom map graph for the Cross-Outpost Strike panel.
    /// Return false to use the active Barotrauma campaign map automatically.
    /// </summary>
    bool TryGetCustomStrikeMap(
        FireControlSystem fcs,
        out IReadOnlyList<FcsMapNode> nodes,
        out IReadOnlyList<FcsMapEdge> edges)
    {
        nodes = [];
        edges = [];
        return false;
    }
}
