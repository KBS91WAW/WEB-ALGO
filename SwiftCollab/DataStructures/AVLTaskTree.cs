using SwiftCollab.Models;

namespace SwiftCollab.DataStructures
{
    /// <summary>
    /// Self-balancing AVL Tree keyed on TaskItem.Id.
    ///
    /// Why AVL over a plain BST?
    ///   A plain BST degrades to O(n) on sorted/near-sorted insertions (common when
    ///   tasks are created with sequential IDs). The AVL tree enforces a height
    ///   invariant: |height(left) - height(right)| ≤ 1, guaranteeing O(log n) for
    ///   insert, delete, and search regardless of insertion order.
    ///
    /// Complexity summary:
    ///   Insert / Delete / Search by ID : O(log n)
    ///   Range query (ID range)         : O(log n + k)  where k = result size
    ///   In-order traversal (sorted)    : O(n)
    /// </summary>
    public sealed class AVLTaskTree
    {
        private sealed class Node
        {
            public TaskItem Task;
            public Node?    Left, Right;
            public int      Height;

            public Node(TaskItem task)
            {
                Task   = task;
                Height = 1;
            }
        }

        private Node? _root;
        public  int   Count { get; private set; }

        // ── Public API ──────────────────────────────────────────────────────────

        /// <summary>Inserts a task. O(log n).</summary>
        public void Insert(TaskItem task)
        {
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

        /// <summary>Finds a task by ID. O(log n).</summary>
        public TaskItem? Search(int taskId)
        {
            Node? node = FindNode(_root, taskId);
            return node?.Task;
        }

        /// <summary>Returns all tasks whose IDs fall within [minId, maxId]. O(log n + k).</summary>
        public IReadOnlyList<TaskItem> RangeSearch(int minId, int maxId)
        {
            var results = new List<TaskItem>();
            RangeQuery(_root, minId, maxId, results);
            return results;
        }

        /// <summary>
        /// Returns all tasks assigned to a specific user.
        /// Full traversal O(n) — acceptable for reporting; hot-path uses the heap.
        /// </summary>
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

        /// <summary>Returns tasks in ascending ID order. O(n).</summary>
        public IReadOnlyList<TaskItem> InOrderTraversal()
        {
            var result = new List<TaskItem>(Count);
            InOrder(_root, result.Add);
            return result;
        }

        /// <summary>Returns the minimum-ID task. O(log n).</summary>
        public TaskItem? Min() => MinNode(_root)?.Task;

        /// <summary>Returns the maximum-ID task. O(log n).</summary>
        public TaskItem? Max() => MaxNode(_root)?.Task;

        // ── Core AVL Operations ─────────────────────────────────────────────────

        private Node? InsertNode(Node? node, TaskItem task)
        {
            if (node is null) return new Node(task);

            int cmp = task.Id.CompareTo(node.Task.Id);
            if      (cmp < 0) node.Left  = InsertNode(node.Left,  task);
            else if (cmp > 0) node.Right = InsertNode(node.Right, task);
            else throw new ArgumentException($"Task #{task.Id} already exists in the tree.");

            UpdateHeight(node);
            return Rebalance(node);
        }

        private Node? DeleteNode(Node? node, int taskId)
        {
            if (node is null) return null;

            int cmp = taskId.CompareTo(node.Task.Id);
            if (cmp < 0)
            {
                node.Left  = DeleteNode(node.Left,  taskId);
            }
            else if (cmp > 0)
            {
                node.Right = DeleteNode(node.Right, taskId);
            }
            else
            {
                Count--;
                // Node found — handle three cases
                if (node.Left  is null) return node.Right;
                if (node.Right is null) return node.Left;

                // Two children: replace with in-order successor (smallest in right subtree)
                Node successor = MinNode(node.Right)!;
                node.Task      = successor.Task;
                node.Right     = DeleteNode(node.Right, successor.Task.Id);
                Count++;   // DeleteNode decrements; we must compensate for the successor removal
            }

            UpdateHeight(node);
            return Rebalance(node);
        }

        private static Node? FindNode(Node? node, int taskId)
        {
            while (node is not null)
            {
                int cmp = taskId.CompareTo(node.Task.Id);
                if      (cmp < 0) node = node.Left;
                else if (cmp > 0) node = node.Right;
                else              return node;
            }
            return null;
        }

        private static void RangeQuery(Node? node, int minId, int maxId, List<TaskItem> results)
        {
            if (node is null) return;

            // Prune left subtree if current node's ID is already ≤ min
            if (node.Task.Id > minId)
                RangeQuery(node.Left, minId, maxId, results);

            if (node.Task.Id >= minId && node.Task.Id <= maxId)
                results.Add(node.Task);

            // Prune right subtree if current node's ID is already ≥ max
            if (node.Task.Id < maxId)
                RangeQuery(node.Right, minId, maxId, results);
        }

        private static void InOrder(Node? node, Action<TaskItem> visit)
        {
            if (node is null) return;
            InOrder(node.Left,  visit);
            visit(node.Task);
            InOrder(node.Right, visit);
        }

        // ── AVL Height & Balance Helpers ────────────────────────────────────────

        private static int Height(Node? n)      => n?.Height ?? 0;
        private static int BalanceFactor(Node n) => Height(n.Left) - Height(n.Right);

        private static void UpdateHeight(Node n) =>
            n.Height = 1 + Math.Max(Height(n.Left), Height(n.Right));

        private static Node Rebalance(Node node)
        {
            int bf = BalanceFactor(node);

            // Left-heavy
            if (bf > 1)
            {
                if (BalanceFactor(node.Left!) < 0)       // Left-Right case
                    node.Left = RotateLeft(node.Left!);
                return RotateRight(node);                 // Left-Left case
            }

            // Right-heavy
            if (bf < -1)
            {
                if (BalanceFactor(node.Right!) > 0)      // Right-Left case
                    node.Right = RotateRight(node.Right!);
                return RotateLeft(node);                  // Right-Right case
            }

            return node;
        }

        /// <summary>
        ///     y                x
        ///    / \              / \
        ///   x   C    →      A   y
        ///  / \                 / \
        /// A   B               B   C
        /// </summary>
        private static Node RotateRight(Node y)
        {
            Node x  = y.Left!;
            Node? b = x.Right;

            x.Right = y;
            y.Left  = b;

            UpdateHeight(y);
            UpdateHeight(x);
            return x;
        }

        /// <summary>
        ///   x                  y
        ///  / \                / \
        /// A   y      →       x   C
        ///    / \            / \
        ///   B   C          A   B
        /// </summary>
        private static Node RotateLeft(Node x)
        {
            Node y  = x.Right!;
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
