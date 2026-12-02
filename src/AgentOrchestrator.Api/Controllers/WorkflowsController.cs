using AgentOrchestrator.Application.Workflows;
using AgentOrchestrator.Application.Workflows.Dtos;
using AgentOrchestrator.Application.Workflows.Requests;
using AgentOrchestrator.Domain.Enums;
using AgentOrchestrator.Api.RateLimiting;
using AgentOrchestrator.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AgentOrchestrator.Api.Controllers;

/// <summary>
/// Create, inspect, steer and cancel multi-agent workflows. Every endpoint needs an Operator or
/// Admin; steering (approvals, cancel) is further limited to the workflow's owner or an Admin.
/// </summary>
[ApiController]
[Authorize(Policy = AuthPolicies.Operator)]
[EnableRateLimiting(RateLimitPolicies.Api)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
[Route("api/workflows")]
[Produces("application/json")]
public sealed class WorkflowsController : ControllerBase
{
    private readonly IWorkflowService _workflows;

    public WorkflowsController(IWorkflowService workflows)
    {
        _workflows = workflows;
    }

    /// <summary>Queues a new workflow for the given goal.</summary>
    [HttpPost]
    [EnableRateLimiting(RateLimitPolicies.WorkflowCreate)]
    [ProducesResponseType<WorkflowDetailDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<WorkflowDetailDto>> Create([FromBody] CreateWorkflowRequest request, CancellationToken cancellationToken)
    {
        var created = await _workflows.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    /// <summary>Lists workflows, newest first.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<WorkflowSummaryDto>>(StatusCodes.Status200OK)]
    public Task<PagedResult<WorkflowSummaryDto>> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] WorkflowStatus? status = null,
        CancellationToken cancellationToken = default) =>
        _workflows.ListAsync(page, pageSize, status, cancellationToken);

    /// <summary>Full workflow state including every agent step (the node graph).</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<WorkflowDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<WorkflowDetailDto> Get(Guid id, CancellationToken cancellationToken) =>
        _workflows.GetAsync(id, cancellationToken);

    /// <summary>Agent log entries after a sequence number (used to replay the live terminal after reconnecting).</summary>
    [HttpGet("{id:guid}/messages")]
    [ProducesResponseType<IReadOnlyList<AgentMessageDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<IReadOnlyList<AgentMessageDto>> Messages(
        Guid id,
        [FromQuery] long afterSequence = 0,
        [FromQuery] int limit = 500,
        CancellationToken cancellationToken = default) =>
        _workflows.GetMessagesAsync(id, afterSequence, limit, cancellationToken);

    /// <summary>Token, cost and latency metrics per role and per step.</summary>
    [HttpGet("{id:guid}/metrics")]
    [ProducesResponseType<WorkflowMetricsDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<WorkflowMetricsDto> Metrics(Guid id, CancellationToken cancellationToken) =>
        _workflows.GetMetricsAsync(id, cancellationToken);

    /// <summary>Delivers a human decision (Approve, Revise with feedback, Abort) to a paused workflow.</summary>
    [HttpPost("{id:guid}/approvals")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SubmitApproval(Guid id, [FromBody] SubmitApprovalRequest request, CancellationToken cancellationToken)
    {
        await _workflows.SubmitApprovalAsync(id, request, cancellationToken);
        return Accepted();
    }

    /// <summary>Cancels a queued, running or paused workflow.</summary>
    [HttpPost("{id:guid}/cancel")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Cancel(Guid id, [FromBody] CancelWorkflowRequest? request, CancellationToken cancellationToken)
    {
        await _workflows.CancelAsync(id, request ?? new CancelWorkflowRequest(), cancellationToken);
        return Accepted();
    }
}
