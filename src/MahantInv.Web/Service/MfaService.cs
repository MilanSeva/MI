using MahantInv.Web.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using QRCoder.Core.Generators;
using QRCoder.Core.Renderers;
using System;
using System.Security.Claims;
using System.Threading.Tasks;

namespace MahantInv.Web.Service
{
    /// <summary>
    /// Two-step sign-in: password first, then an authenticator (TOTP) code.
    /// Between the two steps the user is identified only by Identity's short-lived, encrypted
    /// two-factor cookie, never by anything the browser can type into a URL or form.
    /// </summary>
    public class MfaService
    {
        public const string Issuer = "Mahant Kothar";

        private readonly UserManager<MIIdentityUser> _userManager;
        private readonly SignInManager<MIIdentityUser> _signInManager;
        private readonly IHttpContextAccessor _httpContextAccessor;

        public MfaService(UserManager<MIIdentityUser> userManager, SignInManager<MIIdentityUser> signInManager, IHttpContextAccessor httpContextAccessor)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _httpContextAccessor = httpContextAccessor;
        }

        private HttpContext Context => _httpContextAccessor.HttpContext;

        /// <summary>Call once the password has been verified: remembers the user for the code step (5 minutes).</summary>
        public Task BeginAsync(MIIdentityUser user)
        {
            // Same cookie and claim SignInManager uses, so GetTwoFactorAuthenticationUserAsync reads it back
            var identity = new ClaimsIdentity(IdentityConstants.TwoFactorUserIdScheme);
            identity.AddClaim(new Claim(ClaimTypes.Name, user.Id));
            return Context.SignInAsync(IdentityConstants.TwoFactorUserIdScheme, new ClaimsPrincipal(identity));
        }

        /// <summary>The user who passed the password step, or null if they haven't (or it expired).</summary>
        public async Task<MIIdentityUser> GetPendingUserAsync()
        {
            var user = await _signInManager.GetTwoFactorAuthenticationUserAsync();
            return user != null && user.IsActive ? user : null;
        }

        /// <summary>Checks a code, counting failures towards account lockout.</summary>
        public async Task<MfaCodeResult> VerifyCodeAsync(MIIdentityUser user, string code)
        {
            if (await _userManager.IsLockedOutAsync(user))
            {
                return MfaCodeResult.LockedOut;
            }
            code = (code ?? string.Empty).Replace(" ", string.Empty).Replace("-", string.Empty);
            if (await _userManager.VerifyTwoFactorTokenAsync(user, _userManager.Options.Tokens.AuthenticatorTokenProvider, code))
            {
                return MfaCodeResult.Valid;
            }
            await _userManager.AccessFailedAsync(user);
            return await _userManager.IsLockedOutAsync(user) ? MfaCodeResult.LockedOut : MfaCodeResult.Invalid;
        }

        /// <summary>Finishes sign-in after a valid code.</summary>
        public async Task CompleteAsync(MIIdentityUser user, bool rememberMe)
        {
            await _userManager.ResetAccessFailedCountAsync(user);
            await Context.SignOutAsync(IdentityConstants.TwoFactorUserIdScheme);
            await _signInManager.SignInAsync(user, rememberMe, authenticationMethod: "mfa");
        }

        /// <summary>The user's authenticator key, creating one if they don't have it yet.</summary>
        public async Task<string> GetOrCreateKeyAsync(MIIdentityUser user)
        {
            var key = await _userManager.GetAuthenticatorKeyAsync(user);
            if (string.IsNullOrEmpty(key))
            {
                await _userManager.ResetAuthenticatorKeyAsync(user);
                key = await _userManager.GetAuthenticatorKeyAsync(user);
            }
            return key;
        }

        /// <summary>QR code (PNG data URI) for authenticator apps.</summary>
        public static string GenerateQrCode(MIIdentityUser user, string key)
        {
            var account = Uri.EscapeDataString($"{Issuer}:{user.Email ?? user.UserName}");
            var uri = $"otpauth://totp/{account}?secret={key}&issuer={Uri.EscapeDataString(Issuer)}&digits=6";

            using var qrGenerator = new QRCodeGenerator();
            using var qrCodeData = qrGenerator.CreateQrCode(uri, QRCodeGenerator.ECCLevel.Q);
            using var qrCode = new PngByteQRCode(qrCodeData);
            return $"data:image/png;base64,{Convert.ToBase64String(qrCode.GetGraphic(20))}";
        }
    }

    public enum MfaCodeResult
    {
        Valid,
        Invalid,
        LockedOut
    }
}
