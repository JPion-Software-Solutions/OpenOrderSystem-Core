namespace OpenOrderSystem.Core.Services.Ordering.Stages.Interfaces;

/// <summary>
/// Scoped service that creates, changes and deletes stage chains. It is the only writer of
/// <c>OrderStageHeader</c> and <c>OrderStage</c>, and nothing it saves breaks <see cref="OrderStageChainRules"/>.
/// </summary>
/// <remarks>
/// <para>Each call is all or nothing: a refused or failed change saves nothing.</para>
/// <para>A stage can't be removed while it is protected, while orders are on it (fulfilled orders stay on the
/// terminal stage), or while queued orders are waiting to enter it. A change to a main chain is refused if it
/// would break one of its shadow chains that was valid before; change the shadow first.</para>
/// <para>Two edits of the same chain at the same moment: the last one wins.</para>
/// </remarks>
public interface IOrderStageChainEditor
{
    /// <summary>
    /// Creates a chain, or replaces an existing chain's name, description and stages with the draft's. Stages in
    /// the chain but not in the draft are deleted.
    /// </summary>
    Task<OrderStageChainEditResult> SaveChainAsync(OrderStageChainDraft draft);

    /// <summary>
    /// Deletes a chain and its stages. Refused for a protected chain, a main chain that still has shadow chains,
    /// and a chain with a stage that can't be removed.
    /// </summary>
    Task<OrderStageChainEditResult> DeleteChainAsync(Guid headerId);
}
