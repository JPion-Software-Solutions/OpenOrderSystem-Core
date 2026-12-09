namespace OpenOrderSystem.Core.Services.Ordering.Queries.Dto;

/// <summary>
/// One stage chain, without its stages or orders: enough to list chains and pick one.
/// </summary>
/// <param name="HeaderId">The chain's <c>OrderStageHeader</c> ID.</param>
/// <param name="Name">The chain's name.</param>
/// <param name="Description">What the chain is for.</param>
/// <param name="ShadowOfHeaderId">The main chain this chain shadows, or <see langword="null"/> for a main chain.</param>
public sealed record OrderStageChainSummary(
    Guid HeaderId,
    string Name,
    string Description,
    Guid? ShadowOfHeaderId)
{
    /// <summary>True for a shadow chain.</summary>
    public bool IsShadow => ShadowOfHeaderId is not null;
}
