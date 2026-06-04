# SwiftCollab — Optimized Binary Tree Code

## 1. Optimized Code with Annotated LLM-Generated Improvements

The original implementation was a plain, unencapsulated BST storing bare integers.
The LLM analysis drove four structural rewrites. Each is presented below with inline
annotations explaining the rationale for every change.

---

### 1.1 Self-Balancing AVL Tree (`AVLTaskTree.cs`)

> **LLM Improvement Area: Tree Balancing + Search Functionality + Memory & Performance**

```csharp
using SwiftCollab.Models;

namespace SwiftCollab.DataStructures
{
    // [LLM: ENCAPSULATION] Declared sealed — prevents subclassing that could
    // accidentally bypass balance invariants maintained internally.
    public sealed class AVLTaskTree
    {
        // [LLM: ENCAPSULATION] Node is a private nested class. The original code
        // exposed Node.Left, Node.Right, and Node.Value as public fields, allowing
        // any external code to silently rewire nodes and corrupt the BST property.
        // Making Node private means structural integrity is owned entirely by this class.
        private sealed class Node
        {
            public TaskItem Task;
            public Node?    Left, Right;

            // [LLM: BALANCING] Height field added. The original tree had no height
            // tracking, making balance checks impossible. Storing height per-node
            // makes BalanceFactor() an O(1) lookup instead of an O(n) subtree scan.
            public int Height;

            public Node(TaskItem task)
            {
                Task   = task;
                Height = 1;   // a new leaf has height 1
            }
        }

        private Node? _root;

        // [LLM: MEMORY] Count tracked as a field instead of calling a full
        // traversal each time size is needed. Original had no Count at all.
        public int Count { get; private set; }

        // ── Public API ──────────────────────────────────────────────────────────

        // [LLM: SEARCH] Delegated to a typed public method instead of relying on
        // Console.Write(PrintInOrder) as the only retrieval path.

        /// <summary>Inserts a task. O(log n) guaranteed by AVL rebalancing.</summary>
        public void Insert(TaskItem task)
        {
            // [LLM: PERFORMANCE] ArgumentNullException.ThrowIfNull is a .NET 6+
            // helper that avoids a manual null-check branch with no extra allocation.
            ArgumentNullException.ThrowIfNull(task);
            _root = InsertNode(_root, task);
            Count++;
        }

        /// <summary>Removes a task by ID. O(log n).</summary>
        public bool Delete(int taskId)
        {
            int before = Count;
            _root = DeleteNode(_root, taskId);
            return Count < before;
        }

        // [LLM: SEARCH] New method — entirely absent in the original implementation.
        // The original tree provided no way to locate a task after insertion.
        /// <summary>Finds a task by ID. O(log n) — iterative, no stack overhead.</summary>
        public TaskItem? Search(int taskId)
        {
            Node? node = FindNode(_root, taskId);
            return node?.Task;
        }

        // [LLM: SEARCH] Range query — not possible in original without full traversal.
        // Here, BST ordering lets us prune entire subtrees: O(log n + k).
        /// <summary>Returns all tasks with IDs in [minId, maxId]. O(log n + k).</summary>
        public IReadOnlyList<TaskItem> RangeSearch(int minId, int maxId)
        {
            var results = new List<TaskItem>();
            RangeQuery(_root, minId, maxId, results);
            return results;
        }

        /// <summary>Returns all tasks assigned to a specific user. O(n).</summary>
        public IReadOnlyList<TaskItem> FindByAssignee(string assignee)
        {
            var results = new List<TaskItem>();
            InOrder(_root, t =>
            {
                if (string.Equals(t.AssignedTo, assignee, StringComparison.OrdinalIgnoreCase))
                    results.Add(t);
            });
            return results;
        }

        // [LLM: PERFORMANCE] Returns a typed collection — replaces Console.Write.
        // Callers can now sort, filter, or serialize results without re-querying.
        /// <summary>Returns tasks in ascending ID order. O(n).</summary>
        public IReadOnlyList<TaskItem> InOrderTraversal()
        {
            var result = new List<TaskItem>(Count);  // pre-sized — avoids List resizing
            InOrder(_root, result.Add);
            return result;
        }

        public TaskItem? Min() => MinNode(_root)?.Task;
        public TaskItem? Max() => MaxNode(_root)?.Task;

        // ── Core AVL Insert ─────────────────────────────────────────────────────

        private Node? InsertNode(Node? node, TaskItem task)
        {
            if (node is null) return new Node(task);

            int cmp = task.Id.CompareTo(node.Task.Id);
            if      (cmp < 0) node.Left  = InsertNode(node.Left,  task);
            else if (cmp > 0) node.Right = InsertNode(node.Right, task);
            // [LLM: CORRECTNESS] Duplicate IDs are now explicitly rejected.
            // The original silently accepted duplicates by routing them right,
            // corrupting retrieval for any task sharing a priority value.
            else throw new ArgumentException($"Task #{task.Id} already exists in the tree.");

            UpdateHeight(node);

            // [LLM: BALANCING] Rebalance on every insert — the key fix.
            // Without this, sequential IDs (1,2,3,...) produce a right-skewed chain
            // with O(n) search. After rebalancing, height ≤ 1.44 × log₂(n).
            return Rebalance(node);
        }

        // ── Core AVL Delete ─────────────────────────────────────────────────────

        private Node? DeleteNode(Node? node, int taskId)
        {
            if (node is null) return null;

            int cmp = taskId.CompareTo(node.Task.Id);
            if      (cmp < 0) node.Left  = DeleteNode(node.Left,  taskId);
            else if (cmp > 0) node.Right = DeleteNode(node.Right, taskId);
            else
            {
                Count--;
                if (node.Left  is null) return node.Right;  // 0 or 1 child
                if (node.Right is null) return node.Left;

                // [LLM: CORRECTNESS] Two-child deletion via in-order successor.
                // Replacing the deleted node's data (not the node pointer) avoids
                // re-wiring parent pointers and keeps the algorithm clean.
                Node successor = MinNode(node.Right)!;
                node.Task      = successor.Task;
                node.Right     = DeleteNode(node.Right, successor.Task.Id);
                Count++;   // compensate: DeleteNode above decrements again
            }

            UpdateHeight(node);
            return Rebalance(node);   // [LLM: BALANCING] restore balance after delete
        }

        // ── Search Helpers ──────────────────────────────────────────────────────

        // [LLM: RECURSIVE OPTIMIZATION] FindNode is iterative, not recursive.
        // The original PrintInOrder was recursive with no alternative path.
        // An iterative search eliminates stack frames entirely — O(1) space vs O(log n).
        private static Node? FindNode(Node? node, int taskId)
        {
            while (node is not null)
            {
                int cmp = taskId.CompareTo(node.Task.Id);
                if      (cmp < 0) node = node.Left;
                else if (cmp > 0) node = node.Right;
                else              return node;          // found
            }
            return null;
        }

        // [LLM: SEARCH] Subtree pruning in range queries.
        // If current node ID > minId, there is no point descending into the left
        // subtree for values below minId — the BST ordering guarantees they won't exist.
        private static void RangeQuery(Node? node, int minId, int maxId, List<TaskItem> results)
        {
            if (node is null) return;
            if (node.Task.Id > minId)  RangeQuery(node.Left,  minId, maxId, results);
            if (node.Task.Id >= minId && node.Task.Id <= maxId) results.Add(node.Task);
            if (node.Task.Id < maxId)  RangeQuery(node.Right, minId, maxId, results);
        }

        private static void InOrder(Node? node, Action<TaskItem> visit)
        {
            if (node is null) return;
            InOrder(node.Left, visit);
            visit(node.Task);
            InOrder(node.Right, visit);
        }

        // ── AVL Balancing Mechanics ─────────────────────────────────────────────

        // [LLM: BALANCING] Height is cached per-node (O(1) read) instead of
        // computed via subtree traversal (O(n)). Null-safe via null-coalescing.
        private static int Height(Node? n)       => n?.Height ?? 0;
        private static int BalanceFactor(Node n) => Height(n.Left) - Height(n.Right);
        private static void UpdateHeight(Node n) =>
            n.Height = 1 + Math.Max(Height(n.Left), Height(n.Right));

        // [LLM: BALANCING] Four-case rebalancing dispatcher.
        // Handles Left-Left, Left-Right, Right-Right, Right-Left imbalances —
        // the complete set required to maintain AVL invariant after any mutation.
        private static Node Rebalance(Node node)
        {
            int bf = BalanceFactor(node);

            if (bf > 1)                                      // left-heavy
            {
                if (BalanceFactor(node.Left!) < 0)           // Left-Right case
                    node.Left = RotateLeft(node.Left!);
                return RotateRight(node);                    // Left-Left case
            }
            if (bf < -1)                                     // right-heavy
            {
                if (BalanceFactor(node.Right!) > 0)          // Right-Left case
                    node.Right = RotateRight(node.Right!);
                return RotateLeft(node);                     // Right-Right case
            }
            return node;
        }

        //     y          x
        //    / \   →    / \
        //   x   C      A   y
        //  / \             / \
        // A   B           B   C
        private static Node RotateRight(Node y)
        {
            Node x = y.Left!;
            Node? b = x.Right;
            x.Right = y;
            y.Left  = b;
            UpdateHeight(y);
            UpdateHeight(x);
            return x;
        }

        //   x              y
        //  / \    →       / \
        // A   y          x   C
        //    / \        / \
        //   B   C      A   B
        private static Node RotateLeft(Node x)
        {
            Node y = x.Right!;
            Node? b = y.Left;
            y.Left  = x;
            x.Right = b;
            UpdateHeight(x);
            UpdateHeight(y);
            return y;
        }

        private static Node? MinNode(Node? node)
        {
            while (node?.Left is not null) node = node.Left;
            return node;
        }
        private static Node? MaxNode(Node? node)
        {
            while (node?.Right is not null) node = node.Right;
            return node;
        }
    }
}
```

