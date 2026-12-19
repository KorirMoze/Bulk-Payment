using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using PayRail.Domain.Common;
using PayRail.Domain.ValueObjects;

namespace PayRail.Application.Ingestion;

/// <summary>
/// Streaming RFC 4180 CSV reader. Handles quoted fields, escaped quotes (<c>""</c>), embedded commas and
/// newlines, CRLF/LF, and a UTF-8 BOM. Rows are yielded one at a time, so memory use does not grow with the file.
/// <para>Canonical header (case-insensitive, aliases accepted):
/// <c>recipient_identifier,amount,currency[,external_reference][,recipient_name]</c>.</para>
/// </summary>
public sealed partial class CsvPayoutStreamReader : IBulkPayoutStreamReader
{
    public const int MaxFieldLength = 4_096;
    public const int MaxRecipientLength = 64;
    public const int MaxExternalReferenceLength = 128;

    private static readonly string[] RecipientAliases = ["recipient_identifier", "recipient", "msisdn", "phone", "phone_number", "account_number"];
    private static readonly string[] AmountAliases = ["amount"];
    private static readonly string[] CurrencyAliases = ["currency", "currency_code"];
    private static readonly string[] ReferenceAliases = ["external_reference", "reference", "external_ref"];
    private static readonly string[] NameAliases = ["recipient_name", "name"];

    public static string CanonicalHeader => "recipient_identifier,amount,currency,external_reference,recipient_name";

    public async IAsyncEnumerable<BulkPayoutCsvRow> StreamRowsAsync(
        Stream stream,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 16 * 1024, leaveOpen: true);
        var parser = new RecordParser(reader);

        var header = await parser.ReadRecordAsync(cancellationToken)
            ?? throw new InvalidPayoutFileException("The file is empty: a header row is required.");
        var columns = HeaderMap.Create(header.Fields);

        var lineNumber = 0;
        while (await parser.ReadRecordAsync(cancellationToken) is { } record)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (record.IsBlank)
            {
                continue;
            }

