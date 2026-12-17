namespace Clip.Api.Delivering;

/// <summary>
/// The <c>Clip:Worker</c> configuration section: how the worker feeds deliveries to the
/// courier.
/// </summary>
public sealed class WorkerSettings
{
    /// <summary>
    /// Whether this instance sends. False leaves it accepting dispatches and sending none,
    /// which is how a second instance, or a test, stays out of the queue.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How many deliveries one claim takes.</summary>
    public int BatchSize { get; set; } = 50;

    /// <summary>
    /// How many messages from one sending domain are with the courier at once, counted
    /// across the worker and every request sending in the immediate lane.
    /// </summary>
    public int Concurrency { get; set; } = 8;

    /// <summary>
    /// How long a sending domain is left alone after the courier says it is going too fast,
    /// when the courier does not say how long itself.
    /// </summary>
    public int ThrottleSeconds { get; set; } = 60;

    /// <summary>How long the worker rests when it finds nothing due.</summary>
    public int PollSeconds { get; set; } = 5;

    /// <summary>
    /// How old a claim may get before the delivery is taken back. It has to be comfortably
    /// longer than a batch can take, or a slow worker's deliveries are sent twice.
    /// </summary>
    public int LeaseSeconds { get; set; } = 300;

    /// <summary>How many times a delivery is tried before Clip gives up on it.</summary>
    public int MaxAttempts { get; set; } = 6;

    /// <summary>
    /// How long a dispatch may stay open before it is cancelled as abandoned. A client fills
    /// and seals a dispatch in seconds; one still open after this long was left by a client
    /// that failed partway.
    /// </summary>
    public int OpenMinutes { get; set; } = 60;

    /// <summary>
    /// How many days after a dispatch is completed or cancelled its message bodies and files
    /// are removed. What happened to each recipient is kept. Zero keeps everything for ever.
    /// </summary>
    public int RetainDays { get; set; } = 30;

    /// <summary>
    /// The most recipients a dispatch may have and still be sent by the request that
    /// submitted it. Anything larger, and anything scheduled, is left for the worker. Zero
    /// sends nothing in the request.
    /// </summary>
    public int ImmediateMax { get; set; } = 100;

    /// <summary>
    /// How long a request may spend sending. Deliveries it has not reached by then are handed
    /// to the worker, so a slow courier delays the answer by this much and no more.
    /// </summary>
    public int ImmediateSeconds { get; set; } = 20;

    /// <summary>
    /// How long to wait after each failed attempt, in minutes. The last value repeats for any
    /// attempt beyond the list.
    /// </summary>
    public int[] RetryMinutes { get; set; } = [1, 5, 15, 60];

    /// <summary>The wait after a delivery's nth attempt failed.</summary>
    public TimeSpan RetryDelay(int attempt)
    {
        if (RetryMinutes.Length == 0)
            return TimeSpan.FromMinutes(1);

        var index = Math.Clamp(attempt - 1, 0, RetryMinutes.Length - 1);
        return TimeSpan.FromMinutes(RetryMinutes[index]);
    }

    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();

        void AtLeastOne(string name, int value)
        {
            if (value < 1)
                problems.Add($"Clip:Worker:{name} is {value}; it must be at least 1.");
        }

        AtLeastOne(nameof(BatchSize), BatchSize);
        AtLeastOne(nameof(Concurrency), Concurrency);
        AtLeastOne(nameof(PollSeconds), PollSeconds);
        AtLeastOne(nameof(LeaseSeconds), LeaseSeconds);
        AtLeastOne(nameof(MaxAttempts), MaxAttempts);
        AtLeastOne(nameof(OpenMinutes), OpenMinutes);
        AtLeastOne(nameof(ThrottleSeconds), ThrottleSeconds);
        AtLeastOne(nameof(ImmediateSeconds), ImmediateSeconds);

        if (RetainDays < 0)
            problems.Add($"Clip:Worker:RetainDays is {RetainDays}; it cannot be negative.");

        if (ImmediateMax < 0)
            problems.Add($"Clip:Worker:ImmediateMax is {ImmediateMax}; it cannot be negative.");

        if (RetryMinutes.Any(x => x < 0))
            problems.Add("Clip:Worker:RetryMinutes holds a negative wait.");

        return problems;
    }
}
