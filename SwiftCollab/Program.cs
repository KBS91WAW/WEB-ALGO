using System.Diagnostics;
using SwiftCollab.Models;
using SwiftCollab.Services;
using SwiftCollab.DataStructures;

namespace SwiftCollab
{
    internal static class Program
    {
        static void Main()
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            Section("SWIFTCOLLAB — OPTIMIZED TASK ASSIGNMENT SYSTEM");

            RunScenario();
            RunBenchmarks();
            RunApiSchedulingDemo();
            RunApiSchedulingBenchmarks();

            Console.WriteLine("\nDone. Press any key to exit.");
            Console.ReadKey(intercept: true);
        }

        // ── Realistic Workflow Scenario ─────────────────────────────────────────

        static void RunScenario()
        {
            Section("SCENARIO: SwiftCollab Sprint Planning");

            var manager = new TaskManager(expectedCapacity: 32);

            // ── Seed tasks ──────────────────────────────────────────────────────
            Console.WriteLine("  Adding sprint tasks...\n");

            TaskItem[] tasks =
            [
                manager.AddTask("API rate-limit bug",          priority: 9,  DateTime.Today.AddDays(1)),
                manager.AddTask("Onboarding UI polish",        priority: 4,  DateTime.Today.AddDays(7)),
                manager.AddTask("Database index migration",    priority: 7,  DateTime.Today.AddDays(2)),
                manager.AddTask("Write Q2 release notes",      priority: 2,  DateTime.Today.AddDays(14)),
                manager.AddTask("Fix login token expiry",      priority: 10, DateTime.Today.AddDays(1)),
                manager.AddTask("Add CSV export to reports",   priority: 5,  DateTime.Today.AddDays(5)),
                manager.AddTask("Security audit — OAuth flow", priority: 8,  DateTime.Today.AddDays(3)),
                manager.AddTask("Refactor notification svc",   priority: 3,  DateTime.Today.AddDays(10)),
                manager.AddTask("Load test CI pipeline",       priority: 6,  DateTime.Today.AddDays(4)),
                manager.AddTask("Update SDK documentation",    priority: 1,  DateTime.Today.AddDays(21)),
            ];

            manager.PrintDashboard();

            // ── Demonstrate O(1) peek ───────────────────────────────────────────
            Step("Peek next task (O(1) — no removal)");
            TaskItem? top = manager.PeekNextTask();
            Console.WriteLine($"  → {top}");

            // ── Assign top tasks to engineers ───────────────────────────────────
            Step("Assign top 3 tasks to engineers");
            string[] engineers = ["alice@swiftcollab.io", "bob@swiftcollab.io", "carol@swiftcollab.io"];
            foreach (string eng in engineers)
            {
                TaskItem? assigned = manager.AssignNextTask(eng);
                Console.WriteLine($"  → Assigned to {eng,-28}: {assigned}");
            }

            // ── Search by ID ────────────────────────────────────────────────────
            Step("Search task #0003 by ID (O(log n) AVL search)");
            TaskItem? found = manager.FindById(3);
            Console.WriteLine($"  → {found}");

            // ── Re-prioritise ───────────────────────────────────────────────────
            Step("Escalate task #0004 'Write Q2 release notes' from P2 → P9 (deadline moved up)");
            manager.UpdatePriority(4, 9);
            Console.WriteLine($"  → {manager.FindById(4)}");
            Console.WriteLine($"  → New queue top: {manager.PeekNextTask()}");

            // ── Range query ─────────────────────────────────────────────────────
            Step("Range query: tasks #0002 – #0006");
            IReadOnlyList<TaskItem> range = manager.GetTasksInRange(2, 6);
            foreach (TaskItem t in range) Console.WriteLine($"  → {t}");

            // ── Complete and cancel ─────────────────────────────────────────────
            Step("Complete task #0009, Cancel task #0010");
            manager.CompleteTask(9);
            manager.CancelTask(10);

            // ── Final dashboard ─────────────────────────────────────────────────
            Step("Final dashboard after assignments, escalation, complete, cancel");
            manager.PrintDashboard();
        }

        // ── Performance Benchmarks ──────────────────────────────────────────────

