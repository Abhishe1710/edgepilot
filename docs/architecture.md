# EdgePilot architecture decisions

Each decision lists the context, the choice and the trade-off it accepts.

## ADR-1: Route every request, not every feature

**Context.** The same feature (for example "summarize") can be cheap on a desktop GPU and too heavy
for a thin laptop on battery. Deciding once per feature wastes the hardware some users have.

**Decision.** `HybridRouter` decides per request from a `TaskProfile` (latency budget, memory, model
size), the data's `Sensitivity`, live `DeviceCapabilities` and an enterprise `RoutingPolicy`.
Each decision returns a human-readable reason that is logged.

**Trade-off.** Behaviour can differ between machines. The reason string and attempt log keep this
diagnosable for support and validation teams.

## ADR-2: Confidential data never leaves the device by default

**Decision.** Cloud is excluded for `Sensitivity.Confidential` unless the policy explicitly allows it.
Text sent to the cloud for other levels passes through `PrivacyFilter` (email and phone redaction).

**Trade-off.** Some confidential requests get a lower-quality local answer, or none when memory is
too low. This is the correct default for enterprise customers and is easy to explain in a privacy review.

## ADR-3: Ordered fallback with per-attempt timeouts

**Decision.** `ResilientExecutor` tries the routed targets in order, each with its own timeout,
and records every attempt. User cancellation is never swallowed.

**Trade-off.** A failing first target adds up to one timeout of latency. Timeouts are tuned per task
from on-device measurements.

## ADR-4: CPU is always available

**Decision.** Every route ends with a CPU option, and the offline extractive summarizer needs no model
file, so the feature degrades instead of disappearing on devices without an NPU or GPU.

## ADR-5: Model builds are versioned, selected per device and verified

**Decision.** A JSON manifest lists each model variant (INT8 for CPU/NPU, FP16 for GPU), its targets,
memory needs, priority and SHA-256. `ModelRegistry` picks the best variant for the device and refuses
files whose hash does not match.

**Trade-off.** Shipping several variants increases download size. Variants are only added when
odbench shows they meet the device class's acceptance criteria.

## ADR-6: Keep the core free of native dependencies

**Decision.** Routing, execution, registry and privacy logic live in `EdgePilot.Core`, which has no
native packages. Accelerator-specific code is isolated in `EdgePilot.Onnx`.

**Trade-off.** One more project boundary, in exchange for fast, deterministic tests and the option to
swap the inference runtime (for example Windows ML) without touching product logic.
