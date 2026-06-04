namespace SwiftCollab.Models
{
    /// <summary>
    /// Priority tier for API requests.
    /// Ordinal value is used for tier comparison — lower ordinal = higher urgency.
    /// </summary>
    public enum RequestPriority
    {
        Critical = 0,   // Auth, health checks, emergency circuit-breakers
        High     = 1,   // Payment processing, data writes, user-initiated actions
        Normal   = 2,   // Standard reads, search queries, profile updates
        Low      = 3    // Analytics events, cache warming, background sync
    }

    /// <summary>
    /// Represents an inbound API request entering the SwiftCollab scheduling queue.
    /// </summary>
    public sealed class ApiRequest
    {
        private static int _globalSequence = 0;

        public int             SequenceId  { get; init; }   // global arrival order
        public string          Endpoint    { get; init; }
        public string          HttpMethod  { get; init; }
        public RequestPriority Priority    { get; set;  }   // mutable for aging
        public string?         ClientId    { get; init; }
        public DateTime        EnqueuedAt  { get; init; }
        public DateTime?       ProcessedAt { get; set;  }

        /// <summary>
        /// Effective sort key within a tier.
        /// Earlier arrival (smaller EnqueuedAt) → smaller score → higher urgency.
        /// Using ticks preserves microsecond precision for high-throughput queues.
        /// </summary>
        public long TierScore => EnqueuedAt.Ticks;

        public TimeSpan WaitTime =>
            (ProcessedAt ?? DateTime.UtcNow) - EnqueuedAt;

        public ApiRequest(string endpoint, string httpMethod,
                          RequestPriority priority, string? clientId = null)
        {
            if (string.IsNullOrWhiteSpace(endpoint))
                throw new ArgumentException("Endpoint cannot be empty.", nameof(endpoint));

            SequenceId  = Interlocked.Increment(ref _globalSequence);
            Endpoint    = endpoint;
            HttpMethod  = httpMethod.ToUpperInvariant();
            Priority    = priority;
            ClientId    = clientId;
            EnqueuedAt  = DateTime.UtcNow;
        }

        // Reset the global sequence counter between benchmark runs
        internal static void ResetSequence() =>
            Interlocked.Exchange(ref _globalSequence, 0);

        public override string ToString() =>
            $"[Seq={SequenceId:D5}] {HttpMethod,-6} {Endpoint,-40} Tier={Priority,-8} Wait={WaitTime.TotalMilliseconds:F1}ms";
    }
}
