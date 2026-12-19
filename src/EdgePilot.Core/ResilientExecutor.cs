using System.Diagnostics;

namespace EdgePilot.Core;

public sealed record AttemptRecord(ExecutionTarget Target, bool Succeeded, double ElapsedMs, string? Error);

public sealed record ExecutionReport(string? Output, ExecutionTarget? UsedTarget, string? EngineName, IReadOnlyList<AttemptRecord> Attempts)
{
    public bool Succeeded => Output is not null;
}

/// <summary>
/// Runs the routed targets in order with a per-attempt timeout, so a slow GPU driver or a
/// network outage degrades to the next option instead of failing the user's request.
/// </summary>
public sealed class ResilientExecutor
{
    private readonly Dictionary<ExecutionTarget, ITextEngine> _engines;
    private readonly TimeSpan _attemptTimeout;

    public ResilientExecutor(IEnumerable<ITextEngine> engines, TimeSpan attemptTimeout)
    {
        ArgumentNullException.ThrowIfNull(engines);
        if (attemptTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(attemptTimeout));
        _engines = new Dictionary<ExecutionTarget, ITextEngine>();
        foreach (var engine in engines) _engines.TryAdd(engine.Target, engine);
        _attemptTimeout = attemptTimeout;
    }

    public async Task<ExecutionReport> ExecuteAsync(RouteDecision decision, string instruction, string text, CancellationToken cancellationToken = default)
    {
        var attempts = new List<AttemptRecord>();
        foreach (var target in decision.Order)
        {
            if (!_engines.TryGetValue(target, out var engine))
            {
                attempts.Add(new AttemptRecord(target, false, 0, "No engine registered for this target."));
                continue;
            }

            using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attemptCts.CancelAfter(_attemptTimeout);
            var stopwatch = Stopwatch.StartNew();
            try
            {
                var output = await engine.CompleteAsync(instruction, text, attemptCts.Token).ConfigureAwait(false);
                attempts.Add(new AttemptRecord(target, true, stopwatch.Elapsed.TotalMilliseconds, null));
                return new ExecutionReport(output, target, engine.Name, attempts);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                attempts.Add(new AttemptRecord(target, false, stopwatch.Elapsed.TotalMilliseconds, "Timed out."));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                attempts.Add(new AttemptRecord(target, false, stopwatch.Elapsed.TotalMilliseconds, ex.Message));
            }
        }
        return new ExecutionReport(null, null, null, attempts);
    }
}
