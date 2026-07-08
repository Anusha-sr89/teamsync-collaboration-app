using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using TeamSync.Api.Data;
using TeamSync.Api.DTOs;
using TeamSync.Api.Models;
using TeamSync.Api.Services;

namespace TeamSync.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/workspaces")]
public class WorkspacesController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly IWorkspaceAuthService _auth;
    private readonly UserManager<ApplicationUser> _userManager;

    public WorkspacesController(ApplicationDbContext db, IWorkspaceAuthService auth, UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _auth = auth;
        _userManager = userManager;
    }

    private string CurrentUserId => User.FindFirstValue(JwtRegisteredClaimNames.Sub)!;

    [HttpGet]
    public async Task<ActionResult<List<WorkspaceDto>>> GetMyWorkspaces()
    {
        var memberships = await _db.WorkspaceMembers
            .Include(m => m.Workspace)
            .Where(m => m.UserId == CurrentUserId)
            .ToListAsync();

        var result = new List<WorkspaceDto>();
        foreach (var m in memberships)
        {
            var count = await _db.WorkspaceMembers.CountAsync(x => x.WorkspaceId == m.WorkspaceId);
            result.Add(new WorkspaceDto(m.Workspace.Id, m.Workspace.Name, m.Workspace.Slug, m.Workspace.Description, m.Role, count));
        }
        return Ok(result);
    }

    [HttpPost]
    public async Task<ActionResult<WorkspaceDto>> CreateWorkspace(CreateWorkspaceRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name)) return BadRequest(new { error = "Workspace name is required." });

        var slug = Slugify(request.Name);
        if (await _db.Workspaces.AnyAsync(w => w.Slug == slug))
            slug = $"{slug}-{Guid.NewGuid().ToString()[..6]}";

        var workspace = new Workspace
        {
            Name = request.Name,
            Slug = slug,
            Description = request.Description,
            CreatedByUserId = CurrentUserId
        };
        _db.Workspaces.Add(workspace);

        _db.WorkspaceMembers.Add(new WorkspaceMember { WorkspaceId = workspace.Id, UserId = CurrentUserId, Role = WorkspaceRole.Owner });

        // Every new workspace ships with a default channel and board so the UI is never empty.
        var generalChannel = new Channel { WorkspaceId = workspace.Id, Name = "general", IsPrivate = false };
        _db.Channels.Add(generalChannel);

        var board = new TaskBoard { WorkspaceId = workspace.Id, Name = "Main Board" };
        _db.TaskBoards.Add(board);
        var columns = new[] { "Backlog", "In Progress", "Review", "Done" };
        for (int i = 0; i < columns.Length; i++)
            _db.BoardColumns.Add(new BoardColumn { BoardId = board.Id, Name = columns[i], Order = i });

        await _db.SaveChangesAsync();

        return Ok(new WorkspaceDto(workspace.Id, workspace.Name, workspace.Slug, workspace.Description, WorkspaceRole.Owner, 1));
    }

    [HttpPost("{workspaceId:guid}/invite")]
    public async Task<IActionResult> InviteMember(Guid workspaceId, InviteMemberRequest request)
    {
        if (!await _auth.HasMinimumRoleAsync(workspaceId, CurrentUserId, WorkspaceRole.Admin))
            return Forbid();

        var user = await _userManager.FindByEmailAsync(request.Email);
        if (user == null) return NotFound(new { error = "No user found with that email. They need to register first." });

        var already = await _db.WorkspaceMembers.AnyAsync(m => m.WorkspaceId == workspaceId && m.UserId == user.Id);
        if (already) return Conflict(new { error = "User is already a member of this workspace." });

        _db.WorkspaceMembers.Add(new WorkspaceMember { WorkspaceId = workspaceId, UserId = user.Id, Role = request.Role });
        await _db.SaveChangesAsync();
        return Ok(new { message = $"{user.DisplayName} added as {request.Role}." });
    }

    [HttpGet("{workspaceId:guid}/channels")]
    public async Task<ActionResult<List<ChannelDto>>> GetChannels(Guid workspaceId)
    {
        if (!await _auth.HasMinimumRoleAsync(workspaceId, CurrentUserId, WorkspaceRole.Guest)) return Forbid();
        var channels = await _db.Channels.Where(c => c.WorkspaceId == workspaceId)
            .Select(c => new ChannelDto(c.Id, c.Name, c.IsPrivate)).ToListAsync();
        return Ok(channels);
    }

    [HttpPost("{workspaceId:guid}/channels")]
    public async Task<ActionResult<ChannelDto>> CreateChannel(Guid workspaceId, CreateChannelRequest request)
    {
        if (!await _auth.HasMinimumRoleAsync(workspaceId, CurrentUserId, WorkspaceRole.Member)) return Forbid();
        var channel = new Channel { WorkspaceId = workspaceId, Name = request.Name, IsPrivate = request.IsPrivate };
        _db.Channels.Add(channel);
        await _db.SaveChangesAsync();
        return Ok(new ChannelDto(channel.Id, channel.Name, channel.IsPrivate));
    }

    private static string Slugify(string name) =>
        new string(name.ToLowerInvariant().Trim().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray())
            .Trim('-');
}
