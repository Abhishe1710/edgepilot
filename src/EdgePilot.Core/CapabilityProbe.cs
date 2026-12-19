using System.Net.NetworkInformation;

namespace EdgePilot.Core;

/// <summary>Builds <see cref="DeviceCapabilities"/> from the inference providers the runtime reports.</summary>
public static class CapabilityProbe
{
    private static readonly string[] NpuProviders = { "QNNExecutionProvider", "VitisAIExecutionProvider" };
    private static readonly string[] GpuProviders = { "DmlExecutionProvider", "CUDAExecutionProvider" };

    public static DeviceCapabilities FromProviders(IEnumerable<string> providers, bool onBattery, bool? online = null)
    {
        var set = new HashSet<string>(providers, StringComparer.OrdinalIgnoreCase);
        double memoryGb = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024.0 * 1024 * 1024);
        return new DeviceCapabilities(
            HasNpu: NpuProviders.Any(set.Contains),
            HasGpu: GpuProviders.Any(set.Contains),
            AvailableMemoryGb: memoryGb,
            OnBattery: onBattery,
            IsOnline: online ?? NetworkInterface.GetIsNetworkAvailable(),
            LogicalCores: Environment.ProcessorCount);
    }
}
