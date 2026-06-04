# 06 — Analysis of the Provided Sorting Algorithm

## Original Code

```csharp
using System;

public class Sorting
{
    public static void BubbleSort(int[] arr)
    {
        for (int i = 0; i < arr.Length - 1; i++)
        {
            for (int j = 0; j < arr.Length - i - 1; j++)
            {
                if (arr[j] > arr[j + 1])
                {
                    int temp = arr[j];
                    arr[j] = arr[j + 1];
                    arr[j + 1] = temp;
                }
            }
        }
    }

    public static void PrintArray(int[] arr)
    {
        foreach (var item in arr)
        {
            Console.Write(item + " ");
        }
        Console.WriteLine();
    }

    public static void Main()
    {
        int[] dataset = { 50, 20, 40, 10, 30 };
        Console.WriteLine("Before Sorting:");
        PrintArray(dataset);
        BubbleSort(dataset);
        Console.WriteLine("After Sorting:");
        PrintArray(dataset);
    }
}
```

---

## Algorithm Identified: Bubble Sort

Bubble Sort repeatedly steps through the array, compares each adjacent pair, and swaps
them if they are out of order. After each full pass, the largest unsorted element
"bubbles up" to its correct position at the end of the unsorted region.

### How the inner loop executes on `{ 50, 20, 40, 10, 30 }`:

```
Pass 1 (i=0): compares indices 0-3
  [50,20] → swap → [20,50,40,10,30]
  [50,40] → swap → [20,40,50,10,30]
  [50,10] → swap → [20,40,10,50,30]
  [50,30] → swap → [20,40,10,30,50]  ← 50 settled

Pass 2 (i=1): compares indices 0-2
  [20,40] → ok
  [40,10] → swap → [20,10,40,30,50]
  [40,30] → swap → [20,10,30,40,50]  ← 40 settled

Pass 3 (i=2): compares indices 0-1
  [20,10] → swap → [10,20,30,40,50]
  [20,30] → ok                        ← 30 settled

Pass 4 (i=3): compares index 0
  [10,20] → ok                        ← done

Result: [10, 20, 30, 40, 50]
```

Total comparisons: 4 + 3 + 2 + 1 = **10** = n(n-1)/2 for n=5.

---

## Complexity Analysis

### Time Complexity

| Case         | Comparisons           | Swaps                | Big-O     |
|--------------|-----------------------|----------------------|-----------|
| Best case    | n(n-1)/2 (no swaps)   | 0                    | **O(n²)** |
| Average case | n(n-1)/2              | ~n²/4                | **O(n²)** |
| Worst case   | n(n-1)/2              | n(n-1)/2             | **O(n²)** |

> **Note:** The implementation shown does not have an early-exit flag. Even if the array
> is already sorted (best case), the outer loop still runs n−1 times and the inner loop
> still performs all n(n−1)/2 comparisons. The best case is O(n²) — not O(n).

### Space Complexity

| Resource      | Usage              |
|---------------|--------------------|
| Extra memory  | O(1) — in-place    |
| Stack frames  | O(1) — no recursion|

The O(1) space is the only advantage Bubble Sort holds over alternatives. It is an
in-place, comparison-based sort with no auxiliary array.

---

## Issues Identified

### 1. O(n²) Time Complexity — Unusable at Scale
**Severity: Critical**

For a reporting dashboard processing large datasets, the quadratic growth makes
Bubble Sort impractical. The comparison count grows with the square of the input size:

| Dataset size (n) | Bubble Sort comparisons | Merge/Heap Sort comparisons |
|------------------|-------------------------|-----------------------------|
| 1,000            | 499,500                 | ~10,000                     |
| 10,000           | 49,995,000              | ~133,000                    |
| 100,000          | 4,999,950,000           | ~1,700,000                  |
| 1,000,000        | ~500,000,000,000        | ~20,000,000                 |

At n = 1,000,000 (realistic for a reporting system), Bubble Sort performs 25,000× more
comparisons than Merge Sort. On a modern CPU executing ~10⁹ comparisons per second,
Bubble Sort takes ~500 seconds; Merge Sort takes ~0.02 seconds.

