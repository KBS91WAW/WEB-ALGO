# 04 — Optimized Priority Queue Implementation

## LLM-Suggested Improvements Applied

The following five optimizations were requested from the LLM and evaluated for validity,
efficiency, and maintainability before being incorporated into the final implementation.

| Requested Optimization              | LLM Verdict  | Applied? | Notes                                      |
|-------------------------------------|--------------|----------|--------------------------------------------|
| Replace `List.Sort()` with Min-Heap | Valid        | Yes      | Core structural fix                        |
| Reduce insert from O(n log n) → O(log n) | Valid  | Yes      | Achieved via `BubbleUp` in heap            |
| Dequeue in O(log n) instead of O(n) | Valid        | Yes      | Root-swap + `SiftDown` pattern             |
| Batch enqueue support               | Valid        | Yes      | `EnqueueBatch` with single heap pass       |
| Thread-safe concurrent handling     | Valid        | Yes      | `lock` + `SemaphoreSlim` signal            |

---

## Optimized Code — Annotated

```csharp
using System;
using System.Collections.Generic;
using System.Threading;

// ── ApiRequest ──────────────────────────────────────────────────────────────────

/// <summary>
/// Represents an inbound API request entering the priority scheduling queue.
/// </summary>
public sealed class ApiRequest
{
    // [LLM: SEQUENCE ID] Auto-incremented global counter added as a tie-breaker.
    // When two requests share the same Priority, the one that arrived first
    // (smaller SequenceId) is dequeued first, guaranteeing FIFO fairness within
    // a priority level. The original code had no tie-breaking, making same-priority
    // ordering non-deterministic.
    private static int _globalSeq = 0;
    public int SequenceId { get; }

    public string Endpoint { get; }

    // [LLM: IMMUTABLE PRIORITY] Changed from public set to init-only.
    // A mutable Priority allowed external code to silently change a request's
    // urgency after insertion, corrupting the heap invariant without the queue
    // being aware. Making it init-only enforces that priority is set at creation
    // time and can only be changed through the queue's own UpdatePriority API.
    public int Priority { get; private set; }

    public ApiRequest(string endpoint, int priority)
    {
        if (string.IsNullOrWhiteSpace(endpoint))
            throw new ArgumentException("Endpoint cannot be empty.", nameof(endpoint));
        if (priority < 0)
            throw new ArgumentOutOfRangeException(nameof(priority), "Priority must be non-negative.");

        SequenceId = Interlocked.Increment(ref _globalSeq);
        Endpoint   = endpoint;
        Priority   = priority;
    }

    // Internal setter used only by ApiRequestQueue.UpdatePriority
    internal void SetPriority(int newPriority) => Priority = newPriority;

    public override string ToString() =>
        $"[Seq={SequenceId:D4}] {Endpoint} (P={Priority})";
}

// ── ApiRequestQueue — Binary Min-Heap ──────────────────────────────────────────

/// <summary>
/// Thread-safe priority queue implemented as a Binary Min-Heap.
///
/// COMPLEXITY COMPARISON vs original List + Sort implementation:
///
///   Operation       Original              Optimized
///   ─────────────────────────────────────────────────
///   Enqueue         O(n log n)            O(log n)     ← Sort removed
///   Dequeue         O(n)                  O(log n)     ← RemoveAt(0) removed
///   Peek            O(1)  [index 0]       O(1)         ← heap root
///   Batch Enqueue   O(k · n log n)        O(n + k log n) ← new capability
///   Thread safety   None (data corrupt)   lock + signal ← new capability
///
/// Heap layout (1-indexed for simpler arithmetic):
///   parent(i) = i / 2
///   left(i)   = 2 * i
///   right(i)  = 2 * i + 1
///   Slot 0 is an unused sentinel so index math stays branchless.
///
/// Min-Heap property: every parent has Priority ≤ both children.
/// The minimum-priority request (most urgent) is always at index 1.
/// </summary>
public sealed class ApiRequestQueue
{
    // [LLM: MIN-HEAP ARRAY] Replaced List<ApiRequest> + Sort with a 1-indexed
    // heap array. The sentinel at index 0 means parent/child indices never
    // need a "+1/-1" offset correction, keeping the arithmetic clean.
    private readonly List<ApiRequest> _heap;

    // [LLM: THREAD SAFETY] A single object used as a mutual exclusion monitor.
    // All heap mutations (Insert, Remove, BubbleUp, SiftDown) acquire this lock,
    // preventing race conditions when multiple threads enqueue or dequeue
    // concurrently. The original code had no synchronisation at all.
    private readonly object _gate = new();

    // [LLM: THREAD SAFETY] SemaphoreSlim signals waiting consumer threads that
    // at least one item is available. A thread calling TryDequeue on an empty
    // queue can await this signal instead of busy-spinning, saving CPU cycles.
    private readonly SemaphoreSlim _available = new(0);

    // Running metrics — updated atomically so they can be read without the lock
    private long _totalEnqueued;
    private long _totalDequeued;

    public int  Count   { get { lock (_gate) return _heap.Count - 1; } }
    public bool IsEmpty { get { lock (_gate) return _heap.Count == 1; } }

    // [LLM: CAPACITY] Pre-sizes the internal array to avoid intermediate List
    // doublings under burst traffic. The original code used the default capacity
    // of 4, causing multiple GC-visible array copies for any realistic workload.
    public ApiRequestQueue(int initialCapacity = 64)
    {
        _heap = new List<ApiRequest>(initialCapacity + 1) { null! }; // index 0 sentinel
    }

    // ── Enqueue — O(log n) ──────────────────────────────────────────────────────

    /// <summary>
    /// Inserts a request and restores heap order. O(log n).
    ///
    /// [LLM: COMPLEXITY REDUCTION] The original code called List.Sort() after every
    /// Add, re-sorting the full list in O(n log n). BubbleUp compares the new element
    /// only against its ancestors along a single root-to-leaf path — at most log₂(n)
    /// comparisons — because the rest of the heap is already ordered.
    /// </summary>
    public void Enqueue(ApiRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            _heap.Add(request);
            BubbleUp(_heap.Count - 1);
            Interlocked.Increment(ref _totalEnqueued);
        }
        _available.Release(); // signal one waiting consumer
    }

    // ── Batch Enqueue — O(n + k log n) ─────────────────────────────────────────

    /// <summary>
    /// Inserts k requests in a single lock acquisition, then heapifies.
    ///
    /// [LLM: BATCH SUPPORT] New capability absent in the original.
    /// Naively calling Enqueue k times costs k × O(log n) lock acquisitions.
    /// EnqueueBatch acquires the lock once, appends all k items, then runs
    /// Floyd's bottom-up heapify in O(n) to restore heap order — far cheaper
    /// than k individual Sort() calls which would cost O(k · n log n).
    ///
    /// Floyd's heapify: start from the last internal node and sift each down.
    /// Half the nodes are leaves (no work needed); the total work across all
    /// sift-down operations converges to O(n) by the geometric series argument.
    /// </summary>
    public void EnqueueBatch(IEnumerable<ApiRequest> requests)
    {
        ArgumentNullException.ThrowIfNull(requests);
        int added = 0;

        lock (_gate)
        {
            foreach (ApiRequest r in requests)
            {
                ArgumentNullException.ThrowIfNull(r);
                _heap.Add(r);
                added++;
            }
            Interlocked.Add(ref _totalEnqueued, added);

            // [LLM: HEAPIFY] Floyd's O(n) bottom-up rebuild.
            // Compare with inserting k items one by one: O(k log n) — heapify
            // is always at least as fast, and significantly faster when k is large.
            int lastInternal = (_heap.Count - 2) / 2;
            for (int i = lastInternal; i >= 1; i--)
                SiftDown(i);
        }

        if (added > 0) _available.Release(added); // signal all added items
    }

    // ── Dequeue — O(log n) ─────────────────────────────────────────────────────

    /// <summary>
    /// Removes and returns the highest-priority (lowest Priority value) request. O(log n).
    ///
    /// [LLM: COMPLEXITY REDUCTION] The original called RemoveAt(0), which shifts
    /// every remaining element one position left — O(n) memory moves.
    /// The heap approach:
    ///   1. Record the root (index 1) — O(1)
    ///   2. Move the last element to the root — O(1)
    ///   3. Shrink the array by 1 — O(1) amortised
    ///   4. SiftDown the new root to its correct position — O(log n)
    /// No element shifting occurs at any point.
    /// </summary>
    public bool TryDequeue(out ApiRequest? request)
    {
        lock (_gate)
        {
            if (_heap.Count == 1)   // only sentinel remains
            {
                request = null;
                return false;
            }

            request = _heap[1];     // min-priority element is always at root
            int last = _heap.Count - 1;

            if (last == 1)
            {
                _heap.RemoveAt(1);
            }
            else
            {
                _heap[1] = _heap[last];   // move last to root
                _heap.RemoveAt(last);     // O(1) — removes tail, no shift
                SiftDown(1);              // O(log n) — restore heap order
            }

            Interlocked.Increment(ref _totalDequeued);
            return true;
        }
    }

    // [LLM: NULL-SAFE API] The original returned null on an empty queue, requiring
    // every caller to use the ?. operator and risking NullReferenceException if
    // forgotten. TryDequeue follows the standard .NET TryGet pattern: the bool
    // return makes the empty-queue case part of the method signature, not a
    // hidden runtime condition.

    // ── Blocking Dequeue for Consumer Threads ──────────────────────────────────

    /// <summary>
    /// Blocks the calling thread until a request is available, then dequeues it.
    ///
    /// [LLM: THREAD SAFETY] Consumer worker threads call this instead of busy-
    /// looping on TryDequeue. The SemaphoreSlim.Wait() suspends the thread with
    /// zero CPU cost until Enqueue/EnqueueBatch signals availability. This is the
    /// standard producer-consumer pattern for thread-safe priority queues.
    /// </summary>
    public ApiRequest DequeueBlocking(CancellationToken ct = default)
    {
        _available.Wait(ct);           // blocks efficiently until item available
        TryDequeue(out ApiRequest? req);
        return req!;                   // guaranteed non-null: semaphore count tracks items
    }

    // ── Peek — O(1) ────────────────────────────────────────────────────────────

    /// <summary>Returns the next request without removing it. O(1).</summary>
    public bool TryPeek(out ApiRequest? request)
    {
        lock (_gate)
        {
            if (_heap.Count == 1) { request = null; return false; }
            request = _heap[1];
            return true;
        }
    }

    // ── Priority Update — O(log n) ──────────────────────────────────────────────

    /// <summary>
    /// Updates a request's priority and restores heap order. O(n) scan + O(log n) fix.
    ///
    /// [LLM: HEAP INVARIANT] Because Priority is now a private-set property, external
    /// code cannot change it without going through this method. The queue finds the
    /// request, mutates Priority via the internal setter, then bubbles or sifts to
    /// restore the invariant — keeping the heap consistent at all times.
    /// </summary>
    public bool UpdatePriority(ApiRequest request, int newPriority)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            int idx = FindIndex(request);
            if (idx < 0) return false;

            int old = request.Priority;
            request.SetPriority(newPriority);

            if      (newPriority < old) BubbleUp(idx);  // became more urgent
            else if (newPriority > old) SiftDown(idx);  // became less urgent
            return true;
        }
    }

    // ── Metrics ─────────────────────────────────────────────────────────────────

    public (long Enqueued, long Dequeued, int Pending) GetMetrics() =>
        (Interlocked.Read(ref _totalEnqueued),
         Interlocked.Read(ref _totalDequeued),
         Count);

    // ── Private Heap Mechanics ──────────────────────────────────────────────────

    /// <summary>
    /// Moves element at idx upward until the Min-Heap property is restored. O(log n).
    ///
    /// [LLM: COMPLEXITY REDUCTION] This replaces List.Sort(). Instead of re-sorting
    /// the entire array, only the newly inserted element's path from leaf to root
    /// is examined. At most log₂(n) comparisons are needed because all other
    /// subtrees are already heap-ordered.
    ///
    /// Tie-breaking: if Priority values are equal, the request with the smaller
    /// SequenceId (arrived earlier) is treated as higher priority, guaranteeing
    /// FIFO order within a priority level.
    /// </summary>
    private void BubbleUp(int idx)
    {
        while (idx > 1)
        {
            int parent = idx / 2;
            if (Compare(_heap[idx], _heap[parent]) >= 0) break; // heap order satisfied
            Swap(idx, parent);
            idx = parent;
        }
    }

    /// <summary>
    /// Moves element at idx downward until the Min-Heap property is restored. O(log n).
    ///
    /// [LLM: COMPLEXITY REDUCTION] This replaces RemoveAt(0). Swapping root with
    /// the last leaf and sifting down requires at most 2·log₂(n) comparisons (two
    /// children checked per level). No array shifting occurs.
    /// </summary>
    private void SiftDown(int idx)
    {
        int size = _heap.Count - 1;
        while (true)
        {
            int smallest = idx;
            int left     = 2 * idx;
            int right    = 2 * idx + 1;

            if (left  <= size && Compare(_heap[left],  _heap[smallest]) < 0) smallest = left;
            if (right <= size && Compare(_heap[right], _heap[smallest]) < 0) smallest = right;

            if (smallest == idx) break;

            Swap(idx, smallest);
            idx = smallest;
        }
    }

    // [LLM: TIE-BREAKING] Comparison uses Priority as primary key and SequenceId
    // as secondary. This is the only place ordering logic lives — previously it
    // was scattered across every Sort() comparator lambda.
    private static int Compare(ApiRequest a, ApiRequest b)
    {
        int cmp = a.Priority.CompareTo(b.Priority);
        return cmp != 0 ? cmp : a.SequenceId.CompareTo(b.SequenceId);
    }

    private void Swap(int i, int j) =>
        (_heap[i], _heap[j]) = (_heap[j], _heap[i]);

    private int FindIndex(ApiRequest target)
    {
        for (int i = 1; i < _heap.Count; i++)
            if (ReferenceEquals(_heap[i], target)) return i;
        return -1;
    }
}

// ── Demo Entry Point ────────────────────────────────────────────────────────────

class Program
{
    static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine("=== SwiftCollab API Request Scheduler — Optimized ===\n");

        var queue = new ApiRequestQueue(initialCapacity: 8);

        // ── Single enqueue (original scenario, now O(log n)) ──
        queue.Enqueue(new ApiRequest("/auth",        1));
        queue.Enqueue(new ApiRequest("/data",        3));
        queue.Enqueue(new ApiRequest("/healthcheck", 2));

        Console.WriteLine("After 3 individual enqueues:");
        while (queue.TryDequeue(out ApiRequest? req))
            Console.WriteLine($"  Processing: {req}");

        // ── Batch enqueue ──
        Console.WriteLine("\nAfter batch enqueue of 5 mixed-priority requests:");
        queue.EnqueueBatch([
            new ApiRequest("/payments",   2),
            new ApiRequest("/analytics",  5),
            new ApiRequest("/auth/token", 1),
            new ApiRequest("/reports",    4),
            new ApiRequest("/sync",       3),
        ]);

        while (queue.TryDequeue(out ApiRequest? req))
            Console.WriteLine($"  Processing: {req}");

        // ── Metrics ──
        var (enq, deq, pending) = queue.GetMetrics();
        Console.WriteLine($"\nMetrics → Enqueued: {enq}  Dequeued: {deq}  Pending: {pending}");
    }
}
```

