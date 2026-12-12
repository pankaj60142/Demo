using Demo.Services;
using Demo.Services.Repository;
using Demo.Services.Services;
using log4net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Demo.Controllers
{
    // Resource-style endpoints for accounts. The original /Account/... endpoints
    // (AccountController) still work, but new code should use these.
    [ApiController]
    [Route("accounts")]
    [Tags("Accounts")]
    [Produces("application/json")]
    public class AccountsController : ControllerBase
    {
        private readonly IAccountService _accountService;
        private static readonly ILog _log = LogManager.GetLogger(typeof(AccountsController));

        public AccountsController(IAccountService accountService)
        {
            _accountService = accountService;
        }

        /// <summary>Lists every account.</summary>
        [HttpGet]
        [ProducesResponseType<IEnumerable<Account>>(StatusCodes.Status200OK)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
        public Task<ActionResult<IEnumerable<Account>>> GetAll() =>
            Run<IEnumerable<Account>>("List accounts", async () => Ok(await _accountService.GetAllAccounts()));

        /// <summary>Gets one account by its AccountID.</summary>
        [HttpGet("{id:int}")]
        [ProducesResponseType<Account>(StatusCodes.Status200OK)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
        public Task<ActionResult<Account>> GetById(int id) =>
            Run<Account>("Get account by ID", async () => OkOrNotFound(await _accountService.GetAccountById(id)));

        /// <summary>Gets one account by its Snam (case-insensitive).</summary>
        [HttpGet("by-snam/{snam}")]
        [ProducesResponseType<Account>(StatusCodes.Status200OK)]
        [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
        public Task<ActionResult<Account>> GetBySnam(string snam)
        {
            snam = AccountInput.Clean(snam);
            if (Invalid(nameof(snam), AccountInput.CheckSnam(snam, nameof(snam))))
            {
                return Task.FromResult<ActionResult<Account>>(ValidationProblem(ModelState));
            }
            return Run<Account>("Get account by Snam", async () => OkOrNotFound(await _accountService.GetAccountBySnam(snam)));
        }

        /// <summary>Finds the first account whose AccountID, AccountName or Snam matches the term (case-insensitive).</summary>
        [HttpGet("search")]
        [ProducesResponseType<Account>(StatusCodes.Status200OK)]
        [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
        public Task<ActionResult<Account>> Search([FromQuery] string term)
        {
            term = AccountInput.Clean(term);
            if (string.IsNullOrEmpty(term))
            {
                ModelState.AddModelError(nameof(term), "term is required.");
                return Task.FromResult<ActionResult<Account>>(ValidationProblem(ModelState));
            }
            return Run<Account>("Search accounts", async () => OkOrNotFound(await _accountService.GetAccount(term)));
        }

        /// <summary>Changes the AccountName of the account with this Snam. Nothing else is changed.</summary>
        /// <remarks>Returns the account after the change. Sending its current name changes nothing and also returns 200.</remarks>
        [HttpPatch("by-snam/{snam}")]
        [Authorize]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
        [Consumes("application/json")]
        [ProducesResponseType<Account>(StatusCodes.Status200OK)]
        [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
        public Task<ActionResult<Account>> UpdateName(string snam, [FromBody] UpdateAccountNameRequest request)
        {
            snam = AccountInput.Clean(snam);
            var name = AccountInput.Clean(request?.AccountName);
            var badSnam = Invalid(nameof(snam), AccountInput.CheckSnam(snam, nameof(snam)));
            var badName = Invalid("accountName", AccountInput.CheckAccountName(name, "accountName"));
            if (badSnam || badName)
            {
                return Task.FromResult<ActionResult<Account>>(ValidationProblem(ModelState));
            }

            return Run<Account>("Update account name", async () =>
            {
                var result = await _accountService.UpdateAccountName(snam, name, ChangedBy);
                return OkOrNotFound(result.Account);
            });
        }

        /// <summary>Adds an account.</summary>
        /// <remarks>Returns the new account, with the AccountID the database gave it, and its URL in the Location header.</remarks>
        [HttpPost]
        [Authorize]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
        [Consumes("application/json")]
        [ProducesResponseType<Account>(StatusCodes.Status201Created)]
        [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
        public Task<ActionResult<Account>> Create([FromBody] CreateAccountRequest request)
        {
            var name = AccountInput.Clean(request?.AccountName);
            var snam = AccountInput.Clean(request?.Snam);
            var badName = Invalid("accountName", AccountInput.CheckAccountName(name, "accountName"));
            var badSnam = Invalid("snam", AccountInput.CheckSnam(snam, "snam"));
            if (badName || badSnam)
            {
                return Task.FromResult<ActionResult<Account>>(ValidationProblem(ModelState));
            }

            return Run<Account>("Create account", async () =>
            {
                try
                {
                    var account = await _accountService.CreateAccount(name, snam, ChangedBy);
                    return CreatedAtAction(nameof(GetById), new { id = account.AccountID }, account);
                }
                catch (DuplicateSnamException ex)
                {
                    return Problem(statusCode: StatusCodes.Status409Conflict, title: "Snam already in use.", detail: ex.Message);
                }
            });
        }

        /// <summary>Deletes the account with this Snam (case-insensitive).</summary>
        [HttpDelete("by-snam/{snam}")]
        [Authorize]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
        public Task<ActionResult> Delete(string snam)
        {
            snam = AccountInput.Clean(snam);
            if (Invalid(nameof(snam), AccountInput.CheckSnam(snam, nameof(snam))))
            {
                return Task.FromResult<ActionResult>(ValidationProblem(ModelState));
            }
            return Run("Delete account", async () =>
                await _accountService.DeleteAccountBySnam(snam, ChangedBy) ? NoContent() : NotFound());
        }

        public const int DefaultChangesLimit = 50;
        public const int MaxChangesLimit = 500;

        /// <summary>Lists who created, renamed or deleted accounts, and when, newest first.</summary>
        /// <remarks>Optionally only for one Snam (case-insensitive). Each change names the API key that made it.</remarks>
        /// <param name="snam">Only changes to the account(s) with this Snam.</param>
        /// <param name="limit">How many changes to return: 1 to 500 (default 50).</param>
        [HttpGet("changes")]
        [Authorize]
        [ProducesResponseType<IEnumerable<AccountChange>>(StatusCodes.Status200OK)]
        [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
        public Task<ActionResult<IEnumerable<AccountChange>>> GetChanges([FromQuery] string snam, [FromQuery] int? limit)
        {
            snam = AccountInput.Clean(snam);
            var badSnam = snam.Length > 0 && Invalid(nameof(snam), AccountInput.CheckSnam(snam, nameof(snam)));
            var take = limit ?? DefaultChangesLimit;
            var badLimit = take is < 1 or > MaxChangesLimit
                && Invalid(nameof(limit), $"limit must be between 1 and {MaxChangesLimit}.");
            if (badSnam || badLimit)
            {
                return Task.FromResult<ActionResult<IEnumerable<AccountChange>>>(ValidationProblem(ModelState));
            }
            return Run<IEnumerable<AccountChange>>("List account changes", async () =>
                Ok(await _accountService.GetAccountChanges(snam.Length > 0 ? snam : null, take)));
        }

        // The name of the API key making the request (see ApiKeyAuthentication.cs), for the audit trail.
        private string ChangedBy => User.Identity?.Name;

        private ActionResult OkOrNotFound(Account account) => account is null ? NotFound() : Ok(account);

        private bool Invalid(string key, string error)
        {
            if (error is null)
            {
                return false;
            }
            ModelState.AddModelError(key, error);
            return true;
        }

        // Logs start and finish, and turns unexpected errors into a logged 500.
        private async Task<ActionResult<T>> Run<T>(string action, Func<Task<ActionResult>> body) =>
            await Run(action, body);

        private async Task<ActionResult> Run(string action, Func<Task<ActionResult>> body)
        {
            try
            {
                _log.Info($"{action} start");
                var result = await body();
                _log.Info($"{action} finished");
                return result;
            }
            catch (Exception ex)
            {
                _log.Error(ex.Message, ex);
                return Problem(statusCode: StatusCodes.Status500InternalServerError,
                               title: "An error occurred while processing the request.");
            }
        }
    }
}