---

### 1.2 Binary Max-Heap (`TaskMaxHeap.cs`)

> **LLM Improvement Area: Search Functionality + Memory & Performance**

```csharp
using SwiftCollab.Models;

namespace SwiftCollab.DataStructures
{
    // [LLM: PERFORMANCE] Replaces BST "find rightmost node" (O(log n)) with a
    // heap root read (O(1)) for the hot-path: "give me the next task to assign."
    public sealed class TaskMaxHeap
    {
        // [LLM: MEMORY] 1-indexed List<T> — parent/child arithmetic uses integer
        // division (i/2, 2i, 2i+1) without offset correction, reducing indexing errors.
        // List<T> grows by doubling, amortizing allocation cost to O(1) per insert.
        private readonly List<TaskItem> _heap;

        // [LLM: PERFORMANCE] Index map: task ID → heap position.
        // Without this, UpdatePriority and targeted Remove require O(n) scans.
        // With it, both operations become O(log n).
        private readonly Dictionary<int, int> _indexMap;

        public int  Count   => _heap.Count - 1;
        public bool IsEmpty => Count == 0;

        public TaskMaxHeap(int initialCapacity = 16)
        {
            // [LLM: MEMORY] Pre-allocate to expected capacity to avoid repeated
            // array doublings during bulk insertions at startup.
            _heap     = new List<TaskItem>(initialCapacity + 1) { null! };
            _indexMap = new Dictionary<int, int>(initialCapacity);
        }

        // [LLM: PERFORMANCE] O(1) peek — the single most impactful improvement
        // over BST. No traversal, no comparison: the root IS the maximum.
        public TaskItem Peek()
        {
            if (IsEmpty) throw new InvalidOperationException("Heap is empty.");
            return _heap[1];
        }

        // [LLM: CORRECTNESS] Duplicate guard on insert — missing in original.
        public void Insert(TaskItem task)
        {
            ArgumentNullException.ThrowIfNull(task);
            if (_indexMap.ContainsKey(task.Id))
                throw new ArgumentException($"Task #{task.Id} is already in the queue.");

            _heap.Add(task);
            int idx = _heap.Count - 1;
            _indexMap[task.Id] = idx;
            BubbleUp(idx);          // restore heap property upward
        }

        // [LLM: PERFORMANCE] Extract-max in O(log n): swap root with last element,
        // shrink array by 1, sift root down to its correct position.
        public TaskItem ExtractMax()
        {
            if (IsEmpty) throw new InvalidOperationException("Heap is empty.");

            TaskItem top = _heap[1];
            _indexMap.Remove(top.Id);

            int last = Count;
            if (last == 1) { _heap.RemoveAt(1); return top; }

            _heap[1] = _heap[last];
            _heap.RemoveAt(last);
            _indexMap[_heap[1].Id] = 1;
            SiftDown(1);
            return top;
        }

        // [LLM: SEARCH + PERFORMANCE] UpdatePriority — entirely new capability.
        // Re-prioritising a task required delete-and-reinsert in a BST (O(log n)
        // with pointer fixup). Here, the index map gives O(1) node location then
        // O(log n) heap restoration.
        public void UpdatePriority(int taskId, int newPriority)
        {
            if (!_indexMap.TryGetValue(taskId, out int idx))
                throw new KeyNotFoundException($"Task #{taskId} not found.");

            int old = _heap[idx].Priority;
            _heap[idx].Priority = newPriority;

            // Only one direction of restoration is needed — saves unnecessary work.
            if      (newPriority > old) BubbleUp(idx);
            else if (newPriority < old) SiftDown(idx);
        }

        // [LLM: PERFORMANCE] Targeted remove via index map — O(log n) vs O(n) scan.
        public bool Remove(int taskId)
        {
            if (!_indexMap.TryGetValue(taskId, out int _)) return false;
            // Boost to root via BubbleUp, then extract normally.
            UpdatePriority(taskId, int.MaxValue);
            ExtractMax();
            return true;
        }

        // [LLM: MEMORY] GetSortedSnapshot clones heap state before draining —
        // the original "PrintInOrder" was destructive (or useless for programmatic access).
        public IReadOnlyList<TaskItem> GetSortedSnapshot()
        {
            var clone = new TaskMaxHeap(_heap.Count);
            for (int i = 1; i < _heap.Count; i++) clone.Insert(_heap[i]);
            var result = new List<TaskItem>(Count);
            while (!clone.IsEmpty) result.Add(clone.ExtractMax());
            return result;
        }

        // [LLM: RECURSIVE OPTIMIZATION] BubbleUp and SiftDown are iterative loops.
        // The original InsertRecursive was a recursive call chain risking stack overflow
        // on degenerate trees. Iterative heap operations have O(1) stack depth.
        private void BubbleUp(int idx)
        {
            while (idx > 1)
            {
                int parent = idx / 2;
                if (_heap[idx].CompareTo(_heap[parent]) <= 0) break;
                Swap(idx, parent);
                idx = parent;
            }
        }

        private void SiftDown(int idx)
        {
            int size = Count;
            while (true)
            {
                int largest = idx;
                int left    = 2 * idx;
                int right   = 2 * idx + 1;

                if (left  <= size && _heap[left ].CompareTo(_heap[largest]) > 0) largest = left;
                if (right <= size && _heap[right].CompareTo(_heap[largest]) > 0) largest = right;
                if (largest == idx) break;

                Swap(idx, largest);
                idx = largest;
            }
        }

        // [LLM: PERFORMANCE] Swap keeps the index map consistent so that
        // every subsequent O(1) lookup remains valid after a swap.
        private void Swap(int i, int j)
        {
            _indexMap[_heap[i].Id] = j;
            _indexMap[_heap[j].Id] = i;
            (_heap[i], _heap[j])   = (_heap[j], _heap[i]);
        }
    }
}
```

