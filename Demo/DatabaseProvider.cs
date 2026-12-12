using System;

namespace Demo
{
    public static class DatabaseProvider
    {
        // Returns true for "InMemory", false for "SqlServer" or no value (the default),
        // and stops the app for anything else.
        public static bool IsInMemory(string provider)
        {
            if (string.IsNullOrWhiteSpace(provider) || provider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (provider.Equals("InMemory", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            throw new InvalidOperationException(
                $"Unknown Database:Provider '{provider}'. Use 'SqlServer' or 'InMemory'.");
        }
    }
}
