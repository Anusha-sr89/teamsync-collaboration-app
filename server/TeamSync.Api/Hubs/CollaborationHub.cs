using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using System.Security.Claims;
using TeamSync.Api.Services;

namespace TeamSync.Api.Hubs;

[Authorize]
public class CollaborationHub : Hub
{
    private readonly IPresenceService _presence;
    private readonly IWorkspaceAuthService _auth;

    public CollaborationHub(IPresenceService presence, IWorkspaceAuthService auth)
    {
        _presence = presence;
        _auth = auth;
    }

    private string UserId => Context.User!.FindFirstValue(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Sub)!;
    private string DisplayName => Context.User!.FindFirstValue("displayName") ?? "Unknown";
    private string AvatarColor => Context.User!.FindFirstValue("avatarColor") ?? "#6366F1";

    // Clients call this right after connecting to join the SignalR group for a workspace
    // and register themselves as online. All chat/task/cursor events for a workspace are
    // broadcast only within its group, so workspaces never see each other's traffic.
    public async Task JoinWorkspace(string workspaceIdRaw)
    {
        var workspaceId = Guid.Parse(workspaceIdRaw);
        if (!await _auth.HasMinimumRoleAsync(workspaceId, UserId, Models.WorkspaceRole.Guest))
            throw new HubException("You are not a member of this workspace.");

        await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(workspaceId));

        await _presence.SetOnlineAsync(workspaceId, new PresenceInfo(UserId, DisplayName, AvatarColor, "online", DateTime.UtcNow));
        var onlineUsers = await _presence.GetOnlineUsersAsync(workspaceId);

        await Clients.Group(GroupName(workspaceId)).SendAsync("PresenceUpdated", onlineUsers);
    }

    public async Task LeaveWorkspace(string workspaceIdRaw)
    {
        var workspaceId = Guid.Parse(workspaceIdRaw);
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(workspaceId));
        await _presence.SetOfflineAsync(workspaceId, UserId);
        var onlineUsers = await _presence.GetOnlineUsersAsync(workspaceId);
        await Clients.Group(GroupName(workspaceId)).SendAsync("PresenceUpdated", onlineUsers);
    }

    // Broadcasts a chat message that was already persisted via REST (POST /api/channels/{id}/messages).
    // Persistence and broadcast are split deliberately: REST gives us a reliable, retryable write path
    // with normal HTTP status codes, while SignalR fans the result out to everyone live. The hub
    // itself never writes to SQL Server.
    public async Task BroadcastMessage(string workspaceIdRaw, object messageDto)
    {
        var workspaceId = Guid.Parse(workspaceIdRaw);
        await Clients.Group(GroupName(workspaceId)).SendAsync("MessageReceived", messageDto);
    }

    // Typing indicator - ephemeral, never persisted, just relayed to the rest of the group.
    public async Task NotifyTyping(string workspaceIdRaw, string channelId)
    {
        var workspaceId = Guid.Parse(workspaceIdRaw);
        await Clients.OthersInGroup(GroupName(workspaceId)).SendAsync("UserTyping", new { channelId, userId = UserId, displayName = DisplayName });
    }

    // Live cursor position on the task board / document canvas, throttled client-side.
    public async Task UpdateCursor(string workspaceIdRaw, double x, double y)
    {
        var workspaceId = Guid.Parse(workspaceIdRaw);
        await Clients.OthersInGroup(GroupName(workspaceId)).SendAsync("CursorMoved", new { userId = UserId, displayName = DisplayName, avatarColor = AvatarColor, x, y });
    }

    // Broadcasts a task card move (drag-and-drop across columns) that was already persisted via REST.
    public async Task BroadcastTaskMoved(string workspaceIdRaw, object taskMovedPayload)
    {
        var workspaceId = Guid.Parse(workspaceIdRaw);
        await Clients.OthersInGroup(GroupName(workspaceId)).SendAsync("TaskMoved", taskMovedPayload);
    }

    public async Task BroadcastTaskCreated(string workspaceIdRaw, object taskDto)
    {
        var workspaceId = Guid.Parse(workspaceIdRaw);
        await Clients.OthersInGroup(GroupName(workspaceId)).SendAsync("TaskCreated", taskDto);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        // Best-effort cleanup; the client also calls LeaveWorkspace explicitly on tab close.
        // We don't know which workspace group(s) this connection was in without extra tracking,
        // so presence TTL (see PresenceService) is the real safety net for ungraceful disconnects.
        await base.OnDisconnectedAsync(exception);
    }

    private static string GroupName(Guid workspaceId) => $"workspace-{workspaceId}";
}
