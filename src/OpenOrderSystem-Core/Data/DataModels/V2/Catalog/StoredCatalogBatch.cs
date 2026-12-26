using System.ComponentModel.DataAnnotations;

namespace OpenOrderSystem.Core.Data.DataModels.V2.Catalog;

/// <summary>
/// A catalog batch and when it runs. The row stays after the batch is done, as the record of what changed and who
/// changed it.
/// </summary>
/// <remarks>Every date is in UTC. They are converted when they are saved.</remarks>
public class StoredCatalogBatch
{
    public const int MaxNameLength = 100;

    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>What staff see in the list of scheduled changes.</summary>
    [MaxLength(MaxNameLength)]
    public string Name { get; set; } = string.Empty;

    public CatalogBatchStatus Status { get; set; }

    /// <summary>When it is applied. If the app isn't running then, it is applied late, unless its end has passed too.</summary>
    public DateTimeOffset StartUtc { get; set; }

    /// <summary>When it is undone, or <see langword="null"/> if its changes are meant to stay.</summary>
    public DateTimeOffset? EndUtc { get; set; }

    /// <summary>The batch file, as JSON.</summary>
    public string BatchJson { get; set; } = string.Empty;

    /// <summary>The batch that undoes this one. Saved in the same transaction as the changes it reverses.</summary>
    public string? UndoJson { get; set; }

    /// <summary>
    /// Why it failed, or what undoing it left alone, as a JSON list. <see langword="null"/> if there is nothing to say.
    /// </summary>
    public string? ProblemsJson { get; set; }

    /// <summary>
    /// The user who scheduled it. Not a foreign key, so the record outlives the account.
    /// </summary>
    [MaxLength(450)]
    public string CreatedById { get; set; } = string.Empty;

    public DateTimeOffset CreatedUtc { get; set; }

    public DateTimeOffset? AppliedUtc { get; set; }

    /// <summary>When it was undone.</summary>
    public DateTimeOffset? EndedUtc { get; set; }
}

/// <summary>Where a <see cref="StoredCatalogBatch"/> is. The numbers are stored, so don't change them.</summary>
public enum CatalogBatchStatus
{
    /// <summary>Waiting for its start.</summary>
    Scheduled = 0,

    /// <summary>Its changes are in the catalog. It still has an end coming if one is set.</summary>
    Applied = 1,

    /// <summary>It was applied and then undone.</summary>
    Ended = 2,

    /// <summary>It didn't match the catalog when its time came, so nothing was changed.</summary>
    Failed = 3,

    /// <summary>It was called off before it was applied.</summary>
    Canceled = 4,

    /// <summary>Its end passed before it could be applied, usually because the app was down.</summary>
    Missed = 5
}
