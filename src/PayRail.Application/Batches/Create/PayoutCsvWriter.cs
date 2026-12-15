using System.Globalization;
using System.Text;
using PayRail.Application.Ingestion;

namespace PayRail.Application.Batches.Create;

public sealed record PayoutRowInput(string? RecipientIdentifier, decimal Amount, string? ExternalReference, string? RecipientName);

/// <summary>Renders JSON-submitted rows as canonical CSV so both entry points share one ingestion path.</summary>
public static class PayoutCsvWriter
{
    public static MemoryStream Write(IReadOnlyList<PayoutRowInput> rows, string currency)
    {
        var stream = new MemoryStream();
        using (var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true))
        {
            writer.Write(CsvPayoutStreamReader.CanonicalHeader);
            writer.Write('\n');
            foreach (var row in rows)
            {
                writer.Write(Escape(row.RecipientIdentifier));
                writer.Write(',');
                writer.Write(row.Amount.ToString(CultureInfo.InvariantCulture));
                writer.Write(',');
                writer.Write(Escape(currency));
                writer.Write(',');
                writer.Write(Escape(row.ExternalReference));
                writer.Write(',');
                writer.Write(Escape(row.RecipientName));
                writer.Write('\n');
            }
        }

        stream.Position = 0;
        return stream;
    }

    private static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.AsSpan().IndexOfAny(",\"\r\n") >= 0
            ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : value;
    }
}
