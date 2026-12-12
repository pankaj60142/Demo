using System;
using System.ComponentModel.DataAnnotations;

namespace Demo
{
    public class Account
    {
        // Column sizes in the ACCOUNTS table (see "Demo DB Script.sql").
        public const int AccountNameMaxLength = 240;
        public const int SnamMaxLength = 50;

        public int AccountID { get; set; }
        [Required]
        [StringLength(AccountNameMaxLength)]
        public string AccountName { get; set; }
        [Required]
        [StringLength(SnamMaxLength)]
        public string Snam { get; set; }
    }
}
