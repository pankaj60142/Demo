using Demo.Services;
using Demo.Services.Services;
using log4net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;


namespace Demo.Controllers
{
    // The original endpoints, kept so existing callers keep working.
    // New code should use /accounts (AccountsController).
    // Every endpoint, reads included, needs an API key (see ApiKeyAuthentication.cs).
    [ApiController]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [Route("[Controller]")]
    [Tags("Account (deprecated)")]
    public class AccountController : ControllerBase
    {
        private readonly IAccountService _accountService;
        private static readonly ILog _log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        public AccountController(IAccountService accountService)
        {
            _accountService = accountService;
        }

        /// <summary>Deprecated: use GET /accounts.</summary>
        [HttpGet]
        [Route("GetAllAccounts")]
        [Obsolete("Use GET /accounts.")]
        [DeprecatedEndpoint("/accounts")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<IEnumerable<Account>>> GetAllAccounts()
        {
            try
            {
                _log.Info("Get All Accounts Action start");
                var accounts = await _accountService.GetAllAccounts();
                _log.Info("Get All Accounts Action finished");

                return Ok(accounts);
            }
            catch (Exception ex)
            {
                return ServerError(ex);
            }
        }

        /// <summary>Deprecated: use GET /accounts/search?term=…</summary>
        [HttpGet]
        [Route("GetAccount")]
        [Obsolete("Use GET /accounts/search?term=...")]
        [DeprecatedEndpoint("/accounts/search?term={searchParameter}")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<Account>> GetAccount(string searchParameter)
        {
            var search = AccountInput.Clean(searchParameter);
            if (string.IsNullOrEmpty(search))
            {
                return BadRequest();
            }

            try
            {
                _log.Info("Get Account Action start");
                var account = await _accountService.GetAccount(search);
                _log.Info("Get Account Action finished");

                if (account is null)
                {
                    return NotFound();
                }
                return Ok(account);
            }
            catch (Exception ex)
            {
                return ServerError(ex);
            }
        }

        /// <summary>Deprecated: use PATCH /accounts/by-snam/{snam}.</summary>
        [HttpPut]
        [Route("UpdateAccount")]
        [Obsolete("Use PATCH /accounts/by-snam/{snam}.")]
        [DeprecatedEndpoint("/accounts/by-snam/{snam}")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult> UpdateAccount(string newAccountName, string snam)
        {
            var validNewAccountName = AccountInput.Clean(newAccountName);
            var validSnam = AccountInput.Clean(snam);
            if (string.IsNullOrEmpty(validNewAccountName) || string.IsNullOrEmpty(validSnam))
            {
                return BadRequest();
            }

            // Longer values don't fit the ACCOUNTS columns; SQL Server would reject them with an error.
            var tooLong = AccountInput.CheckAccountName(validNewAccountName, nameof(newAccountName))
                          ?? AccountInput.CheckSnam(validSnam, nameof(snam));
            if (tooLong is not null)
            {
                return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Input too long.", detail: tooLong);
            }

            try
            {
                _log.Info("Update Account Action start");
                var result = await _accountService.UpdateAccountName(validSnam, validNewAccountName, User.Identity?.Name);
                _log.Info("Update Account Action finished");

                return result.Outcome switch
                {
                    UpdateOutcome.NotFound => NotFound(),
                    UpdateOutcome.Unchanged => NoContent(), // the account already has this name
                    _ => Ok(),
                };
            }
            catch (Exception ex)
            {
                return ServerError(ex);
            }
        }

        private ObjectResult ServerError(Exception ex)
        {
            _log.Error(ex.Message, ex);
            return Problem(statusCode: StatusCodes.Status500InternalServerError,
                           title: "An error occurred while processing the request.");
        }
    }
}
