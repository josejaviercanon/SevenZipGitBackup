namespace SevenZipGitBackup.Configuration;

public sealed record MemoryPlan(int Threads, int DictionarySizeMb, string? Notice)
{
    public bool WasClamped => Notice is not null;
}

/// <summary>
/// Approximates LZMA2 peak memory (RAM ~= 11.5 * dictionary * ceil(threads / 2)) and keeps the
/// estimate below 75% of available memory unless the operator opts out.
/// </summary>
public static class MemoryGuard
{
    private const double SafetyFactor = 0.75;
    private const double MemoryMultiplier = 11.5;

    public static MemoryPlan Apply(int dictionarySizeMb, int threads, bool allowHighMemory)
    {
        if (allowHighMemory || dictionarySizeMb <= 0 || threads <= 0)
        {
            return new MemoryPlan(threads, dictionarySizeMb, null);
        }

        var availableMb = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024.0 * 1024.0);
        if (availableMb <= 0)
        {
            return new MemoryPlan(threads, dictionarySizeMb, null);
        }

        var budgetMb = availableMb * SafetyFactor;
        if (EstimateMb(dictionarySizeMb, threads) <= budgetMb)
        {
            return new MemoryPlan(threads, dictionarySizeMb, null);
        }

        for (var candidate = threads - 1; candidate >= 1; candidate--)
        {
            if (EstimateMb(dictionarySizeMb, candidate) <= budgetMb)
            {
                return new MemoryPlan(candidate, dictionarySizeMb,
                    $"Threads reduced from {threads} to {candidate} to keep estimated LZMA2 memory below 75% of available RAM.");
            }
        }

        var dict = dictionarySizeMb;
        while (dict > 4 && EstimateMb(dict, 1) > budgetMb)
        {
            dict /= 2;
        }

        if (EstimateMb(dict, 1) <= budgetMb)
        {
            return new MemoryPlan(1, dict,
                $"Dictionary reduced from {dictionarySizeMb} MB to {dict} MB and threads set to 1 to keep estimated LZMA2 memory below 75% of available RAM.");
        }

        return new MemoryPlan(1, dict,
            "Estimated LZMA2 memory still exceeds 75% of available RAM. Use --allow-high-memory to proceed as configured.");
    }

    public static double EstimateMb(int dictionarySizeMb, int threads)
        => MemoryMultiplier * dictionarySizeMb * Math.Ceiling(threads / 2.0);
}
