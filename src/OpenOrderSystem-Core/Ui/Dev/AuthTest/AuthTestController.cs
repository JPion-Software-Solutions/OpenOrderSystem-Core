using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;

namespace OpenOrderSystem.Core.Ui.Dev.AuthTest;

/// <summary>
/// Development-only pages for trying the sign-in and access-denied flow. <c>/dev/authtest/allowed</c> lets
/// in any signed-in user; <c>/dev/authtest/denied</c> requires a role no account has, so it always ends on
/// the access-denied page. Outside the Development environment both return 404.
/// </summary>
/// <remarks>
/// The checks are made in the actions rather than with <c>[Authorize]</c>: the authorization middleware
/// enforces <c>[Authorize]</c> before MVC runs, which would send visitors to the login page in production
/// instead of a 404. <see cref="ControllerBase.Challenge()"/> and <see cref="ControllerBase.Forbid()"/>
/// produce the same login and access-denied redirects that <c>[Authorize]</c> does.
/// </remarks>
[OosUiActiveMode("run_oos")]
public class AuthTestController(IWebHostEnvironment env) : Controller
{
    /// <summary>A role name that is never assigned, so <see cref="Denied"/> refuses everyone.</summary>
    private const string NoOneHasThisRole = "dev_auth_test_no_one";

    [HttpGet]
    public IActionResult Allowed() => Check() ?? Content(
        $"Access granted. Signed in as {User.Identity?.Name}, " +
        $"roles: {string.Join(", ", User.FindAll(ClaimTypes.Role).Select(c => c.Value).DefaultIfEmpty("(none)"))}.");

    [HttpGet]
    public IActionResult Denied() => Check(NoOneHasThisRole) ??
        Content("You should never see this: no account has the role this page requires.");

    /// <summary>Returns the response that stops the request, or null to let it through.</summary>
    private IActionResult? Check(string? role = null)
    {
        if (!env.IsDevelopment())
            return NotFound();
        if (User.Identity?.IsAuthenticated != true)
            return Challenge();
        if (role != null && !User.IsInRole(role))
            return Forbid();
        return null;
    }
}
