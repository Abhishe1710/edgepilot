using System.Net;
using System.Security.Cryptography;
using System.Text;
using EdgePilot.Core;
using Xunit;

namespace EdgePilot.Core.Tests;

internal sealed class FakeEngine : ITextEngine
{
    private readonly Func<CancellationToken, Task<string>> _behaviour;
    public FakeEngine(ExecutionTarget target, Func<CancellationToken, Task<string>> behaviour) { Target = target; _behaviour = behaviour; }
    public ExecutionTarget Target { get; }
    public string Name => $"fake-{Target}";
    public int Calls { get; private set; }
    public Task<string> CompleteAsync(string instruction, string text, CancellationToken ct) { Calls++; return _behaviour(ct); }
}

public class ExecutionTests
{
    private static RouteDecision Route(params ExecutionTarget[] order) => new(order[0], "test", order.Skip(1).ToList());

    [Fact]
    public async Task FallsBackWhenFirstTargetThrows()
    {
        var gpu = new FakeEngine(ExecutionTarget.LocalGpu, _ => throw new InvalidOperationException("driver reset"));
        var cpu = new FakeEngine(ExecutionTarget.LocalCpu, _ => Task.FromResult("ok"));
        var report = await new ResilientExecutor(new[] { gpu, cpu }, TimeSpan.FromSeconds(1))
            .ExecuteAsync(Route(ExecutionTarget.LocalGpu, ExecutionTarget.LocalCpu), "", "");
        Assert.Equal(ExecutionTarget.LocalCpu, report.UsedTarget);
        Assert.Equal("driver reset", report.Attempts[0].Error);
    }

    [Fact]
    public async Task SlowTargetTimesOutAndNextRuns()
    {
        var cloud = new FakeEngine(ExecutionTarget.Cloud, async ct => { await Task.Delay(5000, ct); return "late"; });
        var cpu = new FakeEngine(ExecutionTarget.LocalCpu, _ => Task.FromResult("fast"));
        var report = await new ResilientExecutor(new[] { cloud, cpu }, TimeSpan.FromMilliseconds(100))
            .ExecuteAsync(Route(ExecutionTarget.Cloud, ExecutionTarget.LocalCpu), "", "");
        Assert.Equal("fast", report.Output);
        Assert.Equal("Timed out.", report.Attempts[0].Error);
    }

    [Fact]
    public async Task UserCancellationIsNotSwallowed()
    {
        var slow = new FakeEngine(ExecutionTarget.LocalCpu, async ct => { await Task.Delay(5000, ct); return "x"; });
        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new ResilientExecutor(new[] { slow }, TimeSpan.FromSeconds(10)).ExecuteAsync(Route(ExecutionTarget.LocalCpu), "", "", cts.Token));
    }

    [Fact]
    public void LatencyPercentilesInterpolate()
    {
        var t = new LatencyTracker();
        foreach (var ms in new[] { 10.0, 20, 30, 40, 50 }) t.Record(ms);
        Assert.Equal(30, t.Percentile(50), 6);
        Assert.Equal(48, t.Percentile(95), 6);
        Assert.Equal(50, t.Summary().MaxMs, 6);
    }

    [Fact]
    public void RedactsEmailAndPhone()
    {
        string redacted = PrivacyFilter.Redact("Mail taro@example.co.jp or call +81 70 1234 5678 today.");
        Assert.Equal("Mail [email] or call [phone] today.", redacted);
    }

    [Fact]
    public void SummaryKeepsOriginalOrderAndLength()
    {
        var engine = new ExtractiveSummaryEngine(maxSentences: 2);
        string text = "The NPU runs the model. Weather is nice. The model on the NPU saves battery. Lunch was good.";
        string summary = engine.Summarize(text);
        Assert.Equal("The NPU runs the model. The model on the NPU saves battery.", summary);
    }

    [Fact]
    public async Task CloudEngineRedactsBeforeSending()
    {
        string? sent = null;
        var handler = new StubHandler(async req =>
        {
            sent = await req.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"summary\"}}]}", Encoding.UTF8, "application/json"),
            };
        });
        var engine = new CloudChatEngine(new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") }, "m");
        Assert.Equal("summary", await engine.CompleteAsync("sum", "contact a@b.com", CancellationToken.None));
        Assert.Contains("[email]", sent);
        Assert.DoesNotContain("a@b.com", sent);
    }

    [Fact]
    public async Task PipelineUsesSelectedTextAndRecordsLatency()
    {
        string? seen = null;
        var capture = new CapturingEngine(t => seen = t);
        var pipeline = new AssistantPipeline(new HybridRouter(), new ResilientExecutor(new ITextEngine[] { capture }, TimeSpan.FromSeconds(1)),
            () => new DeviceCapabilities(false, false, 16, false, false, 8), new RoutingPolicy());
        var result = await pipeline.HandleAsync(new UserRequest(InputModality.Voice, "summarize this",
            new AppContextInfo("WINWORD.EXE", "Report.docx", "Selected paragraph.")));
        Assert.True(result.Execution.Succeeded);
        Assert.Equal("Selected paragraph.", seen);
        Assert.Equal(1, pipeline.Latency.Count);
    }

    [Fact]
    public void RegistryPicksBestVariantAndVerifiesHash()
    {
        string dir = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllBytes(Path.Combine(dir, "m.int8.onnx"), new byte[] { 1, 2, 3 });
        string hash = Convert.ToHexString(SHA256.HashData(new byte[] { 1, 2, 3 }));
        var manifest = new ModelManifest(new[]
        {
            new ModelVariant("intent", "1.0.0", "int8", "m.int8.onnx", hash, new[] { ExecutionTarget.LocalCpu, ExecutionTarget.LocalNpu }, 0.2, 1),
            new ModelVariant("intent", "1.0.0", "fp16", "m.fp16.onnx", "00", new[] { ExecutionTarget.LocalGpu }, 0.4, 2),
        });
        var registry = new ModelRegistry(manifest, dir);
        Assert.Equal("fp16", registry.Select("intent", new DeviceCapabilities(false, true, 16, false, true, 8))!.Variant);
        var cpuPick = registry.Select("intent", new DeviceCapabilities(false, false, 16, false, true, 8))!;
        Assert.Equal("int8", cpuPick.Variant);
        Assert.True(registry.VerifyIntegrity(cpuPick));
        Assert.False(registry.VerifyIntegrity(manifest.Models[1])); // file missing
    }
}

internal sealed class CapturingEngine : ITextEngine
{
    private readonly Action<string> _capture;
    public CapturingEngine(Action<string> capture) => _capture = capture;
    public ExecutionTarget Target => ExecutionTarget.LocalCpu;
    public string Name => "capture";
    public Task<string> CompleteAsync(string instruction, string text, CancellationToken ct) { _capture(text); return Task.FromResult("ok"); }
}

internal sealed class StubHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _respond;
    public StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) => _respond = respond;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => _respond(request);
}
