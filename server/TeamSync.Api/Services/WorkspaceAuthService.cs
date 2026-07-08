using Microsoft.EntityFrameworkCore;
using TeamSync.Api.Data;
using TeamSync.Api.Models;

namespace TeamSync.Api.Services;

public interface IWorkspaceAuthService
{
    Task<WorkspaceRole?> GetRoleAsync(Guid workspaceId, string userId);
    Task<bool> HasMinimumRoleAsync(Guid workspaceId, string userId, WorkspaceRole minimumRole);
}

// Centralizes the RBAC check so every controller asks the same question the same way:
// "does this user hold at least this role in this specific workspace?" Roles are workspace-scoped
// (a user can be Owner of one workspace and Guest in another), so this can't live as a JWT claim -
// it has to be re-checked against WorkspaceMember on every request.
public class WorkspaceAuthService : IWorkspaceAuthService
{
    private readonly ApplicationDbContext _db;

    public WorkspaceAuthService(ApplicationDbContext db)
    {
        _db = db;
    }

    public async Task<WorkspaceRole?> GetRoleAsync(Guid workspaceId, string userId)
    {
        var member = await _db.WorkspaceMembers
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.WorkspaceId == workspaceId && m.UserId == userId);
        return member?.Role;
    }

    public async Task<bool> HasMinimumRoleAsync(Guid workspaceId, string userId, WorkspaceRole minimumRole)
    {
        var role = await GetRoleAsync(workspaceId, userId);
        // Lower enum value = higher privilege (Owner=0 ... Guest=3)
        return role.HasValue && (int)role.Value <= (int)minimumRole;
    }
}
