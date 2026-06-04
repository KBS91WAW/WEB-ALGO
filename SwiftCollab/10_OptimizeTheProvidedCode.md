# 10 — Optimized Task Execution Implementation

## LLM-Suggested Optimizations Evaluated

| Requested Optimization                               | LLM Verdict | Applied? | Notes                                                |
|------------------------------------------------------|-------------|----------|------------------------------------------------------|
| Exception handling to prevent crashes                | Valid        | Yes      | Per-task try-catch isolates failures                |
| Null checks to prevent invalid input crashes         | Valid        | Yes      | `ArgumentNullException` at entry point              |
| Logging to track errors instead of console output   | Valid        | Yes      | Structured `TaskLogger` with timestamps & severity  |
| Simple retry logic for failed tasks                  | Valid        | Yes      | Configurable `MaxRetries` with attempt counter      |
| `ConcurrentQueue<T>` for thread safety               | Valid (modified)| Yes  | Applied; explained as forward-looking improvement   |
| `async`/`await` for non-blocking execution           | Evaluated    | Declined | Too complex; single-threaded retry sufficient here  |

---

## Optimized Code — Annotated

```csharp
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;

// ── Custom Exception Types ──────────────────────────────────────────────────────

// [LLM: SPECIFIC EXCEPTIONS] Replacing the generic Exception base class with
// targeted exception types lets catch blocks distinguish between two fundamentally
// different failure modes:
//   TaskExecutionException — a known, expected failure during task processing
//                             (e.g., task payload is invalid). Should be logged
//                             and may be retried.
//   ArgumentNullException  — a programming error at the call site; should never
//                             be retried, should surface immediately.
// Using Exception for both hides this distinction and forces callers to parse
// the exception message string to decide how to respond — fragile and error-prone.

public sealed class TaskExecutionException : Exception
{
    public string TaskName { get; }

    public TaskExecutionException(string taskName, string message)
        : base(message)
    {
        TaskName = taskName;
    }

    public TaskExecutionException(string taskName, string message, Exception inner)
        : base(message, inner)
    {
        TaskName = taskName;
    }
}

// ── Structured Logger ───────────────────────────────────────────────────────────

// [LLM: LOGGING] Replaces Console.WriteLine with a structured logger that:
//   1. Assigns a severity level (Info / Warning / Error) to every message.
//   2. Adds a UTC timestamp to each entry — essential for post-incident diagnosis.
//   3. Persists all log entries in memory so the caller can retrieve them after
//      ProcessTasks() returns — impossible with Console.WriteLine.
//   4. Optionally mirrors output to Console (controlled by VerboseConsole flag).
//
// In production, this logger would be replaced by Microsoft.Extensions.Logging
// (ILogger<T>), which routes to Azure Monitor, Application Insights, or any
// other sink. The interface used here (LogInfo / LogWarning / LogError) maps
// directly to ILogger.LogInformation / LogWarning / LogError, making that
// migration trivial.

public enum LogLevel { Info, Warning, Error }

public sealed record LogEntry(DateTime Timestamp, LogLevel Level, string Message);

public sealed class TaskLogger
{
    private readonly List<LogEntry> _entries = new();

    public bool VerboseConsole { get; set; } = true;

    public IReadOnlyList<LogEntry> Entries => _entries;

    public void LogInfo(string message)    => Write(LogLevel.Info,    message);
    public void LogWarning(string message) => Write(LogLevel.Warning, message);
    public void LogError(string message)   => Write(LogLevel.Error,   message);

    private void Write(LogLevel level, string message)
    {
        var entry = new LogEntry(DateTime.UtcNow, level, message);
        _entries.Add(entry);

        if (VerboseConsole)
        {
            string prefix = level switch
            {
                LogLevel.Info    => "[INFO ]",
                LogLevel.Warning => "[WARN ]",
                LogLevel.Error   => "[ERROR]",
                _                => "[?????]"
            };
            Console.WriteLine($"{entry.Timestamp:HH:mm:ss.fff} {prefix} {message}");
        }
    }
}

// ── Task Execution Result ───────────────────────────────────────────────────────

// [LLM: RESULT TRACKING] New type that records the outcome of each task attempt.
// The original code provided zero feedback to the caller after ProcessTasks().
// TaskResult exposes:
//   - Whether the task ultimately succeeded or failed
//   - How many attempts were made (useful for diagnosing flaky tasks)
//   - The error message if all retries were exhausted
// The caller can inspect Results after the run to drive downstream decisions
// (e.g., mark the workflow as partially failed, alert on-call, re-queue failed tasks).

public sealed class TaskResult
{
    public string  TaskName    { get; init; }
    public bool    Succeeded   { get; init; }
    public int     Attempts    { get; init; }
    public string? ErrorMessage { get; init; }

    public override string ToString() =>
        Succeeded
            ? $"  ✓  {TaskName} (attempts: {Attempts})"
            : $"  ✗  {TaskName} (attempts: {Attempts}) — {ErrorMessage}";
}

// ── TaskExecutor — Optimized ────────────────────────────────────────────────────

public sealed class TaskExecutor
{
    // [LLM: THREAD SAFETY] ConcurrentQueue<T> replaces Queue<T>.
    // Queue<T> is not thread-safe: concurrent AddTask / ProcessTasks calls on
    // different threads corrupt the internal array without throwing an exception,
    // producing silent data loss. ConcurrentQueue<T> uses lock-free interlocked
    // operations internally — safe for any number of concurrent producers and
    // a single consumer without an explicit lock. Zero API-surface change for
    // the caller; Enqueue / TryDequeue replace Enqueue / Dequeue.
    private readonly ConcurrentQueue<string> _taskQueue = new();

    private readonly TaskLogger _logger;
    private readonly List<TaskResult> _results = new();

    // [LLM: RETRY LOGIC] MaxRetries controls how many times a failing task is
    // retried before being permanently marked as failed. Set to 0 to disable
    // retries (original behaviour). Set to 3 for transient-failure resilience.
    // The retry count is configurable at construction time so tests and
    // production deployments can use different values without code changes.
    public int MaxRetries { get; }

    public IReadOnlyList<TaskResult> Results => _results;

    public TaskExecutor(int maxRetries = 3, TaskLogger? logger = null)
    {
        if (maxRetries < 0)
            throw new ArgumentOutOfRangeException(nameof(maxRetries), "Must be >= 0.");

        MaxRetries = maxRetries;
        _logger    = logger ?? new TaskLogger();
    }

    // ── AddTask — null-safe entry point ────────────────────────────────────────

    /// <summary>
    /// Enqueues a task for processing.
    ///
    /// [LLM: NULL CHECK] ArgumentNullException.ThrowIfNull throws immediately at
    /// the call site if task is null — before it enters the queue. This is the
    /// "fail fast" principle: the stack trace points directly to the line in Main
    /// that passed null, not to a private method three levels deep in the executor.
    /// The original code allowed null into the queue, deferring the crash to
    /// ExecuteTask and making the root cause much harder to find.
    /// </summary>
    public void AddTask(string task)
    {
        // [LLM: NULL CHECK] Fail immediately at the source of the bad input.
        ArgumentNullException.ThrowIfNull(task, nameof(task));

        if (string.IsNullOrWhiteSpace(task))
            throw new ArgumentException("Task name cannot be empty or whitespace.", nameof(task));

        _taskQueue.Enqueue(task);
        _logger.LogInfo($"Task queued: \"{task}\"");
    }

    // ── ProcessTasks — isolated per-task error handling ────────────────────────

    /// <summary>
    /// Processes all queued tasks. One task's failure does not affect others.
    ///
    /// [LLM: EXCEPTION HANDLING] The try-catch is placed inside the while loop,
    /// wrapping a single task's execution. This is the key architectural fix:
    ///
    ///   Original:  try { while (...) { ExecuteTask(); } }   ← one failure exits loop
    ///   Optimized: while (...) { try { ExecuteTask(); } }   ← failure caught per task
    ///
    /// With the try-catch inside the loop, an exception from any task is caught,
    /// logged, and recorded as a failed result — and then the loop continues to
    /// the next task. The queue is fully drained regardless of individual failures.
    /// </summary>
    public void ProcessTasks()
    {
        _logger.LogInfo($"Starting task processing. Queue depth: {_taskQueue.Count}");

        while (_taskQueue.TryDequeue(out string? task))
        {
            _logger.LogInfo($"Dequeued task: \"{task}\"");

            int  attempts = 0;
            bool succeeded = false;
            string? lastError = null;

            // [LLM: RETRY LOGIC] Retry loop: attempt the task up to MaxRetries + 1
            // times. On each attempt, if ExecuteTask throws a TaskExecutionException
            // (a known, potentially transient failure), log a warning and try again.
            // If it throws any other exception type, log it as an error and break
            // immediately — unexpected exceptions should not be silently retried.
            while (attempts <= MaxRetries)
            {
                attempts++;
                try
                {
                    ExecuteTask(task!);
                    succeeded = true;
                    _logger.LogInfo($"Task \"{task}\" completed on attempt {attempts}.");
                    break;   // success — exit retry loop
                }
                catch (TaskExecutionException tex)
                {
                    lastError = tex.Message;
                    if (attempts <= MaxRetries)
                    {
                        // [LLM: RETRY LOGIC] Log a warning (not an error) for intermediate
                        // retries — the task has not permanently failed yet, so Error-level
                        // noise in the logs would be misleading.
                        _logger.LogWarning(
                            $"Task \"{task}\" failed on attempt {attempts}/{MaxRetries + 1}: " +
                            $"{tex.Message}. Retrying...");
                    }
                    else
                    {
                        _logger.LogError(
                            $"Task \"{task}\" permanently failed after {attempts} attempt(s): {tex.Message}");
                    }
                }
                catch (Exception ex)
                {
                    // Unexpected exception: log at Error level and do not retry.
                    // Retrying an unexpected error could cause infinite loops or
                    // worsen the system state (e.g., a database corruption exception).
                    lastError = ex.Message;
                    _logger.LogError(
                        $"Task \"{task}\" failed with unexpected error: {ex.GetType().Name} — {ex.Message}");
                    break;
                }
            }

            // [LLM: RESULT TRACKING] Record outcome regardless of success or failure.
            // This gives the caller a complete post-run summary without parsing logs.
            _results.Add(new TaskResult
            {
                TaskName     = task!,
                Succeeded    = succeeded,
                Attempts     = attempts,
                ErrorMessage = succeeded ? null : lastError
            });
        }

        // Summary report after all tasks processed
        int total    = _results.Count;
        int passed   = _results.Count(r => r.Succeeded);
        int failed   = total - passed;

        _logger.LogInfo($"Processing complete. Passed: {passed}/{total}. Failed: {failed}/{total}.");
    }

    // ── ExecuteTask — private execution with specific exceptions ───────────────

    private void ExecuteTask(string task)
    {
        // [LLM: NULL CHECK] Secondary guard — task should never be null here
        // because AddTask already validates, but defensive coding at layer boundaries
        // prevents future callers from bypassing AddTask and calling ExecuteTask directly.
        ArgumentNullException.ThrowIfNull(task, nameof(task));

        // [LLM: SPECIFIC EXCEPTIONS] TaskExecutionException replaces generic Exception.
        // The retry loop in ProcessTasks catches TaskExecutionException specifically —
        // this is what triggers the retry. If we threw generic Exception, the retry
        // logic would also retry OutOfMemoryException, which is incorrect and dangerous.
        if (task.Contains("Fail", StringComparison.OrdinalIgnoreCase))
            throw new TaskExecutionException(task, $"Task \"{task}\" contains a failure condition.");

        // Simulate successful task work
        Console.WriteLine($"         → Task \"{task}\" executed successfully.");
    }

    // ── Post-run reporting ──────────────────────────────────────────────────────

    public void PrintSummary()
    {
        Console.WriteLine();
        Console.WriteLine("  ┌─ Execution Summary ─────────────────────────────────┐");
        foreach (TaskResult r in _results)
            Console.WriteLine($"  │  {r}");
        int passed = _results.Count(r => r.Succeeded);
        Console.WriteLine($"  ├────────────────────────────────────────────────────┤");
        Console.WriteLine($"  │  Total: {_results.Count}  Succeeded: {passed}  Failed: {_results.Count - passed}        │");
        Console.WriteLine("  └────────────────────────────────────────────────────┘");
    }
}

// ── Demo entry point ────────────────────────────────────────────────────────────

class Program
{
    static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine("=== SwiftCollab Task Executor — Optimized ===\n");

        var logger   = new TaskLogger { VerboseConsole = true };
        var executor = new TaskExecutor(maxRetries: 2, logger: logger);

        // Reproduce the original test cases — none of these crash the program
        try
        {
            executor.AddTask("Task 1");
        }
        catch (ArgumentNullException ex)
        {
            Console.WriteLine($"[CAUGHT at AddTask] {ex.Message}");
        }

        // Null is now rejected at the entry point with a clear error
        try
        {
            executor.AddTask(null!);
        }
        catch (ArgumentNullException ex)
        {
            Console.WriteLine($"\n[CAUGHT at AddTask] {ex.ParamName}: value was null.\n");
        }

        executor.AddTask("Fail Task");    // will fail but be retried, then recorded
        executor.AddTask("Task 2");       // will succeed even though Fail Task failed

        Console.WriteLine();
        executor.ProcessTasks();          // all tasks processed; no crash
        executor.PrintSummary();

        // Show the full log (available for routing to any sink)
        Console.WriteLine("\n  ┌─ Full Log ──────────────────────────────────────────┐");
        foreach (LogEntry entry in logger.Entries)
            Console.WriteLine($"  │  {entry.Timestamp:HH:mm:ss.fff} [{entry.Level,-7}] {entry.Message}");
        Console.WriteLine("  └────────────────────────────────────────────────────┘");
    }
}
```

