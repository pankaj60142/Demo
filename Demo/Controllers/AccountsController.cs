using Demo.Services;
using Demo.Services.Repository;
using Demo.Services.Services;
using log4net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using System;
using System.Collections.Generic;
using System.Linq;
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

        public const int DefaultPageSize = 100;
        public const int MaxPageSize = 500;
        public const string TotalCountHeader = "X-Total-Count";

        /// <summary>Lists accounts in AccountID order: every account, or those matching a search, all at once or a page at a time.</summary>
        /// <remarks>The X-Total-Count header says how many accounts match. With page or pageSize, only that page is returned,
        /// and the Link header has the URLs of the first, previous, next and last pages. A page past the end is an empty list.</remarks>
        /// <param name="search">Only accounts whose AccountName or Snam contains this text (ignoring case), or whose AccountID is this number.</param>
        /// <param name="page">Which page, from 1 (default 1).</param>
        /// <param name="pageSize">Accounts per page: 1 to 500 (default 100). Without page or pageSize, every matching account is returned.</param>
        [HttpGet]
        [ProducesResponseType<IEnumerable<Account>>(StatusCodes.Status200OK)]
        [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
        public Task<ActionResult<IEnumerable<Account>>> GetAll([FromQuery] string search, [FromQuery] int? page, [FromQuery] int? pageSize)
        {
            search = AccountInput.Clean(search);
            var badSearch = search.Length > Account.AccountNameMaxLength
                && Invalid(nameof(search), $"search must be {Account.AccountNameMaxLength} characters or fewer.");
            var badPage = page < 1 && Invalid(nameof(page), "page must be 1 or more.");
            var badPageSize = pageSize is < 1 or > MaxPageSize
                && Invalid(nameof(pageSize), $"pageSize must be between 1 and {MaxPageSize}.");
            if (badSearch || badPage || badPageSize)
            {
                return Task.FromResult<ActionResult<IEnumerable<Account>>>(ValidationProblem(ModelState));
            }

            var paged = page.HasValue || pageSize.HasValue;
            var number = page ?? 1;
            var size = pageSize ?? DefaultPageSize;
            return Run<IEnumerable<Account>>("List accounts", async () =>
            {
                var result = paged
                    ? await _accountService.FindAccounts(search.Length > 0 ? search : null, (int)Math.Min((long)(number - 1) * size, int.MaxValue), size)
                    : await _accountService.FindAccounts(search.Length > 0 ? search : null, 0, int.MaxValue);
                Response.Headers[TotalCountHeader] = result.Total.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (paged)
                {
                    Response.Headers.Link = PageLinks(search, number, size, result.Total);
                }
                return Ok(result.Accounts);
            });
        }

        // RFC 8288 links to the first, previous, next and last pages, relative to this endpoint.
        private string PageLinks(string search, int number, int size, int total)
        {
            var last = Math.Max(1, (int)Math.Ceiling(total / (double)size));
            string Link(int n, string rel)
            {
                var query = QueryString.Create(new Dictionary<string, string>
                {
                    ["search"] = search.Length > 0 ? search : null,
                    ["page"] = n.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ["pageSize"] = size.ToString(System.Globalization.CultureInfo.InvariantCulture),
                }.Where(p => p.Value is not null));
                return $"<{Request.PathBase}{Request.Path}{query}>; rel=\"{rel}\"";
            }

            var links = new List<string> { Link(1, "first") };
            if (number > 1) links.Add(Link(Math.Min(number - 1, last), "prev"));
            if (number < last) links.Add(Link(number + 1, "next"));
            links.Add(Link(last, "last"));
            return string.Join(", ", links);
        }

        /// <summary>Gets one account by its AccountID.</summary>
        /// <remarks>The ETag header identifies this version of the account. Send it back in If-None-Match to get 304 if it hasn't changed, or in If-Match when changing or deleting the account.</remarks>
        [HttpGet("{id:int}")]
        [ProducesResponseType<Account>(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status304NotModified)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
        public Task<ActionResult<Account>> GetById(int id) =>
            Run<Account>("Get account by ID", async () => CurrentAccount(await _accountService.GetAccountById(id)));

        /// <summary>Gets one account by its Snam (case-insensitive).</summary>
        /// <remarks>The ETag header identifies this version of the account. Send it back in If-None-Match to get 304 if it hasn't changed, or in If-Match when changing or deleting the account.</remarks>
        [HttpGet("by-snam/{snam}")]
        [ProducesResponseType<Account>(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status304NotModified)]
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
            return Run<Account>("Get account by Snam", async () => CurrentAccount(await _accountService.GetAccountBySnam(snam)));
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
            return Run<Account>("Search accounts", async () => WithETag(await _accountService.GetAccount(term)));
        }

        /// <summary>Changes the AccountName of the account with this Snam. Nothing else is changed.</summary>
        /// <remarks>Returns the account after the change. Sending its current name changes nothing and also returns 200.
        /// To make sure nobody else changed the account since you read it, send its ETag in If-Match: if the account has changed, nothing is saved and the answer is 412.</remarks>
        [HttpPatch("by-snam/{snam}")]
        [Authorize]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
        [Consumes("application/json")]
        [ProducesResponseType<Account>(StatusCodes.Status200OK)]
        [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status412PreconditionFailed)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
        public Task<ActionResult<Account>> UpdateName(string snam, [FromBody] UpdateAccountNameRequest request)
        {
            snam = AccountInput.Clean(snam);
            var name = AccountInput.Clean(request?.AccountName);
            var badSnam = Invalid(nameof(snam), AccountInput.CheckSnam(snam, nameof(snam)));
            var badName = Invalid("accountName", AccountInput.CheckAccountName(name, "accountName"));
            var badIfMatch = !TryGetIfMatch(out var precondition);
            if (badSnam || badName || badIfMatch)
            {
                return Task.FromResult<ActionResult<Account>>(ValidationProblem(ModelState));
            }

            return Renamed("Update account name", () => _accountService.UpdateAccountName(snam, name, ChangedBy, precondition));
        }

        /// <summary>Changes the AccountName of the account with this AccountID. Nothing else is changed.</summary>
        /// <remarks>Returns the account after the change. Sending its current name changes nothing and also returns 200.
        /// To make sure nobody else changed the account since you read it, send its ETag in If-Match: if the account has changed, nothing is saved and the answer is 412.</remarks>
        [HttpPatch("{id:int}")]
        [Authorize]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
        [Consumes("application/json")]
        [ProducesResponseType<Account>(StatusCodes.Status200OK)]
        [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status412PreconditionFailed)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
        public Task<ActionResult<Account>> UpdateNameById(int id, [FromBody] UpdateAccountNameRequest request)
        {
            var name = AccountInput.Clean(request?.AccountName);
            var badName = Invalid("accountName", AccountInput.CheckAccountName(name, "accountName"));
            var badIfMatch = !TryGetIfMatch(out var precondition);
            if (badName || badIfMatch)
            {
                return Task.FromResult<ActionResult<Account>>(ValidationProblem(ModelState));
            }

            return Renamed("Update account name by ID", () => _accountService.UpdateAccountNameById(id, name, ChangedBy, precondition));
        }

        // 200 with the account and its ETag, 404, or 412.
        private Task<ActionResult<Account>> Renamed(string action, Func<Task<UpdateAccountNameResult>> rename) =>
            Run<Account>(action, async () =>
            {
                var result = await rename();
                return result.Outcome == UpdateOutcome.PreconditionFailed
                    ? PreconditionFailed(result.Account)
                    : WithETag(result.Account);
            });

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
                    Response.Headers.ETag = AccountETag.For(account).ToString();
                    return CreatedAtAction(nameof(GetById), new { id = account.AccountID }, account);
                }
                catch (DuplicateSnamException ex)
                {
                    return Problem(statusCode: StatusCodes.Status409Conflict, title: "Snam already in use.", detail: ex.Message);
                }
            });
        }

        /// <summary>Deletes the account with this Snam (case-insensitive).</summary>
        /// <remarks>To delete it only if nobody changed it since you read it, send its ETag in If-Match: if it has changed, nothing is deleted and the answer is 412.</remarks>
        [HttpDelete("by-snam/{snam}")]
        [Authorize]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status412PreconditionFailed)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
        public Task<ActionResult> Delete(string snam)
        {
            snam = AccountInput.Clean(snam);
            var badSnam = Invalid(nameof(snam), AccountInput.CheckSnam(snam, nameof(snam)));
            var badIfMatch = !TryGetIfMatch(out var precondition);
            if (badSnam || badIfMatch)
            {
                return Task.FromResult<ActionResult>(ValidationProblem(ModelState));
            }
            return Deleted("Delete account", () => _accountService.DeleteAccountBySnam(snam, ChangedBy, precondition));
        }

        /// <summary>Deletes the account with this AccountID.</summary>
        /// <remarks>To delete it only if nobody changed it since you read it, send its ETag in If-Match: if it has changed, nothing is deleted and the answer is 412.</remarks>
        [HttpDelete("{id:int}")]
        [Authorize]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status412PreconditionFailed)]
        [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
        public Task<ActionResult> DeleteById(int id)
        {
            if (!TryGetIfMatch(out var precondition))
            {
                return Task.FromResult<ActionResult>(ValidationProblem(ModelState));
            }
            return Deleted("Delete account by ID", () => _accountService.DeleteAccountById(id, ChangedBy, precondition));
        }

        // 204, 404, or 412.
        private Task<ActionResult> Deleted(string action, Func<Task<DeleteAccountResult>> delete) =>
            Run(action, async () =>
            {
                var result = await delete();
                return result.Outcome switch
                {
                    DeleteOutcome.Deleted => NoContent(),
                    DeleteOutcome.PreconditionFailed => PreconditionFailed(result.Account),
                    _ => NotFound(),
                };
            });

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

        // 200 with the account and its ETag, or 404.
        private ActionResult WithETag(Account account)
        {
            if (account is null)
            {
                return NotFound();
            }
            Response.Headers.ETag = AccountETag.For(account).ToString();
            return Ok(account);
        }

        // Like WithETag, but 304 (with no body) when If-None-Match has the account's current ETag.
        private ActionResult CurrentAccount(Account account)
        {
            var ifNoneMatch = Request.GetTypedHeaders().IfNoneMatch;
            if (account is not null && ifNoneMatch.Count > 0 && AccountETag.MatchesAnyWeakly(ifNoneMatch, account))
            {
                Response.Headers.ETag = AccountETag.For(account).ToString();
                return StatusCode(StatusCodes.Status304NotModified);
            }
            return WithETag(account);
        }

        // Reads If-Match. No header gives no precondition; a header that isn't a list of ETags (or *)
        // is a 400, so a client never thinks it's protected when it isn't.
        private bool TryGetIfMatch(out Func<Account, bool> precondition)
        {
            precondition = null;
            var raw = Request.Headers.IfMatch;
            if (raw.Count == 0)
            {
                return true;
            }
            if (!EntityTagHeaderValue.TryParseStrictList(raw, out var tags) || tags.Count == 0)
            {
                ModelState.AddModelError("If-Match", "If-Match must be an ETag from this API, such as \"0123abcd...\", or *.");
                return false;
            }
            precondition = account => AccountETag.MatchesAny(tags, account);
            return true;
        }

        // 412 with the account's current ETag, so the client can read it again and retry.
        private ActionResult PreconditionFailed(Account current)
        {
            Response.Headers.ETag = AccountETag.For(current).ToString();
            return Problem(statusCode: StatusCodes.Status412PreconditionFailed, title: "The account has changed.",
                detail: "The account no longer matches the ETag in If-Match, so nothing was changed. Read it again and retry.");
        }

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
