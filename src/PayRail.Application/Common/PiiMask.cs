namespace PayRail.Application.Common;

/// <summary>Masks recipient identifiers before logging (§7.4), e.g. <c>254712345104 → 2547****5104</c>.</summary>
public static class PiiMask
{
    public static string Mask(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.Length <= 8
            ? new string('*', value.Length)
            : string.Concat(value.AsSpan(0, 4), "****", value.AsSpan(value.Length - 4));
    }
}
