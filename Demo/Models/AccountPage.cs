using System.Collections.Generic;

namespace Demo
{
    // One page of accounts, and how many accounts match in all.
    public record AccountPage(IReadOnlyList<Account> Accounts, int Total);
}
