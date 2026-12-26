using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Batches;

namespace OpenOrderSystem.Core.Services.Catalog.Dto;

/// <summary>A batch to schedule.</summary>
/// <param name="Name">What staff see in the list of scheduled changes.</param>
/// <param name="Start">When to apply it, in any time zone. A time that has passed means as soon as possible.</param>
/// <param name="CreatedById">The user scheduling it.</param>
/// <param name="End">When to undo it, or <see langword="null"/> if its changes are meant to stay.</param>
public sealed record CatalogBatchScheduleDto(string Name, CatalogBatch Batch, DateTimeOffset Start, string CreatedById, DateTimeOffset? End = null);

/// <summary>A stored batch that should have started or ended by now.</summary>
/// <param name="DueUtc">When it should have.</param>
/// <param name="Ending">Whether it has to be ended, rather than applied.</param>
/// <param name="EndUtc">When it ends, or <see langword="null"/> if its changes are meant to stay.</param>
public sealed record DueCatalogBatch(Guid Id, string Name, DateTimeOffset DueUtc, bool Ending, DateTimeOffset? EndUtc = null);

/// <summary>A stored batch, without the changes themselves.</summary>
/// <param name="Problems">Why it failed, or what undoing it left alone.</param>
public sealed record StoredCatalogBatchDto(
    Guid Id,
    string Name,
    CatalogBatchStatus Status,
    DateTimeOffset StartUtc,
    DateTimeOffset? EndUtc,
    string CreatedById,
    DateTimeOffset CreatedUtc,
    DateTimeOffset? AppliedUtc,
    DateTimeOffset? EndedUtc,
    IReadOnlyList<CatalogBatchProblem> Problems);
