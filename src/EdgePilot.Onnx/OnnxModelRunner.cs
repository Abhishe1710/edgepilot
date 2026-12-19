using System.Diagnostics;
using EdgePilot.Core;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace EdgePilot.Onnx;

/// <summary>
/// Loads an ONNX model on the requested accelerator and falls back to CPU when the
/// accelerator or its driver is not available. The target actually used is exposed,
/// so callers can log it and route the next request accordingly.
/// </summary>
public sealed class OnnxModelRunner : IDisposable
{
    private readonly InferenceSession _session;
    private readonly SessionOptions _options;

    public ExecutionTarget Target { get; }
    public string? FallbackReason { get; }
    public string InputName { get; }
    public IReadOnlyList<int> InputShape { get; }
    public double LoadMs { get; }

    public OnnxModelRunner(string modelPath, ExecutionTarget preferred = ExecutionTarget.LocalCpu, int intraOpThreads = 0)
    {
        if (!File.Exists(modelPath)) throw new FileNotFoundException("Model not found.", modelPath);
        var stopwatch = Stopwatch.StartNew();
        (_session, _options, Target, FallbackReason) = Create(modelPath, preferred, intraOpThreads);
        LoadMs = stopwatch.Elapsed.TotalMilliseconds;
        var input = _session.InputMetadata.First();
        InputName = input.Key;
        InputShape = input.Value.Dimensions;
    }

    public static IReadOnlyList<string> AvailableProviders() => OrtEnv.Instance().GetAvailableProviders();

    private static (InferenceSession, SessionOptions, ExecutionTarget, string?) Create(string path, ExecutionTarget preferred, int threads)
    {
        string? reason = null;
        if (preferred is ExecutionTarget.LocalGpu or ExecutionTarget.LocalNpu)
        {
            var accelerated = BaseOptions(threads);
            try
            {
                if (preferred == ExecutionTarget.LocalGpu)
                {
                    accelerated.EnableMemoryPattern = false; // required by DirectML
                    accelerated.ExecutionMode = ExecutionMode.ORT_SEQUENTIAL;
                    accelerated.AppendExecutionProvider_DML(0);
                }
                else
                {
                    accelerated.AppendExecutionProvider("QNN", new Dictionary<string, string> { ["backend_path"] = "QnnHtp.dll" });
                }
                return (new InferenceSession(path, accelerated), accelerated, preferred, null);
            }
            catch (Exception ex)
            {
                accelerated.Dispose();
                reason = $"{preferred} unavailable ({ex.GetType().Name}); using CPU.";
            }
        }
        var cpu = BaseOptions(threads);
        return (new InferenceSession(path, cpu), cpu, ExecutionTarget.LocalCpu, reason);
    }

    private static SessionOptions BaseOptions(int threads)
    {
        var options = new SessionOptions { GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL };
        if (threads > 0) options.IntraOpNumThreads = threads;
        return options;
    }

    /// <summary>Runs one float32 tensor through the model and returns the first output.</summary>
    public float[] Run(float[] data, int[] shape)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(shape);
        long expected = shape.Aggregate(1L, (acc, d) => acc * d);
        if (expected != data.Length) throw new ArgumentException($"Shape needs {expected} values but got {data.Length}.");
        var tensor = new DenseTensor<float>(data, shape);
        using var results = _session.Run(new[] { NamedOnnxValue.CreateFromTensor(InputName, tensor) });
        return results.First().AsTensor<float>().ToArray();
    }

    /// <summary>Measures steady-state latency after warm-up, the way a release gate would.</summary>
    public LatencySummary Benchmark(float[] data, int[] shape, int warmup = 10, int iterations = 100)
    {
        for (int i = 0; i < warmup; i++) Run(data, shape);
        var tracker = new LatencyTracker();
        for (int i = 0; i < iterations; i++)
        {
            var stopwatch = Stopwatch.StartNew();
            Run(data, shape);
            tracker.Record(stopwatch.Elapsed.TotalMilliseconds);
        }
        return tracker.Summary();
    }

    public void Dispose()
    {
        _session.Dispose();
        _options.Dispose();
    }
}
