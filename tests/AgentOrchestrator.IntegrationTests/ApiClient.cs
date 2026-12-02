using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AgentOrchestrator.Application.Workflows.Dtos;
using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.IntegrationTests;

internal static class ApiClient
{
    public static readonly JsonSerializerOptions Json = CreateJson();

    public static async Task<WorkflowDetailDto> CreateAsync(this HttpClient client, object body)
    {
        var response = await client.PostAsJsonAsync("/api/workflows", body, Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<WorkflowDetailDto>(Json))!;
    }

    public static async Task<WorkflowDetailDto> GetWorkflowAsync(this HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<WorkflowDetailDto>($"/api/workflows/{id}", Json))!;

    /// <summary>Polls until the workflow reaches one of the given states.</summary>
    public static async Task<WorkflowDetailDto> WaitForAsync(this HttpClient client, Guid id, params WorkflowStatus[] statuses)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            var workflow = await client.GetWorkflowAsync(id);
            if (statuses.Contains(workflow.Status))
            {
                return workflow;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Workflow {id} stayed in {workflow.Status}; expected {string.Join("/", statuses)}.");
            }

            await Task.Delay(50);
        }
    }

    private static JsonSerializerOptions CreateJson()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
