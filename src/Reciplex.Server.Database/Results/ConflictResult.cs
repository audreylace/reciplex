namespace Reciplex.Server.Database.Results;

/// <summary>
/// Action failed because of a conflict
/// </summary>
/// <param name="CurrentConcurrencyTag">
/// the current concurrency tag when the operation read it before detecting the conflict
/// </param>
public record class ConflictResult(string? CurrentConcurrencyTag = null) : IDatabaseResult;
