namespace VCE_VirtualizedMagazine;

public sealed record AmmoRun(string Id, int Count);

public static class AmmoPlan
{
    // shortcut: at most 96 groups / 4096 rounds per request; stream plans if larger magazines need support.
    public const int MaxGroups = 96;
    public const int MaxRounds = 4096;

    public static bool IsValid(IReadOnlyList<AmmoRun> plan, int capacity) =>
        plan.Count is > 0 and <= MaxGroups &&
        plan.All(r => r != null && !string.IsNullOrWhiteSpace(r.Id) && r.Count > 0) &&
        plan.Sum(r => (long)r.Count) <= Math.Min(capacity, MaxRounds);

    // Limit the authored sections, not the number of groups produced by repeating them.
    public static bool ValidSections(IReadOnlyList<AmmoRun> start, IReadOnlyList<AmmoRun> main, IReadOnlyList<AmmoRun> end) =>
        IsValid([.. start, .. main, .. end], MaxRounds);

    /// <summary>Expand a validated template to the part that fits, in UI order. A short target keeps the tail.</summary>
    public static string[] Fit(IReadOnlyList<AmmoRun> start, IReadOnlyList<AmmoRun> main, IReadOnlyList<AmmoRun> end,
        bool repeat, int capacity)
    {
        capacity = Math.Clamp(capacity, 0, MaxRounds);
        if (capacity == 0 || !ValidSections(start, main, end)) { return []; }
        int prefix = start.Sum(r => r.Count), middle = main.Sum(r => r.Count), suffix = end.Sum(r => r.Count);
        int length = prefix + middle + suffix;
        if (!repeat || middle == 0 || length >= capacity)
        {
            return Expand(start.Concat(main).Concat(end)).Skip(Math.Max(0, length - capacity)).ToArray();
        }
        var result = new string[capacity];
        int offset = 0;
        foreach (string id in Expand(start)) { result[offset++] = id; }
        foreach (string id in Expand(main)) { result[offset++] = id; }
        while (offset < capacity - suffix)
        {
            result[offset] = result[offset - middle];
            offset++;
        }
        foreach (string id in Expand(end)) { result[offset++] = id; }
        return result;
    }

    public static List<AmmoRun> Compact(IEnumerable<string> rounds)
    {
        var result = new List<AmmoRun>();
        foreach (string id in rounds)
        {
            if (result.Count > 0 && string.Equals(result[^1].Id, id, StringComparison.OrdinalIgnoreCase))
            {
                result[^1] = result[^1] with { Count = result[^1].Count + 1 };
            }
            else { result.Add(new AmmoRun(id, 1)); }
        }
        return result;
    }

    /// <summary>Merges neighbouring groups that hold the same round, keeping every amount.</summary>
    public static List<AmmoRun> Merge(IEnumerable<AmmoRun> plan)
    {
        var result = new List<AmmoRun>();
        foreach (var run in plan)
        {
            if (run == null || run.Count <= 0) { continue; }
            if (result.Count > 0 && string.Equals(result[^1].Id, run.Id, StringComparison.OrdinalIgnoreCase))
            {
                result[^1] = result[^1] with { Count = result[^1].Count + run.Count };
            }
            else { result.Add(run); }
        }
        return result;
    }

    public static IEnumerable<string> Expand(IEnumerable<AmmoRun> plan) =>
        plan.SelectMany(r => Enumerable.Repeat(r.Id, r.Count));
}
