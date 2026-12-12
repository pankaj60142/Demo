using Demo.Services.Helper;
using Demo.Services.Services;
using log4net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;


namespace Demo.Controllers
{
    [ApiController]
    [Route("[Controller]")]
    public class AccountController : ControllerBase
    {
        private readonly IAccountService _accountService;
        private readonly IHelper _helper;
        private static readonly ILog _log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        public AccountController(IAccountService accountService, IHelper helper)
        {
            _accountService = accountService;
            _helper = helper;
        }

        [HttpGet]
        [Route("GetAllAccounts")]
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

        [HttpGet]
        [Route("GetAccount")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<Account>> GetAccount(string searchParameter)
        {
            var search = _helper.ValidateInput(searchParameter);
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

        [HttpPut]
        [Route("UpdateAccount")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult> UpdateAccount(string newAccountName, string snam)
        {
            var validNewAccountName = _helper.ValidateInput(newAccountName);
            var validSnam = _helper.ValidateInput(snam);
            if (string.IsNullOrEmpty(validNewAccountName) || string.IsNullOrEmpty(validSnam))
            {
                return BadRequest();
            }

            // Longer values don't fit the ACCOUNTS columns; SQL Server would reject them with an error.
            if (validNewAccountName.Length > Account.AccountNameMaxLength)
            {
                return TooLong(nameof(newAccountName), Account.AccountNameMaxLength);
            }
            if (validSnam.Length > Account.SnamMaxLength)
            {
                return TooLong(nameof(snam), Account.SnamMaxLength);
            }

            try
            {
                var account = await _accountService.GetAccountBySnam(validSnam);
                if (account is null)
                {
                    return NotFound();
                }

                // Nothing to change: the account already has this name.
                if (string.Equals(_helper.ValidateInput(account.AccountName), validNewAccountName))
                {
                    return NoContent();
                }

                _log.Info("Update Account Action start");
                await _accountService.UpdateAccountNameBySnam(validNewAccountName, validSnam);
                _log.Info("Update Account Action finished");

                return Ok();
            }
            catch (Exception ex)
            {
                return ServerError(ex);
            }
        }

        private ObjectResult TooLong(string parameter, int maxLength) =>
            Problem(statusCode: StatusCodes.Status400BadRequest,
                    title: "Input too long.",
                    detail: $"{parameter} must be {maxLength} characters or fewer.");

        private ObjectResult ServerError(Exception ex)
        {
            _log.Error(ex.Message, ex);
            return Problem(statusCode: StatusCodes.Status500InternalServerError,
                           title: "An error occurred while processing the request.");
        }
    }
}
