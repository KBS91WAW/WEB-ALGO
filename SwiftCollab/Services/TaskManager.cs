using SwiftCollab.DataStructures;
using SwiftCollab.Models;

namespace SwiftCollab.Services
{
    /// <summary>
    /// Orchestrates the two optimized data structures for SwiftCollab task management.
    ///
    /// Dual-structure design:
    ///   TaskMaxHeap   — primary assignment queue; O(1) peek, O(log n) insert/extract/update
    ///   AVLTaskTree   — secondary search index;   O(log n) find/delete by ID, range queries
    ///
    /// Both structures are kept in sync on every mutating operation so each
    /// can be queried independently without stale data.
    /// </summary>
    public sealed class TaskManager
    {
        private readonly TaskMaxHeap  _heap;
        private readonly AVLTaskTree  _tree;
        private          int          _nextId = 1;

        public int PendingCount   => _heap.Count;
        public int TotalTracked   => _tree.Count;

        public TaskManager(int expectedCapacity = 64)
        {
            _heap = new TaskMaxHeap(expectedCapacity);
            _tree = new AVLTaskTree();
        }

        // ── Task Lifecycle ──────────────────────────────────────────────────────

        /// <summary>
        /// Creates, registers, and enqueues a new task.
        /// Returns the newly created task so callers can inspect the assigned ID.
        /// Insert: O(log n) heap + O(log n) AVL = O(log n).
        /// </summary>
        public TaskItem AddTask(string title, int priority, DateTime deadline, string assignedTo = "Unassigned")
        {
            var task = new TaskItem(_nextId++, title, priority, deadline, assignedTo);
            _heap.Insert(task);
            _tree.Insert(task);
            return task;
        }

        /// <summary>
        /// Assigns the highest-priority pending task to the specified team member.
        /// Peek: O(1) — heap root is always the top task.
        /// Status update + AVL sync: O(log n).
        /// </summary>
        public TaskItem? AssignNextTask(string assignee)
        {
            if (_heap.IsEmpty) return null;

            TaskItem task = _heap.ExtractMax();   // O(log n)
            task.AssignedTo = assignee;
            task.Status     = Models.TaskStatus.InProgress;

            // Keep AVL tree in sync — update the same object reference in-place.
            // The AVL tree stores the same TaskItem reference, so mutating the
            // object above already updates the tree's view. No re-insert needed.
            return task;
        }

        /// <summary>
        /// Completes a task: marks it done and removes it from both structures.
        /// O(log n) heap remove + O(log n) AVL delete.
        /// </summary>
        public bool CompleteTask(int taskId)
        {
            TaskItem? task = _tree.Search(taskId);    // O(log n)
            if (task is null) return false;

            task.Status = Models.TaskStatus.Completed;
            _heap.Remove(taskId);   // no-op if already extracted via AssignNextTask
            _tree.Delete(taskId);   // O(log n)
            return true;
        }

        /// <summary>
        /// Cancels a task, removing it from active processing.
        /// O(log n) heap remove + O(log n) AVL delete.
        /// </summary>
        public bool CancelTask(int taskId)
        {
            TaskItem? task = _tree.Search(taskId);
            if (task is null) return false;

            task.Status = Models.TaskStatus.Cancelled;
            _heap.Remove(taskId);
            _tree.Delete(taskId);
            return true;
        }

        // ── Priority Management ─────────────────────────────────────────────────

        /// <summary>
        /// Re-prioritises a task without removing and reinserting it.
        /// Uses the heap's index map for O(log n) targeted update.
        /// </summary>
        public bool UpdatePriority(int taskId, int newPriority)
        {
            TaskItem? task = _tree.Search(taskId);    // O(log n)
            if (task is null) return false;

            _heap.UpdatePriority(taskId, newPriority); // O(log n) — restores heap order
            // task.Priority is mutated inside UpdatePriority; AVL key (Id) is unchanged,
            // so no AVL rebalance is needed.
            return true;
        }

        // ── Queries ─────────────────────────────────────────────────────────────

        /// <summary>Returns the next task to be assigned without consuming it. O(1).</summary>
        public TaskItem? PeekNextTask() => _heap.IsEmpty ? null : _heap.Peek();

        /// <summary>Finds a task by its unique ID. O(log n) AVL search.</summary>
        public TaskItem? FindById(int taskId) => _tree.Search(taskId);

        /// <summary>Returns all tasks assigned to a specific team member. O(n).</summary>
        public IReadOnlyList<TaskItem> GetTasksByAssignee(string assignee) =>
            _tree.FindByAssignee(assignee);

        /// <summary>
        /// Returns tasks whose IDs fall within [minId, maxId].
        /// Useful for paginated dashboards. O(log n + k).
        /// </summary>
        public IReadOnlyList<TaskItem> GetTasksInRange(int minId, int maxId) =>
            _tree.RangeSearch(minId, maxId);

        /// <summary>
        /// Returns all pending tasks sorted by descending priority.
        /// Non-destructive snapshot of the heap. O(n log n).
        /// </summary>
        public IReadOnlyList<TaskItem> GetPendingByPriority() =>
            _heap.GetSortedSnapshot();

        /// <summary>Returns all tracked tasks in ascending ID order. O(n).</summary>
        public IReadOnlyList<TaskItem> GetAllTasksById() =>
            _tree.InOrderTraversal();

        // ── Diagnostics ─────────────────────────────────────────────────────────

        public void PrintDashboard()
        {
            Console.WriteLine();
            Console.WriteLine("╔══════════════════════════════════════════════════════════════╗");
            Console.WriteLine("║              SwiftCollab — Task Dashboard                    ║");
            Console.WriteLine("╠══════════════════════════════════════════════════════════════╣");
            Console.WriteLine($"║  Pending in queue : {PendingCount,-5}  Total tracked : {TotalTracked,-5}          ║");

            TaskItem? next = PeekNextTask();
            if (next is not null)
                Console.WriteLine($"║  Next to assign   : #{next.Id:D4} \"{next.Title}\" (P={next.Priority})");

            Console.WriteLine("╚══════════════════════════════════════════════════════════════╝");

            IReadOnlyList<TaskItem> sorted = GetPendingByPriority();
            if (sorted.Count == 0) { Console.WriteLine("  (no pending tasks)"); return; }

            Console.WriteLine($"\n  {"#",-6} {"Title",-28} {"Pri",3}  {"Deadline",-12} {"Assignee",-18} Status");
            Console.WriteLine($"  {new string('─', 80)}");
            foreach (TaskItem t in sorted)
                Console.WriteLine($"  #{t.Id:D4}  {Truncate(t.Title, 26),-28} {t.Priority,3}  {t.Deadline:yyyy-MM-dd}  {Truncate(t.AssignedTo, 16),-18} {t.Status}");
        }

        private static string Truncate(string s, int max) =>
            s.Length <= max ? s : s[..(max - 1)] + "…";
    }
}
