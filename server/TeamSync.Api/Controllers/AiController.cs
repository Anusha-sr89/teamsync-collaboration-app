using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeamSync.Api.DTOs;
using TeamSync.Api.Services;

namespace TeamSync.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/ai")]
public class AiController : ControllerBase
{
    private readonly IAiSuggestionService _ai;

    public AiController(IAiSuggestionService ai)
    {
        _ai = ai;
    }

    // Powers three "smart suggestion" surfaces in the UI:
    //  - mode=task-breakdown: turns a vague task title into actionable subtasks (task board "✨ Suggest" button)
    //  - mode=summary:        condenses a channel's recent messages (chat header "Summarize" button)
    //  - mode=reply:          drafts a quick reply suggestion in the chat composer
    [HttpPost("suggest")]
    public async Task<ActionResult<AiSuggestResponse>> Suggest(AiSuggestRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Prompt)) return BadRequest(new { error = "Prompt is required." });
        var suggestion = await _ai.GetSuggestionAsync(request.Prompt, request.Context, request.Mode, ct);
        return Ok(new AiSuggestResponse(suggestion));
    }
}
