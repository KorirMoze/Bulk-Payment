using System.Globalization;
using System.Text;
using PayRail.Application.Ingestion;
using PayRail.Application.Queries;

namespace PayRail.Api.Contracts.PayoutBatches;

/// <summary>CSV files served by the API: the item export and the upload template.</summary>
internal static class PayoutItemCsv
{
    public const string ContentType = "text/csv";

    private const string ExportHeader =
        "line_number,recipient_identifier,amount,currency,external_reference,status,failure_code,failure_reason,provider_reference";

    /// <summary>The canonical upload header and one example row.</summary>
    public static byte[] Template() => Encoding.UTF8.GetBytes(
        $"{CsvPayoutStreamReader.CanonicalHeader}\n254712345678,1500.00,KES,INV-0001,Jane Doe\n");

    /// <summary>Streams the items as CSV, flushing every 500 rows so large exports start downloading at once.</summary>
    public static async Task WriteAsync(IAsyncEnumerable<PayoutItemView> items, Stream body, CancellationToken cancellationToken)
    {
        await using var writer = new StreamWriter(body, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true);
        await writer.WriteAsync(ExportHeader.AsMemory(), cancellationToken);
        await writer.WriteAsync("\n".AsMemory(), cancellationToken);

        var rows = 0;
        await foreach (var item in items.WithCancellation(cancellationToken))
        {
            await writer.WriteAsync(string.Join(',',
                item.LineNumber.ToString(CultureInfo.InvariantCulture),
                Cell(item.RecipientIdentifier),
                item.Amount.ToString("0.####", CultureInfo.InvariantCulture), // numeric(19,4): drop the padding zeros
                Cell(item.Currency),
                Cell(item.ExternalReference),
                item.Status.ToString(),
                Cell(item.FailureCode),
                Cell(item.FailureReason),
                Cell(item.ProviderReference)).AsMemory(), cancellationToken);
            await writer.WriteAsync("\n".AsMemory(), cancellationToken);

            if (++rows % 500 == 0)
            {
                await writer.FlushAsync(cancellationToken);
            }
        }

        await writer.FlushAsync(cancellationToken);
    }

    /// <summary>
    /// Quotes when needed, and prefixes a leading <c>= + - @</c> (or tab/CR) with an apostrophe so a spreadsheet does
    /// not run uploaded text as a formula.
    /// </summary>
    private static string Cell(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            value = "'" + value;
        }

        return value.AsSpan().IndexOfAny(",\"\r\n") >= 0
            ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : value;
    }
}
