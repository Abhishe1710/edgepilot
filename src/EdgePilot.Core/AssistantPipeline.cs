namespace EdgePilot.Core;

public sealed record AssistantResult(UserRequest Request, TaskProfile Task, RouteDecision Decision, ExecutionReport Execution);

/// <summary>
/// End-to-end flow: user input + app context -> task -> routing decision -> resilient execution.
/// Each stage is an interface so capture, models and UI can change without touching the others.
/// </summary>
public sealed class AssistantPipeline
{
    public static readonly TaskProfile Summarize = new("summarize", LatencyBudgetMs: 1500, LocalMemoryGb: 0.5, NeedsLargeModel: false);
    public static readonly TaskProfile Rewrite = new("rewrite", LatencyBudgetMs: 3000, LocalMemoryGb: 4.0, NeedsLargeModel: true);

    private readonly HybridRouter _router;
    private readonly ResilientExecutor _executor;
    private readonly Func<DeviceCapabilities> _capabilities;
    private readonly RoutingPolicy _policy;
    private readonly LatencyTracker _latency = new();

    public AssistantPipeline(HybridRouter router, ResilientExecutor executor, Func<DeviceCapabilities> capabilities, RoutingPolicy policy)
    {
        _router = router;
        _executor = executor;
        _capabilities = capabilities;
        _policy = policy;
    }

    public LatencyTracker Latency => _latency;

    public static TaskProfile Classify(UserRequest request) =>
        request.Text.Contains("rewrite", StringComparison.OrdinalIgnoreCase) ||
        request.Text.Contains("polish", StringComparison.OrdinalIgnoreCase)
            ? Rewrite
            : Summarize;

    public async Task<AssistantResult> HandleAsync(UserRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var task = Classify(request);
        var decision = _router.Decide(task, request.Sensitivity, _capabilities(), _policy);
        string content = request.Context?.SelectedText is { Length: > 0 } selected ? selected : request.Text;
        string instruction = task == Rewrite
            ? "Rewrite the text clearly and professionally."
            : "Summarize the text in three sentences.";
        var execution = await _executor.ExecuteAsync(decision, instruction, content, cancellationToken).ConfigureAwait(false);
        if (execution.Succeeded) _latency.Record(execution.Attempts.Sum(a => a.ElapsedMs));
        return new AssistantResult(request, task, decision, execution);
    }
}
