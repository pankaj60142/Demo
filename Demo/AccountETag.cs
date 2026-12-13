using Microsoft.Net.Http.Headers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Demo
{
    // An account's ETag: a short hash of its AccountID, Snam and AccountName, so it changes
    // whenever the account does. Sent with every response that returns one account.
    //
    //   If-None-Match on a GET: 304 Not Modified when the account hasn't changed.
    //   If-Match on PATCH or DELETE: the change is made only if the account still has that ETag,
    //   otherwise 412 Precondition Failed, so nobody overwrites a change they haven't seen.
    public static class AccountETag
    {
        public static EntityTagHeaderValue For(Account account)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{account.AccountID}\n{account.Snam}\n{account.AccountName}"));
            return new EntityTagHeaderValue("\"" + Convert.ToHexStringLower(hash.AsSpan(0, 16)) + "\"");
        }

        // If-Match uses the strong comparison: a weak ETag (W/"...") never matches. "*" matches any account.
        public static bool MatchesAny(IList<EntityTagHeaderValue> ifMatch, Account account)
        {
            var current = For(account);
            return ifMatch.Any(tag => tag.Equals(EntityTagHeaderValue.Any) || tag.Compare(current, useStrongComparison: true));
        }

        // If-None-Match uses the weak comparison, so W/"..." matches too. "*" matches any account.
        public static bool MatchesAnyWeakly(IList<EntityTagHeaderValue> ifNoneMatch, Account account)
        {
            var current = For(account);
            return ifNoneMatch.Any(tag => tag.Equals(EntityTagHeaderValue.Any) || tag.Compare(current, useStrongComparison: false));
        }
    }
}
