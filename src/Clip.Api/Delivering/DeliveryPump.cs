using Clip.Api.Attachments;
using Clip.Api.Dispatches;
using Clip.Api.Mail;

namespace Clip.Api.Delivering;

/// <summary>
/// Moves deliveries from the queue to the courier, one batch at a time.
/// </summary>
/// <remarks>
/// <para>
/// One pass claims a batch, hands each delivery to the active courier, and records what the
/// courier said: accepted, refused for good, or try again later. The pump keeps nothing
/// between passes. Everything it knows is in the delivery rows, which is what lets a second
/// instance run beside it and a restarted one carry on where the last stopped.
/// </para>
/// <para>
/// The hosted <see cref="DeliveryWorker"/> calls this on a loop. It is separate so a test can
/// run exactly one pass, or two at once, against a real database.
/// </para>
/// </remarks>
public sealed class DeliveryPump(
    IDeliveryQueue queue,
    ICourierSource couriers,
    AttachmentFiles files,
    DomainGate gate,
    WorkerSettings settings,
    TimeProvider clock,
    ILogger<DeliveryPump> logger)
{
    /// <summary>
    /// Who this pump is in a claim: machine, process and instance, so two pumps in one
    /// process are still told apart in the log.
    /// </summary>
    public string Name { get; } =
        $"{Environment.MachineName}:{Environment.ProcessId}:{Guid.NewGuid().ToString("N")[..8]}";

    /// <summary>
    /// Claims and sends one batch. Returns how many deliveries it claimed; zero means nothing
    /// was due.
    /// </summary>
    public async Task<int> RunOnceAsync(CancellationToken stopping = default)
    {
        // A domain the courier has asked to be left alone is not claimed from at all, so its
        // deliveries stay pending and other domains' mail is not held up behind them.
        var claimed = await queue.ClaimAsync(Name, settings.BatchSize, Now(), gate.Paused(), stopping);
        if (claimed.Count == 0)
            return 0;

        // Read once a batch is in hand, so a choice made in the web app holds from the next
        // pass, and a batch already started finishes with the courier it began with.
        var courier = await couriers.ActiveAsync(CancellationToken.None);

        // Once deliveries are claimed the batch is seen through even if the host is stopping:
        // a send abandoned halfway is a message nobody knows the fate of. The courier's own
        // timeout bounds each send. The whole batch is started at once; the gate is what
        // holds each domain to its limit.
        await Parallel.ForEachAsync(
            claimed,
            new ParallelOptions { MaxDegreeOfParallelism = claimed.Count },
            async (delivery, _) => await SendAsync(courier, delivery));


        var dispatches = claimed.Select(x => x.DispatchId).Distinct().ToArray();
        var completed = await queue.CompleteDispatchesAsync(dispatches, Now());

        logger.LogInformation(
            "Sent a batch of {Count} through {Courier}; {Completed} dispatch(es) completed.",
            claimed.Count, courier.Name, completed);

        return claimed.Count;
    }

    /// <summary>
    /// Sends the deliveries of one dispatch that were stored already claimed by
    /// <paramref name="claimedBy"/>: the immediate lane, run by the request that submitted it.
    /// </summary>
    /// <remarks>
    /// The request has a time budget. Whatever it has not started on when the budget runs out
    /// is put back as pending, due now, for the worker to send. A delivery already with the
    /// courier is always seen through.
    /// </remarks>
    public async Task SendClaimedAsync(Guid dispatchId, string claimedBy, CancellationToken stopping = default)
    {
        var claimed = await queue.TakeClaimedAsync(dispatchId, claimedBy, stopping);
        if (claimed.Count == 0)
            return;

        var courier = await couriers.ActiveAsync(CancellationToken.None);
        var deadline = clock.GetUtcNow() + TimeSpan.FromSeconds(settings.ImmediateSeconds);
        var handedOver = 0;

        await Parallel.ForEachAsync(
            claimed,
            new ParallelOptions { MaxDegreeOfParallelism = claimed.Count },
            async (delivery, _) =>
            {
                if (!await SendAsync(courier, delivery, deadline))
                    Interlocked.Increment(ref handedOver);
            });

        await queue.CompleteDispatchesAsync([dispatchId], Now());

        if (handedOver > 0)
            logger.LogWarning(
                "Dispatch {DispatchId} ran out of time in its request: {Sent} sent through "
                + "{Courier}, {HandedOver} left for the worker.",
                dispatchId, claimed.Count - handedOver, courier.Name, handedOver);
    }

    /// <summary>
    /// Returns deliveries left in sending by a worker that stopped without recording an
    /// outcome.
    /// </summary>
    public async Task<int> ReleaseStaleAsync(CancellationToken stopping = default)
    {
        var now = Now();
        var (returned, failed) = await queue.ReleaseStaleAsync(
            now.AddSeconds(-settings.LeaseSeconds), settings.MaxAttempts, now, stopping);

        if (returned + failed > 0)
            logger.LogWarning(
                "Took back {Returned} delivery(ies) from a worker that stopped, and failed "
                + "{Failed} that had no attempts left. Any of them may already have been sent once.",
                returned, failed);

        return returned + failed;
    }

    /// <summary>
    /// Cancels dispatches that were opened and never sealed.
    /// </summary>
    public async Task<int> AbandonOpenAsync(CancellationToken stopping = default)
    {
        var now = Now();
        var abandoned = await queue.AbandonOpenAsync(now.AddMinutes(-settings.OpenMinutes), now, stopping);

        if (abandoned > 0)
            logger.LogWarning(
                "Cancelled {Count} dispatch(es) left open for more than {Minutes} minutes without "
                + "being sealed. Nothing of them was sent.", abandoned, settings.OpenMinutes);

        return abandoned;
    }

    /// <summary>
    /// Removes the bodies and files of dispatches that finished more than
    /// <c>RetainDays</c> ago. Returns how many dispatches were swept.
    /// </summary>
    public async Task<int> SweepAsync(CancellationToken stopping = default)
    {
        if (settings.RetainDays <= 0)
            return 0;

        var now = Now();
        var swept = await queue.SweepAsync(now.AddDays(-settings.RetainDays), now, limit: 20, stopping);

        foreach (var dispatchId in swept)
        {
            try
            {
                files.DeleteFor(dispatchId);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The records are gone and the dispatch is stamped, so this folder is now an
                // orphan. It is named here because nothing will come back for it.
                logger.LogWarning(ex, "Could not delete the files of swept dispatch {DispatchId}.", dispatchId);
            }
        }

        if (swept.Count > 0)
            logger.LogInformation(
                "Removed the bodies and files of {Count} dispatch(es) finished more than {Days} days ago.",
                swept.Count, settings.RetainDays);

        return swept.Count;
    }

    /// <summary>
    /// Sends one delivery and records the outcome. With a <paramref name="deadline"/>, a
    /// delivery whose turn comes after it is put back for the worker instead, and the answer
    /// is false.
    /// </summary>
    private async Task<bool> SendAsync(
        ICourier courier, ClaimedDelivery delivery, DateTimeOffset? deadline = null)
    {
        CourierResult result;

        // One of the domain's slots is held for as long as the message is with the courier.
        using (await gate.EnterAsync(delivery.Domain))
        {
            // The domain may have been closed while this delivery waited its turn. It goes
            // back untouched, due when the domain reopens, and the courier is not asked.
            if (gate.PausedUntil(delivery.Domain) is { } reopens)
            {
                await queue.RetryAsync(delivery, error: null, nextAttemptAt: reopens, Now());
                return false;
            }

            // Checked here, with the slot in hand, because waiting for the slot is where a
            // request's time goes when the courier is slow.
            if (deadline is not null && clock.GetUtcNow() >= deadline)
            {
                var now = Now();
                await queue.RetryAsync(delivery, error: null, nextAttemptAt: now, now);
                return false;
            }

            result = await AskAsync(courier, delivery);

            // The domain is closed before the slot is given back. Closing it afterwards
            // would let the next delivery in line through, straight into the same refusal.
            if (result.Throttled)
                Close(courier, delivery.Domain, result);
        }

        if (result.Throttled)
        {
            // Back to wait for the domain to reopen. It is not given up on, however many
            // times this happens: the courier never judged the message.
            var now = Now();
            await queue.RetryAsync(
                delivery, result.Error, gate.PausedUntil(delivery.Domain) ?? now, now);
        }
        else
        {
            await RecordAsync(courier, delivery, result);
        }

        return true;
    }

    /// <summary>
    /// The courier said the domain is sending too fast. The domain is closed for as long as
    /// the courier asked, or for the configured wait when it did not say.
    /// </summary>
    private void Close(ICourier courier, string domain, CourierResult result)
    {
        var wait = result.RetryAfter ?? TimeSpan.FromSeconds(settings.ThrottleSeconds);

        // Only the first refusal of a burst is news.
        if (gate.Pause(domain, Now() + wait))
            logger.LogWarning(
                "{Courier} says {Domain} is sending too fast. Nothing more is sent from it for "
                + "{Seconds:n0} seconds. {Error}",
                courier.Name, domain, wait.TotalSeconds, result.Error);
    }

    private async Task<CourierResult> AskAsync(ICourier courier, ClaimedDelivery delivery)
    {
        try
        {
            return await courier.SendAsync(delivery.ToMessage(files));
        }
        catch (Exception ex)
        {
            // A courier is meant to report failure, not throw it. If one does, the delivery
            // is treated as worth another try and not left claimed until its lease runs out.
            logger.LogError(ex, "The {Courier} courier threw while sending delivery {DeliveryId}.",
                courier.Name, delivery.DeliveryId);
            return CourierResult.Unavailable($"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private async Task RecordAsync(ICourier courier, ClaimedDelivery delivery, CourierResult result)
    {
        var now = Now();
        bool recorded;

        if (result.Accepted)
        {
            // The courier that was asked may have passed the message to another: one to a
            // recipient off the allow-list goes to the shredder. The record says who had it,
            // and whether a recipient off the list was reached all the same.
            var carriedBy = result.CarriedBy ?? courier.Name;
            var status = (result.Sent ?? courier.Sends) ? DeliveryStatus.Queued : DeliveryStatus.Shredded;
            recorded = await queue.AcceptAsync(
                delivery, status, carriedBy, result.MessageId, now, result.PastAllowList);
        }
        else if (!result.Retryable)
        {
            recorded = await queue.StopAsync(
                delivery, DeliveryStatus.Rejected, courier.Name, result.Error ?? "Refused.", now);
        }
        else if (delivery.Attempt >= settings.MaxAttempts)
        {
            recorded = await queue.StopAsync(
                delivery, DeliveryStatus.Failed, courier.Name,
                $"Gave up after {delivery.Attempt} attempts. Last error: {result.Error}", now);
        }
        else
        {
            recorded = await queue.RetryAsync(
                delivery, result.Error ?? "Unavailable.", now + settings.RetryDelay(delivery.Attempt), now);
        }

        // The claim was taken back while the courier was being asked, which means this send
        // overran the lease and the delivery has been, or will be, sent by someone else too.
        if (!recorded)
            logger.LogWarning(
                "Delivery {DeliveryId} was reclaimed before attempt {Attempt} finished (accepted: "
                + "{Accepted}). It may be sent twice. Is Clip:Worker:LeaseSeconds too short?",
                delivery.DeliveryId, delivery.Attempt, result.Accepted);
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
}