        static void RunBenchmarks()
        {
            Section("BENCHMARKS: Optimized vs Naive BST");

            int[] sizes = [1_000, 10_000, 50_000, 100_000];

            // Header
            Console.WriteLine($"  {"N",8}  {"NaiveBST Insert(ms)",22}  {"AVL Insert(ms)",16}  {"NaiveBST Search(ms)",22}  {"AVL Search(ms)",16}  {"Heap Peek(ms)",14}");
            Console.WriteLine($"  {new string('─', 105)}");

            foreach (int n in sizes)
            {
                // --- Naive BST (worst-case: sorted insertion = degenerate chain) ---
                long naiveInsert = BenchmarkNaiveBstInsert(n);
                long naiveSearch = BenchmarkNaiveBstSearch(n);

                // --- AVL Tree ---
                long avlInsert = BenchmarkAvlInsert(n);
                long avlSearch = BenchmarkAvlSearch(n);

                // --- Max-Heap peek ---
                long heapPeek = BenchmarkHeapPeek(n);

                Console.WriteLine($"  {n,8}  {naiveInsert,22}  {avlInsert,16}  {naiveSearch,22}  {avlSearch,16}  {heapPeek,14}");
            }

            Console.WriteLine();
            Console.WriteLine("  Notes:");
            Console.WriteLine("  • Naive BST uses sorted insertion (sequential IDs) — the common real-world case.");
            Console.WriteLine("  • Naive BST search degenerates to O(n) because the tree becomes a linked list.");
            Console.WriteLine("  • AVL insert includes rotation overhead but search stays O(log n) always.");
            Console.WriteLine("  • Heap Peek is O(1) — constant regardless of n.");
        }

        // ── Benchmark Helpers ───────────────────────────────────────────────────

        static long BenchmarkNaiveBstInsert(int n)
        {
            // Simulate original implementation: plain BST, sequential IDs = worst case
            var bst = new NaiveBst();
            var sw  = Stopwatch.StartNew();
            for (int i = 1; i <= n; i++) bst.Insert(i);  // sorted → O(n²) total
            sw.Stop();
            return sw.ElapsedMilliseconds;
        }

        static long BenchmarkNaiveBstSearch(int n)
        {
            var bst = new NaiveBst();
            for (int i = 1; i <= n; i++) bst.Insert(i);

            var sw = Stopwatch.StartNew();
            // Search for element near the bottom of the degenerate right chain
            bst.Search(n);
            sw.Stop();
            return sw.ElapsedMilliseconds;
        }

        static long BenchmarkAvlInsert(int n)
        {
            var tree = new AVLTaskTree();
            var rng  = new Random(42);
            var sw   = Stopwatch.StartNew();
            for (int i = 1; i <= n; i++)
            {
                var task = new TaskItem(i, $"Task {i}", rng.Next(1, 11), DateTime.Today.AddDays(rng.Next(1, 30)));
                tree.Insert(task);
            }
            sw.Stop();
            return sw.ElapsedMilliseconds;
        }

        static long BenchmarkAvlSearch(int n)
        {
            var tree = new AVLTaskTree();
            var rng  = new Random(42);
            for (int i = 1; i <= n; i++)
            {
                var task = new TaskItem(i, $"Task {i}", rng.Next(1, 11), DateTime.Today.AddDays(rng.Next(1, 30)));
                tree.Insert(task);
            }
            var sw = Stopwatch.StartNew();
            tree.Search(n / 2);   // mid-tree search
            sw.Stop();
            return sw.ElapsedMilliseconds;
        }

