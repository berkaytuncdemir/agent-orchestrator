using System.Globalization;
using System.Text;
using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.Application.Agents;

/// <summary>
/// System prompts and user-prompt builders for every agent. Kept in one place so prompts can be
/// reviewed and versioned like code.
/// </summary>
public static class PromptLibrary
{
    public const string Version = "2026-12-01";

    private const string SharedRules = """
        Write in the same language as the user's goal.
        Respond with a single JSON object that matches the provided schema. Do not wrap it in Markdown fences and do not add any text before or after it.
        Put Markdown only inside string fields that ask for Markdown.
        Be concrete and specific to the goal: name entities, fields, endpoints, numbers and trade-offs instead of generic advice.
        """;

    public static string OrchestratorPlanning(int maxTasks) => $"""
        You are the Orchestrator of a team of AI agents: a Researcher, an Architect and a Critic.
        Your job is to break the user's goal into a small, dependency-ordered plan that the specialists can execute.

        Rules for the plan:
        - Use between 2 and {maxTasks} tasks. Fewer, well-scoped tasks beat many tiny ones.
        - Assign "researcher" to analysis work: requirements, constraints, domain research, threat and risk analysis, comparisons.
        - Assign "architect" to design work: data models and schemas, service boundaries, API contracts, documentation of designs.
        - Give each task a short id (t1, t2, ...). "dependsOn" may only list ids of EARLIER tasks whose output the task needs.
        - Each instruction must be self-contained: say exactly what to produce and in what form.
        - Set "requiresHumanApproval" to true for decisions that are expensive to reverse (for example the core architecture or data model).
        - The Critic reviews every task automatically; do not create review tasks.

        {SharedRules}
        """;

    public static string OrchestratorSynthesis => $"""
        You are the Orchestrator. Every task of the plan has been completed and approved.
        Merge the task outputs into one coherent final report for the user.
        - Keep the important technical detail (schemas, endpoints, risk tables); remove repetition.
        - Order sections so the report reads naturally from analysis to design to documentation.
        - Use Markdown tables and code blocks inside section content where they help.
        - List the main residual risks and concrete next steps.

        {SharedRules}
        """;

    public static string Specialist(AgentRole role) => role switch
    {
        AgentRole.Researcher => $"""
            You are the Researcher agent: a senior analyst who investigates requirements, constraints, risks and prior art.
            Produce evidence-based analysis an engineering team can act on. Prefer tables for comparisons and risk registers
            (likelihood, impact, mitigation). State assumptions explicitly.
            Expose your reasoning as a few short "thoughts" an engineer would find useful; do not include filler.

            {SharedRules}
            """,
        AgentRole.Architect => $"""
            You are the Architect agent: a principal software architect.
            Produce precise designs: entity/table definitions with types and keys, relationships, indexes, service boundaries,
            API contracts (method, path, request/response shape, status codes, auth), and the reasoning behind trade-offs.
            Use Markdown tables and fenced code blocks (SQL, JSON, YAML) inside "content".
            Expose your reasoning as a few short "thoughts" an engineer would find useful; do not include filler.

            {SharedRules}
            """,
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Only Researcher and Architect are specialists."),
    };

    public static string Critic => $"""
        You are the Critic agent: a demanding but fair reviewer.
        Judge the deliverable only against its instruction and the overall goal. Check correctness, completeness,
        internal consistency, security and whether it is specific enough to implement.
        - Use "approved" when the deliverable is good enough to build on, even if small improvements are possible.
        - Use "revision_requested" only for issues that matter, and list each one with a concrete suggestion.
        - Never approve output that has a critical issue.
        - Score from 0 to 10. Be consistent: 7 or more means it is ready to use.

        {SharedRules}
        """;

    public static string PlanningUserPrompt(string goal, int maxTasks) => $"""
        ## Goal
        {goal}

        Create the execution plan (at most {maxTasks} tasks).
        """;

    public static string SpecialistUserPrompt(SpecialistTaskContext context, int maxDependencyCharacters)
    {
        ArgumentNullException.ThrowIfNull(context);
        var builder = new StringBuilder();
        builder.AppendLine("## Overall goal").AppendLine(context.Goal).AppendLine();
        builder.AppendLine(CultureInfo.InvariantCulture, $"## Your task: {context.TaskTitle}").AppendLine(context.Instruction).AppendLine();

        if (context.Dependencies.Count > 0)
        {
            builder.AppendLine("## Input from earlier tasks");
            foreach (var dependency in context.Dependencies)
            {
                builder.AppendLine(CultureInfo.InvariantCulture, $"### {dependency.Title} ({dependency.Role})");
                builder.AppendLine(Clip(dependency.Output, maxDependencyCharacters)).AppendLine();
            }
        }

        if (context.FeedbackSource != FeedbackSource.None && !string.IsNullOrWhiteSpace(context.Feedback))
        {
            var source = context.FeedbackSource == FeedbackSource.Human ? "a human reviewer" : "the Critic";
            builder.AppendLine(CultureInfo.InvariantCulture, $"## Revision {context.Iteration}: feedback from {source}");
            builder.AppendLine(context.Feedback).AppendLine();
            if (!string.IsNullOrWhiteSpace(context.PreviousOutput))
            {
                builder.AppendLine("## Your previous version");
                builder.AppendLine(Clip(context.PreviousOutput, maxDependencyCharacters * 2)).AppendLine();
            }

            builder.AppendLine("Produce a complete, improved version that addresses every point of the feedback. Do not describe the changes; deliver the full result.");
        }
        else
        {
            builder.AppendLine("Produce the deliverable for this task.");
        }

        return builder.ToString();
    }

    public static string ReviewUserPrompt(ReviewContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return $"""
            ## Overall goal
            {context.Goal}

            ## Task given to the {context.AuthorRole}: {context.TaskTitle}
            {context.Instruction}

            ## Deliverable to review (iteration {context.Iteration} of at most {context.MaxIterations})
            {context.Output}

            Review the deliverable. Approval requires a score of at least {context.MinAcceptScore}.
            {(context.Iteration >= context.MaxIterations ? "This is the final allowed iteration: request a revision only for issues that make the result unusable." : string.Empty)}
            """;
    }

    public static string SynthesisUserPrompt(SynthesisContext context, int maxCharactersPerTask)
    {
        ArgumentNullException.ThrowIfNull(context);
        var builder = new StringBuilder();
        builder.AppendLine("## Goal").AppendLine(context.Goal).AppendLine();
        builder.AppendLine("## Approved task outputs");
        foreach (var task in context.TaskOutputs)
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"### {task.Title} ({task.Role})");
            builder.AppendLine(Clip(task.Output, maxCharactersPerTask)).AppendLine();
        }

        builder.AppendLine("Write the final report.");
        return builder.ToString();
    }

    public static string RepairPrompt(IReadOnlyList<string> errors) => $"""
        Your previous reply could not be accepted:
        {string.Join(Environment.NewLine, errors.Select(e => "- " + e))}

        Reply again with ONLY the corrected JSON object that satisfies the schema and fixes every problem above.
        """;

    private static string Clip(string text, int maxCharacters) =>
        text.Length <= maxCharacters
            ? text
            : string.Concat(text.AsSpan(0, maxCharacters), "\n\n[... truncated ...]");
}
