using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Batches;
using OpenOrderSystem.Core.Services.Catalog.Dto;

namespace OpenOrderSystem.Core.Services.Catalog.Interfaces;

/// <summary>
/// Stores catalog batches, with when they start and end. <see cref="Jobs.CatalogBatchJob"/> applies and ends them on time.
/// </summary>
/// <remarks>Doesn't check permissions. The caller has to.</remarks>
public interface ICatalogBatchStore
{
    /// <summary>
    /// Checks a batch and stores it to be applied later. Refused if the batch isn't valid, if something it adds can't be
    /// added to the catalog as it is now, or if it changes a price during another batch that also ends.
    /// </summary>
    /// <returns>
    /// The new <see cref="CatalogBatchResult.StoredId"/>. <see cref="CatalogBatchResult.Warnings"/> lists what doesn't
    /// match yet but still could by the time it starts.
    /// </returns>
    Task<CatalogBatchResult> ScheduleBatch(CatalogBatchScheduleDto schedule);

    /// <summary>Stored batches, by start. Pass statuses to get only those.</summary>
    /// <exception cref="Exception">The database couldn't be read.</exception>
    Task<IReadOnlyList<StoredCatalogBatchDto>> GetStoredBatches(params CatalogBatchStatus[] statuses);

    /// <summary>The changes in a stored batch, or <see langword="null"/> if there is no such batch.</summary>
    /// <exception cref="Exception">The database couldn't be read.</exception>
    Task<CatalogBatch?> GetStoredBatchContent(Guid id);

    /// <summary>
    /// Everything that should have started or ended by now, in the order it was meant to happen. When one batch ends as
    /// another starts, the end comes first.
    /// </summary>
    /// <exception cref="Exception">The database couldn't be read.</exception>
    Task<IReadOnlyList<DueCatalogBatch>> GetDueBatches();

    /// <summary>
    /// Applies a scheduled batch now, whatever its start is, and stores its undo in the same transaction. One that
    /// doesn't match the catalog becomes <see cref="CatalogBatchStatus.Failed"/>, and one whose end has passed becomes
    /// <see cref="CatalogBatchStatus.Missed"/>. After a
    /// <see cref="CatalogResultStatus.StorageError"/> it is still scheduled and can be tried again.
    /// </summary>
    Task<CatalogBatchResult> ApplyStoredBatch(Guid id);

    /// <summary>Undoes an applied batch now, whether or not it has an end.</summary>
    Task<CatalogBatchResult> EndStoredBatch(Guid id);

    /// <summary>Calls off a scheduled batch, or undoes it if it has already been applied.</summary>
    Task<CatalogBatchResult> CancelStoredBatch(Guid id);
}
