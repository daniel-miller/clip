using System.Collections.Concurrent;

namespace Clip.Api.Delivering;

/// <summary>
/// Paces sending per domain, for the whole process.
/// </summary>
/// <remarks>
/// <para>
/// A courier limits each sending domain separately, so that is the unit Clip paces by. The
/// gate does two things. It lets only <c>Clip:Worker:Concurrency</c> messages from one domain
/// be with the courier at a time, counted across the worker and every request sending in the
/// immediate lane together. And when the courier says a domain is sending too fast, it closes
/// that domain for a while, so the next message is not the next refusal.
/// </para>
/// <para>
/// A pause is kept in memory. It is a courtesy to the courier and not a record: a restart
/// forgets it, and the first message afterwards finds out again.
/// </para>
/// </remarks>
public sealed class DomainGate(WorkerSettings settings, TimeProvider clock)
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _slots = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTime> _pausedUntil = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Waits for one of the domain's slots. Dispose the result to give it back.
    /// </summary>
    public async Task<IDisposable> EnterAsync(string domain)
    {
        var slots = _slots.GetOrAdd(domain, _ => new SemaphoreSlim(settings.Concurrency, settings.Concurrency));
        await slots.WaitAsync();
        return new Slot(slots);
    }

    /// <summary>
    /// Closes a domain until the given time. A later time replaces an earlier one, never the
    /// other way round. True when the domain was open until this call, which is the one
    /// moment worth reporting: the refusals that follow in the same burst are not news.
    /// </summary>
    public bool Pause(string domain, DateTime until)
    {
        lock (_pausedUntil)
        {
            var wasOpen = PausedUntil(domain) is null;
            _pausedUntil.AddOrUpdate(domain, until, (_, current) => until > current ? until : current);
            return wasOpen;
        }
    }

    /// <summary>When the domain reopens, or null if it is open now.</summary>
    public DateTime? PausedUntil(string domain)
    {
        if (!_pausedUntil.TryGetValue(domain, out var until))
            return null;

        if (until > Now())
            return until;

        _pausedUntil.TryRemove(new KeyValuePair<string, DateTime>(domain, until));
        return null;
    }

    /// <summary>The domains closed at this moment.</summary>
    public string[] Paused() => [.. _pausedUntil.Keys.Where(domain => PausedUntil(domain) is not null)];

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private sealed class Slot(SemaphoreSlim slots) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
                slots.Release();
        }
    }
}
