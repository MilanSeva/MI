using MahantInv.Web.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Logging;
using System.Threading.Tasks;

using MahantInv.Web.Infrastructure.Audit;

namespace MahantInv.Web.Areas.Identity.Pages.Account
{
    [AllowAnonymous]
    public class LogoutModel : PageModel
    {
        private readonly SignInManager<MIIdentityUser> _signInManager;
        private readonly ILogger<LogoutModel> _logger;

        private readonly IAuditService _audit;

        public LogoutModel(SignInManager<MIIdentityUser> signInManager, ILogger<LogoutModel> logger, IAuditService audit)
        {
            _signInManager = signInManager;
            _logger = logger;
            _audit = audit;
        }

        public void OnGet()
        {
        }

        public async Task<IActionResult> OnPost(string returnUrl = null)
        {
            if (User.Identity?.IsAuthenticated == true)
            {
                // Before signing out, while the cookie still says who this is
                await _audit.LogAsync(AuditCategories.Security, AuditActions.SignedOut, "Signed out");
            }
            await _signInManager.SignOutAsync();
            _logger.LogInformation("User logged out.");
            if (returnUrl != null)
            {
                return LocalRedirect(returnUrl);
            }
            else
            {
                return RedirectToPage();
            }
        }
    }
}
