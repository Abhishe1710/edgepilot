namespace EdgePilot.Core;

/// <summary>How the user asked for help. Each modality has its own capture path.</summary>
public enum InputModality { Keyboard, Voice, Pen, Camera, Screen }

/// <summary>Data classification of the request. Confidential content never leaves the device by default.</summary>
public enum Sensitivity { Public, Internal, Confidential }

/// <summary>Where a workload runs. Ordered roughly from most to least power-efficient on an AI PC.</summary>
public enum ExecutionTarget { LocalNpu, LocalGpu, LocalCpu, Cloud, Unavailable }

/// <summary>What the user was doing when they invoked the assistant.</summary>
public sealed record AppContextInfo(string ProcessName, string WindowTitle, string? SelectedText = null);

public sealed record UserRequest(
    InputModality Modality,
    string Text,
    AppContextInfo? Context = null,
    Sensitivity Sensitivity = Sensitivity.Internal);

/// <summary>What this machine can do right now.</summary>
public sealed record DeviceCapabilities(
    bool HasNpu,
    bool HasGpu,
    double AvailableMemoryGb,
    bool OnBattery,
    bool IsOnline,
    int LogicalCores);

/// <summary>Resource needs of one assistant task, used for local-vs-cloud decisions.</summary>
public sealed record TaskProfile(
    string Name,
    int LatencyBudgetMs,
    double LocalMemoryGb,
    bool NeedsLargeModel);

/// <summary>Product and enterprise policy that constrains routing.</summary>
public sealed record RoutingPolicy(
    bool AllowCloud = true,
    bool AllowCloudForConfidential = false,
    double MemoryHeadroomGb = 2.0,
    bool PreferCloudOnBatteryWithoutNpu = true);

public sealed record RouteDecision(ExecutionTarget Target, string Reason, IReadOnlyList<ExecutionTarget> Fallbacks)
{
    /// <summary>Targets to try, in order.</summary>
    public IReadOnlyList<ExecutionTarget> Order =>
        Target == ExecutionTarget.Unavailable ? Fallbacks : new[] { Target }.Concat(Fallbacks).ToList();
}

/// <summary>A text-producing engine bound to one execution target (local model, rule engine or cloud API).</summary>
public interface ITextEngine
{
    ExecutionTarget Target { get; }
    string Name { get; }
    Task<string> CompleteAsync(string instruction, string text, CancellationToken cancellationToken);
}
