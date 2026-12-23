using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using OpenOrderSystem.Core.Data.DataModels.V2.Auth;

namespace OpenOrderSystem.Core.Ui.Auth.TwoFactor;

/// <summary>
/// The signed-in user's own two-factor settings: set up an authenticator app, turn 2FA off, make new
/// recovery codes and forget a remembered browser. Whether anyone has to use 2FA is up to the operator.
/// </summary>
[OosUiActiveMode("run_oos")]
[Authorize]
public class TwoFactorController : Controller
{
    /// <summary>The issuer name authenticator apps show next to the account.</summary>
    private const string AuthenticatorIssuer = "Open Order System";

    /// <summary>How many recovery codes a user gets at a time.</summary>
    private const int RecoveryCodeCount = 10;

    private readonly ILogger<TwoFactorController> _logger;
    private readonly SignInManager<OosUser> _signInManager;
    private readonly UserManager<OosUser> _userManager;

    public TwoFactorController(ILogger<TwoFactorController> logger, SignInManager<OosUser> signInManager, UserManager<OosUser> userManager)
    {
        _logger = logger;
        _signInManager = signInManager;
        _userManager = userManager;
    }

    public class TwoFactorStatusModel
    {
        public bool IsEnabled { get; set; }
        public bool HasAuthenticator { get; set; }
        public int RecoveryCodesLeft { get; set; }
        public bool IsMachineRemembered { get; set; }
    }

    /// <summary>The user's current 2FA state.</summary>
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        return View(new TwoFactorStatusModel
        {
            IsEnabled = await _userManager.GetTwoFactorEnabledAsync(user),
            HasAuthenticator = !string.IsNullOrEmpty(await _userManager.GetAuthenticatorKeyAsync(user)),
            RecoveryCodesLeft = await _userManager.CountRecoveryCodesAsync(user),
            IsMachineRemembered = await _signInManager.IsTwoFactorClientRememberedAsync(user)
        });
    }

    public class EnableAuthenticatorModel
    {
        /// <summary>The secret key, grouped in fours for typing it in by hand.</summary>
        public string SharedKey { get; set; } = string.Empty;

        /// <summary>The <c>otpauth://</c> URI to render as a QR code.</summary>
        public string AuthenticatorUri { get; set; } = string.Empty;

        /// <summary>The code from the authenticator app, proving it was set up correctly.</summary>
        public string Code { get; set; } = string.Empty;
    }

    public class RecoveryCodesModel
    {
        /// <summary>Shown once; only hashes are stored.</summary>
        public IReadOnlyList<string> RecoveryCodes { get; set; } = [];
    }

    /// <summary>The key and QR code URI for setting up an authenticator app. Creates a key if the user has none.</summary>
    [HttpGet]
    public async Task<IActionResult> EnableAuthenticator()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        return View(await BuildEnableModelAsync(user));
    }

    /// <summary>
    /// Checks a code from the app and turns 2FA on. Recovery codes are made the first time only; if the
    /// user still has some, they keep them.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EnableAuthenticator(EnableAuthenticatorModel model)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        var code = model.Code.Replace(" ", string.Empty).Replace("-", string.Empty);
        var isValid = await _userManager.VerifyTwoFactorTokenAsync(
            user, _userManager.Options.Tokens.AuthenticatorTokenProvider, code);

        if (!isValid)
        {
            ModelState.AddModelError("Code", "Verification code is invalid.");
            return View(await BuildEnableModelAsync(user));
        }

        await _userManager.SetTwoFactorEnabledAsync(user, true);
        _logger.LogInformation($"User {user.UserName} enabled two factor authentication with an authenticator app.");

        if (await _userManager.CountRecoveryCodesAsync(user) == 0)
            return View("RecoveryCodes", await GenerateRecoveryCodesAsync(user));

        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Turns 2FA off and throws away the authenticator key, so the old app entry stops working. The user
    /// is sent to set up a new one.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetAuthenticator()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        await _userManager.SetTwoFactorEnabledAsync(user, false);
        await _userManager.ResetAuthenticatorKeyAsync(user);
        await _signInManager.RefreshSignInAsync(user);
        _logger.LogInformation($"User {user.UserName} reset their authenticator app key.");

        return RedirectToAction(nameof(EnableAuthenticator));
    }

    /// <summary>Turns 2FA off. The authenticator key is kept, so turning it back on needs no new scan.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Disable()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        var result = await _userManager.SetTwoFactorEnabledAsync(user, false);
        if (!result.Succeeded)
        {
            _logger.LogError($"Disabling two factor authentication for {user.UserName} failed: " +
                             string.Join("; ", result.Errors.Select(e => e.Description)));
            return RedirectToAction(nameof(Index));
        }

        _logger.LogInformation($"User {user.UserName} disabled two factor authentication.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Replaces the user's recovery codes with a new set; the old ones stop working.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GenerateRecoveryCodes()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        // Codes are useless without 2FA on; the Index view shows the user why nothing happened.
        if (!await _userManager.GetTwoFactorEnabledAsync(user))
            return RedirectToAction(nameof(Index));

        return View("RecoveryCodes", await GenerateRecoveryCodesAsync(user));
    }

    /// <summary>Makes this browser ask for a code again on the next login.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ForgetBrowser()
    {
        await _signInManager.ForgetTwoFactorClientAsync();
        return RedirectToAction(nameof(Index));
    }

    private async Task<EnableAuthenticatorModel> BuildEnableModelAsync(OosUser user)
    {
        var key = await _userManager.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key))
        {
            await _userManager.ResetAuthenticatorKeyAsync(user);
            key = await _userManager.GetAuthenticatorKeyAsync(user);
        }

        var issuer = Uri.EscapeDataString(AuthenticatorIssuer);
        var account = Uri.EscapeDataString(user.UserName ?? user.Id);

        return new EnableAuthenticatorModel
        {
            SharedKey = FormatKey(key!),
            AuthenticatorUri = $"otpauth://totp/{issuer}:{account}?secret={key}&issuer={issuer}&digits=6"
        };
    }

    private async Task<RecoveryCodesModel> GenerateRecoveryCodesAsync(OosUser user)
    {
        var codes = await _userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount);
        _logger.LogInformation($"User {user.UserName} generated new two factor recovery codes.");
        return new RecoveryCodesModel { RecoveryCodes = codes?.ToList() ?? [] };
    }

    /// <summary>Splits the key into lowercase groups of four ("abcd efgh ...") for typing by hand.</summary>
    private static string FormatKey(string key)
    {
        var result = new StringBuilder();
        for (var i = 0; i < key.Length; i += 4)
        {
            if (i > 0) result.Append(' ');
            result.Append(key.AsSpan(i, Math.Min(4, key.Length - i)));
        }
        return result.ToString().ToLowerInvariant();
    }
}
