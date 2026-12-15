using AutoMapper;
using MahantInv.Web.Infrastructure.Audit;
using MahantInv.Web.Infrastructure.Data;
using MahantInv.Web.Infrastructure.Dtos.User;
using MahantInv.Web.Infrastructure.Entities;
using MahantInv.Web.Infrastructure.Identity;
using MahantInv.Web.Service;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using static MahantInv.Web.Infrastructure.Utility.Meta;
using PermissionCatalog = MahantInv.Web.Infrastructure.Utility.Permissions;

namespace MahantInv.Web.Api
{
    /// <summary>User management. Only Admins may call any of it.</summary>
    [Route("api/user")]
    [ApiController]
    [Authorize(Roles = Roles.Admin)]
    public class UsersApiController : BaseApiController
    {
        // Built-in account that never appears in, or can be changed from, the Users page
        private const string HiddenUserName = "msystem";

        private readonly MIDbContext _context;
        private readonly UserManager<MIIdentityUser> _userManager;
        private readonly IUserAccessService _accessService;
        private readonly ILogger<UsersApiController> _logger;
        private readonly IAuditService _audit;

        public UsersApiController(UserManager<MIIdentityUser> userManager, IMapper mapper, MIDbContext context,
            IUserAccessService accessService, ILogger<UsersApiController> logger, IAuditService audit) : base(mapper)
        {
            _context = context;
            _userManager = userManager;
            _accessService = accessService;
            _logger = logger;
            _audit = audit;
        }

        private string CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier);

        private static IActionResult Fail(params string[] errors) =>
            new BadRequestObjectResult(new { success = false, errors });

        private IActionResult ModelErrors() =>
            Fail(ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToArray());

        /// <summary>Loads a user an Admin may manage, or returns why not.</summary>
        private async Task<(MIIdentityUser user, IActionResult error)> FindManageableAsync(string id)
        {
            var user = await _userManager.FindByIdAsync(id ?? "");
            if (user == null || user.UserName.Equals(HiddenUserName, StringComparison.OrdinalIgnoreCase))
            {
                return (null, NotFound(new { success = false, errors = new[] { "User not found" } }));
            }
            return (user, null);
        }

        /// <summary>True when the user is the only active Admin left; they must stay an active Admin.</summary>
        private async Task<bool> IsLastActiveAdminAsync(MIIdentityUser user)
        {
            if (!await _userManager.IsInRoleAsync(user, Roles.Admin)) return false;
            var admins = await _userManager.GetUsersInRoleAsync(Roles.Admin);
            return !admins.Any(a => a.Id != user.Id && a.IsActive
                && !a.UserName.Equals(HiddenUserName, StringComparison.OrdinalIgnoreCase));
        }

        /// <returns>The audit lines for what was granted and taken away.</returns>
        private async Task<List<AuditChange>> ReplacePermissionsAsync(string userId, IEnumerable<string> codes)
        {
            var wanted = codes.Where(PermissionCatalog.AllCodes.Contains).ToHashSet();
            var current = await _context.UserPermissions.Where(up => up.UserId == userId).ToListAsync();
            var removed = current.Where(up => !wanted.Contains(up.PermissionCode)).ToList();
            var added = wanted.Where(c => !current.Any(up => up.PermissionCode == c)).OrderBy(c => c).ToList();
            _context.UserPermissions.RemoveRange(removed);
            foreach (var code in added)
            {
                _context.UserPermissions.Add(new UserPermission { UserId = userId, PermissionCode = code });
            }
            await _context.SaveChangesAsync();

            var changes = added.Select(c => new AuditChange(c, null, "Granted")).ToList();
            changes.AddRange(removed.Select(r => r.PermissionCode).OrderBy(c => c).Select(c => new AuditChange(c, "Granted", null)));
            return changes;
        }

        /// <summary>An Admin action on a user, for the audit log.</summary>
        private Task AuditUserAsync(string action, string summary, MIIdentityUser user, IReadOnlyList<AuditChange> changes = null) =>
            _audit.LogAsync(AuditCategories.UserManagement, action, summary, "User", user.Id, changes);

        private async Task<string[]> RoleDefaultsAsync(string roleName)
        {
            return await _context.RolePermissions
                .Where(rp => rp.Role.Name == roleName)
                .Select(rp => rp.PermissionCode)
                .ToArrayAsync();
        }

        [HttpGet("all")]
        public async Task<IActionResult> Users()
        {
            var users = await _context.Users
                .Where(u => u.UserName != HiddenUserName)
                .Select(u => new UserListDto
                {
                    Id = u.Id,
                    UserName = u.UserName,
                    Email = u.Email,
                    Status = u.IsActive ? "Active" : "Inactive",
                    IsMfaEnabled = u.IsMfaEnabled ? "Enable" : "Disable",
                    Role = u.UserRoles.Select(ur => ur.Role.Name).FirstOrDefault()
                })
                .OrderBy(u => u.UserName)
                .ToListAsync();
            return Ok(users);
        }

