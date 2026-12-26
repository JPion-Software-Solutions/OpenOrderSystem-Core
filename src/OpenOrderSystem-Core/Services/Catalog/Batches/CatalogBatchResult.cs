namespace OpenOrderSystem.Core.Services.Catalog.Batches;

/// <summary>The outcome of checking, applying or undoing a batch.</summary>
/// <remarks>
/// <see cref="CatalogResultStatus.ValidationError"/> means the batch itself is wrong, and
/// <see cref="CatalogResultStatus.Conflict"/> that it doesn't fit the catalog as it is now. Nothing is saved either way.
/// </remarks>
public sealed class CatalogBatchResult : CatalogResult
{
    /// <summary>Everything that kept the batch from being applied.</summary>
    public IReadOnlyList<CatalogBatchProblem> Problems { get; init; } = [];

    /// <summary>What an undo left alone, usually because it was changed after the batch was applied.</summary>
    public IReadOnlyList<CatalogBatchProblem> Skipped { get; init; } = [];

    /// <summary>
    /// The batch to pass to <see cref="Interfaces.ICatalogManager.UndoBatch"/> to reverse this one. Only set after
    /// applying a batch. It isn't stored anywhere, so keep it.
    /// </summary>
    public CatalogBatch? Undo { get; init; }

    /// <summary>The ID given to each thing that was added with a key.</summary>
    public IReadOnlyDictionary<string, Guid> AddedIds { get; init; } = new Dictionary<string, Guid>();
}
