using OpenOrderSystem.Core.Services.EventBus.Events.Interfaces;
namespace OpenOrderSystem.Core.Services.EventBus.Dispatch.Interfaces;

/// <summary>
/// Wakes the dispatcher so newly saved events are dispatched now, instead of on the next fallback run.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="ISystemEventBus"/> calls <see cref="RequestDispatch"/> after the context an event was raised on
/// saves successfully, so every event wakes the dispatcher. Other code does not need to call it.
/// </para>
/// <para>
/// A missed wake only costs time: the dispatcher's fallback timer picks up anything left in the outbox.
/// </para>
/// </remarks>
public interface IEventDispatchSignalService
{
    /// <summary>
    /// Asks the dispatcher to run as soon as it can. Returns at once and never throws.
    /// </summary>
    /// <remarks>
    /// Requests made while one is already waiting for the dispatcher to start are combined into it, so a
    /// burst of events wakes the dispatcher once, not once per event.
    /// </remarks>
    void RequestDispatch();

    /// <summary>
    /// Called by the dispatcher job as it starts, before it reads the outbox, so that a request made from
    /// then on wakes it again.
    /// </summary>
    void DispatchStarted();
}
