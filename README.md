# Framedash Godot SDK

Godot 4.3+ C# addon for collecting game telemetry and sending it to the Framedash platform.

## Use cases

- **Game telemetry:** capture custom gameplay events, 3D positions, automatic performance metrics, and build/session metadata.
- **Heatmap analytics:** explore cloud-aggregated player and performance hotspots in the Framedash dashboard or directly in the Godot 3D editor.
- **Performance regression CI:** label automated runs by build, compare candidates with `framedash perf-diff`, and fail CI when a configured regression threshold is exceeded.

## Requirements

- Godot 4.3 or newer with the **.NET (C#)** build (the editor download labeled "mono"). The standard (GDScript-only) Godot build cannot compile the addon's C# sources. Developed and verified against Godot 4.6.3.
- .NET 8 SDK (the addon targets `net8.0` via GodotSharp).

## Compatibility

- **Primary target:** Godot 4.6.x (the current stable line) — the version the SDK is developed and verified against.
- **Minimum:** Godot 4.3. The SDK uses only long-stable Godot 4.x APIs, but Godot's minor releases can introduce breaking changes, so smoke-test against the exact Godot version you ship on.
- **Export targets:** Desktop (Windows / macOS / Linux), Android, and iOS. Web (HTML5) export is not supported for the C# build (Godot's .NET web export is experimental).
- Some C# export-toolchain requirements are set by Godot, not this SDK — for example, C# Android export on Godot 4.5+ requires the .NET 9 SDK at build time even though the addon itself targets `net8.0`.

## Installation

1. Copy the mirror repository's `addons/framedash/` folder into your Godot project's `res://addons/` folder so it lands at `res://addons/framedash/`. You can instead install it from the editor's **AssetLib** tab (see the [Godot Asset Library](https://godotengine.org/asset-library/asset/5355) listing).
2. Build the project before enabling the plugin (**Build** in the editor or `dotnet build`). The addon's C# `EditorPlugin` (`FramedashEditorPlugin.cs`) compiles into your project's own assembly, and Godot cannot enable or instantiate it until that type exists.
3. Open **Project > Project Settings > Plugins** and enable **Framedash Telemetry SDK**.

After the first build, enabling the plugin registers a **Framedash** autoload singleton automatically, so the SDK node is created and persists for the lifetime of the game. There is no separate scene wiring to do.

> **Test sources are intentionally excluded from this public distribution.** The private monorepo keeps NextUnit tests and a `Godot.GD` stub under `Tests/` for SDK development. They are omitted from the public mirror because a Godot .NET project would compile them into the game assembly, pulling in unavailable NextUnit packages and conflicting with the real `Godot.GD` type. There is no `Tests/` folder in the mirror download to remove before shipping.

## Components

| File | Description |
|------|-------------|
| `TelemetrySDK*.cs` | Main entry point — initialization, tracking, flushing, session lifecycle, autoload `Node` |
| `TelemetryEvent.cs` | Event data model |
| `TelemetrySerializer.cs` | Event serialization |
| `ProtobufWriter.cs` | Protobuf binary encoding |
| `TransportLayer*.cs` | HTTPS transport with gzip compression and bounded shutdown drain |
| `SessionManager.cs` | Session ID and metadata management |
| `PerformanceCollector.cs` | Automatic FPS, frame time, memory, GPU/render/process time collection |
| `SamplingPolicy.cs` | Configurable event sampling and throttling |
| `EventBuffer.cs` | Batched event buffering before transmission, default 10,000 events |
| `IoStats.cs` | Thread-safe accumulator for manually-reported disk I/O samples (`ReportIoSample`) |
| `Editor/` | Editor-only cloud heatmap controls, secure REST client, and cached voxel overlay |

## In-Editor Cloud Heatmap

Enabling the plugin adds a **Framedash Heatmap** dock to the Godot editor. It
loads server-aggregated cloud heatmap cells and renders them in the 3D editor at
their recorded world coordinates; it does not replay local files or run
per-cell physics traces.

1. Create an API key with the `analytics:read` scope. Do not use the game's
   write-only ingest key.
2. Enter the read key, Framedash project ID, and API base URL in the dock. As an
   alternative to typing the key, set `FRAMEDASH_ANALYTICS_API_KEY` before
   launching Godot. A key from the environment is sent only to
   `https://app.framedash.dev` or to a base URL set through
   `FRAMEDASH_API_BASE_URL`, which overrides the dock field; for any other base
   URL, type the key into the dock.
3. Select the time range and cell size, then choose **Refresh Maps**.
4. Select a map and choose **Fetch Heatmap**.
5. Enable **Show** and use **Frame Heatmap** to focus the 3D editor camera.

XYZ responses render as translucent voxels, preserving load at different
heights. Older API responses without `z` remain visible as flat cells. The
five-stop blue-to-red palette is normalized to the highest returned cell, and
the dock reports both cell count and maximum weight. Framedash requests at most
the API's 10,000-cell aggregate; drawing uses one cached mesh rather than a node
or trace per cell.

The overlay is off by default, remains owned by the editor plugin when the dock
is rearranged, hides automatically while a game is running, and restores after
play stops. Settings and the optional typed read key are stored under Godot's
per-project `.godot/editor/editor_layout.cfg` metadata, not `project.godot`.
Keep `.godot/` excluded from version control. All heatmap code is guarded by
`TOOLS`, so it and the read key are excluded from exported games.

The SDK still records raw Godot `Vector3` positions. Register the map as Y-up
via the dashboard Upload Map "Up axis" select or the CLI sidecar (`up_axis: "y"`
with `"version": "1.1"`) so the dashboard bins X/Z and the overlay draws on the
X/Z ground with height along Y. After changing a map's up axis, choose **Refresh
Maps** in the dock. **Height Offset** moves along Y for Y-up maps and remains only a
display translation. A Godot top-down capture has -Z up (right-handed), so flip
it vertically before upload; there is no automatic flip.

## Automatic Events

The SDK automatically sends the following events with `Source=Automated`. These bypass sampling policy and always fire regardless of the configured sampling rate.

| Event | Trigger | Description |
|-------|---------|-------------|
| `session_start` | Once, on initialization | Guarantees the backend sees at least one event per session |
| `perf_heartbeat` | Every 10 seconds | Continuous performance baseline (FPS, frame time, memory, GPU/render/process time) |

Both events include full performance metrics from `PerformanceCollector`.

## Automatic Flush

The SDK requests a flush at 100 buffered events, after 30 seconds, or when its
payload estimate reaches 102,400 bytes. The estimate is a fixed 500 bytes per
event; it does not measure attribute text, encoded Protobuf, or gzip bytes.
With the defaults, the 100-event trigger fires before the size estimate reaches
its limit. For example, 80 attribute-heavy events still count as 40,000 estimated
bytes even when their encoded payload is larger than 100 KiB. Transport separately
splits oversized serialized requests to respect its payload limit.

## Performance Collection

`PerformanceCollector.cs` reads from Godot's engine APIs:

- **FPS and frame time** — computed from the real (wall-clock) frame delta measured via `Time.GetTicksUsec()`, so the values are independent of any in-game time scaling (`Engine.TimeScale`).
- **Memory** — `Performance.MemoryStatic` for the static memory used by the
  engine when Godot exposes it; otherwise the managed GC heap from
  `GC.GetTotalMemory(false)`.
- **GPU and render-CPU time** — measured via `RenderingServer` (the GPU and CPU times the renderer reports for the last frame), converted to milliseconds.
- **Game-thread (process) time** — `Performance.TimeProcess` for the time spent in the game's `_process` step.

`memory_used_bytes` is therefore a best-available runtime-memory indicator, not
a single cross-build measurement source. Exported release builds commonly use
the managed-heap fallback because Godot reports `MemoryStatic` as unavailable.
The event does not carry a source tag, so compare this field only between builds
with the same export/runtime configuration; a switch between the engine-static
and managed-heap sources can look like a memory change. Other performance
metrics that the platform or build cannot report are left as `0`, which the
wire contract treats as "not collected" (it is not a measured zero).

## GPU Memory Metrics (Automatic)

In addition to the best-available `memory_used_bytes` field above, the SDK also
samples three GPU-memory monitors and attaches them to the metrics map as bytes:

- `metrics["mem.vram"]` — `Performance.Monitor.RenderVideoMemUsed`
- `metrics["mem.textures"]` — `Performance.Monitor.RenderTextureMemUsed`
- `metrics["mem.buffers"]` — `Performance.Monitor.RenderBufferMemUsed`

These attach to **every `perf_heartbeat`**, AND to **any other event tracked
with a non-empty `mapId`** (a "position-qualified" event). The heartbeat alone
has an empty `map_id` and no position, so the spatial heatmap grid query (which
keys on `map_id` + cell bounds) would never see `mem.*` data from it alone;
attaching to position-qualified events too makes `mem.*` queryable per heatmap
cell. An event tracked with an empty `mapId` (other than `perf_heartbeat`, e.g.
`map_load`) gets no `mem.*` keys. If your own `Track()` call already supplies a
metric under one of these exact keys, your value is kept — the SDK never
overwrites a caller-supplied metric.

No opt-in flag is needed (these monitors are cheap to read). Each key follows
the same "absent means not collected" rule as the other performance fields: a
monitor reading of `0` or less (headless build, unsupported backend, or a
sampling failure) omits that key entirely from the event rather than
sending a `0` metric. Unlike the `memory_used_bytes` Tier-1 field, these values
have no fixed byte ceiling -- a large workstation GPU's true VRAM reading is
sent as-is. If a `Track()` call's own metrics are already at the 50-metric
ingest cap, no `mem.*` key is appended (your metrics always fit first); if
partial room remains, `mem.vram` is appended before `mem.textures` before
`mem.buffers`.

## Disk I/O Metrics (Manual Feed)

Godot exposes no engine-level disk I/O counters, so unlike the Unity/UE5 SDKs
this SDK collects `io.*` metrics **only** if your game reports them. Call
`ReportIoSample` from your own loader/VFS code as reads complete; the SDK
accumulates a window and attaches it to the next `perf_heartbeat` as
`metrics["io.read_bytes"]`, `metrics["io.read_time_ms"]`, and
`metrics["io.read_ops"]` (window deltas since the previous heartbeat, then
reset). If `ReportIoSample` is never called, these keys are simply absent from
`perf_heartbeat` -- absent means "not collected", not a measured zero. Safe to
call from any thread; never throws.

```csharp
using Godot;

// Poll a threaded resource load and report the elapsed time as one I/O sample
// once it finishes. Adapt bytes/ops to whatever your loader actually knows.
ResourceLoader.LoadThreadedRequest(path);
ulong startUsec = Time.GetTicksUsec();

// ... on a later frame, once ResourceLoader.LoadThreadedGetStatus(path)
// reports ThreadLoadStatus.Loaded ...
float elapsedMs = (Time.GetTicksUsec() - startUsec) / 1000f;
Framedash.TelemetrySDK.Instance.ReportIoSample(
    bytes: estimatedFileSizeBytes,
    readTimeMs: elapsedMs,
    ops: 1);
```

## Map/Level Load-Time

Measure how long a scene/level takes to load and emit it as a `map_load` event.
The load time rides the generic metrics map (`load_time_ms`) and the loaded map
name rides the attributes map as `attributes["map_name"]`. `map_id` is left **empty**
on purpose (like `perf_heartbeat`): a `map_load` has no world position, so an empty
`map_id` keeps it out of the spatial heatmap and the activation gate, which key on a
non-empty `map_id`. There is no dedicated proto or ClickHouse column yet (web/CLI
charts, grouped by `attributes['map_name']`, and `perf-diff` gating land in a
follow-up PR). Query it today via the data-export / query REST API (e.g.
`metrics['load_time_ms']`). The event flows through the normal `Track` path, so it is
sampled and buffered like any other event.

```csharp
// Time a load with the built-in timer:
Framedash.TelemetrySDK.Instance.BeginMapLoad("world_1");
// ... load the scene ...
Framedash.TelemetrySDK.Instance.EndMapLoad();   // emits map_load (map_name="world_1", load_time_ms=elapsed)

// Or report a time you measured yourself (custom/streaming loaders):
Framedash.TelemetrySDK.Instance.ReportMapLoad("world_1", loadTimeMs: 842.0);
```

The timer uses a monotonic wall clock, so a paused tree or changed
`Engine.TimeScale` does not distort the measurement. Calling `BeginMapLoad` again
before `EndMapLoad` replaces the pending measurement; `EndMapLoad` with no pending
`BeginMapLoad` is a no-op. A NaN/Infinity/negative `ReportMapLoad` time is dropped
(not clamped). All three methods are safe to call from any thread, never throw, and
are no-ops before `Initialize()`.

## Camera Direction

When **Capture Camera Rotation** is enabled (the default), every event records the active `Camera3D`'s yaw and pitch, which powers the direction breakdown on the heatmap cell-detail view. The yaw/pitch are derived from the camera's forward vector. Yaw is normalized to `[0, 360)` and increases clockwise; the direction chart labels yaw 0 as North, with the engine's default forward axis as that reference (a game world has no geographic North, so the compass labels are relative). Pitch is `[-90, 90]` (+90 = looking up).

Capture is skipped whenever there is no active `Camera3D` — for example a 2D-only game or a headless build — so the camera fields are simply omitted from those events.

Disable it by unchecking **Capture Camera Rotation** on the autoload's inspector fields, or from code:

```csharp
Framedash.TelemetrySDK.Instance.CaptureCameraRotation = false;
```

## Quick Start

### 1. Enable the plugin

Enable **Framedash Telemetry SDK** under **Project > Project Settings > Plugins** (see Installation). This registers the **Framedash** autoload.

### 2. Initialize once at startup

```csharp
Framedash.TelemetrySDK.Initialize("your-api-key");
// optional 2nd arg endpointUrl, 3rd arg buildId:
// Framedash.TelemetrySDK.Initialize("your-api-key", "https://ingest.framedash.dev/v1/events", "1.0.0");
```

### 3. Track gameplay events

```csharp
Framedash.TelemetrySDK.Instance.Track("player_death", "map_01", playerNode.GlobalPosition);
```

### 4. Set the player ID after login (optional)

```csharp
Framedash.TelemetrySDK.Instance.SetPlayerId(playerId);
```

### 5. Sampling

The SDK applies a global sampling rate (default `1.0` = keep all). High-frequency events can opt into a lower per-event-name rate that overrides the global rate at runtime:

```csharp
Framedash.TelemetrySDK.Instance.SetEventSamplingRate("ai_pathfind_step", 0.05f); // ~5%
Framedash.TelemetrySDK.Instance.RemoveEventSamplingRate("ai_pathfind_step");      // back to global
```

Automatic events (`session_start`, `perf_heartbeat`) bypass sampling.

> **Configuration is code-first.** The plugin registers a *script* autoload, which Godot instantiates from `TelemetrySDK.cs` using the code defaults — its `[Export]` fields are **not** editable from Project Settings, so configure the SDK by calling `TelemetrySDK.Initialize(...)` (typically from an early `_Ready()`). The `[Export]` fields (API key, endpoint, sampling rate, capture-camera-rotation, etc.) become editable only if you instead add the `TelemetrySDK` script to a node in a scene you control (for example, your own autoload scene) and set them in the inspector there; if you set `ApiKey` that way, the SDK initializes from that node's settings with no code. With the plugin enabled, its **Framedash** autoload stays the SDK instance and your node is freed: a code `Initialize(...)` call wins, and otherwise the node's settings (when it has an `ApiKey`) initialize the autoload through a deferred call at the end of the frame the node enters, so `Track` calls made before that (for example in the main scene's `_Ready()`) are dropped with the not-initialized warning; initialize from code or an autoload if events that early matter. A node whose settings are not used logs a warning.

### 6. Automated profiling sessions (CI)

For build-over-build performance gating, tag a run's events with build metadata
so the dashboard and `framedash perf-diff` can compare one build against another.
Call this once after `Initialize()` in your automated-test / profiling entry point:

```csharp
Framedash.TelemetrySDK.Instance.BeginAutomatedSession(
    buildId:  commitSha,       // -> the first-class build_id field
    branch:   "main",          // -> ci.branch attribute
    commit:   commitSha,       // -> ci.commit attribute
    scenario: "boot_to_menu"); // -> ci.scenario attribute

// ... run the scenario; gameplay + perf_heartbeat events are now tagged ...

Framedash.TelemetrySDK.Instance.Flush();
Framedash.TelemetrySDK.Instance.EndAutomatedSession();
```

`branch`, `commit`, and `scenario` ride in the existing event `attributes` map
(`ci.*`), so no schema change is required; the tags apply to every event,
including the automatic `perf_heartbeat` that carries the frame-time / memory /
GPU metrics. A per-event attribute with the same key overrides the session value.

If your CI harness exports the standard Framedash variables (`FRAMEDASH_BUILD_ID`,
`FRAMEDASH_GIT_BRANCH`, `FRAMEDASH_GIT_COMMIT`, `FRAMEDASH_TEST_SCENARIO`) -- the
`framedash run-profile-test` runner exports these for you -- call the
zero-argument overload instead:

```csharp
Framedash.TelemetrySDK.Instance.BeginAutomatedSessionFromEnvironment();
```

Then gate the build in CI with
`framedash perf-diff --baseline <old_build_id> --candidate <new_build_id> --fail-on-regression`.

Two things to know when wiring this into a real pipeline:

- `build_id` is the dimension `perf-diff` compares. It groups and compares by
  `build_id` (optionally narrowed by map/platform), not by `ci.scenario`, so two
  scenarios under one `build_id` fold into a single aggregate. To compare
  scenarios independently, give each its own `build_id` (for example
  `<commit>-<scenario>`) and treat `ci.scenario` as a queryable label rather than
  a `perf-diff` split key.
- The `ci.*` tags live in the event `attributes` map, which COPPA-redacted
  projects strip on ingest -- under COPPA only `build_id` survives. If you run
  automated profiling on a COPPA project, make `build_id` carry everything the
  comparison must distinguish.

### 7. Synchronous flush (level end / pre-quit)

`Flush()` is asynchronous and returns immediately. At a moment your game can
afford a short block -- the end of a level, or just before quitting -- you can
instead wait for delivery with `FlushBlocking`:

```csharp
// Block for up to 5s waiting for confirmed delivery. Returns true only if
// everything buffered at call time was delivered within the budget.
bool delivered = Framedash.TelemetrySDK.Instance.FlushBlocking(5000);
```

It blocks the calling (main) thread until every event buffered at call time --
including any unconfirmed in-flight async batch -- is confirmed delivered, or the
budget elapses. Guarantees:

- **Non-destructive.** Unlike shutdown, events not confirmed within the budget
  stay buffered for the normal periodic flush to retry later -- nothing is lost.
  This no-loss guarantee covers timeouts and transient failures (5xx, 429,
  network). A **permanent** server rejection (3xx, or a non-retryable 4xx such as
  `401`/`400`) is the exception: re-sending it could never succeed, so those
  events are dropped by transport policy rather than requeued forever, and the
  drop is surfaced by returning `false`.
- **Bounded block.** `timeoutMs` is clamped to at most `30000`; the call never
  blocks meaningfully past the budget, so a wedged endpoint cannot hang the game.
  If a delivery confirmation arrives only after the budget elapsed, the batch is
  still acknowledged (kept as delivered, not resent) but the call returns `false`
  -- the `false` reports only that confirmation did not arrive within the budget.
- **Never throws.** Returns `false` (rather than raising) on timeout, a transient
  or permanent transport failure, a disabled or uninitialized SDK, `timeoutMs <=
  0`, or a call made off the main thread.

Call it only from the main thread; an off-main-thread call logs a warning and
returns `false` instead of blocking.

## Collecting Only After Consent

The SDK collects nothing until it is initialized, so a game that needs the
player's consent first initializes it after the player has agreed:

- Leave **Api Key** empty on the `Framedash` autoload (the default). An
  autoload with a key initializes itself in `_Ready()`; one without a key does
  not, and there is no environment-variable fallback.
- Call `TelemetrySDK.Initialize(apiKey)` once the player has consented.

Until then there is no session and no request is made. Calls made before that
drop their input (`Track()` logs a warning). Godot has no offline queue.

To stop collection and discard buffered data after initialization, see
[Handling Consent Withdrawal](#handling-consent-withdrawal).

## Handling Consent Withdrawal

If a player withdraws consent while the game is running, call
`ShutdownAndDiscard()` to end the session and drop unsent telemetry:

```csharp
// Store the player's consent choice in game settings:
SaveConsentChoice(consentGranted: false);

// Stop any game worker-thread Track() calls before discarding:
StopWorkerTelemetryThreads();

bool success = Framedash.TelemetrySDK.Instance.ShutdownAndDiscard();
if (!success)
{
    // The call was refused (for example called off the main thread, or the SDK
    // was not initialized) or an internal error occurred. Keep consent withdrawn,
    // prevent initialization, resolve the refusal condition, and retry on the
    // main thread.
}
```

### What It Does

- Ends the active telemetry session synchronously on the main thread (unlike
  `Shutdown()`, which is deferred when called off the main thread,
  `ShutdownAndDiscard()` returns `false` off the main thread).
- Discards buffered events and batches still owned by the SDK, and stops new
  sends synchronously; requests already handed to the network may still
  complete.
- A send already parked on a timer at the time of the discard (retry backoff,
  DNS poll, or scene-tree entry poll) holds its batch in memory until that
  timer fires (normally within the retry delay, capped by the flush budget of
  about 33 seconds at the default retry policy, but longer while the app is
  suspended or not processing frames), then returns without sending.
- If an initialization requested before the autoload entered the scene tree is
  still pending, cancels that request and returns `true`.
- Sets the shutdown latch and clears the stored `ApiKey` property so that the
  autoload node will not re-initialize itself in a later `_Ready()`.
- Godot has no offline persistence queue, so there are no queue files on disk to
  delete, and there is no `DeleteOfflineQueue` method.

The normal `Shutdown()` method is unchanged: it ends the session but still
sends buffered events.

### Return Value

`ShutdownAndDiscard()` returns `true` when teardown completes successfully or
when a pending autoload initialization request is cancelled. It returns `false`
when refused (called off the main thread, SDK is not initialized with no pending
initialization, or a discard is already running) or if an internal error occurs.

If `ShutdownAndDiscard()` returns `false`, keep consent withdrawn, prevent
initialization, and resolve the refusal (for example, call from the main thread)
or internal error before retrying on the main thread.

### Startup While Consent Is Withdrawn

The SDK does not persist consent state across game restarts; your game must store
the player's consent choice. While consent is withdrawn:

- Keep **Api Key** empty on the `Framedash` autoload node so that it does not
  initialize in `_Ready()`.
- Do not call `TelemetrySDK.Initialize(...)`.
- When the player grants consent again later, calling `TelemetrySDK.Initialize(...)`
  starts a new session that sends only new events collected after that point.

### Boundaries and Limitations

- **Main thread only:** Must be called from Godot's main thread. Calls from other
  threads log a warning and return `false`.
- **Network handoff:** A request already handed to the network stack before the
  call may still complete transmission. Requests left by an
  earlier session that ended with the normal shutdown (`Shutdown()`) are not
  cancelled by this call.
- **Concurrent threads:** Discard does not stop concurrent tracking calls from
  other threads. Stop your game's worker-thread calls before calling
  `ShutdownAndDiscard()`. Calls made after discard returns record nothing.
- **Log handlers:** Never call `ShutdownAndDiscard()` from a Godot log handler or
  custom message callback that receives SDK output.

## Local Development

Pointing the SDK at a local Framedash stack is an internal workflow for Framedash contributors who have access to the private monorepo and its service setup instructions. The public SDK mirror does not include the stack services or their environment configuration. After starting the local stack and ingest Worker through that internal workflow, initialize the SDK with the localhost ingest endpoint:

```csharp
Framedash.TelemetrySDK.Initialize(
    "your-local-api-key",
    "http://localhost:8787/v1/events",
    "1.0.0"
);
```

The local API key must exist in your local PostgreSQL `api_keys` table. Create one via the dashboard at `http://localhost:3000`.
