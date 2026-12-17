namespace Clip.Api.Delivering;

/// <summary>
/// How the rest of the API tells the worker there is something to send.
/// </summary>
/// <remarks>
/// The worker rests between passes when it finds nothing due. Without this, a dispatch
/// submitted a moment after a pass would wait out the whole rest before anything moved. A
/// request that makes deliveries due calls <see cref="Notify"/>, and the worker's rest ends
/// at once. The signal is a hint and not a queue: any number of notifications before the
/// worker wakes count as one, and a missed one costs only the usual wait.
/// </remarks>
public sealed class WorkerSignal
{
    private readonly SemaphoreSlim _pending = new(0, 1);

    public void Notify()
    {
        try
        {
            _pending.Release();
        }
        catch (SemaphoreFullException)
        {
            // Already signalled and not yet seen. One wake-up is enough.
        }
    }

    /// <summary>
    /// Waits until notified or until <paramref name="rest"/> has passed, whichever is first.
    /// </summary>
    public Task WaitAsync(TimeSpan rest, CancellationToken stopping) => _pending.WaitAsync(rest, stopping);
}
