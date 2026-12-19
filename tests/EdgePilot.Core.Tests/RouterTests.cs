using EdgePilot.Core;
using Xunit;

namespace EdgePilot.Core.Tests;

public class RouterTests
{
    private static readonly HybridRouter Router = new();
    private static readonly RoutingPolicy Policy = new();
    private static readonly TaskProfile Small = new("small", 1000, LocalMemoryGb: 0.5, NeedsLargeModel: false);
    private static readonly TaskProfile Large = new("large", 3000, LocalMemoryGb: 6, NeedsLargeModel: true);

    private static DeviceCapabilities Device(bool npu = false, bool gpu = false, double mem = 16, bool battery = false, bool online = true) =>
        new(npu, gpu, mem, battery, online, 8);

    [Fact]
    public void PrefersNpuThenGpuThenCpuThenCloud()
    {
        var d = Router.Decide(Small, Sensitivity.Internal, Device(npu: true, gpu: true), Policy);
        Assert.Equal(new[] { ExecutionTarget.LocalNpu, ExecutionTarget.LocalGpu, ExecutionTarget.LocalCpu, ExecutionTarget.Cloud }, d.Order);
    }

    [Fact]
    public void ConfidentialDataNeverGoesToCloudByDefault()
    {
        var d = Router.Decide(Large, Sensitivity.Confidential, Device(mem: 32), Policy);
        Assert.Equal(ExecutionTarget.LocalCpu, d.Target);
        Assert.DoesNotContain(ExecutionTarget.Cloud, d.Order);
    }

    [Fact]
    public void LargeModelGoesToCloudWhenAllowed()
    {
        var d = Router.Decide(Large, Sensitivity.Public, Device(mem: 7), Policy);
        Assert.Equal(ExecutionTarget.Cloud, d.Target);
        Assert.Empty(d.Fallbacks); // 7 GB - 6 GB leaves less than the 2 GB headroom
    }

    [Fact]
    public void OfflineDeviceStaysLocal()
    {
        var d = Router.Decide(Small, Sensitivity.Public, Device(gpu: true, online: false), Policy);
        Assert.Equal(new[] { ExecutionTarget.LocalGpu, ExecutionTarget.LocalCpu }, d.Order);
    }

    [Fact]
    public void BatteryWithoutNpuOffloadsButKeepsLocalFallback()
    {
        var d = Router.Decide(Small, Sensitivity.Internal, Device(battery: true), Policy);
        Assert.Equal(ExecutionTarget.Cloud, d.Target);
        Assert.Contains(ExecutionTarget.LocalCpu, d.Fallbacks);
    }

    [Fact]
    public void NoMemoryAndNoCloudIsUnavailable()
    {
        var d = Router.Decide(Small, Sensitivity.Confidential, Device(mem: 2), Policy);
        Assert.Equal(ExecutionTarget.Unavailable, d.Target);
        Assert.Empty(d.Order);
    }
}
