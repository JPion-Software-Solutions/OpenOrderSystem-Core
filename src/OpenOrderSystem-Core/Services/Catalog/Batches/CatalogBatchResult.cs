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
    /// applying a batch. Only <see cref="Interfaces.ICatalogBatchStore"/> stores it; otherwise the caller has to keep it.
    /// </summary>
    public CatalogBatch? Undo { get; init; }

    /// <summary>
    /// What didn't match the catalog when a batch was scheduled. Unless that changes before it starts, it will fail.
    /// </summary>
    public IReadOnlyList<CatalogBatchProblem> Warnings { get; init; } = [];

    /// <summary>The stored batch this is about, when it came from <see cref="Interfaces.ICatalogBatchStore"/>.</summary>
    public Guid? StoredId { get; init; }

    /// <summary>The ID given to each thing that was added with a key.</summary>
    public IReadOnlyDictionary<string, Guid> AddedIds { get; init; } = new Dictionary<string, Guid>();
}
