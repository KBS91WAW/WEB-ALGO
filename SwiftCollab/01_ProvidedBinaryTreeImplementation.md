# SwiftCollab — Provided Binary Tree Implementation Review

## Original Code

```csharp
public class Node
{
    public int Value;
    public Node Left, Right;
    public Node(int value)
    {
        Value = value;
        Left = Right = null;
    }
}
public class BinaryTree
{
    public Node Root;
    public void Insert(int value)
    {
        if (Root == null)
            Root = new Node(value);
        else
            InsertRecursive(Root, value);
    }
    private void InsertRecursive(Node current, int value)
    {
        if (value < current.Value)
        {
            if (current.Left == null)
                current.Left = new Node(value);
            else
                InsertRecursive(current.Left, value);
        }
        else
        {
            if (current.Right == null)
                current.Right = new Node(value);
            else
                InsertRecursive(current.Right, value);
        }
    }
    public void PrintInOrder(Node node)
    {
        if (node == null) return;
        PrintInOrder(node.Left);
        Console.Write(node.Value + " ");
        PrintInOrder(node.Right);
    }
}
```

---

## Issues Identified

### 1. No Balancing — O(n) Worst-Case Performance
**Severity: Critical**

The tree is a plain, unbalanced BST. When tasks are inserted in sorted or near-sorted order
(e.g., sequential task IDs, ascending priorities), the tree degenerates into a linked list.

```
Insert: 1, 2, 3, 4, 5 ...

Root → 1
        \
         2
          \
           3
            \
             4   ← depth = n, not log n
```

| Operation | Balanced Tree | Degenerate Tree |
|-----------|--------------|-----------------|
| Insert    | O(log n)     | **O(n)**        |
| Search    | O(log n)     | **O(n)**        |
| Delete    | O(log n)     | **O(n)**        |

**Fix:** Use an AVL tree or Red-Black tree that enforces the height invariant
`|height(left) − height(right)| ≤ 1` after every insert/delete via rotations.

---

### 2. Stores Only `int` — No Task Context
**Severity: Critical**

`Node.Value` is a bare `int`. A task system needs to store a full task object —
title, assignee, deadline, status, and priority — not just a priority number.
This design throws away all actionable data.

**Fix:** Replace `int Value` with a typed `TaskItem` payload. The BST key should be
`TaskItem.Id`; priority-based ordering belongs in the heap layer.

---

### 3. No Search / Delete Operations
**Severity: High**

The class exposes only `Insert` and `PrintInOrder`. There is no way to:
- Find a task by ID or priority
- Remove a completed or cancelled task
- Update a task's priority

Without `Search` and `Delete`, the data structure is write-only and cannot support
any real workflow operation.

**Fix:** Implement `Search(int id)`, `Delete(int id)`, and `UpdatePriority(int id, int newPriority)`.

---

### 4. Recursive Insert — Stack Overflow Risk at Scale
**Severity: High**

`InsertRecursive` is a recursive method with no iterative fallback. In a degenerate tree
with `n = 10,000` nodes, the call stack depth reaches 10,000 frames, which overflows the
default .NET thread stack (~1 MB / ~5,000–10,000 frames).

