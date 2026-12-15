using MahantInv.Web.Infrastructure.Data;
using MahantInv.Web.Infrastructure.Entities;
using MahantInv.Web.Infrastructure.Utility;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace MahantInv.Web.Infrastructure.SeedScripts
{
    /// <summary>
    /// Keeps the Permissions table in step with Utility/Permissions.cs and fills role defaults.
    /// Mirrors the data part of Scripts/20261215_UserPermissions.sql.
    /// </summary>
    public static class PermissionSeeder
    {
        public static async Task SeedAsync(MIDbContext context, bool backfillUsers)
        {
            // 1. Catalog: add new permissions, refresh labels of existing ones
            var existing = await context.Permissions.ToDictionaryAsync(p => p.Code);
            var added = new List<string>();
            foreach (var def in Permissions.All)
            {
                if (existing.TryGetValue(def.Code, out var permission))
                {
                    permission.Module = def.Module;
                    permission.Action = def.Action;
                    permission.Description = def.Description;
                    permission.SortOrder = def.SortOrder;
                }
                else
                {
                    context.Permissions.Add(new Permission
                    {
                        Code = def.Code,
                        Module = def.Module,
                        Action = def.Action,
                        Description = def.Description,
                        SortOrder = def.SortOrder
                    });
                    added.Add(def.Code);
                }
            }
            await context.SaveChangesAsync();

            // 2. Role defaults, only for permissions that are new (so edits made in the DB are kept)
            var roles = await context.Roles.ToListAsync();
            var rolePermissions = await context.RolePermissions.ToListAsync();
            foreach (var role in roles)
            {
                if (!Permissions.RoleDefaults.TryGetValue(role.Name, out var defaults)) continue;
                bool roleHasNone = !rolePermissions.Any(rp => rp.RoleId == role.Id);
                foreach (var code in defaults.Where(c => roleHasNone || added.Contains(c)))
                {
                    if (!rolePermissions.Any(rp => rp.RoleId == role.Id && rp.PermissionCode == code))
                    {
                        context.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionCode = code });
                    }
                }
            }
            await context.SaveChangesAsync();

            // 3. First run on an existing database: users keep the access their role gave them
            if (backfillUsers)
            {
                var adminRoleId = roles.FirstOrDefault(r => r.Name == Meta.Roles.Admin)?.Id;
                var userRoles = await context.UserRoles.Where(ur => ur.RoleId != adminRoleId).ToListAsync();
                var defaults = await context.RolePermissions.ToListAsync();
                var usersWithPermissions = (await context.UserPermissions.Select(up => up.UserId).Distinct().ToListAsync()).ToHashSet();
                foreach (var user in userRoles.Where(ur => !usersWithPermissions.Contains(ur.UserId)).GroupBy(ur => ur.UserId))
                {
                    var roleIds = user.Select(ur => ur.RoleId).ToHashSet();
                    foreach (var code in defaults.Where(d => roleIds.Contains(d.RoleId)).Select(d => d.PermissionCode).Distinct())
                    {
                        context.UserPermissions.Add(new UserPermission { UserId = user.Key, PermissionCode = code });
                    }
                }
                await context.SaveChangesAsync();
            }
        }
    }
}
