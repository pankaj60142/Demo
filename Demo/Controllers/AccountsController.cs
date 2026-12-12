using Demo.Services;
using Demo.Services.Services;
using log4net;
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
                var result = await _accountService.UpdateAccountName(snam, name);
                return OkOrNotFound(result.Account);
            });
        }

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
        private async Task<ActionResult<T>> Run<T>(string action, Func<Task<ActionResult>> body)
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
