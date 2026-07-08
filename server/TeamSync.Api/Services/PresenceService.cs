using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;

namespace TeamSync.Api.Services;

public record PresenceInfo(string UserId, string DisplayName, string AvatarColor, string Status, DateTime LastSeenUtc);

public interface IPresenceService
{
    Task SetOnlineAsync(Guid workspaceId, PresenceInfo info);
    Task SetOfflineAsync(Guid workspaceId, string userId);
    Task<List<PresenceInfo>> GetOnlineUsersAsync(Guid workspaceId);
}

// Presence is intentionally stored in IDistributedCache rather than the SQL database:
// it's high-churn, short-lived data (a user's online/offline flicker) that would otherwise
// hammer SQL Server with writes on every connect/disconnect. In production this resolves to
// Azure Cache for Redis (see Program.cs UseRedis flag), which is also what lets presence stay
// consistent when the API is horizontally scaled across multiple instances behind a load balancer -
// every instance reads/writes the same shared cache instead of keeping state in local memory.
public class PresenceService : IPresenceService
{
    private readonly IDistributedCache _cache;
    private static readonly TimeSpan PresenceTtl = TimeSpan.FromMinutes(5);

    public PresenceService(IDistributedCache cache)
    {
        _cache = cache;
    }

    private static string Key(Guid workspaceId) => $"presence:workspace:{workspaceId}";

    public async Task SetOnlineAsync(Guid workspaceId, PresenceInfo info)
    {
        var users = await GetOnlineUsersAsync(workspaceId);
        users.RemoveAll(u => u.UserId == info.UserId);
        users.Add(info with { LastSeenUtc = DateTime.UtcNow });
        await SaveAsync(workspaceId, users);
    }

    public async Task SetOfflineAsync(Guid workspaceId, string userId)
    {
        var users = await GetOnlineUsersAsync(workspaceId);
        users.RemoveAll(u => u.UserId == userId);
        await SaveAsync(workspaceId, users);
    }

    public async Task<List<PresenceInfo>> GetOnlineUsersAsync(Guid workspaceId)
    {
        var raw = await _cache.GetStringAsync(Key(workspaceId));
        if (string.IsNullOrEmpty(raw)) return new List<PresenceInfo>();
        var list = JsonSerializer.Deserialize<List<PresenceInfo>>(raw) ?? new List<PresenceInfo>();
        // Drop stale entries (e.g. a client that dropped without a clean disconnect)
        return list.Where(u => DateTime.UtcNow - u.LastSeenUtc < PresenceTtl).ToList();
    }

    private async Task SaveAsync(Guid workspaceId, List<PresenceInfo> users)
    {
        await _cache.SetStringAsync(Key(workspaceId), JsonSerializer.Serialize(users),
            new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = PresenceTtl });
    }
}
