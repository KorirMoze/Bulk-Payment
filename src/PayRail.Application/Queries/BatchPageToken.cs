using System.Buffers.Text;
using System.Globalization;
using System.Text;
using PayRail.Application.Common;

namespace PayRail.Application.Queries;

/// <summary>
/// Keyset position in the batch list (newest first): the last row's creation time and id. Sent to clients as an
/// opaque base64url string so they never build one themselves.
/// </summary>
public sealed record BatchPageToken(DateTime CreatedOnUtc, Guid Id)
{
    public string Encode() =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes(FormattableString.Invariant($"{CreatedOnUtc.Ticks}:{Id:N}")));

    /// <summary>Null for a missing token; <see cref="RequestValidationException"/> for one this API did not issue.</summary>
    public static BatchPageToken? Decode(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        try
        {
            var parts = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(token)).Split(':');
            if (parts.Length == 2
                && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                && ticks is >= 0 && ticks <= DateTime.MaxValue.Ticks
                && Guid.TryParseExact(parts[1], "N", out var id))
            {
                return new BatchPageToken(new DateTime(ticks, DateTimeKind.Utc), id);
            }
        }
        catch (FormatException)
        {
            // Not base64url: reported below.
        }

        throw new RequestValidationException("pageToken", "The page token is not valid. Use nextPageToken from the previous page.");
    }
}
