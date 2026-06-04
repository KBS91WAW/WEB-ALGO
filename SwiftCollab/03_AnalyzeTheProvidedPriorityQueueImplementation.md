# 03 — Analysis of the Provided Priority Queue Implementation

## Original Code

```csharp
using System;
using System.Collections.Generic;

public class ApiRequest
{
    public string Endpoint { get; set; }
    public int Priority { get; set; }
    public ApiRequest(string endpoint, int priority)
    {
        Endpoint = endpoint;
        Priority = priority;
    }
}

public class ApiRequestQueue
{
    private List<ApiRequest> requests = new List<ApiRequest>();

    public void Enqueue(ApiRequest request)
    {
        requests.Add(request);
        requests.Sort((a, b) => a.Priority.CompareTo(b.Priority)); // Inefficient sorting
    }

    public ApiRequest Dequeue()
    {
        if (requests.Count == 0)
            return null;
        ApiRequest nextRequest = requests[0];
        requests.RemoveAt(0);
        return nextRequest;
    }
}

class Program
{
    static void Main()
    {
        ApiRequestQueue queue = new ApiRequestQueue();
        queue.Enqueue(new ApiRequest("/auth", 1));
        queue.Enqueue(new ApiRequest("/data", 3));
        queue.Enqueue(new ApiRequest("/healthcheck", 2));
        Console.WriteLine($"Processing: {queue.Dequeue()?.Endpoint}");
    }
}
```

---

## Issues Identified

### 1. `List.Sort()` on Every Insert — O(n log n) per Enqueue
**Severity: Critical**

Calling `requests.Sort()` after each `Add` re-sorts the entire list from scratch on every
insertion. For a queue receiving n requests, the total insertion cost is:

$$\sum_{i=1}^{n} O(i \log i) = O(n^2 \log n)$$

A Min-Heap inserts a single element and bubbles it up in O(log n), making the total
cost for n insertions O(n log n).

```
n = 10,000 requests
  List.Sort per insert : ~10,000 × O(10,000 × log 10,000) ≈ 1.3 billion operations
  Min-Heap insert      : ~10,000 × O(log 10,000)          ≈    140,000 operations
```

**Fix:** Replace `List<T>` + `Sort()` with a Binary Min-Heap where each insert is O(log n).

---

### 2. `RemoveAt(0)` — O(n) Dequeue
**Severity: Critical**

`List<T>.RemoveAt(0)` removes the first element by shifting every remaining element one
index to the left in memory — an O(n) operation.

```
Before: [/auth, /healthcheck, /data]
After RemoveAt(0): all elements shift left → O(n) memory moves
```

Combined with the O(n log n) insert, a full enqueue-then-dequeue cycle costs
O(n log n) + O(n) = O(n log n) when it should be O(log n) + O(log n) = O(log n).

**Fix:** In a heap, dequeue swaps the root with the last element, removes the last slot
(O(1) array pop), then sifts the new root down — O(log n) with no element shifting.

---

### 3. No Thread Safety
**Severity: High**

`List<T>` is not thread-safe. If multiple worker threads call `Enqueue` or `Dequeue`
concurrently (the normal case in an API server handling parallel requests), the shared
`requests` list will be corrupted — duplicate entries, missed elements, or index-out-of-range
exceptions.

```csharp
// Two threads simultaneously calling Enqueue:
Thread A: requests.Add(r1);          // list is [r1]
Thread B: requests.Add(r2);          // list is [r1, r2]  — or race-corrupted
Thread A: requests.Sort(...);        // partially sorted
Thread B: requests.Sort(...);        // re-sorting a list another thread is mid-sort
// → undefined behaviour
```

**Fix:** Protect all mutations with a `lock`, or use `SemaphoreSlim` + signalling for a
producer-consumer scheduler pattern.

---

### 4. No Batch Enqueue Support
**Severity: Medium**

`Enqueue` accepts a single `ApiRequest`. Under burst traffic (hundreds of requests arriving
simultaneously from a load balancer), callers must loop and call `Enqueue` repeatedly.
Each call re-sorts the entire list, compounding the O(n log n) cost.

**Fix:** Add an `EnqueueBatch(IEnumerable<ApiRequest>)` method that inserts all items
before restoring heap order, reducing batch-insert cost from O(k × n log n) to O(n + k log n).

---

### 5. `Dequeue` Returns `null` on Empty Queue
**Severity: Medium**

Returning `null` forces every caller to null-check the result:

```csharp
Console.WriteLine($"Processing: {queue.Dequeue()?.Endpoint}"); // ?.  required everywhere
```

In a high-throughput dispatcher, a forgotten null-check causes a `NullReferenceException`
that is hard to diagnose under load.

**Fix:** Expose a `bool TryDequeue(out ApiRequest? request)` pattern — the standard .NET
convention for try-get operations — making the empty-queue case explicit in the API
contract without relying on null propagation.

---

### 6. No Priority Tie-Breaking
**Severity: Medium**

When two requests share the same `Priority` value, `Sort` and heap ordering are both
non-deterministic on stable ties. For an API scheduler, FIFO ordering within a priority
level (the request that arrived first should be served first) is the correct semantic.

```csharp
queue.Enqueue(new ApiRequest("/auth",        1)); // arrived first
queue.Enqueue(new ApiRequest("/healthcheck", 1)); // arrived second
// Which is dequeued first? Undefined.
```

**Fix:** Add a `SequenceId` (auto-incremented on construction) to `ApiRequest` and use it
as a secondary sort key: if `Priority` is equal, smaller `SequenceId` wins.

---

### 7. `Priority` Is a Mutable Public Setter
**Severity: Low**

`Priority` has a public `set` accessor. External code can silently change a request's
priority after it has been inserted into the queue, breaking the heap invariant without
the queue being aware.

**Fix:** Make `Priority` `init`-only or `private set`. Expose a dedicated `UpdatePriority`
method on the queue so the heap can restore its invariant after any change.

---

### 8. No Capacity Management
**Severity: Low**

`List<T>` starts with capacity 4 and doubles when full, triggering GC-visible array copies.
For a high-frequency API gateway processing thousands of requests per second, these
allocations add measurable GC pressure.

**Fix:** Accept an `initialCapacity` constructor parameter and pre-size the internal array
to the expected queue depth, avoiding intermediate reallocations.

---

## Summary Table

| # | Issue                                     | Severity | Current Cost       | Optimized Cost |
|---|-------------------------------------------|----------|--------------------|----------------|
| 1 | `List.Sort()` on every insert             | Critical | O(n² log n) total  | O(n log n)     |
| 2 | `RemoveAt(0)` shifts entire array         | Critical | O(n) per dequeue   | O(log n)       |
| 3 | No thread safety                          | High     | Data corruption    | `lock` guard   |
| 4 | No batch enqueue                          | Medium   | O(k·n log n)       | O(n + k log n) |
| 5 | `null` return on empty queue              | Medium   | NullRefException   | `TryDequeue`   |
| 6 | No FIFO tie-breaking within priority      | Medium   | Non-deterministic  | SequenceId key |
| 7 | Mutable `Priority` breaks heap invariant  | Low      | Silent corruption  | `init` + API   |
| 8 | No capacity pre-allocation                | Low      | GC pressure        | Pre-sized heap |
