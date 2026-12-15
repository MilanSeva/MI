using MahantInv.Web.Infrastructure.Data;
using MahantInv.Web.Infrastructure.Utility;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace MahantInv.Web.Service
{
    /// <summary>What a signed-in user may do, read from the database (not the cookie).</summary>
    public sealed class UserAccess
    {
        public string UserId { get; init; }
        public bool IsActive { get; init; }
        public IReadOnlyList<string> Roles { get; init; } = Array.Empty<string>();
        public IReadOnlySet<string> Permissions { get; init; } = new HashSet<string>();
        public bool IsAdmin => Roles.Contains(Meta.Roles.Admin);
    }

    public interface IUserAccessService
    {
        /// <summary>Null when the user no longer exists.</summary>
        Task<UserAccess> GetAsync(string userId);
        /// <summary>Call after changing a user's role, status or permissions so it applies on their next request.</summary>
        void Invalidate(string userId);
    }

    public class UserAccessService : IUserAccessService
    {
        // Short safety net for changes made straight in the database; app changes call Invalidate.
        private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(5);
        private readonly MIDbContext _context;
        private readonly IMemoryCache _cache;

        public UserAccessService(MIDbContext context, IMemoryCache cache)
        {
            _context = context;
            _cache = cache;
        }

        private static string Key(string userId) => "user-access:" + userId;

        public async Task<UserAccess> GetAsync(string userId)
        {
            if (string.IsNullOrEmpty(userId)) return null;
            if (_cache.TryGetValue(Key(userId), out UserAccess cached)) return cached;

            var user = await _context.Users.AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => new { u.Id, u.IsActive, Roles = u.UserRoles.Select(ur => ur.Role.Name).ToList() })
                .FirstOrDefaultAsync();

            UserAccess access = null;
            if (user != null)
            {
                HashSet<string> permissions;
                if (user.Roles.Contains(Meta.Roles.Admin))
                {
                    permissions = Permissions.AllCodes.ToHashSet();
                }
                else
                {
                    permissions = (await _context.UserPermissions.AsNoTracking()
                        .Where(up => up.UserId == userId)
                        .Select(up => up.PermissionCode)
                        .ToListAsync()).ToHashSet();
                }
                access = new UserAccess { UserId = user.Id, IsActive = user.IsActive, Roles = user.Roles, Permissions = permissions };
            }

            _cache.Set(Key(userId), access, CacheFor);
            return access;
        }

        public void Invalidate(string userId) => _cache.Remove(Key(userId));
    }
}