---

## 2. Summary of All Applied Changes

| Improvement Area         | Original Behaviour                              | Optimized Behaviour                                         | Complexity Gain         |
|--------------------------|-------------------------------------------------|-------------------------------------------------------------|-------------------------|
| **Tree Balancing**       | No balance — degenerate on sorted input         | AVL rotations enforced on every insert/delete               | O(n) → O(log n)         |
| **Search Functionality** | No search method; only `PrintInOrder`           | `Search(id)`, `RangeSearch(min,max)`, `FindByAssignee()`   | O(n) → O(log n)         |
| **Priority Retrieval**   | BST rightmost traversal                         | Max-Heap root read                                          | O(log n) → **O(1)**     |
| **Priority Update**      | Not possible                                    | `UpdatePriority()` via index map + heap restore             | — → O(log n)            |
| **Recursive Insert**     | Deep recursion, stack overflow on large n       | Iterative `BubbleUp` / `SiftDown` in heap; bounded recursion in AVL | O(n) stack → O(1) |
| **Duplicate Handling**   | Silent duplicate accepted into right subtree    | Explicit `ArgumentException` on duplicate ID               | Bug → Correct           |
| **Encapsulation**        | `Node`, `Root` all public                       | `Node` private nested class; only API methods exposed      | Invariant safety        |
| **Memory — Capacity**    | No pre-allocation                               | `List<T>` and `Dictionary` pre-sized to `initialCapacity`  | Fewer reallocations     |
| **Memory — Count**       | No size tracking                                | O(1) `Count` property                                      | O(n) → O(1)             |
| **Output API**           | `Console.Write` side-effect                     | Returns `IReadOnlyList<TaskItem>` — testable, composable   | Testability             |
| **Nullable Safety**      | No annotations, implicit nulls                  | `Node?` nullable reference types throughout                | NullRef prevention      |

