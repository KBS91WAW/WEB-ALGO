using SwiftCollab.DataStructures;
using SwiftCollab.Models;

namespace SwiftCollab.Services
{
    /// <summary>
    /// Thread-safe, multi-tier API request scheduler for SwiftCollab's workflow engine.
    ///
    /// ARCHITECTURE — three layered optimizations over a naive sequential queue:
    ///
    ///  ┌────────────────────────────────────────────────────────┐
    ///  │  Tier 0 — Critical  [DaryHeap]  auth, health checks   │  ← drained first
    ///  │  Tier 1 — High      [DaryHeap]  writes, payments      │
    ///  │  Tier 2 — Normal    [DaryHeap]  reads, searches       │
    ///  │  Tier 3 — Low       [DaryHeap]  analytics, sync       │  ← drained last
    ///  └────────────────────────────────────────────────────────┘
    ///
    ///  Optimization 1 — Tier Isolation
    ///    Critical requests never compete with Low requests inside a single heap.
    ///    TryDequeue scans tiers 0→3 and returns the first non-empty tier's head.
    ///    Tier selection is O(number_of_tiers) = O(1) since tier count is fixed.
    ///
    ///  Optimization 2 — D-ary Heap per Tier (D=4)
    ///    Within each tier, requests are ordered by arrival time (FIFO fairness).
    ///    The 4-ary heap halves tree height vs binary heap, cutting insert cost by ~50%
    ///    and improving cache locality for sift-down operations (see DaryHeap.cs).
    ///
    ///  Optimization 3 — Anti-Starvation Aging
    ///    Low/Normal requests that wait longer than a configurable threshold are
    ///    promoted one tier up, preventing indefinite starvation under sustained
    ///    high-priority traffic. Promotion is O(1) dequeue + O(log n) enqueue.
    ///
    ///  Thread Safety
    ///    A single ReaderWriterLockSlim guards the four heap instances.
    ///    Reads (Peek, metrics) acquire a shared read lock — non-blocking between readers.
    ///    Writes (Enqueue, Dequeue, aging) acquire an exclusive write lock.
    /// </summary>
    public sealed class ApiRequestScheduler : IDisposable
    {
        // One D-ary heap per RequestPriority tier, ordered by arrival time (FIFO within tier)
        private readonly DaryHeap<ApiRequest>[] _tiers;

        // Ordering within a tier: earlier arrival (smaller ticks) → higher urgency
        private static readonly Comparison<ApiRequest> ArrivalOrder =
            (a, b) => a.TierScore.CompareTo(b.TierScore);

        private readonly ReaderWriterLockSlim _rwLock = new(LockRecursionPolicy.NoRecursion);

        // Metrics — accessed under read lock or via atomic increment
        private long _totalEnqueued;
        private long _totalProcessed;
        private long _totalPromoted;
        private long _totalWaitMs;

        // Configurable aging thresholds (milliseconds waiting before promotion)
        public int LowToNormalAgingMs    { get; set; } = 500;
        public int NormalToHighAgingMs   { get; set; } = 1_000;
        public int HighToCriticalAgingMs { get; set; } = 2_000;

        public int TotalPending
        {
            get
            {
                _rwLock.EnterReadLock();
                try   { return _tiers.Sum(h => h.Count); }
                finally { _rwLock.ExitReadLock(); }
            }
        }

        public ApiRequestScheduler(int tierCapacity = 256)
        {
            int tierCount = Enum.GetValues<RequestPriority>().Length;
            _tiers = new DaryHeap<ApiRequest>[tierCount];
            for (int i = 0; i < tierCount; i++)
                _tiers[i] = new DaryHeap<ApiRequest>(tierCapacity, ArrivalOrder);
        }

        // ── Core Operations ─────────────────────────────────────────────────────

        /// <summary>
        /// Enqueues a request into its priority tier. O(log_4 n) heap insert.
        /// Thread-safe: acquires exclusive write lock.
        /// </summary>
        public void Enqueue(ApiRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            _rwLock.EnterWriteLock();
            try
            {
                _tiers[(int)request.Priority].Push(request);
                Interlocked.Increment(ref _totalEnqueued);
            }
            finally { _rwLock.ExitWriteLock(); }
        }

        /// <summary>
        /// Enqueues a batch of requests in a single lock acquisition.
        /// More efficient than calling Enqueue() N times (N lock acquisitions → 1).
        /// O(k × log_4 n) for k requests.
        /// </summary>
        public void EnqueueBatch(IEnumerable<ApiRequest> requests)
        {
            _rwLock.EnterWriteLock();
            try
            {
                foreach (ApiRequest req in requests)
                {
                    _tiers[(int)req.Priority].Push(req);
                    Interlocked.Increment(ref _totalEnqueued);
                }
            }
            finally { _rwLock.ExitWriteLock(); }
        }

        /// <summary>
        /// Dequeues the highest-priority request across all tiers.
        /// Tier 0 (Critical) is always drained before Tier 1 (High), etc.
        /// O(1) tier scan + O(D × log_D n) heap extract.
        /// Thread-safe: acquires exclusive write lock.
        /// </summary>
        public bool TryDequeue(out ApiRequest? request)
        {
            _rwLock.EnterWriteLock();
            try
            {
                for (int tier = 0; tier < _tiers.Length; tier++)
                {
                    if (_tiers[tier].IsEmpty) continue;

                    request = _tiers[tier].Pop();
                    request.ProcessedAt = DateTime.UtcNow;

                    long waitMs = (long)request.WaitTime.TotalMilliseconds;
                    Interlocked.Add(ref _totalWaitMs, waitMs);
                    Interlocked.Increment(ref _totalProcessed);
                    return true;
                }

                request = null;
                return false;
            }
            finally { _rwLock.ExitWriteLock(); }
        }

