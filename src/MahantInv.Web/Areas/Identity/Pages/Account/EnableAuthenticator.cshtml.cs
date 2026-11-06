using MahantInv.Web.Infrastructure.Identity;
using MahantInv.Web.Service;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.Threading.Tasks;
using static MahantInv.Web.Infrastructure.Utility.Meta;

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

        public EnableAuthenticatorModel(UserManager<MIIdentityUser> userManager, MfaService mfaService)
        {
            _userManager = userManager;
            _mfaService = mfaService;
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

            if (await _userManager.IsInRoleAsync(user, Roles.SellView))
            {
                return RedirectToAction("QuickSell", "Home");
            }
            return RedirectToPage("/Index");
        }

        private async Task LoadQrCodeAsync(MIIdentityUser user)
        {
            SharedKey = await _mfaService.GetOrCreateKeyAsync(user);
            QrCodeImage = MfaService.GenerateQrCode(user, SharedKey);
        }
    }
}
