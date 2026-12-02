using AgentOrchestrator.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace AgentOrchestrator.Api.Hubs;

/// <summary>
/// Real-time channel for the dashboard. Clients join one group per workflow they are watching
/// and, optionally, the global feed used by the workflow list. Connections must present a valid
/// access token (the <c>access_token</c> query parameter for WebSockets) for an Operator or Admin.
/// </summary>
[Authorize(Policy = AuthPolicies.Operator)]
public sealed class WorkflowHub : Hub<IWorkflowClient>
{
    public const string Route = "/hubs/workflows";
    public const string AllWorkflowsGroup = "workflows:all";

    public static string GroupFor(Guid workflowRunId) => $"workflow:{workflowRunId:N}";

    public Task SubscribeToWorkflow(Guid workflowRunId) =>
        Groups.AddToGroupAsync(Context.ConnectionId, GroupFor(workflowRunId), Context.ConnectionAborted);

    public Task UnsubscribeFromWorkflow(Guid workflowRunId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupFor(workflowRunId), Context.ConnectionAborted);

    public Task SubscribeToAll() =>
        Groups.AddToGroupAsync(Context.ConnectionId, AllWorkflowsGroup, Context.ConnectionAborted);

    public Task UnsubscribeFromAll() =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, AllWorkflowsGroup, Context.ConnectionAborted);
}
