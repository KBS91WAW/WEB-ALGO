using SwiftCollab.Models;

namespace SwiftCollab.DataStructures
{
    /// <summary>
    /// Binary Max-Heap (Priority Queue) optimized for SwiftCollab task assignment.
    ///
    /// Why a heap instead of a plain BST?
    ///   Plain BST worst-case: O(n) insert / O(n) find-max when degenerate (sorted input).
    ///   Max-Heap guarantees:
    ///     • Peek highest-priority task : O(1)
    ///     • Insert new task            : O(log n)
    ///     • Assign (extract) top task  : O(log n)
    ///     • Update priority            : O(log n)  — via index map
    ///
    /// The heap array is 1-indexed so parent/child arithmetic stays simple:
    ///     parent(i) = i / 2
    ///     left(i)   = 2 * i
    ///     right(i)  = 2 * i + 1
    /// </summary>
    public sealed class TaskMaxHeap
    {
        // 1-indexed internal array; index 0 is unused sentinel
        private readonly List<TaskItem> _heap;

        // Maps task ID → heap index for O(log n) priority updates
        private readonly Dictionary<int, int> _indexMap;

        public int  Count     => _heap.Count - 1;   // slot 0 is unused
        public bool IsEmpty   => Count == 0;

        public TaskMaxHeap(int initialCapacity = 16)
        {
            _heap     = new List<TaskItem>(initialCapacity + 1) { null! }; // slot 0 placeholder
            _indexMap = new Dictionary<int, int>(initialCapacity);
        }

        // ── Public API ──────────────────────────────────────────────────────────

        /// <summary>Returns the highest-priority task without removing it. O(1).</summary>
        public TaskItem Peek()
        {
            if (IsEmpty) throw new InvalidOperationException("Heap is empty.");
            return _heap[1];
        }

        /// <summary>Adds a task to the heap. O(log n).</summary>
        public void Insert(TaskItem task)
        {
            ArgumentNullException.ThrowIfNull(task);
            if (_indexMap.ContainsKey(task.Id))
                throw new ArgumentException($"Task #{task.Id} is already in the queue.");

            _heap.Add(task);
            int idx = _heap.Count - 1;
            _indexMap[task.Id] = idx;
            BubbleUp(idx);
        }

        /// <summary>Removes and returns the highest-priority task. O(log n).</summary>
        public TaskItem ExtractMax()
        {
            if (IsEmpty) throw new InvalidOperationException("Heap is empty.");

            TaskItem top = _heap[1];
            _indexMap.Remove(top.Id);

            int last = Count;
            if (last == 1)
            {
                _heap.RemoveAt(1);
                return top;
            }

            // Move last element to root then sift down
            _heap[1] = _heap[last];
            _heap.RemoveAt(last);
            _indexMap[_heap[1].Id] = 1;
            SiftDown(1);

            return top;
        }

        /// <summary>
        /// Changes the priority of an existing task and restores heap order. O(log n).
        /// Critical for real-time re-prioritisation as deadlines approach.
        /// </summary>
        public void UpdatePriority(int taskId, int newPriority)
        {
            if (!_indexMap.TryGetValue(taskId, out int idx))
                throw new KeyNotFoundException($"Task #{taskId} not found in heap.");

            int oldPriority = _heap[idx].Priority;
            _heap[idx].Priority = newPriority;

            if (newPriority > oldPriority)
                BubbleUp(idx);
            else if (newPriority < oldPriority)
                SiftDown(idx);
        }

        /// <summary>Removes a specific task by ID. O(log n).</summary>
        public bool Remove(int taskId)
        {
            if (!_indexMap.TryGetValue(taskId, out int idx)) return false;

            // Temporarily boost priority to root, then extract
            int oldPriority = _heap[idx].Priority;
            _heap[idx].Priority = int.MaxValue;
            BubbleUp(idx);
            ExtractMax();

            return true;
        }

        /// <summary>Returns all tasks sorted by descending priority (non-destructive). O(n log n).</summary>
        public IReadOnlyList<TaskItem> GetSortedSnapshot()
        {
            // Clone heap state and drain a copy — does not mutate original
            var clone = new TaskMaxHeap(_heap.Count);
            for (int i = 1; i < _heap.Count; i++)
                clone.Insert(_heap[i]);

            var result = new List<TaskItem>(Count);
            while (!clone.IsEmpty)
                result.Add(clone.ExtractMax());
            return result;
        }

        // ── Private Heap Mechanics ──────────────────────────────────────────────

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

        private void Swap(int i, int j)
        {
            _indexMap[_heap[i].Id] = j;
            _indexMap[_heap[j].Id] = i;
            (_heap[i], _heap[j]) = (_heap[j], _heap[i]);
        }
    }
}
