namespace SwiftCollab.Models
{
    /// <summary>
    /// Represents a task in the SwiftCollab workflow system.
    /// Priority is an integer in [1, 10] — higher value = higher urgency.
    /// </summary>
    public sealed class TaskItem : IComparable<TaskItem>
    {
        public int    Id          { get; init; }
        public string Title       { get; init; }
        public string AssignedTo  { get; set;  }
        public int    Priority    { get; set;  }   // 1 (low) – 10 (critical)
        public DateTime Deadline  { get; init; }
        public TaskStatus Status  { get; set;  }
        public DateTime CreatedAt { get; init; }

        public TaskItem(int id, string title, int priority, DateTime deadline, string assignedTo = "Unassigned")
        {
            if (priority < 1 || priority > 10)
                throw new ArgumentOutOfRangeException(nameof(priority), "Priority must be between 1 and 10.");
            if (string.IsNullOrWhiteSpace(title))
                throw new ArgumentException("Title cannot be empty.", nameof(title));

            Id         = id;
            Title      = title;
            Priority   = priority;
            Deadline   = deadline;
            AssignedTo = assignedTo;
            Status     = TaskStatus.Pending;
            CreatedAt  = DateTime.UtcNow;
        }

        /// <summary>
        /// Primary sort: higher priority first.
        /// Tie-break: earlier deadline first (more urgent).
        /// </summary>
        public int CompareTo(TaskItem? other)
        {
            if (other is null) return 1;
            int cmp = Priority.CompareTo(other.Priority);
            return cmp != 0 ? cmp : other.Deadline.CompareTo(Deadline); // earlier deadline wins
        }

        public override string ToString() =>
            $"[#{Id:D4}] \"{Title}\" | Priority={Priority} | Deadline={Deadline:yyyy-MM-dd} | Assignee={AssignedTo} | Status={Status}";
    }

    public enum TaskStatus
    {
        Pending,
        InProgress,
        Completed,
        Cancelled
    }
}
