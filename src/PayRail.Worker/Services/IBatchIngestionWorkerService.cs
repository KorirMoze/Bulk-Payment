namespace PayRail.Worker.Services;

/// <summary>One ingestion pass: ingest every batch waiting in Uploaded (or left in Ingesting by a crash). Implemented by <see cref="BatchIngestionWorkerService"/>.</summary>
public interface IBatchIngestionWorkerService : IWorkerService;
