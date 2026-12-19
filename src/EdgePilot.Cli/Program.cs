using EdgePilot.Core;
using EdgePilot.Onnx;

// edgepilot ask "<text>" [--confidential] [--on-battery] [--offline]
// edgepilot bench <model.onnx> [--target cpu|gpu|npu] [--iterations N]
// edgepilot providers
if (args.Length == 0)
{
    Console.WriteLine("usage: edgepilot ask \"text\" [--confidential] [--on-battery] [--offline]");
    Console.WriteLine("       edgepilot bench model.onnx [--target cpu|gpu|npu] [--iterations N]");
    Console.WriteLine("       edgepilot providers");
    return 1;
}

bool Flag(string name) => args.Contains(name);
string? Option(string name) => args.SkipWhile(a => a != name).Skip(1).FirstOrDefault();

switch (args[0])
{
    case "providers":
        foreach (var p in OnnxModelRunner.AvailableProviders()) Console.WriteLine(p);
        return 0;

    case "bench":
    {
        string model = args.ElementAtOrDefault(1) ?? throw new ArgumentException("bench needs a model path");
        var target = (Option("--target") ?? "cpu") switch
        {
            "gpu" => ExecutionTarget.LocalGpu,
            "npu" => ExecutionTarget.LocalNpu,
            _ => ExecutionTarget.LocalCpu,
        };
        int iterations = int.TryParse(Option("--iterations"), out var n) ? n : 100;
        using var runner = new OnnxModelRunner(model, target);
        int[] shape = runner.InputShape.Select(d => d > 0 ? d : 1).ToArray();
        var input = Enumerable.Range(0, shape.Aggregate(1, (a, d) => a * d)).Select(i => (float)Math.Sin(i)).ToArray();
        var summary = runner.Benchmark(input, shape, iterations: iterations);
        Console.WriteLine($"target={runner.Target} load={runner.LoadMs:F1}ms p50={summary.P50Ms:F3}ms p95={summary.P95Ms:F3}ms p99={summary.P99Ms:F3}ms");
        if (runner.FallbackReason is not null) Console.WriteLine($"note: {runner.FallbackReason}");
        return 0;
    }

    case "ask":
    {
        string text = args.ElementAtOrDefault(1) ?? throw new ArgumentException("ask needs text");
        var engines = new List<ITextEngine> { new ExtractiveSummaryEngine() };
        string? endpoint = Environment.GetEnvironmentVariable("EDGEPILOT_CLOUD_ENDPOINT");
        string? key = Environment.GetEnvironmentVariable("EDGEPILOT_CLOUD_KEY");
        if (!string.IsNullOrEmpty(endpoint) && !string.IsNullOrEmpty(key))
        {
            var http = new HttpClient { BaseAddress = new Uri(endpoint.TrimEnd('/') + "/") };
            http.DefaultRequestHeaders.Authorization = new("Bearer", key);
            engines.Add(new CloudChatEngine(http, Environment.GetEnvironmentVariable("EDGEPILOT_CLOUD_MODEL") ?? "gpt-4o-mini"));
        }

        var caps = CapabilityProbe.FromProviders(OnnxModelRunner.AvailableProviders(), Flag("--on-battery"),
                                                 Flag("--offline") ? false : null);
        var pipeline = new AssistantPipeline(new HybridRouter(), new ResilientExecutor(engines, TimeSpan.FromSeconds(10)),
                                             () => caps, new RoutingPolicy());
        var request = new UserRequest(InputModality.Keyboard, text,
                                      Sensitivity: Flag("--confidential") ? Sensitivity.Confidential : Sensitivity.Internal);
        var result = await pipeline.HandleAsync(request);

        Console.WriteLine($"device   : npu={caps.HasNpu} gpu={caps.HasGpu} memory={caps.AvailableMemoryGb:F1}GB battery={caps.OnBattery} online={caps.IsOnline}");
        Console.WriteLine($"task     : {result.Task.Name}");
        Console.WriteLine($"decision : {result.Decision.Target} ({result.Decision.Reason})");
        foreach (var attempt in result.Execution.Attempts)
            Console.WriteLine($"attempt  : {attempt.Target} {(attempt.Succeeded ? "ok" : "failed")} {attempt.ElapsedMs:F1}ms {attempt.Error}");
        Console.WriteLine();
        Console.WriteLine(result.Execution.Output ?? "No engine could complete the request.");
        return result.Execution.Succeeded ? 0 : 2;
    }

    default:
        Console.Error.WriteLine($"Unknown command '{args[0]}'.");
        return 1;
}
