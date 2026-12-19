namespace EdgePilot.Core;

/// <summary>
/// Decides where a task runs. The rules are deliberately explicit so that product,
/// privacy and engineering reviews can read them, and every decision carries a reason.
/// </summary>
public sealed class HybridRouter
{
    private static readonly IReadOnlyList<ExecutionTarget> None = Array.Empty<ExecutionTarget>();

    public RouteDecision Decide(TaskProfile task, Sensitivity sensitivity, DeviceCapabilities caps, RoutingPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(caps);
        ArgumentNullException.ThrowIfNull(policy);

        bool cloudAllowed = policy.AllowCloud && caps.IsOnline &&
                            (sensitivity != Sensitivity.Confidential || policy.AllowCloudForConfidential);
        bool memoryFits = caps.AvailableMemoryGb - task.LocalMemoryGb >= policy.MemoryHeadroomGb;
        List<ExecutionTarget> locals = LocalTargets(caps);
        List<ExecutionTarget> localFallbacks = locals.Skip(1).ToList();

        if (task.NeedsLargeModel)
        {
            if (cloudAllowed)
            {
                return new RouteDecision(ExecutionTarget.Cloud,
                    "Task needs a large model; cloud is allowed for this data.",
                    memoryFits ? locals : None);
            }
            if (memoryFits)
            {
                return new RouteDecision(locals[0],
                    "Task needs a large model but cloud is not allowed; running the local model.",
                    localFallbacks);
            }
            return new RouteDecision(ExecutionTarget.Unavailable,
                "Task needs a large model, cloud is not allowed and memory is insufficient.", None);
        }

        if (!memoryFits)
        {
            return cloudAllowed
                ? new RouteDecision(ExecutionTarget.Cloud,
                    "Not enough free memory to load the local model without hurting other apps.", None)
                : new RouteDecision(ExecutionTarget.Unavailable,
                    "Not enough free memory and cloud is not allowed.", None);
        }

        if (caps.OnBattery && !caps.HasNpu && cloudAllowed && policy.PreferCloudOnBatteryWithoutNpu)
        {
            return new RouteDecision(ExecutionTarget.Cloud,
                "On battery without an NPU; offloading saves power. Local runs if cloud fails.", locals);
        }

        List<ExecutionTarget> fallbacks = localFallbacks;
        if (cloudAllowed) fallbacks.Add(ExecutionTarget.Cloud);
        string cloudNote = cloudAllowed ? "cloud is a fallback" : "cloud is not allowed";
        return new RouteDecision(locals[0], $"Runs locally on {locals[0]}; {cloudNote}.", fallbacks);
    }

    private static List<ExecutionTarget> LocalTargets(DeviceCapabilities caps)
    {
        var targets = new List<ExecutionTarget>();
        if (caps.HasNpu) targets.Add(ExecutionTarget.LocalNpu);
        if (caps.HasGpu) targets.Add(ExecutionTarget.LocalGpu);
        targets.Add(ExecutionTarget.LocalCpu); // CPU is always the last local option
        return targets;
    }
}