**Fix:** Replace with Merge Sort (O(n log n) guaranteed), Heap Sort (O(n log n), O(1) space),
or Introsort (O(n log n) average, used by .NET's `Array.Sort`).

---

### 2. No Early-Exit Optimisation — Best Case Remains O(n²)
**Severity: High**

The standard optimisation for Bubble Sort is adding a `swapped` flag: if a full inner
pass completes without any swaps, the array is already sorted and the outer loop can exit
early. The provided implementation omits this entirely.

```csharp
// Current — always runs n(n-1)/2 comparisons regardless of input order
for (int i = 0; i < arr.Length - 1; i++)
    for (int j = 0; j < arr.Length - i - 1; j++)
        if (arr[j] > arr[j + 1]) { /* swap */ }

// With early-exit — O(n) best case on already-sorted data
bool swapped;
for (int i = 0; i < arr.Length - 1; i++)
{
    swapped = false;
    for (int j = 0; j < arr.Length - i - 1; j++)
        if (arr[j] > arr[j + 1]) { /* swap */ swapped = true; }
    if (!swapped) break;
}
```

Even with the early-exit flag, the worst and average cases remain O(n²). This optimisation
only rescues the fully-sorted scenario; it does not fix the fundamental complexity problem.

---

### 3. Sorts Only `int[]` — No Generic or Typed Report Support
**Severity: High**

The method signature is `BubbleSort(int[] arr)`. SwiftCollab's reporting dashboard sorts
structured records — `Report`, `AnalyticsEvent`, `UserActivity` — not raw integers. The
current implementation cannot be used without wrapping every sort in a conversion layer.

**Fix:** Use a generic `Sort<T>(T[] arr, IComparer<T> comparer)` signature or leverage
`Array.Sort<T>` with a `Comparison<T>` delegate, sorting on whichever field the report
requires (date, revenue, user count, etc.).

---

### 4. In-Place Mutation — Caller's Array Is Destroyed
**Severity: Medium**

`BubbleSort` sorts `arr` in place and returns nothing. The caller has no access to the
original unsorted order after the call. For analytics pipelines that need to emit both
sorted and unsorted views of the same dataset (e.g., original insertion order for audit
logs alongside sorted results for display), this forces an upfront defensive copy.

**Fix:** Return a new sorted array or `IReadOnlyList<T>` and leave the original intact,
or clearly document that the method mutates its argument and let callers copy explicitly.

---

### 5. `Main` Is in the Sorting Class — No Separation of Concerns
**Severity: Low**

The algorithm, printer, and demo entry point are all in one `Sorting` class. This makes
unit testing `BubbleSort` impossible without executing the full `Main` method, and
prevents reuse of `BubbleSort` across the codebase without dragging in the demo code.

**Fix:** Separate the algorithm into a dedicated `SortingService` or `ReportSorter` class,
keep `PrintArray` in a display/utility class, and restrict `Main` to the entry-point
project.

---

### 6. `PrintArray` Writes to Console — Not Testable
**Severity: Low**

`Console.Write` in a library method is a side-effect that cannot be captured or
redirected in unit tests without redirecting `Console.Out`. Any test that calls
`PrintArray` will produce noise in the test runner output.

**Fix:** Return `string` (or `IEnumerable<string>`) and let the caller decide how to
display it, or inject an `ILogger` / `TextWriter`.

---

## Recommended Replacements

| Algorithm   | Time (avg/worst) | Space  | Stable | Best for SwiftCollab use case          |
|-------------|------------------|--------|--------|----------------------------------------|
| Bubble Sort | O(n²) / O(n²)    | O(1)   | Yes    | ❌ Never — too slow beyond n ~1,000    |
| Merge Sort  | O(n log n) both  | O(n)   | Yes    | ✅ Large reports, stable ordering needed|
| Heap Sort   | O(n log n) both  | O(1)   | No     | ✅ Memory-constrained environments     |
| Quick Sort  | O(n log n) / O(n²)| O(log n)| No   | ✅ Average case; avoid for sorted data |
| Introsort   | O(n log n) both  | O(log n)| No   | ✅ `Array.Sort` — production default   |
| Tim Sort    | O(n log n) both  | O(n)   | Yes    | ✅ Partially sorted real-world data    |

**Recommendation:** For SwiftCollab's reporting dashboard:
- **Default case** → `Array.Sort` (Introsort, O(n log n) guaranteed, in-place)
- **Stable required** (preserve insertion order of equal records) → `Array.Sort` with
  `Span<T>` or a custom Merge Sort
- **Partially sorted data** (incremental report updates) → TimSort (used by `List<T>.Sort`)
