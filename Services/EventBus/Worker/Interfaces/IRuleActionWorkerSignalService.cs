namespace OpenOrderSystem.Core.Services.EventBus.Worker.Interfaces;

/// <summary>
/// Wakes the action worker so newly queued rule actions run now, instead of on the next fallback run.
/// </summary>
/// <remarks>
/// <para>
/// The dispatcher job calls <see cref="RequestRun"/> after a run that queued actions. Other code does not
/// need to call it.
/// </para>
/// <para>
/// A missed wake only costs time: the worker's fallback timer picks up anything still pending, including
/// retries whose wait has passed.
/// </para>
/// </remarks>
public interface IRuleActionWorkerSignalService
{
    /// <summary>
    /// Asks the worker to run as soon as it can. Returns at once and never throws.
    /// </summary>
    /// <remarks>
    /// Requests made while one is already waiting for the worker to start are combined into it.
    /// </remarks>
    void RequestRun();

    /// <summary>
    /// Called by the worker job as it starts, before it reads the queue, so that a request made from then
    /// on wakes it again.
    /// </summary>
    void RunStarted();
}
