namespace Demo.Services
{
    // Input rules shared by the old and new endpoints: values are trimmed, must not be empty,
    // and must fit the ACCOUNTS columns.
    public static class AccountInput
    {
        public static string Clean(string value) => value?.Trim() ?? string.Empty;

        // Returns an error message, or null when the value is valid.
        public static string CheckAccountName(string name, string field) =>
            Check(name, field, Account.AccountNameMaxLength);

        public static string CheckSnam(string snam, string field) =>
            Check(snam, field, Account.SnamMaxLength);

        private static string Check(string value, string field, int maxLength)
        {
            if (string.IsNullOrEmpty(value))
            {
                return $"{field} is required.";
            }
            if (value.Length > maxLength)
            {
                return $"{field} must be {maxLength} characters or fewer.";
            }
            return null;
        }
    }
}
