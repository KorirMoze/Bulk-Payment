using System.Text;
using PayRail.Application.Ingestion;
using PayRail.Domain.ValueObjects;

namespace PayRail.Application.Tests.Ingestion;

public sealed class CsvPayoutStreamReaderTests
{
    private readonly CsvPayoutStreamReader _reader = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static MemoryStream Csv(string content, bool bom = false)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        return new MemoryStream(bom ? [.. Encoding.UTF8.GetPreamble(), .. bytes] : bytes);
    }

    private async Task<List<BulkPayoutCsvRow>> ReadAllAsync(string content, bool bom = false)
    {
        var rows = new List<BulkPayoutCsvRow>();
        await foreach (var row in _reader.StreamRowsAsync(Csv(content, bom), Ct))
        {
            rows.Add(row);
        }

        return rows;
    }

    [Fact]
    public async Task Parses_valid_rows_with_line_numbers_excluding_header()
    {
        var rows = await ReadAllAsync("recipient_identifier,amount,currency,external_reference,recipient_name\n254712345104,100.50,KES,INV-1,Jane Doe\n254700000001,20,kes,,\n");

        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.True(r.IsValid, r.Error));
        Assert.Equal(1, rows[0].LineNumber);
        Assert.Equal(2, rows[1].LineNumber);
        Assert.Equal(new Money(100.50m, "KES"), rows[0].Amount);
        Assert.Equal("INV-1", rows[0].ExternalReference);
        Assert.Equal("Jane Doe", rows[0].RecipientName);
        Assert.Null(rows[1].ExternalReference);
    }

    [Fact]
    public async Task Handles_quoted_fields_with_commas_quotes_and_newlines()
    {
        var csv = "recipient_identifier,amount,currency,external_reference,recipient_name\r\n" +
                  "254712345104,\"1,250.75\",KES,\"REF \"\"A\"\"\",\"Doe, Jane\nSecond line\"\r\n";

        var row = Assert.Single(await ReadAllAsync(csv));

        Assert.True(row.IsValid, row.Error);
        Assert.Equal(1_250.75m, row.Amount!.Value.Amount);
        Assert.Equal("REF \"A\"", row.ExternalReference);
        Assert.Equal("Doe, Jane\nSecond line", row.RecipientName);
    }

    [Theory]
    [InlineData("100.125", "KES", "100.13")]
    [InlineData("100.124", "KES", "100.12")]
    [InlineData("2500.5", "UGX", "2501")]
    [InlineData("2500.49", "UGX", "2500")]
    public async Task Rounds_amounts_through_money(string amount, string currency, string expected)
    {
        var row = Assert.Single(await ReadAllAsync($"recipient_identifier,amount,currency\n254712345104,{amount},{currency}\n"));

        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), row.Amount!.Value.Amount);
    }

    [Theory]
    [InlineData("3450", "3450")]
    [InlineData("3450.00", "3450.00")]
    [InlineData("\"3,450.00\"", "3450.00")]
    [InlineData("\"1,234,567.89\"", "1234567.89")]
    [InlineData("\"100,000\"", "100000")]
    [InlineData(".5", "0.50")]
    [InlineData("+20", "20")]
    public async Task Accepts_plain_and_correctly_grouped_amounts(string amount, string expected)
    {
        var row = Assert.Single(await ReadAllAsync($"recipient_identifier,amount,currency\n254712345104,{amount},KES\n"));

        Assert.True(row.IsValid, row.Error);
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), row.Amount!.Value.Amount);
    }

    [Theory]
    [InlineData("254712345104,abc,KES", "Amount is not a valid number.")]
    [InlineData("254712345104,\"3,450,00\",KES", "Amount is not a valid number.")]
    [InlineData("254712345104,\"1,2,3\",KES", "Amount is not a valid number.")]
    [InlineData("254712345104,\"3.450,00\",KES", "Amount is not a valid number.")]
    [InlineData("254712345104,\"12,34\",KES", "Amount is not a valid number.")]
    [InlineData("254712345104,\"1,000,0000.00\",KES", "Amount is not a valid number.")]
    [InlineData("254712345104,\",100\",KES", "Amount is not a valid number.")]
    [InlineData("254712345104,100.,KES", "Amount is not a valid number.")]
    [InlineData("254712345104,5-,KES", "Amount is not a valid number.")]
    [InlineData("254712345104,-5,KES", "greater than zero")]
    [InlineData("254712345104,0.001,KES", "greater than zero")]
    [InlineData("254712345104,10,XYZ", "not supported")]
    [InlineData(",10,KES", "Recipient identifier is required.")]
    [InlineData("not a phone!,10,KES", "not a valid MSISDN")]
    [InlineData("254712345104,10", "Expected 3 fields")]
    [InlineData("254712345104,10,KES,extra", "Expected 3 fields")]
    [InlineData("254712345104,\"10\"x,KES", "Unexpected character after closing quote.")]
    public async Task Malformed_rows_are_reported_without_stopping_the_stream(string badRow, string expectedError)
    {
        var rows = await ReadAllAsync($"recipient_identifier,amount,currency\n254700000001,1,KES\n{badRow}\n254700000002,2,KES\n");

        Assert.Equal(3, rows.Count);
        Assert.True(rows[0].IsValid);
        Assert.False(rows[1].IsValid);
        Assert.Contains(expectedError, rows[1].Error, StringComparison.Ordinal);
        Assert.Equal(2, rows[1].LineNumber);
        Assert.True(rows[2].IsValid);
        Assert.Equal(3, rows[2].LineNumber);
    }

    [Fact]
    public async Task Unterminated_quote_at_end_of_file_is_a_row_error()
    {
        var rows = await ReadAllAsync("recipient_identifier,amount,currency\n254700000001,\"10,KES");

        Assert.Equal("Unterminated quoted field.", Assert.Single(rows).Error);
    }

    [Fact]
    public async Task Skips_blank_lines_and_handles_bom_and_missing_trailing_newline()
    {
        var rows = await ReadAllAsync("Recipient_Identifier,AMOUNT,Currency\n\n254700000001,1,KES\n\n254700000002,2,KES", bom: true);

        Assert.Equal([1, 2], rows.Select(r => r.LineNumber));
        Assert.All(rows, r => Assert.True(r.IsValid));
    }

    [Fact]
    public async Task Accepts_header_aliases_in_any_order()
    {
        var row = Assert.Single(await ReadAllAsync("currency,msisdn,reference,amount\nKES,254700000001,R1,5\n"));

        Assert.True(row.IsValid, row.Error);
        Assert.Equal("254700000001", row.RecipientIdentifier);
        Assert.Equal("R1", row.ExternalReference);
    }

    [Fact]
    public async Task Missing_required_columns_fail_the_file()
    {
        var ex = await Assert.ThrowsAsync<InvalidPayoutFileException>(() => ReadAllAsync("recipient,amount\n2547,1\n"));

        Assert.Contains("currency", ex.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<InvalidPayoutFileException>(() => ReadAllAsync(string.Empty));
    }

    [Fact]
    public async Task Runaway_field_fails_the_file_instead_of_buffering_it()
    {
        var csv = "recipient_identifier,amount,currency\n254700000001,\"" + new string('x', CsvPayoutStreamReader.MaxFieldLength + 10);

        await Assert.ThrowsAsync<InvalidPayoutFileException>(() => ReadAllAsync(csv));
    }

    [Fact]
    public async Task Honors_cancellation()
    {
        var builder = new StringBuilder("recipient_identifier,amount,currency\n");
        for (var i = 0; i < 1_000; i++)
        {
            builder.Append("254700000001,1,KES\n");
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var count = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in _reader.StreamRowsAsync(Csv(builder.ToString()), cts.Token))
            {
                if (++count == 10)
                {
                    await cts.CancelAsync();
                }
            }
        });
        Assert.Equal(10, count);
    }

    [Fact]
    public async Task Streams_large_files_row_by_row()
    {
        var stream = new GeneratedCsvStream(rows: 200_000);
        var count = 0;
        await foreach (var row in _reader.StreamRowsAsync(stream, Ct))
        {
            Assert.True(row.IsValid);
            count++;
        }

        Assert.Equal(200_000, count);
    }

    /// <summary>Produces CSV on the fly so the test proves the reader never needs the whole file.</summary>
    private sealed class GeneratedCsvStream(int rows) : Stream
    {
        private byte[] _pending = Encoding.UTF8.GetBytes("recipient_identifier,amount,currency\n");
        private int _offset;
        private int _row;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_offset == _pending.Length)
            {
                if (_row == rows)
                {
                    return 0;
                }

                _row++;
                _pending = Encoding.UTF8.GetBytes($"2547{_row:D8},{_row % 1000 + 1}.50,KES\n");
                _offset = 0;
            }

            var n = Math.Min(count, _pending.Length - _offset);
            Array.Copy(_pending, _offset, buffer, offset, n);
            _offset += n;
            return n;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
