namespace PayRail.Application.Abstractions.Storage;

/// <summary>Stores uploaded payout files. Ingestion streams them back from byte 0 on every (re)run.</summary>
public interface IFileStorage
{
    Task SaveAsync(string key, Stream content, CancellationToken cancellationToken);

    Task<Stream> OpenReadAsync(string key, CancellationToken cancellationToken);
}
