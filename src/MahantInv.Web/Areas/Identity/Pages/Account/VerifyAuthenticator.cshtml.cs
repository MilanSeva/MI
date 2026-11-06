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
    /// <summary>Second login step for users who have already set up their authenticator app.</summary>
    [AllowAnonymous]
    public class VerifyAuthenticatorModel : PageModel
    {
        private readonly UserManager<MIIdentityUser> _userManager;
        private readonly MfaService _mfaService;

        [BindProperty]
        public string Code { get; set; }
        [BindProperty(SupportsGet = true)]
        public bool RememberMe { get; set; }

        public VerifyAuthenticatorModel(UserManager<MIIdentityUser> userManager, MfaService mfaService)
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
            if (!user.IsMfaEnabled)
            {
                return RedirectToPage("./EnableAuthenticator", new { RememberMe });
            }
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
            if (!user.IsMfaEnabled)
            {
                return RedirectToPage("./EnableAuthenticator", new { RememberMe });
            }

            switch (await _mfaService.VerifyCodeAsync(user, Code))
            {
                case MfaCodeResult.LockedOut:
                    ModelState.AddModelError("Code", "Too many failed attempts. Your account is locked for 15 minutes.");
                    return Page();
                case MfaCodeResult.Invalid:
                    ModelState.AddModelError("Code", "Invalid code.");
                    return Page();
            }

            await _mfaService.CompleteAsync(user, RememberMe);

            if (await _userManager.IsInRoleAsync(user, Roles.SellView))
            {
                return RedirectToAction("QuickSell", "Home");
            }
            return RedirectToPage("/Index");
        }
    }
}