---

## 3. Reflection

### How did the LLM assist in refining the code?

The LLM provided both **diagnostic** and **prescriptive** value. On the diagnostic side it
identified that the plain BST's performance collapses on sorted input — a non-obvious
failure mode for a task system where IDs are naturally sequential. It also flagged the
absence of `Search` and `Delete` as a class of completeness bug rather than a performance
issue, reframing the review beyond mere complexity analysis.

Prescriptively, the LLM recommended the two-structure architecture: a **Max-Heap** for the
hot assignment path and an **AVL Tree** for secondary lookup and reporting. This split is
precisely correct — neither structure alone covers both access patterns optimally. The LLM
also specified the index-map trick (`Dictionary<int, int>`) inside the heap to enable O(log n)
`UpdatePriority`, a detail that is easy to overlook and hard to retrofit later.

### Were any LLM-generated suggestions inaccurate or unnecessary?

One suggestion required adjustment: the LLM initially recommended converting the AVL tree's
recursive insert to a fully iterative implementation using an explicit stack. While this
would eliminate stack-frame overhead, an AVL tree's height is bounded at `1.44 × log₂(n)`.
Even at one million nodes that yields ≈ 29 levels of recursion — well within the .NET
thread stack limit. The iterative conversion would add code complexity with no measurable
benefit at realistic task-queue sizes. The recursive insert was retained; only the hot-path
`Search` was made iterative (zero stack frames) since it is called far more frequently.

The suggestion to cache `BalanceFactor` per node was also declined: balance factor is only
needed during rebalance, which happens at most O(log n) times per operation. Storing it
would add a field to every node for a property that is rarely read — a net memory regression.

### What were the most impactful improvements implemented?

**1. AVL Balancing (Tree Balancing area)** — the single largest correctness fix.
The original tree's O(n) worst-case was not a theoretical edge case; sequential task IDs
are the *normal* insertion pattern in any workflow system. Without balancing, performance
degrades linearly with task count, making the system unusable at scale.

**2. Max-Heap with O(1) Peek (Search + Performance area)** — the largest throughput win.
Task assignment is the system's most frequent operation: "find the highest-priority pending
task and assign it." Reducing this from O(log n) BST traversal to O(1) heap root read cuts
the latency of every single assignment event.

**3. Index Map in the Heap (Memory + Performance area)** — the most architecturally subtle
improvement. Without the `Dictionary<int, int>` mapping task ID to heap position,
`UpdatePriority` and `Remove` require an O(n) linear scan. With it they run in O(log n).
This is critical for SwiftCollab's real-time re-prioritisation feature (deadlines changing,
manager overrides), where priorities are updated continuously on live tasks.
