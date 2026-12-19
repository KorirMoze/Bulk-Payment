namespace PayRail.Application.Queries;

/// <summary>A page read newest first. Pass <see cref="NextPageToken"/> back for the next page (null = last page).</summary>
public sealed record TokenPage<T>(IReadOnlyList<T> Items, string? NextPageToken);
