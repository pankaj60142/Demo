namespace Demo
{
    // Body of PATCH /accounts/by-snam/{snam}: only AccountName can be changed.
    public class UpdateAccountNameRequest
    {
        /// <summary>The new account name (1-240 characters; surrounding spaces are removed).</summary>
        public string AccountName { get; set; }
    }
}
