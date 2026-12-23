using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using OpenOrderSystem.Core.Data.DataModels.V2.Auth;

namespace OpenOrderSystem.Core.Ui.Auth;

[OosUiActiveMode("run_oos")]
public class AuthController : Controller
{
    private readonly ILogger<AuthController> _logger;
    private readonly SignInManager<OosUser> _signInManager;
    private readonly UserManager<OosUser> _userManager;

    public AuthController(ILogger<AuthController> logger, SignInManager<OosUser> signInManager, UserManager<OosUser> userManager)
    {
        _logger = logger;
        _signInManager = signInManager;
        _userManager = userManager;
    }

    [HttpGet]
    public IActionResult Login(string? returnUrl)
    {
        var model = new LoginModel { ReturnUrl = returnUrl };
        return View(model);
    }
    
    public class LoginModel
    {
        public string UserName { get; set; } = string.Empty;
        
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;
        public string? ReturnUrl { get; set; }

        [Display(Name = "Remember me")]
        public bool RememberMe { get; set; } = false;
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginModel model)
    {
        var result = await _signInManager.PasswordSignInAsync(model.UserName, model.Password, model.RememberMe, true);
        if (result.Succeeded)
        {
            _logger.LogInformation($"User {model.UserName} logged in.");
            return LocalRedirect(Url.IsLocalUrl(model.ReturnUrl) ? model.ReturnUrl : "/");
        }
        else if (result.IsLockedOut)
        {
            _logger.LogWarning($"User {model.UserName} account locked out.");
            ModelState.AddModelError("UserName", "Your account has been locked! Please, contact the administrator if you believe this to be in error.");
        }
        else if (result.IsNotAllowed)
        {
            _logger.LogWarning($"User {model.UserName} account is not allowed to login.");
            ModelState.AddModelError("UserName", "Account confirmation has been enabled on this OOS server. You must confirm your account before loging in.");
        }
        else if (result.RequiresTwoFactor)
        {
            _logger.LogInformation($"User {model.UserName} passed password check, two factor login required.");
            return RedirectToAction(nameof(LoginWith2fa), new { returnUrl = model.ReturnUrl, rememberMe = model.RememberMe });
        }
        else
        {
            _logger.LogWarning($"Someone attempted to access the system with the username {model.UserName}.");
            
            //check why the login failed for the log but do not return it to the user
            if (await _userManager.FindByNameAsync(model.UserName) != null)
            {
                _logger.LogWarning($"User {model.UserName} exists, incorrect password entered.");
            }
            else if (await _userManager.FindByEmailAsync(model.UserName) is { } byEmail)
            {
                _logger.LogInformation($"User {byEmail.UserName} located, possible login mismatch. User attempted to login via " +
                                       $"unsupported email login. Please advise users to use their username.");
            }
            else
            {
                _logger.LogWarning($"User {model.UserName} could not be found.");
            }
            
            ModelState.AddModelError("UserName", "An unknown error occured, please check your username and " +
                                                 "password. Email login is not supported.");
        }
        
        //error logging in
        return View(model);
    }

    public class LoginWith2faModel
    {
        [Display(Name = "Authenticator code")]
        public string Code { get; set; } = string.Empty;
        public string? ReturnUrl { get; set; }
        public bool RememberMe { get; set; } = false;

        /// <summary>Skip the second factor on this browser next time (Identity's two-factor remember cookie).</summary>
        [Display(Name = "Remember this device")]
        public bool RememberMachine { get; set; } = false;
    }

