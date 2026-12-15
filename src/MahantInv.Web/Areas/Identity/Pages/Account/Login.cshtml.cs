using MahantInv.Web.Infrastructure.Identity;
using MahantInv.Web.Infrastructure.Utility;
using MahantInv.Web.Service;
using System;
using System.Linq;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Logging;
using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;

using MahantInv.Web.Infrastructure.Audit;

namespace MahantInv.Web.Areas.Identity.Pages.Account
{
    [AllowAnonymous]
    public class LoginModel : PageModel
    {
        private readonly UserManager<MIIdentityUser> _userManager;
        private readonly SignInManager<MIIdentityUser> _signInManager;
        private readonly ILogger<LoginModel> _logger;
        private readonly GoogleCaptchaService _captchaService;
        private readonly MfaService _mfaService;
        private readonly IAuditService _audit;

        private const string LockedOutMessage = "Too many failed attempts. Your account is locked for 15 minutes.";

        public LoginModel(SignInManager<MIIdentityUser> signInManager,
            ILogger<LoginModel> logger,
            UserManager<MIIdentityUser> userManager, GoogleCaptchaService captchaService, MfaService mfaService,
            IAuditService audit)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _logger = logger;
            _captchaService = captchaService;
            _mfaService = mfaService;
            _audit = audit;
        }

        // Nobody is signed in yet on this page, so every audit row names the account being tried
        private Task AuditAsync(string action, string summary, MIIdentityUser user) =>
            _audit.LogAsync(AuditCategories.Security, action, summary, "User", user?.Id,
                actor: new AuditActor(user?.Id, user?.UserName ?? AuditWriter.Truncate(Input.Email, 100)));

        [BindProperty]
        public InputModel Input { get; set; }

        //public IList<AuthenticationScheme> ExternalLogins { get; set; }

        public string ReturnUrl { get; set; }

        [TempData]
        public string ErrorMessage { get; set; }

        public class InputModel
        {
            [Required, Display(Name = "Email/Username")]
            public string Email { get; set; }

            [Required]
            [DataType(DataType.Password)]
            public string Password { get; set; }

            [Display(Name = "Remember me?")]
            public bool RememberMe { get; set; }
            // Checked by GoogleCaptchaService (not [Required]: it is empty when the captcha is switched off)
            public string gRecaptchaResponse { get; set; }
        }

        /// <summary>Action name the browser requests the token for; the server rejects tokens issued for anything else.</summary>
        public const string CaptchaAction = "login";

        public GoogleCaptchaOptions Captcha => _captchaService.Options;

        public async Task OnGetAsync(string returnUrl = null)
        {
            if (!string.IsNullOrEmpty(ErrorMessage))
            {
                ModelState.AddModelError(string.Empty, ErrorMessage);
            }

            returnUrl ??= Url.Content("~/");

            // Clear the existing external cookie to ensure a clean login process
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);

            //ExternalLogins = (await _signInManager.GetExternalAuthenticationSchemesAsync()).ToList();

            ReturnUrl = returnUrl;
        }

        public async Task<IActionResult> OnPostAsync(string returnUrl = null)
        {
            returnUrl ??= Url.Content("~/");

            if (ModelState.IsValid)
            {
                // Before touching the password, so bots can't use this form to guess passwords
                var captchaResult = await _captchaService.VerifyAsync(Input.gRecaptchaResponse, CaptchaAction,
                    HttpContext.Connection.RemoteIpAddress?.ToString());
                if (!captchaResult.Passed)
                {
                    _logger.LogWarning("Login blocked by reCAPTCHA ({Reason}) for {User}", captchaResult.Reason, Input.Email);
                    ModelState.AddModelError(string.Empty, captchaResult.Reason == "verify-unavailable"
                        ? "We couldn't check that you're not a robot (Google reCAPTCHA is unreachable). Please try again in a moment."
                        : "We couldn't confirm you're not a robot. Please try logging in again.");
                    return Page();
                }
                MIIdentityUser identityUser;
                identityUser = await _userManager.FindByNameAsync(Input.Email);
                if (identityUser == null)
                {
                    identityUser = await _userManager.FindByEmailAsync(Input.Email);
                }
                if (identityUser == null)
                {
                    await AuditAsync(AuditActions.SignInFailed, "Sign-in failed: no such user", null);
                    ModelState.AddModelError(string.Empty, "Invalid login attempt.");
                    return Page();
                }
                // Older accounts were created with lockout off; without it failed attempts are never counted
                if (!await _userManager.GetLockoutEnabledAsync(identityUser))
                {
                    await _userManager.SetLockoutEnabledAsync(identityUser, true);
                }
                if (await _userManager.IsLockedOutAsync(identityUser))
                {
                    _logger.LogWarning("Login attempt on locked-out account {User}", identityUser.UserName);
                    await AuditAsync(AuditActions.SignInBlocked, "Sign-in blocked: account is locked out", identityUser);
                    ModelState.AddModelError(string.Empty, LockedOutMessage);
                    return Page();
                }
                if (!await _userManager.CheckPasswordAsync(identityUser, Input.Password))
                {
                    await _userManager.AccessFailedAsync(identityUser);
                    bool nowLocked = await _userManager.IsLockedOutAsync(identityUser);
                    await AuditAsync(AuditActions.SignInFailed,
                        nowLocked ? "Sign-in failed: wrong password; account is now locked out" : "Sign-in failed: wrong password", identityUser);
                    ModelState.AddModelError(string.Empty, nowLocked
                        ? LockedOutMessage
                        : "Invalid login attempt.");
                    return Page();
                }
                if (!identityUser.IsActive)
                {
                    await AuditAsync(AuditActions.SignInBlocked, "Sign-in blocked: account is deactivated", identityUser);
                    ModelState.AddModelError(string.Empty, "Account Deactivated. Please contact Admin.");
                    return Page();
                }
                // MFA-exempt users sign in straight after the password check
                if (Meta.MfaExemptUserNames.Contains(identityUser.UserName, StringComparer.OrdinalIgnoreCase))
                {
                    await _userManager.ResetAccessFailedCountAsync(identityUser);
                    await _signInManager.SignInAsync(identityUser, Input.RememberMe);
                    _logger.LogInformation("MFA-exempt user {User} signed in with password only", identityUser.UserName);
                    await AuditAsync(AuditActions.SignedIn, "Signed in (password only, MFA-exempt account)", identityUser);
                    return RedirectToPage("/Index");
                }
                // MFA is mandatory for everyone else: remember the password step in Identity's
                // encrypted two-factor cookie, then ask for the code (or set the app up the first time)
                await _mfaService.BeginAsync(identityUser);
                return identityUser.IsMfaEnabled
                    ? RedirectToPage("./VerifyAuthenticator", new { Input.RememberMe })
                    : RedirectToPage("./EnableAuthenticator", new { Input.RememberMe });
            }

            // If we got this far, something failed, redisplay form
            return Page();
        }
    }
}