**Fix:** Convert to an iterative insert using an explicit loop, or guarantee tree balance
(an AVL tree's height is bounded at `1.44 × log₂(n)`, so recursion depth stays safe).

---

### 5. Duplicate Values Are Silently Accepted
**Severity: Medium**

When `value >= current.Value`, the code routes the new node to the right subtree.
This means inserting the same priority value twice creates a duplicate node — there is
no guard or exception. In a task system, duplicate task IDs corrupt retrieval logic.

**Fix:** Add an equality check and either reject duplicates or update the existing node.

```csharp
// current implementation — duplicates land in right subtree silently
else
{
    if (current.Right == null)
        current.Right = new Node(value);   // duplicate accepted
    ...
}
```

---

### 6. Public Mutable Fields — Broken Encapsulation
**Severity: Medium**

Both `Node.Left`, `Node.Right`, `Node.Value`, and `BinaryTree.Root` are `public` fields.
Any external code can rewire nodes arbitrarily, destroying structural invariants and
invalidating the BST property without the tree being aware.

```csharp
tree.Root.Right = tree.Root.Left;  // silently corrupts the tree
```

**Fix:** Make `Node` a `private sealed class` nested inside `BinaryTree`. Expose only
the public API (`Insert`, `Search`, `Delete`). Use properties with `private set` where
external read access is genuinely needed.

---

### 7. `PrintInOrder` Is the Only Output — No Structured Query
**Severity: Medium**

The only retrieval mechanism writes directly to `Console.Write`. This:
- Cannot be unit-tested (side-effectful)
- Cannot be used by any other system layer (no return value)
- Provides no way to retrieve a prioritized list programmatically

**Fix:** Replace with `IReadOnlyList<TaskItem> InOrderTraversal()` that returns a
structured collection, and separate display concerns from data logic.

---

### 8. Wrong Data Structure for Priority-Based Retrieval
**Severity: Medium**

A BST is optimised for ordered search by key. For task assignment, the dominant
operation is "give me the highest-priority pending task." A BST requires traversing to
the rightmost node — O(log n) — whereas a **Binary Max-Heap** answers this in **O(1)**
(`Peek`) and assigns (removes) the top task in O(log n) with a much smaller constant.

**Fix:** Use a Max-Heap as the primary assignment queue. Keep the AVL tree as a
secondary index for ID-based lookups and range queries.

---

### 9. No Null-Safety / Nullable Annotations
**Severity: Low**

The code targets implicit nullable semantics. `Node.Left` and `Node.Right` can be
`null` at runtime but are typed as non-nullable `Node`. In .NET 6+, enabling
`<Nullable>enable</Nullable>` and annotating `Node? Left, Right` makes nullability
explicit and eliminates entire classes of `NullReferenceException`.

---

## Summary Table

| # | Issue                                 | Severity | Impact                                   |
|---|---------------------------------------|----------|------------------------------------------|
| 1 | No balancing — O(n) degenerate case   | Critical | Platform grinds to a halt at scale       |
| 2 | Stores `int`, not `TaskItem`          | Critical | No usable task data stored               |
| 3 | No Search or Delete                   | High     | Tree is write-only; unusable in practice |
| 4 | Recursive insert — stack overflow risk| High     | Crashes under large or sorted input      |
| 5 | Silent duplicate acceptance           | Medium   | Data corruption for duplicate IDs        |
| 6 | Public mutable fields                 | Medium   | External code can corrupt invariants     |
| 7 | `PrintInOrder` only — no query API    | Medium   | Untestable; unusable by other layers     |
| 8 | BST is wrong structure for peek-max   | Medium   | Suboptimal hot-path for task assignment  |
| 9 | Missing nullable annotations          | Low      | Latent NullReferenceException risk       |

---

## Recommended Architecture (Implemented in This Project)

```
TaskManager
 ├── TaskMaxHeap   (Binary Max-Heap)
 │     • Insert          O(log n)
 │     • Peek top task   O(1)       ← replaces BST rightmost traversal
 │     • ExtractMax      O(log n)
 │     • UpdatePriority  O(log n)   ← via index map
 │
 └── AVLTaskTree   (Self-Balancing BST, keyed on Task.Id)
       • Insert / Delete  O(log n)  ← guaranteed, never degenerates
       • Search by ID     O(log n)
       • Range query      O(log n + k)
       • Find by assignee O(n)      ← full scan; acceptable for reports
```

The AVL tree eliminates issues 1, 4, 5, and 6.
The Max-Heap fixes issue 8 and makes the highest-priority task retrieval O(1).
The `TaskItem` model fixes issue 2.
Proper encapsulation and a query API fix issues 3, 6, 7, and 9.