        /// <summary>The permission catalog and each role's default permissions, for the permission editor.</summary>
        [HttpGet("permissions/catalog")]
        public async Task<IActionResult> PermissionCatalogue()
        {
            var permissions = await _context.Permissions
                .OrderBy(p => p.SortOrder)
                .Select(p => new { p.Code, p.Module, p.Action, p.Description })
                .ToListAsync();
            var roleDefaults = await _context.Roles
                .Select(r => new { r.Name, Permissions = _context.RolePermissions.Where(rp => rp.RoleId == r.Id).Select(rp => rp.PermissionCode).ToList() })
                .ToListAsync();
            return Ok(new
            {
                actions = PermissionCatalog.Actions.All,
                permissions,
                roles = roleDefaults.ToDictionary(r => r.Name, r => r.Permissions)
            });
        }

        [HttpGet("{id}")]
        public async Task<IActionResult> GetUser(string id)
        {
            var (user, error) = await FindManageableAsync(id);
            if (error != null) return error;

            var roles = await _userManager.GetRolesAsync(user);
            bool isAdmin = roles.Contains(Roles.Admin);
            var permissions = isAdmin
                ? PermissionCatalog.AllCodes.ToList()
                : await _context.UserPermissions.Where(up => up.UserId == user.Id).Select(up => up.PermissionCode).ToListAsync();

            return Ok(new UserDetailDto
            {
                Id = user.Id,
                UserName = user.UserName,
                Email = user.Email,
                Role = roles.FirstOrDefault(),
                IsActive = user.IsActive,
                IsMfaEnabled = user.IsMfaEnabled,
                IsAdmin = isAdmin,
                IsSelf = user.Id == CurrentUserId,
                Permissions = permissions
            });
        }

        [HttpPost("save")]
        public async Task<IActionResult> SaveUser([FromBody] AddUserDto request)
        {
            if (!ModelState.IsValid) return ModelErrors();

            if (!await _context.Roles.AnyAsync(r => r.Name == request.Role))
            {
                ModelState.AddModelError(nameof(request.Role), "Select a valid role.");
            }
            if (await _userManager.FindByNameAsync(request.UserName) != null)
            {
                ModelState.AddModelError(nameof(request.UserName), "User Name already exists!");
            }
            if (await _userManager.FindByEmailAsync(request.Email) != null)
            {
                ModelState.AddModelError(nameof(request.Email), "Email address already exists!");
            }
            if (!ModelState.IsValid) return ModelErrors();

            MIIdentityUser user = new()
            {
                Email = request.Email,
                UserName = request.UserName,
                EmailConfirmed = true,
                IsActive = true,
            };
            var userResult = await _userManager.CreateAsync(user, request.Password);
            if (!userResult.Succeeded)
            {
                return Fail(userResult.Errors.Select(e => e.Description).ToArray());
            }
            await _userManager.AddToRoleAsync(user, request.Role);
            var changes = new List<AuditChange>
            {
                new("UserName", null, user.UserName),
                new("Email", null, user.Email),
                new("Role", null, request.Role),
            };
            if (request.Role != Roles.Admin)
            {
                changes.AddRange(await ReplacePermissionsAsync(user.Id, await RoleDefaultsAsync(request.Role)));
            }
            _logger.LogInformation("Admin {Admin} created user {User} with role {Role}", User.Identity?.Name, user.UserName, request.Role);
            await AuditUserAsync(AuditActions.UserCreated, $"Created user {user.UserName} ({request.Role})", user, changes);
            return Ok(new { success = true, id = user.Id });
        }

        [HttpPost("{id}/password")]
        public async Task<IActionResult> ChangePassword(string id, [FromBody] AdminChangePasswordDto request)
        {
            if (!ModelState.IsValid) return ModelErrors();
            var (user, error) = await FindManageableAsync(id);
            if (error != null) return error;

            // A reset token lets the Admin set a password without knowing the old one, and still runs the password rules.
            var token = await _userManager.GeneratePasswordResetTokenAsync(user);
            var result = await _userManager.ResetPasswordAsync(user, token, request.NewPassword);
            if (!result.Succeeded)
            {
                return Fail(result.Errors.Select(e => e.Description).ToArray());
            }
            // A forgotten password often comes with a lockout: clear it so the new password works now
            await _userManager.SetLockoutEndDateAsync(user, null);
            await _userManager.ResetAccessFailedCountAsync(user);
            _logger.LogInformation("Admin {Admin} changed the password of {User}", User.Identity?.Name, user.UserName);
            await AuditUserAsync(AuditActions.PasswordReset, $"Set a new password for {user.UserName}", user);
            return Ok(new { success = true });
        }

        [HttpPost("resetmfa/{id}")]
        public async Task<IActionResult> ResetMFA(string id)
        {
            var (user, error) = await FindManageableAsync(id);
            if (error != null) return error;

            user.IsMfaEnabled = false;
            user.TwoFactorEnabled = false;
            user.AuthenticatorKey = null;
            await _userManager.UpdateAsync(user);
            // Identity keeps the real key in AspNetUserTokens: issue a new one so the old phone's codes stop working.
            // This also changes the security stamp, which signs the user out everywhere within 15 minutes.
            await _userManager.ResetAuthenticatorKeyAsync(user);
            _logger.LogInformation("Admin {Admin} reset MFA of {User}", User.Identity?.Name, user.UserName);
            await AuditUserAsync(AuditActions.MfaReset, $"Reset MFA of {user.UserName}", user);
            return Ok(new { success = true });
        }

