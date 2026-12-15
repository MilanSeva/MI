using MahantInv.Web.Infrastructure.Utility;
using MahantInv.Web.Service;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;

namespace MahantInv.Web.Infrastructure.Authorization
{
    public static class PermissionClaimTypes
    {
        public const string Permission = "mi:permission";
        /// <summary>Marks a principal whose roles and permissions were loaded from the database for this request.</summary>
        public const string AccessLoaded = "mi:access-loaded";
        /// <summary>The account was deactivated or deleted: the request is signed out by <see cref="ActiveUserMiddleware"/>.</summary>
        public const string Inactive = "mi:inactive";
    }

    public static class PermissionPrincipalExtensions
    {
        public static bool HasPermission(this ClaimsPrincipal user, string permission) =>
            user?.HasClaim(PermissionClaimTypes.Permission, permission) == true;

        public static bool HasAnyPermission(this ClaimsPrincipal user, params string[] permissions) =>
            permissions.Any(p => user.HasPermission(p));

        public static IEnumerable<string> GetPermissions(this ClaimsPrincipal user) =>
            user?.FindAll(PermissionClaimTypes.Permission).Select(c => c.Value) ?? Enumerable.Empty<string>();

        /// <summary>The first page the user may open, or null when they may open none.</summary>
        public static string GetLandingUrl(this ClaimsPrincipal user) =>
            Permissions.LandingPages.FirstOrDefault(p => user.HasPermission(p.Permission)).Url;
    }

    /// <summary>
    /// Allows the action when the user holds at least one of the given permissions.
    /// Admins hold every permission.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
    public sealed class HasPermissionAttribute : AuthorizeAttribute
    {
        public const string PolicyPrefix = "Permission:";

        public HasPermissionAttribute(params string[] permissions)
        {
            Policy = PolicyPrefix + string.Join("|", permissions);
        }
    }

    public sealed class PermissionRequirement : IAuthorizationRequirement
    {
        public PermissionRequirement(IReadOnlyList<string> permissions) => Permissions = permissions;
        public IReadOnlyList<string> Permissions { get; }
    }

    public sealed class PermissionHandler : AuthorizationHandler<PermissionRequirement>
    {
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
        {
            if (requirement.Permissions.Any(p => context.User.HasPermission(p)))
            {
                context.Succeed(requirement);
            }
            return Task.CompletedTask;
        }
    }

    /// <summary>Builds "Permission:A|B" policies on demand; everything else goes to the default provider.</summary>
    public sealed class PermissionPolicyProvider : IAuthorizationPolicyProvider
    {
        private readonly DefaultAuthorizationPolicyProvider _fallback;

        public PermissionPolicyProvider(IOptions<AuthorizationOptions> options)
        {
            _fallback = new DefaultAuthorizationPolicyProvider(options);
        }

        public Task<AuthorizationPolicy> GetPolicyAsync(string policyName)
        {
            if (policyName.StartsWith(HasPermissionAttribute.PolicyPrefix, StringComparison.Ordinal))
            {
                var permissions = policyName.Substring(HasPermissionAttribute.PolicyPrefix.Length)
                    .Split('|', StringSplitOptions.RemoveEmptyEntries);
                var policy = new AuthorizationPolicyBuilder()
                    .RequireAuthenticatedUser()
                    .AddRequirements(new PermissionRequirement(permissions))
                    .Build();
                return Task.FromResult(policy);
            }
            return _fallback.GetPolicyAsync(policyName);
        }

        public Task<AuthorizationPolicy> GetDefaultPolicyAsync() => _fallback.GetDefaultPolicyAsync();
        public Task<AuthorizationPolicy> GetFallbackPolicyAsync() => _fallback.GetFallbackPolicyAsync();
    }

    /// <summary>
    /// Replaces the role claims stored in the sign-in cookie with the user's current roles and permissions
    /// from the database, so an Admin's changes apply on the user's next request instead of their next sign-in.
    /// </summary>
    public sealed class UserAccessClaimsTransformation : IClaimsTransformation
    {
        private readonly IUserAccessService _accessService;

        public UserAccessClaimsTransformation(IUserAccessService accessService)
        {
            _accessService = accessService;
        }

        public async Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
        {
            if (principal.Identity is not ClaimsIdentity { IsAuthenticated: true } identity
                || identity.AuthenticationType != IdentityConstants.ApplicationScheme
                || principal.HasClaim(c => c.Type == PermissionClaimTypes.AccessLoaded))
            {
                return principal;
            }
            var userId = identity.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (userId == null) return principal;

            var access = await _accessService.GetAsync(userId);

            var clone = principal.Clone();
            var cloneIdentity = (ClaimsIdentity)clone.Identity;
            foreach (var claim in cloneIdentity.FindAll(cloneIdentity.RoleClaimType).ToList())
            {
                cloneIdentity.RemoveClaim(claim);
            }
            cloneIdentity.AddClaim(new Claim(PermissionClaimTypes.AccessLoaded, "1"));

            if (access == null || !access.IsActive)
            {
                cloneIdentity.AddClaim(new Claim(PermissionClaimTypes.Inactive, "1"));
                return clone;
            }
            foreach (var role in access.Roles)
            {
                cloneIdentity.AddClaim(new Claim(cloneIdentity.RoleClaimType, role));
            }
            foreach (var permission in access.Permissions)
            {
                cloneIdentity.AddClaim(new Claim(PermissionClaimTypes.Permission, permission));
            }
            return clone;
        }
    }

    /// <summary>Signs out a user whose account was deactivated or deleted, on their very next request.</summary>
    public sealed class ActiveUserMiddleware
    {
        private readonly RequestDelegate _next;

        public ActiveUserMiddleware(RequestDelegate next) => _next = next;

        public async Task InvokeAsync(HttpContext context)
        {
            if (context.User.HasClaim(c => c.Type == PermissionClaimTypes.Inactive))
            {
                await context.SignOutAsync(IdentityConstants.ApplicationScheme);
                context.User = new ClaimsPrincipal(new ClaimsIdentity());
                if (context.Request.Path.StartsWithSegments("/api"))
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return;
                }
                context.Response.Redirect("/Identity/Account/Login");
                return;
            }
            await _next(context);
        }
    }
}