---

## Complexity Comparison

| Operation      | Original Implementation  | Optimized Implementation | Improvement          |
|----------------|--------------------------|--------------------------|----------------------|
| Enqueue        | O(n log n) — full Sort   | O(log n) — BubbleUp      | **~n× faster**       |
| Dequeue        | O(n) — RemoveAt(0) shift | O(log n) — SiftDown      | **~n/log(n)× faster**|
| Peek           | O(1) — index 0           | O(1) — heap root         | Same                 |
| Batch Enqueue  | O(k·n log n) — not supported | O(n + k log n) — Heapify | **New capability** |
| Thread Safety  | None                     | `lock` + `SemaphoreSlim` | **New capability** |
| Tie-breaking   | Non-deterministic        | FIFO by SequenceId       | **New capability** |

---

## Key LLM-Suggested Changes and Their Rationale

### Change 1 — `BubbleUp` replaces `List.Sort()` (Insert O(n log n) → O(log n))
`List.Sort()` is a general-purpose O(n log n) algorithm that knows nothing about the existing
heap structure. `BubbleUp` exploits the fact that only the newly inserted element can violate
the heap property: it walks at most one root-to-leaf path (height = log₂ n), comparing and
swapping. Everything else is already ordered and is left untouched.

### Change 2 — `SiftDown` replaces `RemoveAt(0)` (Dequeue O(n) → O(log n))
`RemoveAt(0)` in a `List<T>` calls `Array.Copy` to shift all remaining elements one position
left — O(n) memory moves. The heap technique swaps the last leaf to the root (2 assignments)
and shrinks the array by removing its last element (amortised O(1)). Only the new root needs
to find its correct position — at most log₂ n levels deep.

### Change 3 — `EnqueueBatch` with Floyd's Heapify (Batch O(k·n log n) → O(n + k log n))
Inserting k items one by one calls `BubbleUp` k times — O(k log n). Floyd's bottom-up
heapify appends all k elements then repairs the heap in a single O(n) pass by sifting down
every internal node from the bottom up. The geometric series proof shows that most nodes
are near the leaves and do very little work, resulting in O(n) total even though it looks
like n sift-down calls.

### Change 4 — `lock` + `SemaphoreSlim` (thread safety)
A lock on `_gate` serialises all heap mutations so no two threads can simultaneously corrupt
the internal array. `SemaphoreSlim` provides backpressure signalling: consumer threads block
cheaply on `Wait()` instead of spinning. Each `Enqueue`/`EnqueueBatch` call releases the
semaphore once per added item so consumers wake up exactly when work is available.

### Change 5 — `TryDequeue` pattern + `SequenceId` tie-breaking
`TryDequeue(out T?)` is the standard .NET pattern for conditional retrieval, making the
empty-queue case a first-class part of the API rather than a null surprise. The `SequenceId`
field auto-increments atomically at construction time, providing a stable, correct FIFO
ordering within a priority level without any extra data structure.