---

## Bug-Fix Map: Original → Optimized

| Original Bug                              | Fix Applied                                                                 |
|-------------------------------------------|-----------------------------------------------------------------------------|
| `null` enqueued silently                  | `ArgumentNullException.ThrowIfNull` in `AddTask` — fail fast at entry point |
| No try-catch → whole queue crashes        | try-catch inside `while` loop — per-task isolation                         |
| No retry on transient failure             | `while (attempts <= MaxRetries)` retry loop with warning logging            |
| `throw new Exception(...)` (generic)      | `TaskExecutionException` for known failures; generic catch for unexpected   |
| `Console.WriteLine` only                  | `TaskLogger` with severity levels, timestamps, and in-memory log entries   |
| No result tracking                        | `TaskResult` per task; `PrintSummary()` after run                          |
| `Queue<T>` — not thread-safe              | `ConcurrentQueue<T>` — lock-free, safe for concurrent producers             |
| No input validation in `AddTask`          | Null + whitespace guard; clear `ArgumentException` message                  |

---

## Complexity Impact

| Operation         | Original Behaviour       | Optimized Behaviour                            |
|-------------------|--------------------------|------------------------------------------------|
| `AddTask(null)`   | Silently enqueued        | `ArgumentNullException` thrown immediately     |
| Task failure      | Crashes entire queue     | Caught, retried up to MaxRetries, then logged  |
| Post-run insight  | None                     | Full `TaskResult` list + log entries           |
| Thread safety     | Unsafe (Queue<T>)        | Safe (ConcurrentQueue<T>)                      |
| Error granularity | One generic message      | Severity-levelled, timestamped structured log  |
