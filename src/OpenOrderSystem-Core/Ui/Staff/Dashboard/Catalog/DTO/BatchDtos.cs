// OpenOrderSystem.Core/Ui/Staff/Dashboard/Catalog/DTO/BatchDtos.cs

using OpenOrderSystem.Core.Services.Catalog.Batches;

namespace OpenOrderSystem.Core.Ui.Staff.Dashboard.Catalog;

/// <summary>The review dialog's form.</summary>
public class SubmitBatchDto
{
    /// <summary>The pending changes, as a catalog batch.</summary>
    public string? BatchJson { get; set; }

    /// <summary>Whether to use the fields below, rather than apply the changes now.</summary>
    public bool Scheduled { get; set; }

    /// <summary>What staff see in the list of scheduled changes.</summary>
    public string? Name { get; set; }

    /// <summary>When to apply the changes, on the store's clock.</summary>
    public DateTime? ApplyAt { get; set; }

    /// <summary>When to undo them, on the store's clock. Null if they are meant to stay.</summary>
    public DateTime? RevertAt { get; set; }
}

/// <summary>Pending changes, described for people.</summary>
/// <param name="Problems">What would stop them from being applied now.</param>
public sealed record BatchPreviewDto(IReadOnlyList<BatchEntryPreviewDto> Entries, IReadOnlyList<CatalogBatchProblem> Problems);

/// <param name="Path">Where the entry is in the batch, such as <c>update[0]</c>. The path of a problem with it starts the same way.</param>
/// <param name="Action"><c>Change</c>, <c>Add</c> or <c>Remove</c>.</param>
public sealed record BatchEntryPreviewDto(string Path, string Action, string Title, IReadOnlyList<BatchChangePreviewDto> Changes);

/// <param name="Previous">Null for something new.</param>
public sealed record BatchChangePreviewDto(string Label, string? Previous, string New);

/// <summary>Why changes weren't saved.</summary>
public sealed record BatchRefusedDto(string Message, IReadOnlyList<CatalogBatchProblem> Problems);
