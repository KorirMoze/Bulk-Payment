using PayRail.Application.Common;
using PayRail.Application.Queries;

namespace PayRail.Application.Tests.Queries;

public sealed class BatchPageTokenTests
{
    [Fact]
    public void Round_trips_the_position_exactly()
    {
        var token = new BatchPageToken(new DateTime(2026, 12, 19, 8, 2, 11, 123, 456, DateTimeKind.Utc), Guid.NewGuid());

        var decoded = BatchPageToken.Decode(token.Encode());

        Assert.Equal(token, decoded);
        Assert.Equal(DateTimeKind.Utc, decoded!.CreatedOnUtc.Kind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Missing_page_token_means_the_first_page(string? token)
    {
        Assert.Null(BatchPageToken.Decode(token));
    }

    [Theory]
    [InlineData("not-a-page-token")]
    [InlineData("%%%")]
    [InlineData("MTIzNDU")] // "12345": no id part
    [InlineData("LTE6MDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDA")] // negative ticks
    public void Rejects_page_tokens_this_api_did_not_issue(string token)
    {
        var error = Assert.Throws<RequestValidationException>(() => BatchPageToken.Decode(token));
        Assert.Contains("pageToken", error.Errors.Keys);
    }
}
