using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace EduLab_Domain.IRepository
{
    /// <summary>
    /// Batched read-only query interface for resolving role names for a page of users without N+1 queries.
    /// </summary>
    public interface IUserRoleQuery
    {
        Task<Dictionary<string, List<string>>> GetRolesForUsersAsync(
            IReadOnlyCollection<string> userIds,
            CancellationToken cancellationToken = default);
    }
}
