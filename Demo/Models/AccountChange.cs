using System;

namespace Demo
{
    // One row of the audit trail (the AccountChanges table): who created, renamed or deleted an account, and when.
    public class AccountChange
    {
        public const string Created = "Created";
        public const string Renamed = "Renamed";
        public const string Deleted = "Deleted";

        // Column size in the AccountChanges table.
        public const int ChangedByMaxLength = 100;

        /// <summary>Order of the changes: a later change has a higher Id.</summary>
        public int Id { get; set; }

        /// <summary>When the change was saved, in UTC.</summary>
        public DateTime ChangedAt
        {
            get => _changedAt;
            // SQL Server's datetime2 doesn't say it's UTC; marking it makes the JSON end in "Z".
            set => _changedAt = DateTime.SpecifyKind(value, DateTimeKind.Utc);
        }
        private DateTime _changedAt;

        /// <summary>The name of the API key that made the change.</summary>
        public string ChangedBy { get; set; }

        /// <summary>Created, Renamed or Deleted.</summary>
        public string Action { get; set; }

        public int AccountID { get; set; }

        public string Snam { get; set; }

        /// <summary>The name before the change (null when Created).</summary>
        public string OldAccountName { get; set; }

        /// <summary>The name after the change (null when Deleted).</summary>
        public string NewAccountName { get; set; }
    }
}
