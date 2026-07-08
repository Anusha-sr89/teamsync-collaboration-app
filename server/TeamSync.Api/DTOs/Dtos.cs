using TeamSync.Api.Models;

namespace TeamSync.Api.DTOs;

public record RegisterRequest(string Email, string Password, string DisplayName);
public record LoginRequest(string Email, string Password);
public record AuthResponse(string Token, DateTime ExpiresAtUtc, UserDto User);
public record UserDto(string Id, string Email, string DisplayName, string AvatarColor);

public record CreateWorkspaceRequest(string Name, string? Description);
public record WorkspaceDto(Guid Id, string Name, string Slug, string? Description, WorkspaceRole MyRole, int MemberCount);

public record InviteMemberRequest(string Email, WorkspaceRole Role);

public record CreateChannelRequest(string Name, bool IsPrivate);
public record ChannelDto(Guid Id, string Name, bool IsPrivate);

public record SendMessageRequest(string Body);
public record MessageDto(Guid Id, Guid ChannelId, string AuthorUserId, string AuthorName, string AuthorAvatarColor, string Body, DateTime SentAtUtc, bool IsAiGenerated);

public record CreateBoardRequest(string Name);
public record BoardDto(Guid Id, string Name, List<ColumnDto> Columns);
public record ColumnDto(Guid Id, string Name, int Order, List<TaskCardDto> Cards);

public record CreateTaskRequest(Guid ColumnId, string Title, string? Description, TaskPriority Priority, string? AssigneeUserId, DateTime? DueDateUtc);
public record MoveTaskRequest(Guid TaskId, Guid TargetColumnId, int NewOrder);
public record TaskCardDto(Guid Id, Guid ColumnId, string Title, string? Description, TaskPriority Priority, string? AssigneeUserId, int Order, DateTime? DueDateUtc);

public record AiSuggestRequest(string Prompt, string Context, string Mode); // Mode: "task-breakdown" | "reply" | "summary"
public record AiSuggestResponse(string Suggestion);