        /// <summary>
        /// Peeks at the next request to be processed without removing it. O(1).
        /// Thread-safe: acquires shared read lock (non-blocking between readers).
        /// </summary>
        public ApiRequest? PeekNext()
        {
            _rwLock.EnterReadLock();
            try
            {
                for (int tier = 0; tier < _tiers.Length; tier++)
                    if (!_tiers[tier].IsEmpty) return _tiers[tier].Peek();
                return null;
            }
            finally { _rwLock.ExitReadLock(); }
        }

        // ── Anti-Starvation Aging ───────────────────────────────────────────────

        /// <summary>
        /// Promotes requests that have waited beyond their tier's aging threshold.
        ///
        /// Called periodically by the processing loop (e.g., every 100ms or every
        /// N processed requests). Lazy aging keeps the hot Enqueue/Dequeue path
        /// free of timestamp comparisons.
        ///
        /// Promotion is O(k log n) where k = number of requests promoted.
        /// In steady state k ≈ 0 (no starvation), so amortized cost is negligible.
        /// </summary>
        public int PromoteStaleRequests()
        {
            _rwLock.EnterWriteLock();
            try
            {
                return PromoteTier(RequestPriority.Low,    LowToNormalAgingMs,    RequestPriority.Normal)
                     + PromoteTier(RequestPriority.Normal, NormalToHighAgingMs,   RequestPriority.High)
                     + PromoteTier(RequestPriority.High,   HighToCriticalAgingMs, RequestPriority.Critical);
            }
            finally { _rwLock.ExitWriteLock(); }
        }

        /// <summary>
        /// Drains one tier, re-enqueuing promoted items into the target tier.
        /// Only stale items are moved; the rest are returned to their original heap
        /// in a single Heapify pass to avoid O(n log n) individual re-insertions.
        /// </summary>
        private int PromoteTier(RequestPriority from, int thresholdMs, RequestPriority to)
        {
            int fromIdx    = (int)from;
            int toIdx      = (int)to;
            var sourceHeap = _tiers[fromIdx];
            if (sourceHeap.IsEmpty) return 0;

            var keep    = new List<ApiRequest>(sourceHeap.Count);
            var promote = new List<ApiRequest>();
            DateTime now = DateTime.UtcNow;

            while (!sourceHeap.IsEmpty)
            {
                ApiRequest req = sourceHeap.Pop();
                double waited  = (now - req.EnqueuedAt).TotalMilliseconds;

                if (waited >= thresholdMs)
                {
                    req.Priority = to;  // mutate tier label
                    promote.Add(req);
                }
                else
                {
                    keep.Add(req);
                }
            }

            // Rebuild source tier — Heapify is O(n) vs O(n log n) for re-inserting one by one
            _tiers[fromIdx] = DaryHeap<ApiRequest>.Heapify(keep, ArrivalOrder);

            // Push promoted items into the higher-priority tier
            foreach (ApiRequest req in promote)
                _tiers[toIdx].Push(req);

            Interlocked.Add(ref _totalPromoted, promote.Count);
            return promote.Count;
        }

        // ── Metrics ─────────────────────────────────────────────────────────────

        public SchedulerMetrics GetMetrics()
        {
            _rwLock.EnterReadLock();
            try
            {
                long processed = Interlocked.Read(ref _totalProcessed);
                return new SchedulerMetrics(
                    TotalEnqueued  : Interlocked.Read(ref _totalEnqueued),
                    TotalProcessed : processed,
                    TotalPromoted  : Interlocked.Read(ref _totalPromoted),
                    PendingPerTier : _tiers.Select(h => h.Count).ToArray(),
                    AvgWaitMs      : processed == 0 ? 0
                                     : (double)Interlocked.Read(ref _totalWaitMs) / processed
                );
            }
            finally { _rwLock.ExitReadLock(); }
        }

        public void PrintMetrics()
        {
            SchedulerMetrics m = GetMetrics();
            Console.WriteLine();
            Console.WriteLine("  ┌─ Scheduler Metrics ──────────────────────────────────┐");
            Console.WriteLine($"  │  Enqueued   : {m.TotalEnqueued,-8}  Processed : {m.TotalProcessed,-8}      │");
            Console.WriteLine($"  │  Promoted   : {m.TotalPromoted,-8}  Avg Wait  : {m.AvgWaitMs:F2}ms         │");
            Console.WriteLine($"  │  Pending → Critical:{m.PendingPerTier[0],-4} High:{m.PendingPerTier[1],-4} " +
                              $"Normal:{m.PendingPerTier[2],-4} Low:{m.PendingPerTier[3],-4}  │");
            Console.WriteLine("  └──────────────────────────────────────────────────────┘");
        }

        public void Dispose() => _rwLock.Dispose();
    }

    /// <summary>Immutable snapshot of scheduler performance counters.</summary>
    public sealed record SchedulerMetrics(
        long    TotalEnqueued,
        long    TotalProcessed,
        long    TotalPromoted,
        int[]   PendingPerTier,
        double  AvgWaitMs
    );
}
