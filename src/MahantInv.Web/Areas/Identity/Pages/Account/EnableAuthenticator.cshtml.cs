using MahantInv.Web.Infrastructure.Identity;
using MahantInv.Web.Service;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.Threading.Tasks;
using static MahantInv.Web.Infrastructure.Utility.Meta;

using MahantInv.Web.Infrastructure.Audit;

namespace MahantInv.Web.Areas.Identity.Pages.Account
{
    /// <summary>
    /// Mandatory one-time authenticator setup, shown after the password step to users who haven't set it up yet.
    /// Users who already have it set up are never shown their key again.
    /// </summary>
    [AllowAnonymous]
    public class EnableAuthenticatorModel : PageModel
    {
        private readonly UserManager<MIIdentityUser> _userManager;
        private readonly MfaService _mfaService;

        public string QrCodeImage { get; set; }
        public string SharedKey { get; set; }
        [BindProperty]
        public string Code { get; set; }
        [BindProperty(SupportsGet = true)]
        public bool RememberMe { get; set; }

        private readonly IAuditService _audit;

        public EnableAuthenticatorModel(UserManager<MIIdentityUser> userManager, MfaService mfaService, IAuditService audit)
        {
            _userManager = userManager;
            _mfaService = mfaService;
            _audit = audit;
        }

        public async Task<IActionResult> OnGetAsync()
        {
            var user = await _mfaService.GetPendingUserAsync();
            if (user == null)
            {
                return RedirectToPage("./Login");
            }
            if (user.IsMfaEnabled)
            {
                return RedirectToPage("./VerifyAuthenticator", new { RememberMe });
            }

            await LoadQrCodeAsync(user);
            return Page();
        }

        public async Task<IActionResult> OnPostAsync()
        {
            var user = await _mfaService.GetPendingUserAsync();
            if (user == null)
            {
                TempData["ErrorMessage"] = "Your login session expired. Please log in again.";
                return RedirectToPage("./Login");
            }
            if (user.IsMfaEnabled)
            {
                return RedirectToPage("./VerifyAuthenticator", new { RememberMe });
            }

            var result = await _mfaService.VerifyCodeAsync(user, Code);
            if (result != MfaCodeResult.Valid)
            {
                await _audit.LogAsync(AuditCategories.Security,
                    result == MfaCodeResult.LockedOut ? AuditActions.SignInBlocked : AuditActions.SignInFailed,
                    result == MfaCodeResult.LockedOut
                        ? "Authenticator set-up blocked: too many wrong codes, account locked out"
                        : "Authenticator set-up failed: wrong code",
                    "User", user.Id, actor: new AuditActor(user.Id, user.UserName));
                ModelState.AddModelError("Code", result == MfaCodeResult.LockedOut
                    ? "Too many failed attempts. Your account is locked for 15 minutes."
                    : "Invalid code.");
                await LoadQrCodeAsync(user);
                return Page();
            }

            user.IsMfaEnabled = true;
            user.TwoFactorEnabled = true;
            await _userManager.UpdateAsync(user);
            await _mfaService.CompleteAsync(user, RememberMe);
            var actor = new AuditActor(user.Id, user.UserName);
            await _audit.LogAsync(AuditCategories.Security, AuditActions.MfaEnabled, "Set up the authenticator app", "User", user.Id, actor: actor);
            await _audit.LogAsync(AuditCategories.Security, AuditActions.SignedIn, "Signed in (password + authenticator code)", "User", user.Id, actor: actor);

            return RedirectToPage("/Index");
        }

        private async Task LoadQrCodeAsync(MIIdentityUser user)
        {
            SharedKey = await _mfaService.GetOrCreateKeyAsync(user);
            QrCodeImage = MfaService.GenerateQrCode(user, SharedKey);
        }
    }
}