    /// <summary>
    /// Second login step for accounts with 2FA enabled. Only reachable after a successful password check;
    /// Identity tracks that in a short-lived two-factor cookie set by <c>PasswordSignInAsync</c>.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> LoginWith2fa(string returnUrl, bool rememberMe)
    {
        if (await _signInManager.GetTwoFactorAuthenticationUserAsync() == null)
            return RedirectToAction(nameof(Login), new { returnUrl });

        return View(new LoginWith2faModel { ReturnUrl = returnUrl, RememberMe = rememberMe });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> LoginWith2fa(LoginWith2faModel model)
    {
        var user = await _signInManager.GetTwoFactorAuthenticationUserAsync();
        if (user == null)
            return RedirectToAction(nameof(Login), new { returnUrl = model.ReturnUrl });

        var code = NormalizeCode(model.Code);
        var result = await _signInManager.TwoFactorAuthenticatorSignInAsync(code, model.RememberMe, model.RememberMachine);
        if (result.Succeeded)
        {
            _logger.LogInformation($"User {user.UserName} logged in with two factor authentication.");
            return LocalRedirect(Url.IsLocalUrl(model.ReturnUrl) ? model.ReturnUrl : "/");
        }
        else if (result.IsLockedOut)
        {
            _logger.LogWarning($"User {user.UserName} account locked out during two factor login.");
            ModelState.AddModelError("Code", "Your account has been locked! Please, contact the administrator if you believe this to be in error.");
        }
        else
        {
            _logger.LogWarning($"User {user.UserName} entered an invalid authenticator code.");
            ModelState.AddModelError("Code", "Invalid authenticator code.");
        }

        return View(model);
    }

    public class LoginWithRecoveryCodeModel
    {
        [Display(Name = "Recovery code")]
        public string RecoveryCode { get; set; } = string.Empty;
        public string? ReturnUrl { get; set; }
    }

    /// <summary>Second login step using a one-time recovery code instead of the authenticator app.</summary>
    [HttpGet]
    public async Task<IActionResult> LoginWithRecoveryCode(string returnUrl)
    {
        if (await _signInManager.GetTwoFactorAuthenticationUserAsync() == null)
            return RedirectToAction(nameof(Login), new { returnUrl });

        return View(new LoginWithRecoveryCodeModel { ReturnUrl = returnUrl });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> LoginWithRecoveryCode(LoginWithRecoveryCodeModel model)
    {
        var user = await _signInManager.GetTwoFactorAuthenticationUserAsync();
        if (user == null)
            return RedirectToAction(nameof(Login), new { returnUrl = model.ReturnUrl });

        // Recovery codes are stored as "xxxxx-xxxxx", so only spaces are stripped here.
        var code = model.RecoveryCode.Replace(" ", string.Empty);
        var result = await _signInManager.TwoFactorRecoveryCodeSignInAsync(code);
        if (result.Succeeded)
        {
            _logger.LogWarning($"User {user.UserName} logged in with a recovery code, " +
                               $"{await _userManager.CountRecoveryCodesAsync(user)} codes remaining.");
            return LocalRedirect(Url.IsLocalUrl(model.ReturnUrl) ? model.ReturnUrl : "/");
        }
        else if (result.IsLockedOut)
        {
            _logger.LogWarning($"User {user.UserName} account locked out during recovery code login.");
            ModelState.AddModelError("RecoveryCode", "Your account has been locked! Please, contact the administrator if you believe this to be in error.");
        }
        else
        {
            _logger.LogWarning($"User {user.UserName} entered an invalid recovery code.");
            ModelState.AddModelError("RecoveryCode", "Invalid recovery code.");
        }

        return View(model);
    }

    /// <summary>Authenticator apps often display codes as "123 456"; Identity expects the bare digits.</summary>
    private static string NormalizeCode(string code) =>
        code.Replace(" ", string.Empty).Replace("-", string.Empty);

    public class AccessDeniedModel
    {
        /// <summary>The local page the user was refused, so they can sign in as someone else and go back to it.</summary>
        public string? ReturnUrl { get; set; }
    }

    [HttpGet]
    public IActionResult AccessDenied(string? returnUrl)
    {
        return View(new AccessDeniedModel { ReturnUrl = Url.IsLocalUrl(returnUrl) ? returnUrl : null });
    }
    
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout(string returnUrl)
    {
        await _signInManager.SignOutAsync();
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl : "/");
    }
}