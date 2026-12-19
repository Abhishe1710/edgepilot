using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EdgePilot.Core;

/// <summary>One shippable model build, e.g. "intent-classifier 1.3.0, int8, for CPU and NPU".</summary>
public sealed record ModelVariant(
    string Id,
    string Version,
    string Variant,
    string File,
    string Sha256,
    IReadOnlyList<ExecutionTarget> Targets,
    double MemoryGb,
    int Priority);

public sealed record ModelManifest(IReadOnlyList<ModelVariant> Models);

/// <summary>
/// Picks the right build of a model for this device and verifies it before loading.
/// Versioned manifests make model updates reviewable and let support reproduce a user's setup.
/// </summary>
public sealed class ModelRegistry
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly ModelManifest _manifest;
    private readonly string _baseDirectory;

    public ModelRegistry(ModelManifest manifest, string baseDirectory)
    {
        _manifest = manifest ?? throw new ArgumentNullException(nameof(manifest));
        _baseDirectory = baseDirectory;
    }

    public static ModelRegistry Load(string manifestPath)
    {
        var manifest = JsonSerializer.Deserialize<ModelManifest>(File.ReadAllText(manifestPath), Json)
                       ?? throw new InvalidDataException("Empty model manifest.");
        return new ModelRegistry(manifest, Path.GetDirectoryName(Path.GetFullPath(manifestPath))!);
    }

    /// <summary>Highest-priority variant that supports the best local target and fits in memory.</summary>
    public ModelVariant? Select(string modelId, DeviceCapabilities caps)
    {
        var preferred = new List<ExecutionTarget>();
        if (caps.HasNpu) preferred.Add(ExecutionTarget.LocalNpu);
        if (caps.HasGpu) preferred.Add(ExecutionTarget.LocalGpu);
        preferred.Add(ExecutionTarget.LocalCpu);

        foreach (var target in preferred)
        {
            var match = _manifest.Models
                .Where(m => m.Id == modelId && m.Targets.Contains(target) && m.MemoryGb <= caps.AvailableMemoryGb)
                .OrderByDescending(m => m.Priority)
                .FirstOrDefault();
            if (match is not null) return match;
        }
        return null;
    }

    public string PathOf(ModelVariant variant) => Path.Combine(_baseDirectory, variant.File);

    /// <summary>Refuse to load a model file whose hash does not match the manifest.</summary>
    public bool VerifyIntegrity(ModelVariant variant)
    {
        string path = PathOf(variant);
        if (!File.Exists(path)) return false;
        using var stream = File.OpenRead(path);
        string actual = Convert.ToHexString(SHA256.HashData(stream));
        return string.Equals(actual, variant.Sha256, StringComparison.OrdinalIgnoreCase);
    }
}
