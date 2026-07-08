using Microsoft.AspNetCore.Authorization;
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
[Route("api/channels")]
public class ChannelsController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly IWorkspaceAuthService _auth;

    public ChannelsController(ApplicationDbContext db, IWorkspaceAuthService auth)
    {
        _db = db;
        _auth = auth;
    }

    private string CurrentUserId => User.FindFirstValue(JwtRegisteredClaimNames.Sub)!;

    [HttpGet("{channelId:guid}/messages")]
    public async Task<ActionResult<List<MessageDto>>> GetMessages(Guid channelId, [FromQuery] int take = 50)
    {
        var channel = await _db.Channels.FindAsync(channelId);
        if (channel == null) return NotFound();
        if (!await _auth.HasMinimumRoleAsync(channel.WorkspaceId, CurrentUserId, WorkspaceRole.Guest)) return Forbid();

        var messages = await _db.ChannelMessages
            .Include(m => m.Author)
            .Where(m => m.ChannelId == channelId)
            .OrderByDescending(m => m.SentAtUtc)
            .Take(take)
            .OrderBy(m => m.SentAtUtc)
            .Select(m => new MessageDto(m.Id, m.ChannelId, m.AuthorUserId, m.Author.DisplayName, m.Author.AvatarColor, m.Body, m.SentAtUtc, m.IsAiGenerated))
            .ToListAsync();

        return Ok(messages);
    }

    // Messages are written here over plain HTTP (reliable, retryable, normal status codes)
    // and the caller is responsible for also calling hub.BroadcastMessage with the returned DTO
    // so every connected client sees it instantly. See CollaborationHub.BroadcastMessage.
    [HttpPost("{channelId:guid}/messages")]
    public async Task<ActionResult<MessageDto>> SendMessage(Guid channelId, SendMessageRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Body)) return BadRequest(new { error = "Message body cannot be empty." });

        var channel = await _db.Channels.FindAsync(channelId);
        if (channel == null) return NotFound();
        if (!await _auth.HasMinimumRoleAsync(channel.WorkspaceId, CurrentUserId, WorkspaceRole.Guest)) return Forbid();

        var message = new ChannelMessage { ChannelId = channelId, AuthorUserId = CurrentUserId, Body = request.Body };
        _db.ChannelMessages.Add(message);
        await _db.SaveChangesAsync();

        var author = await _db.Users.FindAsync(CurrentUserId);
        var dto = new MessageDto(message.Id, channelId, CurrentUserId, author!.DisplayName, author.AvatarColor, message.Body, message.SentAtUtc, false);
        return Ok(dto);
    }
}