        static long BenchmarkHeapPeek(int n)
        {
            var heap = new TaskMaxHeap(n);
            var rng  = new Random(42);
            for (int i = 1; i <= n; i++)
            {
                var task = new TaskItem(i, $"Task {i}", rng.Next(1, 11), DateTime.Today.AddDays(rng.Next(1, 30)));
                heap.Insert(task);
            }
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < 1_000_000; i++) _ = heap.Peek();  // O(1) × 1M iterations
            sw.Stop();
            return sw.ElapsedMilliseconds;
        }

        // ── Naive BST for comparison ────────────────────────────────────────────
        // Mirrors the original SwiftCollab implementation (int-keyed, no balancing).

        private sealed class NaiveBst
        {
            private sealed class Node { public int V; public Node? L, R; public Node(int v) => V = v; }
            private Node? _root;

            public void Insert(int v)
            {
                if (_root is null) { _root = new Node(v); return; }
                InsertRec(_root, v);
            }

            // Iterative to avoid stack overflow at n=100_000 on degenerate tree
            private static void InsertRec(Node cur, int v)
            {
                while (true)
                {
                    if (v < cur.V)
                    {
                        if (cur.L is null) { cur.L = new Node(v); return; }
                        cur = cur.L;
                    }
                    else
                    {
                        if (cur.R is null) { cur.R = new Node(v); return; }
                        cur = cur.R;
                    }
                }
            }

            public bool Search(int v)
            {
                Node? cur = _root;
                while (cur is not null)
                {
                    if      (v < cur.V) cur = cur.L;
                    else if (v > cur.V) cur = cur.R;
                    else return true;
                }
                return false;
            }
        }

        // ── Formatting Helpers ──────────────────────────────────────────────────

        // ── API Scheduling Scenario ─────────────────────────────────────────

        static void RunApiSchedulingDemo()
        {
            Section("SCENARIO: API Request Scheduling — Priority Queue");

            using var scheduler = new ApiRequestScheduler(tierCapacity: 32);

            // Simulate a burst of mixed incoming requests
            Step("Enqueue 15 mixed-priority API requests (burst arrival)");

            var requests = new[]
            {
                new ApiRequest("/api/reports/quarterly",        "GET",    RequestPriority.Low,      "client-analytics"),
                new ApiRequest("/api/auth/token",               "POST",   RequestPriority.Critical, "client-mobile"),
                new ApiRequest("/api/users/profile",            "GET",    RequestPriority.Normal,   "client-web"),
                new ApiRequest("/api/health",                   "GET",    RequestPriority.Critical, "load-balancer"),
                new ApiRequest("/api/payments/checkout",        "POST",   RequestPriority.High,     "client-web"),
                new ApiRequest("/api/cache/warm",               "POST",   RequestPriority.Low,      "system"),
                new ApiRequest("/api/tasks/assign",             "PUT",    RequestPriority.High,     "client-mobile"),
                new ApiRequest("/api/search",                   "GET",    RequestPriority.Normal,   "client-web"),
                new ApiRequest("/api/auth/refresh",             "POST",   RequestPriority.Critical, "client-mobile"),
                new ApiRequest("/api/analytics/events",         "POST",   RequestPriority.Low,      "client-sdk"),
                new ApiRequest("/api/notifications/send",       "POST",   RequestPriority.High,     "system"),
                new ApiRequest("/api/users/preferences",        "PATCH",  RequestPriority.Normal,   "client-web"),
                new ApiRequest("/api/circuit-breaker/status",   "GET",    RequestPriority.Critical, "ops-monitor"),
                new ApiRequest("/api/exports/csv",              "GET",    RequestPriority.Low,      "client-analytics"),
                new ApiRequest("/api/payments/refund",          "POST",   RequestPriority.High,     "client-web"),
            };

            scheduler.EnqueueBatch(requests);  // single lock acquisition for the whole batch
            scheduler.PrintMetrics();

            // Show the next request without consuming it
            Step("Peek next request (O(1))");
            ApiRequest? next = scheduler.PeekNext();
            Console.WriteLine($"  → {next}");

            // Process all requests and show dispatch order
            Step("Drain queue — verify Critical → High → Normal → Low ordering");
            Console.WriteLine();
            Console.WriteLine($"  {"Order",-6} {"Tier",-10} {"Method",-7} {"Endpoint",-42} {"Wait",7}");
            Console.WriteLine($"  {new string('─', 78)}");

            int order = 1;
            while (scheduler.TryDequeue(out ApiRequest? req))
            {
                Console.WriteLine($"  {order,-6} {req!.Priority,-10} {req.HttpMethod,-7} " +
                                  $"{req.Endpoint,-42} {req.WaitTime.TotalMilliseconds:F1}ms");
                order++;
            }

            scheduler.PrintMetrics();

            // ── Demonstrate Aging / Anti-Starvation ────────────────────────────
            Step("Anti-starvation aging: re-enqueue Low requests with tight thresholds");

            ApiRequest.ResetSequence();
            using var agingScheduler = new ApiRequestScheduler()
            {
                LowToNormalAgingMs    = 1,   // 1ms threshold (forces promotion in test)
                NormalToHighAgingMs   = 1,
                HighToCriticalAgingMs = 1,
            };

            agingScheduler.EnqueueBatch([
                new ApiRequest("/api/analytics/daily",  "GET",  RequestPriority.Low,    "system"),
                new ApiRequest("/api/sync/offline",     "POST", RequestPriority.Low,    "client-mobile"),
                new ApiRequest("/api/reports/weekly",   "GET",  RequestPriority.Normal, "client-web"),
            ]);

            // Simulate elapsed time — spin briefly so timestamps drift
            Thread.Sleep(5);

            int promoted = agingScheduler.PromoteStaleRequests();
            Console.WriteLine($"  → {promoted} request(s) promoted to higher tier");

            Console.WriteLine();
            Console.WriteLine($"  {"Order",-6} {"Tier",-10} {"Method",-7} Endpoint");
            Console.WriteLine($"  {new string('─', 55)}");
            order = 1;
            while (agingScheduler.TryDequeue(out ApiRequest? req))
            {
                Console.WriteLine($"  {order,-6} {req!.Priority,-10} {req.HttpMethod,-7} {req.Endpoint}");
                order++;
            }
        }

        // ── API Scheduling Benchmarks ───────────────────────────────────────────

        static void RunApiSchedulingBenchmarks()
        {
            Section("BENCHMARKS: Naive Sequential Queue vs Optimized Priority Scheduler");

            int[] sizes = [1_000, 10_000, 50_000, 100_000];

            Console.WriteLine($"  {"N",8}  {"Naive Enqueue(ms)",20}  {"Naive Dequeue(ms)",20}  " +
                              $"{"Sched Enqueue(ms)",20}  {"Sched Dequeue(ms)",20}  {"Heapify(ms)",12}");
            Console.WriteLine($"  {new string('─', 104)}");

            var rng = new Random(99);

            foreach (int n in sizes)
            {
                ApiRequest.ResetSequence();
                ApiRequest[] pool = GenerateRequests(n, rng);

                long naiveEnq = BenchNaiveEnqueue(pool);
                long naiveDeq = BenchNaiveDequeue(pool);
                long schedEnq = BenchSchedulerEnqueue(pool);
                long schedDeq = BenchSchedulerDequeue(pool);
                long heapify  = BenchHeapify(pool);

                Console.WriteLine($"  {n,8}  {naiveEnq,20}  {naiveDeq,20}  {schedEnq,20}  {schedDeq,20}  {heapify,12}");
            }

            Console.WriteLine();
            Console.WriteLine("  Notes:");
            Console.WriteLine("  • Naive queue: List<T> append (enqueue) + Sort + dequeue from front.");
            Console.WriteLine("  • Scheduler enqueue: single-lock batch insert into 4-ary heap per tier.");
            Console.WriteLine("  • Scheduler dequeue: O(1) tier scan + O(4×log₄n) heap pop.");
            Console.WriteLine("  • Heapify: O(n) bulk-load — use on service restart from persisted queue.");
        }

        // ── Benchmark Helpers ───────────────────────────────────────────────────

        static ApiRequest[] GenerateRequests(int n, Random rng)
        {
            ApiRequest.ResetSequence();
            string[] endpoints = ["/api/auth", "/api/tasks", "/api/reports", "/api/health", "/api/payments"];
            string[] methods   = ["GET", "POST", "PUT", "DELETE"];
            var tiers = Enum.GetValues<RequestPriority>();

            return Enumerable.Range(0, n)
                .Select(_ => new ApiRequest(
                    endpoints[rng.Next(endpoints.Length)],
                    methods[rng.Next(methods.Length)],
                    tiers[rng.Next(tiers.Length)]))
                .ToArray();
        }

        static long BenchNaiveEnqueue(ApiRequest[] pool)
        {
            // Naive: unsorted List — O(1) append, but O(n log n) sort before dequeue
            var list = new List<ApiRequest>(pool.Length);
            var sw = Stopwatch.StartNew();
            foreach (ApiRequest r in pool) list.Add(r);
            sw.Stop();
            return sw.ElapsedMilliseconds;
        }

        static long BenchNaiveDequeue(ApiRequest[] pool)
        {
            var list = new List<ApiRequest>(pool);
            // Sort by priority then arrival — what a naive implementation does before draining
            var sw = Stopwatch.StartNew();
            list.Sort((a, b) =>
            {
                int t = a.Priority.CompareTo(b.Priority);
                return t != 0 ? t : a.TierScore.CompareTo(b.TierScore);
            });
            int consumed = 0;
            while (consumed < list.Count) consumed++; // simulate draining
            sw.Stop();
            return sw.ElapsedMilliseconds;
        }

        static long BenchSchedulerEnqueue(ApiRequest[] pool)
        {
            using var sched = new ApiRequestScheduler(pool.Length);
            var sw = Stopwatch.StartNew();
            sched.EnqueueBatch(pool);  // single-lock batch
            sw.Stop();
            return sw.ElapsedMilliseconds;
        }

        static long BenchSchedulerDequeue(ApiRequest[] pool)
        {
            using var sched = new ApiRequestScheduler(pool.Length);
            sched.EnqueueBatch(pool);
            var sw = Stopwatch.StartNew();
            while (sched.TryDequeue(out _)) { }
            sw.Stop();
            return sw.ElapsedMilliseconds;
        }

        static long BenchHeapify(ApiRequest[] pool)
        {
            // Bulk-load all requests into a single 4-ary heap — O(n) vs O(n log n) sequential inserts
            var sw = Stopwatch.StartNew();
            DaryHeap<ApiRequest>.Heapify(pool,
                (a, b) =>
                {
                    int t = a.Priority.CompareTo(b.Priority);
                    return t != 0 ? t : a.TierScore.CompareTo(b.TierScore);
                });
            sw.Stop();
            return sw.ElapsedMilliseconds;
        }

        static void Section(string title)
        {
            Console.WriteLine();
            Console.WriteLine(new string('═', 68));
            Console.WriteLine($"  {title}");
            Console.WriteLine(new string('═', 68));
        }

        static void Step(string description)
        {
            Console.WriteLine();
            Console.WriteLine($"  ▶ {description}");
        }
    }
}
