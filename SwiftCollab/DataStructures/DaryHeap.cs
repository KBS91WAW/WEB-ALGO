namespace SwiftCollab.DataStructures
{
    /// <summary>
    /// Generic D-ary Min-Heap — the core scheduling data structure.
    ///
    /// WHY D-ARY OVER BINARY HEAP FOR API SCHEDULING?
    /// ──────────────────────────────────────────────
    /// A binary heap (d=2) is optimal for extract-heavy workloads but in API
    /// scheduling, INSERT dominates: every incoming request enqueues once and
    /// dequeues once, but high-volume endpoints produce bursts of insertions.
    ///
    /// Increasing d reduces tree height (log_d n), cutting insert comparisons:
    ///   Binary (d=2):  height = log₂(n)        — e.g., 17 levels at n=100,000
    ///   4-ary  (d=4):  height = log₄(n) = log₂(n)/2  — e.g.,  9 levels at n=100,000
    ///   8-ary  (d=8):  height = log₈(n) = log₂(n)/3  — e.g.,  6 levels at n=100,000
    ///
    /// Cache locality advantage:
    ///   All D children of a node are stored at contiguous indices [D·i+1 .. D·i+D].
    ///   For D=4, one 64-byte cache line covers a parent + all 4 children (assuming
    ///   8-byte references), eliminating the cache-miss penalty of binary heap's
    ///   scattered child access at lower tree levels.
    ///
    /// D=4 is the empirical sweet spot for mixed insert/extract API workloads:
    ///   • Extract: O(D × log_D n) comparisons — slightly more than binary but
    ///     dominated by the cache gain at scale.
    ///   • Insert:  O(log_D n) comparisons     — measurably fewer than binary.
    ///
    /// This is a MIN-HEAP: the item with the SMALLEST key is always at the root.
    /// For priority queues, pass a Comparison that returns negative when the
    /// left argument has HIGHER urgency (should come out first).
    /// </summary>
    public sealed class DaryHeap<T>
    {
        // Branching factor — 4 is optimal for most API scheduling workloads.
        // Increasing to 8 improves insert speed at the cost of slower extracts.
        private const int D = 4;

        private readonly List<T>         _items;
        private readonly Comparison<T>   _compare; // negative = left has higher priority

        public int  Count   => _items.Count;
        public bool IsEmpty => _items.Count == 0;

        public DaryHeap(int initialCapacity = 64, Comparison<T>? compare = null)
        {
            _items  = new List<T>(initialCapacity);
            // Default: use IComparable<T>
            _compare = compare ?? ((a, b) =>
                ((IComparable<T>)a!).CompareTo(b));
        }

        // ── Public API ──────────────────────────────────────────────────────────

        /// <summary>
        /// Returns the highest-priority item without removing it. O(1).
        /// This is the primary speed advantage over a sorted list or unordered queue.
        /// </summary>
        public T Peek()
        {
            if (IsEmpty) throw new InvalidOperationException("Heap is empty.");
            return _items[0];
        }

        /// <summary>
        /// Inserts an item and restores heap order. O(log_D n).
        /// For D=4 at n=100,000: ≤9 comparisons (vs ≤17 for binary heap).
        /// </summary>
        public void Push(T item)
        {
            _items.Add(item);
            BubbleUp(_items.Count - 1);
        }

        /// <summary>
        /// Removes and returns the highest-priority item. O(D × log_D n).
        /// Move-last-to-root strategy avoids shifting the entire array (O(n)).
        /// </summary>
        public T Pop()
        {
            if (IsEmpty) throw new InvalidOperationException("Heap is empty.");

            T top  = _items[0];
            int last = _items.Count - 1;

            if (last == 0)
            {
                _items.RemoveAt(0);
                return top;
            }

            // Replace root with last element; remove duplicate at tail; sift down.
            _items[0] = _items[last];
            _items.RemoveAt(last);
            SiftDown(0);
            return top;
        }

        /// <summary>
        /// Bulk-loads n items in O(n) time using Floyd's heapify algorithm.
        /// Far faster than n individual Push() calls (O(n log n)) for initial loads
        /// such as restoring a persisted request queue on service startup.
        /// </summary>
        public static DaryHeap<T> Heapify(IEnumerable<T> source, Comparison<T>? compare = null)
        {
            var items  = new List<T>(source);
            var heap   = new DaryHeap<T>(items.Count, compare);
            heap._items.AddRange(items);

            // Start from the last internal node and sift each down — O(n) total work.
            int lastInternal = (heap._items.Count - 2) / D;
            for (int i = lastInternal; i >= 0; i--)
                heap.SiftDown(i);

            return heap;
        }

        // ── Heap Mechanics ──────────────────────────────────────────────────────

        /// <summary>
        /// Moves item at idx upward until the heap property is restored.
        /// Parent index: (i - 1) / D
        /// </summary>
        private void BubbleUp(int idx)
        {
            while (idx > 0)
            {
                int parent = (idx - 1) / D;
                if (_compare(_items[idx], _items[parent]) >= 0) break; // already ordered
                Swap(idx, parent);
                idx = parent;
            }
        }

        /// <summary>
        /// Moves item at idx downward until the heap property is restored.
        /// First child of i: D*i + 1
        /// Last  child of i: D*i + D  (or array end, whichever is smaller)
        ///
        /// Key insight: iterating all D children to find the minimum costs D
        /// comparisons per level, but with D=4 the depth is halved vs binary heap,
        /// so total comparisons stay comparable while cache behaviour improves.
        /// </summary>
        private void SiftDown(int idx)
        {
            int count = _items.Count;
            while (true)
            {
                int firstChild = D * idx + 1;
                if (firstChild >= count) break; // idx is a leaf

                // Find the child with the highest priority (smallest comparison key)
                int best  = firstChild;
                int limit = Math.Min(firstChild + D, count); // exclusive upper bound

                for (int c = firstChild + 1; c < limit; c++)
                {
                    if (_compare(_items[c], _items[best]) < 0)
                        best = c;
                }

                if (_compare(_items[best], _items[idx]) >= 0) break; // heap property holds

                Swap(idx, best);
                idx = best;
            }
        }

        private void Swap(int i, int j) =>
            (_items[i], _items[j]) = (_items[j], _items[i]);
    }
}