            lineNumber++;
            yield return ParseRow(lineNumber, record, columns);
        }
    }

    /// <summary>Validates only the header (used at upload time to reject unreadable files with a 400).</summary>
    public static async Task ValidateHeaderAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4 * 1024, leaveOpen: true);
        var header = await new RecordParser(reader).ReadRecordAsync(cancellationToken)
            ?? throw new InvalidPayoutFileException("The file is empty: a header row is required.");
        _ = HeaderMap.Create(header.Fields);
    }

    private static BulkPayoutCsvRow ParseRow(int lineNumber, CsvRecord record, HeaderMap columns)
    {
        if (record.Error is not null)
        {
            return Invalid(lineNumber, null, null, record.Error);
        }

        var fields = record.Fields;
        if (fields.Count != columns.ColumnCount)
        {
            return Invalid(lineNumber, null, null, $"Expected {columns.ColumnCount} fields but found {fields.Count}.");
        }

        var recipient = Normalize(fields[columns.Recipient]);
        var reference = columns.Reference is { } r ? Normalize(fields[r]) : null;
        var name = columns.Name is { } n ? Normalize(fields[n]) : null;
        var rawAmount = Normalize(fields[columns.Amount]);
        var rawCurrency = Normalize(fields[columns.Currency]);

        if (recipient is null)
        {
            return Invalid(lineNumber, null, reference, "Recipient identifier is required.");
        }

        if (recipient.Length > MaxRecipientLength || !RecipientPattern().IsMatch(recipient))
        {
            return Invalid(lineNumber, Truncate(recipient, MaxRecipientLength), reference, "Recipient identifier is not a valid MSISDN or account number.");
        }

        if (reference is { Length: > MaxExternalReferenceLength })
        {
            return Invalid(lineNumber, recipient, null, $"External reference exceeds {MaxExternalReferenceLength} characters.");
        }

        // NumberStyles.Number accepts a comma anywhere ("3,450,00" parses as 345000), which would pay 100x the
        // intended amount. Check the shape first: plain digits or commas every three digits, then an optional decimal part.
        if (rawAmount is null
            || !AmountPattern().IsMatch(rawAmount)
            || !decimal.TryParse(rawAmount, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
        {
            return Invalid(lineNumber, recipient, reference, "Amount is not a valid number.");
        }

        if (!CurrencyRegistry.IsSupported(rawCurrency))
        {
            return Invalid(lineNumber, recipient, reference, $"Currency '{rawCurrency}' is not supported.");
        }

        var amount = new Money(value, rawCurrency!);
        if (!amount.IsPositive)
        {
            return Invalid(lineNumber, recipient, reference, "Amount must be greater than zero after rounding.");
        }

        return new BulkPayoutCsvRow(lineNumber, recipient, amount, reference, name, null);
    }

    private static BulkPayoutCsvRow Invalid(int lineNumber, string? recipient, string? reference, string error) =>
        new(lineNumber, recipient, null, reference, null, error);

    private static string? Normalize(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    [GeneratedRegex(@"^\+?[0-9A-Za-z][0-9A-Za-z\-]{3,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex RecipientPattern();

    /// <summary>"1234.56", "1,234.56", ".5", "-5" (rejected later as not positive). Not "3,450,00", "1,2,3" or "3.450,00".</summary>
    [GeneratedRegex(@"^[+-]?(?:(?:[0-9]{1,3}(?:,[0-9]{3})+|[0-9]+)(?:\.[0-9]+)?|\.[0-9]+)$", RegexOptions.CultureInvariant)]
    private static partial Regex AmountPattern();

    private sealed record HeaderMap(int ColumnCount, int Recipient, int Amount, int Currency, int? Reference, int? Name)
    {
        public static HeaderMap Create(IReadOnlyList<string> header)
        {
            var names = header.Select(h => h.Trim().ToLowerInvariant().Replace(' ', '_')).ToArray();
            int? Find(string[] aliases)
            {
                var index = Array.FindIndex(names, n => aliases.Contains(n));
                return index < 0 ? null : index;
            }

            var recipient = Find(RecipientAliases);
            var amount = Find(AmountAliases);
            var currency = Find(CurrencyAliases);
            var missing = new List<string>();
            if (recipient is null)
            {
                missing.Add("recipient_identifier");
            }

            if (amount is null)
            {
                missing.Add("amount");
            }

            if (currency is null)
            {
                missing.Add("currency");
            }

            if (missing.Count > 0)
            {
                throw new InvalidPayoutFileException($"Missing required column(s): {string.Join(", ", missing)}. Expected header: {CanonicalHeader}.");
            }

            return new HeaderMap(names.Length, recipient!.Value, amount!.Value, currency!.Value, Find(ReferenceAliases), Find(NameAliases));
        }
    }

    private sealed record CsvRecord(IReadOnlyList<string> Fields, string? Error)
    {
        public bool IsBlank => Error is null && Fields.Count == 1 && Fields[0].Length == 0;
    }

    /// <summary>Character-level RFC 4180 state machine over a buffered <see cref="TextReader"/>.</summary>
    private sealed class RecordParser(TextReader reader)
    {
        private readonly char[] _buffer = new char[16 * 1024];
        private readonly StringBuilder _field = new();
        private int _length;
        private int _position;
        private bool _eof;

        public async ValueTask<CsvRecord?> ReadRecordAsync(CancellationToken cancellationToken)
        {
            var fields = new List<string>();
            _field.Clear();
            var inQuotes = false;
            var quotedFieldClosed = false;
            var any = false;
            string? error = null;

            while (true)
            {
                if (_position >= _length)
                {
                    if (_eof || !await FillAsync(cancellationToken))
                    {
                        if (!any)
                        {
                            return null;
                        }

                        if (inQuotes)
                        {
                            error ??= "Unterminated quoted field.";
                        }

                        fields.Add(_field.ToString());
                        return new CsvRecord(fields, error);
                    }
                }

                var c = _buffer[_position++];
                any = true;

                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (await PeekAsync(cancellationToken) == '"')
                        {
                            _position++;
                            Append('"');
                        }
                        else
                        {
                            inQuotes = false;
                            quotedFieldClosed = true;
                        }
                    }
                    else
                    {
                        Append(c);
                    }

                    continue;
                }

                switch (c)
                {
                    case ',':
                        fields.Add(_field.ToString());
                        _field.Clear();
                        quotedFieldClosed = false;
                        break;
                    case '\r':
                        if (await PeekAsync(cancellationToken) == '\n')
                        {
                            _position++;
                        }

                        fields.Add(_field.ToString());
                        return new CsvRecord(fields, error);
                    case '\n':
                        fields.Add(_field.ToString());
                        return new CsvRecord(fields, error);
                    case '"' when _field.Length == 0 && !quotedFieldClosed:
                        inQuotes = true;
                        break;
                    default:
                        if (quotedFieldClosed && !char.IsWhiteSpace(c))
                        {
                            error ??= "Unexpected character after closing quote.";
                        }

                        Append(c);
                        break;
                }
            }
        }

        private void Append(char c)
        {
            if (_field.Length >= MaxFieldLength)
            {
                throw new InvalidPayoutFileException($"A field exceeds {MaxFieldLength} characters (unterminated quote?). The file cannot be read safely.");
            }

            _field.Append(c);
        }

        private async ValueTask<int> PeekAsync(CancellationToken cancellationToken)
        {
            if (_position >= _length && (_eof || !await FillAsync(cancellationToken)))
            {
                return -1;
            }

            return _buffer[_position];
        }

        private async ValueTask<bool> FillAsync(CancellationToken cancellationToken)
        {
            _length = await reader.ReadAsync(_buffer.AsMemory(), cancellationToken);
            _position = 0;
            if (_length == 0)
            {
                _eof = true;
                return false;
            }

            return true;
        }
    }
}
