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
[Route("api")]
public class TasksController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly IWorkspaceAuthService _auth;

    public TasksController(ApplicationDbContext db, IWorkspaceAuthService auth)
    {
        _db = db;
        _auth = auth;
    }

    private string CurrentUserId => User.FindFirstValue(JwtRegisteredClaimNames.Sub)!;

    [HttpGet("workspaces/{workspaceId:guid}/boards")]
    public async Task<ActionResult<List<BoardDto>>> GetBoards(Guid workspaceId)
    {
        if (!await _auth.HasMinimumRoleAsync(workspaceId, CurrentUserId, WorkspaceRole.Guest)) return Forbid();

        var boards = await _db.TaskBoards
            .Include(b => b.Columns).ThenInclude(c => c.Cards)
            .Where(b => b.WorkspaceId == workspaceId)
            .ToListAsync();

        var result = boards.Select(b => new BoardDto(
            b.Id, b.Name,
            b.Columns.OrderBy(c => c.Order).Select(c => new ColumnDto(
                c.Id, c.Name, c.Order,
                c.Cards.OrderBy(t => t.Order).Select(t => new TaskCardDto(
                    t.Id, t.ColumnId, t.Title, t.Description, t.Priority, t.AssigneeUserId, t.Order, t.DueDateUtc
                )).ToList()
            )).ToList()
        )).ToList();

        return Ok(result);
    }

    [HttpPost("boards/{boardId:guid}/tasks")]
    public async Task<ActionResult<TaskCardDto>> CreateTask(Guid boardId, CreateTaskRequest request)
    {
        var board = await _db.TaskBoards.FindAsync(boardId);
        if (board == null) return NotFound();
        if (!await _auth.HasMinimumRoleAsync(board.WorkspaceId, CurrentUserId, WorkspaceRole.Member)) return Forbid();

        var maxOrder = await _db.TaskCards.Where(t => t.ColumnId == request.ColumnId).Select(t => (int?)t.Order).MaxAsync() ?? -1;

        var task = new TaskCard
        {
            ColumnId = request.ColumnId,
            Title = request.Title,
            Description = request.Description,
            Priority = request.Priority,
            AssigneeUserId = request.AssigneeUserId,
            DueDateUtc = request.DueDateUtc,
            Order = maxOrder + 1
        };
        _db.TaskCards.Add(task);
        await _db.SaveChangesAsync();

        return Ok(new TaskCardDto(task.Id, task.ColumnId, task.Title, task.Description, task.Priority, task.AssigneeUserId, task.Order, task.DueDateUtc));
    }

    // Handles drag-and-drop: moving a card to a (possibly different) column at a specific index.
    // Re-numbers the Order field of every card in the target column so the board stays
    // consistently sorted for everyone, then the caller broadcasts the result over SignalR.
    [HttpPut("tasks/move")]
    public async Task<IActionResult> MoveTask(MoveTaskRequest request)
    {
        var task = await _db.TaskCards.Include(t => t.Column).FirstOrDefaultAsync(t => t.Id == request.TaskId);
        if (task == null) return NotFound();

        var targetColumn = await _db.BoardColumns.FindAsync(request.TargetColumnId);
        if (targetColumn == null) return NotFound();

        var board = await _db.TaskBoards.FindAsync(targetColumn.BoardId);
        if (!await _auth.HasMinimumRoleAsync(board!.WorkspaceId, CurrentUserId, WorkspaceRole.Member)) return Forbid();

        task.ColumnId = request.TargetColumnId;
        task.UpdatedAtUtc = DateTime.UtcNow;

        var siblings = await _db.TaskCards.Where(t => t.ColumnId == request.TargetColumnId && t.Id != task.Id)
            .OrderBy(t => t.Order).ToListAsync();
        siblings.Insert(Math.Clamp(request.NewOrder, 0, siblings.Count), task);
        for (int i = 0; i < siblings.Count; i++) siblings[i].Order = i;

        await _db.SaveChangesAsync();
        return Ok(new { message = "Task moved." });
    }

    [HttpPut("tasks/{taskId:guid}")]
    public async Task<ActionResult<TaskCardDto>> UpdateTask(Guid taskId, CreateTaskRequest request)
    {
        var task = await _db.TaskCards.Include(t => t.Column).FirstOrDefaultAsync(t => t.Id == taskId);
        if (task == null) return NotFound();

        var board = await _db.TaskBoards.FindAsync(task.Column.BoardId);
        if (!await _auth.HasMinimumRoleAsync(board!.WorkspaceId, CurrentUserId, WorkspaceRole.Member)) return Forbid();

        task.Title = request.Title;
        task.Description = request.Description;
        task.Priority = request.Priority;
        task.AssigneeUserId = request.AssigneeUserId;
        task.DueDateUtc = request.DueDateUtc;
        task.UpdatedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        return Ok(new TaskCardDto(task.Id, task.ColumnId, task.Title, task.Description, task.Priority, task.AssigneeUserId, task.Order, task.DueDateUtc));
    }

    [HttpDelete("tasks/{taskId:guid}")]
    public async Task<IActionResult> DeleteTask(Guid taskId)
    {
        var task = await _db.TaskCards.Include(t => t.Column).FirstOrDefaultAsync(t => t.Id == taskId);
        if (task == null) return NotFound();

        var board = await _db.TaskBoards.FindAsync(task.Column.BoardId);
        if (!await _auth.HasMinimumRoleAsync(board!.WorkspaceId, CurrentUserId, WorkspaceRole.Member)) return Forbid();

        _db.TaskCards.Remove(task);
        await _db.SaveChangesAsync();
        return NoContent();
    }
}
