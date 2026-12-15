using System.Collections.Frozen;
using PayRail.Domain.Exceptions;

namespace PayRail.Domain.Common;

/// <summary>
/// Single source of truth for ISO-4217 minor units (§3.1). Never hard-code a decimal count elsewhere.
/// </summary>
public static class CurrencyRegistry
{
    private static readonly FrozenDictionary<string, int> MinorUnitsByCode = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["KES"] = 2,
        ["UGX"] = 0,
        ["TZS"] = 2,
        ["RWF"] = 0,
        ["USD"] = 2,
        ["EUR"] = 2,
        ["GBP"] = 2,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static IReadOnlyCollection<string> SupportedCurrencies => MinorUnitsByCode.Keys;

    /// <summary>Normalizes a currency code to upper-case and verifies it is supported.</summary>
    public static string Normalize(string? currency)
    {
        if (string.IsNullOrWhiteSpace(currency))
        {
            throw new DomainException("Currency is required.");
        }

        var code = currency.Trim().ToUpperInvariant();
        if (!MinorUnitsByCode.ContainsKey(code))
        {
            throw new DomainException($"Currency '{code}' is not supported.");
        }

        return code;
    }

    public static bool IsSupported(string? currency) =>
        !string.IsNullOrWhiteSpace(currency) && MinorUnitsByCode.ContainsKey(currency.Trim().ToUpperInvariant());

    public static int GetMinorUnits(string currency) => MinorUnitsByCode[Normalize(currency)];
}
