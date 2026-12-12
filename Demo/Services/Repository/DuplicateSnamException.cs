using System;

namespace Demo.Services.Repository
{
    // Thrown when adding an account whose Snam another account already has.
    public class DuplicateSnamException : Exception
    {
        public DuplicateSnamException(string snam, Exception innerException = null)
            : base($"An account with Snam '{snam}' already exists.", innerException)
        {
            Snam = snam;
        }

        public string Snam { get; }
    }
}
