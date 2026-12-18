namespace SealBot;

/// <summary>Finds bounded lexical variants without changing the meaning of the embedding input.</summary>
internal static class LibraryQuery
{
    internal static string Alternatives(string question)
    {
        ArgumentNullException.ThrowIfNull(question);
        var original = LibraryDatabase.Terms(question).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var variants = _groups.Where(group => group.Any(original.Contains)).SelectMany(group => group)
            .Where(word => !original.Contains(word)).Take(MAX_VARIANTS);
        const char separator = ' ';
        return string.Join(separator, variants);
    }

    private const int MAX_VARIANTS = 6;
    private static readonly string[][] _groups =
    [
        ["refund", "reimbursement", "reimburse", "reimbursements"],
        ["expense", "expenses", "costs"],
        ["access", "permissions", "authorization"],
        ["policy", "policies", "rules"],
        ["exception", "exceptions", "exclusions"],
        ["возмещение", "компенсация", "возмещения", "компенсации"],
        ["расходы", "затраты", "расходов", "затрат"],
        ["доступ", "права", "разрешения"],
        ["правила", "политика", "регламент"],
        ["исключение", "исключения"]
    ];
}
