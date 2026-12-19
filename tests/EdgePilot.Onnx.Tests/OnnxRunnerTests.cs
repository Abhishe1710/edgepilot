using EdgePilot.Core;
using EdgePilot.Onnx;
using Xunit;

namespace EdgePilot.Onnx.Tests;

public class OnnxRunnerTests
{
    private static readonly string Model = Path.Combine(AppContext.BaseDirectory, "assets", "tiny_mlp.onnx");
    private static readonly float[] Input = Enumerable.Range(0, 8).Select(i => 0.1f * i).ToArray();

    [Fact]
    public void MatchesReferenceOutputFromPythonOnnxRuntime()
    {
        using var runner = new OnnxModelRunner(Model);
        float[] output = runner.Run(Input, new[] { 1, 8 });
        float[] expected = { 0.072132f, -0.470981f, -0.588202f }; // computed with onnxruntime (Python)
        Assert.Equal(expected.Length, output.Length);
        for (int i = 0; i < expected.Length; i++) Assert.Equal(expected[i], output[i], 4);
    }

    [Fact]
    public void UnavailableAcceleratorFallsBackToCpu()
    {
        using var runner = new OnnxModelRunner(Model, ExecutionTarget.LocalNpu);
        if (!OnnxModelRunner.AvailableProviders().Contains("QNNExecutionProvider"))
        {
            Assert.Equal(ExecutionTarget.LocalCpu, runner.Target);
            Assert.NotNull(runner.FallbackReason);
        }
        Assert.Equal(3, runner.Run(Input, new[] { 1, 8 }).Length);
    }

    [Fact]
    public void RejectsWrongShape()
    {
        using var runner = new OnnxModelRunner(Model);
        Assert.Throws<ArgumentException>(() => runner.Run(Input, new[] { 1, 9 }));
    }

    [Fact]
    public void BenchmarkReportsOrderedPercentiles()
    {
        using var runner = new OnnxModelRunner(Model);
        var s = runner.Benchmark(Input, new[] { 1, 8 }, warmup: 2, iterations: 30);
        Assert.Equal(30, s.Count);
        Assert.True(s.P50Ms <= s.P95Ms && s.P95Ms <= s.MaxMs);
    }
}
