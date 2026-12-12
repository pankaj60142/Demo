namespace Demo
{
    // Body of POST /accounts. AccountID is chosen by the database.
    public class CreateAccountRequest
    {
        /// <summary>The account name (1-240 characters; surrounding spaces are removed).</summary>
        public string AccountName { get; set; }

        /// <summary>The Snam (1-50 characters; surrounding spaces are removed). No other account may have it, ignoring case.</summary>
        public string Snam { get; set; }
    }
}
