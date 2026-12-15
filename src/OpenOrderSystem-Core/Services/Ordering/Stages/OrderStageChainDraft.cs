using System.Text.Json;
using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;

namespace OpenOrderSystem.Core.Services.Ordering.Stages;

/// <summary>
/// A whole stage chain as it should be saved by <see cref="Interfaces.IOrderStageChainEditor.SaveChainAsync"/>.
/// </summary>
/// <param name="HeaderId">The chain to replace, or <see langword="null"/> to create one.</param>
/// <param name="Name">The chain's display name.</param>
/// <param name="Description">What the chain is for.</param>
/// <param name="ShadowOfHeaderId">The main chain this chain shadows, or <see langword="null"/> for a main chain.
/// Fixed when the chain is created: a chain can't change between main and shadow, or move to another main chain.</param>
/// <param name="Stages">The chain's stages in chain order, first stage first. Position is the contract: the
/// first stage becomes the initial stage, the last the terminal stage, and the previous/next links follow the
/// list.</param>
public sealed record OrderStageChainDraft(
    Guid? HeaderId,
    string Name,
    string Description,
    Guid? ShadowOfHeaderId,
    IReadOnlyList<OrderStageDraft> Stages);

/// <summary>
/// One stage of an <see cref="OrderStageChainDraft"/>.
/// </summary>
/// <param name="Id">The existing stage, or <see langword="null"/> for a new one. An existing stage must already
/// belong to the chain.</param>
/// <param name="Name">The stage's display name.</param>
/// <param name="Description">What the stage represents.</param>
/// <param name="Flags">The stage's flags. <see cref="OrderStageFlagsExtensions.StructuralMask"/> flags are ignored;
/// they come from the stage's position.</param>
/// <param name="AutoCompleteTime">Main chains: minutes until an order auto-advances, or <see langword="null"/> for
/// manual progression. Ignored on shadow chains.</param>
/// <param name="ShadowAnchorStageId">Shadow chains: the last main-chain stage this stage rolls up. Ignored on main
/// chains.</param>
/// <param name="Metadata">The stage's extension metadata (such as its hue). <see langword="null"/> keeps an existing
/// stage's metadata; an empty dictionary clears it.</param>
public sealed record OrderStageDraft(
    Guid? Id,
    string Name,
    string Description = "",
    OrderStageFlags Flags = OrderStageFlags.None,
    decimal? AutoCompleteTime = null,
    Guid? ShadowAnchorStageId = null,
    IReadOnlyDictionary<string, JsonElement>? Metadata = null);

/// <summary>
/// Outcome of a change made through <see cref="Interfaces.IOrderStageChainEditor"/>.
/// </summary>
/// <param name="Status">What happened.</param>
/// <param name="HeaderId">The chain, when it exists.</param>
/// <param name="Problems">Why the change was refused, when <see cref="Status"/> is
/// <see cref="OrderStageChainEditStatus.Invalid"/>.</param>
/// <param name="Message">A sentence for staff when the change failed for some other reason.</param>
public sealed record OrderStageChainEditResult(
    OrderStageChainEditStatus Status,
    Guid? HeaderId,
    IReadOnlyList<OrderStageChainProblem> Problems,
    string? Message = null)
{
    /// <summary><see langword="true"/> when the change was saved.</summary>
    public bool IsSuccess => Status == OrderStageChainEditStatus.Success;
}

/// <summary>What happened to a change made through <see cref="Interfaces.IOrderStageChainEditor"/>.</summary>
public enum OrderStageChainEditStatus
{
    /// <summary>Saved.</summary>
    Success,

    /// <summary>No such chain.</summary>
    NotFound,

    /// <summary>Refused: the result would break the chain rules, or a stage or chain can't be removed. Nothing was
    /// saved; see the result's problems.</summary>
    Invalid,

    /// <summary>A database failure, including another change at the same moment. Nothing was saved; retry.</summary>
    StorageError
}
