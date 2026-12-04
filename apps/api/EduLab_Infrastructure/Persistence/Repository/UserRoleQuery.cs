using EduLab_Domain.IRepository;
using EduLab_Infrastructure.DB;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EduLab_Infrastructure.Persistence.Repositories
{
    /// <summary>
    /// Batched SQL Server query for resolving Identity role names across multiple user IDs in one query.
    /// </summary>
    public class UserRoleQuery : IUserRoleQuery
    {
        private readonly ApplicationDbContext _context;

        public UserRoleQuery(ApplicationDbContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public async Task<Dictionary<string, List<string>>> GetRolesForUsersAsync(
            IReadOnlyCollection<string> userIds,
            CancellationToken cancellationToken = default)
        {
            if (userIds == null || userIds.Count == 0)
            {
                return new Dictionary<string, List<string>>(StringComparer.Ordinal);
            }

            var pairs = await (
                from ur in _context.UserRoles.AsNoTracking()
                join r in _context.Roles.AsNoTracking() on ur.RoleId equals r.Id
                where userIds.Contains(ur.UserId) && r.Name != null
                select new { ur.UserId, RoleName = r.Name! })
                .ToListAsync(cancellationToken);

            var map = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var pair in pairs)
            {
                if (!map.TryGetValue(pair.UserId, out var list))
                {
                    list = new List<string>();
                    map[pair.UserId] = list;
                }
                list.Add(pair.RoleName);
            }

            return map;
        }
    }
}
