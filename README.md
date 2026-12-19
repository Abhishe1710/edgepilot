# EdgePilot: hybrid on-device AI assistant for Windows PCs

[![ci](https://github.com/Abhishe1710/edgepilot/actions/workflows/ci.yml/badge.svg)](https://github.com/Abhishe1710/edgepilot/actions/workflows/ci.yml)

EdgePilot is a reference architecture, written in C# / .NET 8, for an AI assistant that runs on a
laptop's own NPU, GPU or CPU, and uses the cloud only when policy, privacy and device state allow it.
It is built around the questions a PC AI feature has to answer before it ships:

- **Where should this request run?** NPU, GPU, CPU or cloud, decided per request from the task's
  needs, the data's sensitivity, free memory, battery and network state, with a written reason.
- **What happens when that fails?** A driver error, a slow accelerator or a network drop falls back
  to the next target within a time budget instead of failing the user.
- **Which model build do we load, and is it the one we shipped?** A versioned manifest picks the
  INT8 / FP16 variant for the hardware and checks its SHA-256 before loading.
- **Is it fast enough on this device?** The ONNX runner benchmarks p50/p95/p99 latency on the
  target hardware, and CI runs the tests on Windows and Linux for every commit.

```
 Keyboard / Voice / Pen / Camera / Screen        (IInputSource: capture + app context)
                     |
                     v
          UserRequest + AppContextInfo  ----->  task profile (latency budget, memory, model size)
                     |
                     v
              HybridRouter  ---- RouteDecision(target, reason, fallbacks)
                     |
                     v
            ResilientExecutor  -- per-attempt timeout, ordered fallback, attempt log
          /        |         \            \
   LocalNpu    LocalGpu    LocalCpu       Cloud
   (ONNX Runtime + QNN / DirectML / CPU)  (OpenAI-compatible API, PII redacted)
```

## Run it

```sh
dotnet test tests/EdgePilot.Core.Tests
dotnet test tests/EdgePilot.Onnx.Tests

# Confidential text on an offline laptop: stays on the device, offline summarizer answers
dotnet run --project src/EdgePilot.Cli -- ask "<paste a paragraph>" --confidential --offline

# Benchmark a model on the GPU through DirectML, falling back to CPU if it is not available
dotnet run --project src/EdgePilot.Cli -p:UseDirectML=true -- bench model.onnx --target gpu --iterations 200
dotnet run --project src/EdgePilot.Cli -- providers
```

To enable the cloud path, set `EDGEPILOT_CLOUD_ENDPOINT`, `EDGEPILOT_CLOUD_KEY` and optionally
`EDGEPILOT_CLOUD_MODEL` (any OpenAI-compatible endpoint).

## Layout

| Project | Responsibility |
|---|---|
| `EdgePilot.Core` | Request model, `HybridRouter`, `ResilientExecutor`, `ModelRegistry` (variants + SHA-256), `LatencyTracker`, `PrivacyFilter`, offline summarizer, cloud engine. No native dependencies, fully unit-tested. |
| `EdgePilot.Onnx` | `OnnxModelRunner`: ONNX Runtime session on DirectML (GPU), QNN (NPU) or CPU with automatic fallback, input validation and on-device benchmarking. |
| `EdgePilot.Cli` | Command-line host for demos and CI smoke tests. A WinUI tray app with a global hotkey is the next host. |
| `tests/*` | xUnit tests: routing rules, fallback and timeouts, cancellation, PII redaction, manifest selection and integrity, and ONNX output checked against a reference computed in Python. |

Design decisions and trade-offs are recorded in [docs/architecture.md](docs/architecture.md).

## Roadmap

- Voice input: Whisper (tiny/base) encoder on ONNX Runtime with streaming capture.
- WinUI 3 tray app: global hotkey, reads the selected text of the foreground window via UI Automation.
- Local small language model through ONNX Runtime GenAI, quantized to INT4 for NPUs.
- MSIX packaging and model updates delivered separately from app updates.

Companion project: [odbench](https://github.com/Abhishe1710/odbench), which measures latency,
memory and INT8 quality against acceptance criteria before a model is added to the manifest.

MIT License.