        [HttpPost("{id}/status")]
        public async Task<IActionResult> ChangeStatus(string id, [FromBody] ChangeStatusDto request)
        {
            var (user, error) = await FindManageableAsync(id);
            if (error != null) return error;

            if (!request.IsActive)
            {
                if (user.Id == CurrentUserId) return Fail("You cannot deactivate your own account.");
                if (await IsLastActiveAdminAsync(user)) return Fail("This is the last active Admin and must stay active.");
            }
            bool wasActive = user.IsActive;
            user.IsActive = request.IsActive;
            await _userManager.UpdateAsync(user);
            if (!request.IsActive)
            {
                // Ends their other sessions too; ActiveUserMiddleware already blocks their next request
                await _userManager.UpdateSecurityStampAsync(user);
            }
            _accessService.Invalidate(user.Id);
            _logger.LogInformation("Admin {Admin} set {User} {Status}", User.Identity?.Name, user.UserName, request.IsActive ? "active" : "inactive");
            await AuditUserAsync(AuditActions.StatusChanged,
                $"{(request.IsActive ? "Activated" : "Deactivated")} {user.UserName}", user,
                new[] { new AuditChange("Status", wasActive ? "Active" : "Inactive", request.IsActive ? "Active" : "Inactive") });
            return Ok(new { success = true });
        }

        [HttpPost("{id}/role")]
        public async Task<IActionResult> ChangeRole(string id, [FromBody] ChangeRoleDto request)
        {
            if (!ModelState.IsValid) return ModelErrors();
            var (user, error) = await FindManageableAsync(id);
            if (error != null) return error;
            if (!await _context.Roles.AnyAsync(r => r.Name == request.Role)) return Fail("Select a valid role.");

            var currentRoles = await _userManager.GetRolesAsync(user);
            bool losesAdmin = currentRoles.Contains(Roles.Admin) && request.Role != Roles.Admin;
            if (losesAdmin && user.Id == CurrentUserId) return Fail("You cannot remove your own Admin role.");
            if (losesAdmin && await IsLastActiveAdminAsync(user)) return Fail("This is the last active Admin and must stay Admin.");

            await using var transaction = await _context.Database.BeginTransactionAsync();
            if (!(currentRoles.Count == 1 && currentRoles[0] == request.Role))
            {
                var removed = await _userManager.RemoveFromRolesAsync(user, currentRoles);
                if (!removed.Succeeded) return Fail(removed.Errors.Select(e => e.Description).ToArray());
                var added = await _userManager.AddToRoleAsync(user, request.Role);
                if (!added.Succeeded) return Fail(added.Errors.Select(e => e.Description).ToArray());
            }
            var changes = new List<AuditChange> { new("Role", string.Join(", ", currentRoles), request.Role) };
            if (request.Role == Roles.Admin)
            {
                // Admins hold every permission implicitly; stored rows would only go stale
                changes.AddRange(await ReplacePermissionsAsync(user.Id, Array.Empty<string>()));
            }
            else if (request.ApplyRoleDefaults || losesAdmin)
            {
                changes.AddRange(await ReplacePermissionsAsync(user.Id, await RoleDefaultsAsync(request.Role)));
            }
            // Inside the transaction: the audit row commits with the change
            await AuditUserAsync(AuditActions.RoleChanged, $"Changed role of {user.UserName} to {request.Role}", user, changes);
            await transaction.CommitAsync();

            _accessService.Invalidate(user.Id);
            _logger.LogInformation("Admin {Admin} changed role of {User} to {Role}", User.Identity?.Name, user.UserName, request.Role);
            return Ok(new { success = true });
        }

        [HttpPut("{id}/permissions")]
        public async Task<IActionResult> UpdatePermissions(string id, [FromBody] UpdatePermissionsDto request)
        {
            var (user, error) = await FindManageableAsync(id);
            if (error != null) return error;
            if (await _userManager.IsInRoleAsync(user, Roles.Admin))
            {
                return Fail("Admins have every permission. Change the role to set permissions one by one.");
            }
            var unknown = (request.Permissions ?? new()).Where(p => !PermissionCatalog.AllCodes.Contains(p)).ToArray();
            if (unknown.Length > 0) return Fail("Unknown permission: " + string.Join(", ", unknown));

            var changes = await ReplacePermissionsAsync(user.Id, request.Permissions ?? new());
            _accessService.Invalidate(user.Id);
            _logger.LogInformation("Admin {Admin} updated permissions of {User}: {Permissions}", User.Identity?.Name, user.UserName, string.Join(",", request.Permissions ?? new()));
            if (changes.Count > 0)
            {
                int granted = changes.Count(c => c.New != null);
                await AuditUserAsync(AuditActions.PermissionsChanged,
                    $"Changed permissions of {user.UserName}: {granted} granted, {changes.Count - granted} removed", user, changes);
            }
            return Ok(new { success = true });
        }
    }
}
