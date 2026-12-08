# Changelog

All notable changes to the Framedash Godot SDK are documented here. This project
follows [Keep a Changelog](https://keepachangelog.com/) and
[Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.1.10] - 2026-12-07

### Added

- `TelemetrySDK.ShutdownAndDiscard()` to shut down the session, discard buffered
  events and batches still owned by the SDK, and stop new sends synchronously
  (requests already handed to the network may still complete); a send parked on
  a timer (retry backoff, DNS poll, scene-tree entry poll) holds its batch in
  memory until the timer fires (normally within the retry delay, capped by the
  flush budget of about 33 seconds at the default retry policy, but longer while
  the app is suspended or not processing frames) and then returns without
  sending. See [Handling Consent
  Withdrawal](README.md#handling-consent-withdrawal) in the README for details.
  The existing `Shutdown()` method is unchanged and no overload was added.

### Changed

- Clarified that automatic-flush payload bytes are estimated at 500 bytes per
  event, separately from encoded transport limits. Runtime behavior is unchanged.
- `perf_heartbeat` no longer measures the frame that crosses the 10-second
  heartbeat boundary. That frame now only arms the sample, and the next frame
  that does not itself cross the boundary is measured, matching the UE5 SDK.
  Previously a frame's chance of being sampled grew with its duration, which
  skewed heartbeat `frame_time_ms` percentiles toward long frames, and any gap
  of 10 seconds or more (resume from background, a debugger break, a long load)
  was reported as a 10000 ms frame. Heartbeats still fire about every 10
  seconds; the wire format is unchanged.
- An asynchronous flush now takes only a leading chunk of the event buffer,
  sized from a per-event serialized-size estimate so its first serialization
  normally fits under the payload limit (102,400 bytes by default). Previously
  a flush serialized and gzipped the entire buffer (up to 10,000 events) on the
  main thread before checking the payload size, then re-serialized each half
  while splitting, all in one frame. A larger backlog now drains over
  consecutive flushes while delivery succeeds; after a failed chunk the
  remaining events wait for the normal flush triggers. The wire format and the
  per-request server limits are unchanged.

### Fixed

- A second `TelemetrySDK` node that enters the scene tree while another node is
  already the SDK instance (for example a scene node with an inspector API key
  while the plugin's **Framedash** autoload is enabled) no longer starts its own
  session. Previously it was queued for deletion but still initialized itself
  in `_Ready()`, blocked up to 2.5 seconds draining when freed, and left
  `TelemetrySDK.Instance` uninitialized, so `Track` calls were dropped. A code
  `Initialize(...)` call still wins; otherwise a node with an API key now
  initializes the instance with its inspector configuration through a deferred
  call at the end of the frame it enters, and `Track` calls made before that
  (for example in the main scene's `_Ready()`) are dropped with the
  not-initialized warning. A node whose configuration is not used logs a
  warning.
- The "Event buffer full" warning is no longer pushed while the event buffer is
  locked, so a custom logger that calls `Track` cannot wait on that lock.
- Application pause (`NOTIFICATION_APPLICATION_PAUSED`, Android/iOS) now runs a
  bounded synchronous `FlushBlocking` of at most 1000 ms instead of starting an
  asynchronous flush that cannot progress while the app is suspended. The
  budget is kept small because it blocks the main thread inside the roughly
  5-second window iOS allows for backgrounding, which the game's own save work
  also needs; on a slow network the send may not confirm in time. Events not
  confirmed within the budget stay buffered and are sent after resume. Godot
  still has no offline queue, so a background kill can lose events that were
  not confirmed before suspension.
- A 301 or 302 response is no longer retried. `HttpRequest` reports a redirect
  it does not follow as a failed request, which the transport treated as a
  network error and retried; it is now classified by its status like any other
  3xx, so the batch is dropped immediately with a warning, as documented and
  as the Unity and UE5 SDKs do. Redirects were never followed and still are
  not.
- The IP-literal URL used for the IPv4/IPv6 attempts keeps the percent escaping
  of the configured endpoint. Previously an escaped path or query (for example
  `%20` or `%26`) was unescaped when the host was rewritten, which changed the
  request.
- A failed asynchronous flush (retries exhausted, flush budget exhausted, or
  owner node not in the scene tree) now logs that it is keeping N events in
  memory for a later flush. Previously it logged "Dropping N events" even
  though those events are handed back to the buffer.
- A blocking flush (`FlushBlocking`, including the flush run when the app
  pauses) that cannot confirm delivery within its time budget now logs one
  warning with the number of events kept in memory, and the shutdown flush logs
  one error with the number of events it drops. Previously, the pause flush
  logged nothing.

### Security

- The editor heatmap no longer sends an `analytics:read` key taken from the
  `FRAMEDASH_ANALYTICS_API_KEY` environment variable to whatever API base URL
  the project settings name. Those settings live in a per-project file that
  anyone who can change the project can change, and the heatmap restores its
  data without a click, so opening a project could send the environment key to
  a host named by that file. The environment key is now sent only to the
  default origin (`https://app.framedash.dev`) or to a base URL that itself
  comes from the new `FRAMEDASH_API_BASE_URL` environment variable, which
  overrides the API base URL setting when set. A key typed into the heatmap
  settings is sent to the configured base URL as before. Origins are compared
  on scheme, host and port. The editor request does not follow redirects
  (`MaxRedirects = 0`, unchanged), so a key is never repeated to a redirect
  target.
  Migration: a self-hosted setup that relied on the environment key together
  with a base URL from the settings now sees a status message (and one log
  warning) and no heatmap. Either type the key into the heatmap settings, or
  set `FRAMEDASH_API_BASE_URL` to the base URL before launching the editor.
- The editor heatmap keeps the existing 10,000-cell cap. It now also drops a
  cell whose coordinates or weight are not finite, whose coordinates lie
  outside +/-1e9 world units, or whose box is pushed outside that range by the
  map bounds. The status line says how many cells were dropped.
- Response bodies of event delivery are limited to 64 KiB, and a logged
  failure body is cut to 500 characters with control characters replaced by
  spaces. A response whose
  body exceeds the limit is still classified by its HTTP status.

## [0.1.9] - 2026-11-04

### Added

- Add `FieldClamp.ClampNullableValueAttributes(Dictionary<string, string?>?)`: the same
  attribute clamping as `ClampAttributes`, for callers whose dictionary VALUES are
  nullable (deserialized JSON, a save file, an interop boundary). Previously such a
  caller had to null-forgive the dictionary or accept a CS8620 nullability warning.
  Behavior is unchanged in both entry points -- a null value is serialized as the
  empty string, and a null or empty key still skips the entry. It is a separately
  named method rather than an overload because C# erases the nullability of a type
  argument, so a second `ClampAttributes` differing only in value nullability cannot
  be declared. No wire-format change and no version bump; `ClampAttributes` keeps its
  signature and now forwards to the new method. Kept in step with the Unity SDK.

- Add `TelemetrySDK.FlushBlocking(int timeoutMs)`, an optional public synchronous
  flush for moments a game can afford a short block (level end, pre-quit). It
  blocks the main thread until every event buffered at call time -- including any
  unconfirmed in-flight async batch -- is confirmed delivered, or the budget
  elapses. Unlike the best-effort shutdown drain it is NON-DESTRUCTIVE: events not
  confirmed within the budget stay buffered for the periodic async flush to retry,
  so nothing is lost. The no-loss guarantee covers timeouts and transient failures
  (5xx / 429 / network); a permanent server rejection (3xx / non-retryable 4xx such
  as 401/400) is dropped by transport policy -- re-sending it could never succeed,
  so requeuing would poison the buffer forever -- and is surfaced by returning
  false. Returns true only when everything was confirmed (or there was nothing to
  send); returns false on timeout, a transient or permanent transport failure, a
  disabled or uninitialized SDK, `timeoutMs <= 0`, or an off-main-thread call.
  A confirmation that arrives only after the budget elapsed is still acknowledged
  (the batch is kept as delivered, not resent); the `false` in that case reports
  only the budget overrun. `timeoutMs` is clamped to at most 30000. Never throws.
- Add engine-independent NUnit coverage for the flush-blocking timeout fast-fail,
  budget clamp, buffered-envelope partitioning on partial delivery, and the no-loss
  re-enqueue decision (buffered re-enqueued on failure; the in-flight batch left to
  the async flush to avoid a non-dedupable duplicate).

### Changed

- `memory_used_bytes` now falls back to `GC.GetTotalMemory(false)` when Godot's
  `Performance.MemoryStatic` monitor is unavailable, as it commonly is in
  exported release builds. The field remains engine static memory when that
  monitor returns a positive reading. Because the wire event does not identify
  which source supplied the value, compare it only across matching
  export/runtime configurations; changing source can otherwise resemble a
  memory regression.
- `FieldClamp.ClampAttributes` and `FieldClamp.ClampMetrics` now carry
  `[return: NotNullIfNotNull(...)]`, matching the Unity SDK. Only a null dictionary
  ever yields a null list, so a nullable-enabled game passing a non-null dictionary
  no longer warns (CS8602) on an ordinary `.Count` -- which mattered here because an
  addon's `.cs` files compile into the host project, so the warning could fail a
  build using `TreatWarningsAsErrors`. Annotation only: no behavior change.
- The in-editor heatmap overlay now requests `coordinates=world` and renders Y-up
  maps on the engine X/Z ground with height along Y. The Z Offset control is
  renamed Height Offset and moves along the map's active up axis (Y for Y-up
  maps). Click Refresh Maps after changing a
  map's up axis in the dashboard.

### Fixed

- The shared editor JSON reader rejects more than 64 nested containers before
  recursion can exhaust the stack. Wide map and heatmap responses remain supported.

- Bound the optional server-clock bootstrap across all address families rather
  than granting each family a fresh timeout. Blocking flushes now reserve at
  least half of short caller budgets for the telemetry POST (and skip HEAD for a
  one-millisecond budget), and a seized in-flight envelope is restamped in place
  before blocking serialization so a concurrent pre-quit flush cannot retain an
  invalid client timestamp.

## [0.1.8] - 2026-07-24

### Added

- Add an editor-only **Framedash Heatmap** dock that fetches maps and up to
  10,000 server-aggregated cells with an `analytics:read` key, then renders
  measured XYZ data as a cached translucent voxel mesh in the 3D editor. The
  overlay uses the shared five-stop blue-to-red palette, keeps older responses
  without `z` visible as flat cells, and includes Show, Frame Heatmap, opacity,
  Z offset, event/time/cell filters, legend, cell count, and maximum weight
  controls.
- Add engine-independent NUnit coverage for map/heatmap parsing, exact map
  selection restore, five-stop colors, voxel and flat topology, cached bounds,
  query encoding with `includeZ=true`, and redirect-origin checks.

### Changed

- Persist heatmap controls in Godot's per-project editor metadata and support
  the non-persistent `FRAMEDASH_ANALYTICS_API_KEY` fallback. The editor blocks
  redirects before forwarding the read key, hides the overlay while a game is
  running, and restores it after play stops.
- Include the new `Editor/` sources under `addons/framedash/` in public mirror
  snapshots while continuing to exclude monorepo-only NUnit tests.

## [0.1.7] - 2026-07-20

### Changed

- Updated the SDK release identifier after auditing ring-buffer eviction against
  the persisted-prefix invariant. Godot has no offline persistence or restored
  durable prefix, so no equivalent buffer behavior change was required.

## [0.1.6] - 2026-07-17

- Restructure the public mirror so `plugin.cfg`, `Runtime/`, and
  `FramedashEditorPlugin.cs` land under `addons/framedash/`, with `LICENSE` and
  `README.md` duplicated there while the listing files remain at the repository
  root. The Godot Asset Library installs repository zip paths directly under
  `res://`, so this layout lets it register the plugin at
  `res://addons/framedash/`. This is only a mirror packaging change in
  `scripts/snapshot-sdk.ps1`; the runtime code and the flat `sdks/godot/`
  monorepo source layout are unchanged, so existing addon users see no behavior
  change.
- Correct the installation order to build the project before enabling the
  plugin. A C# `EditorPlugin` cannot be enabled until the project's assembly has
  compiled its type; the previous steps incorrectly told readers to enable it
  first.

## [0.1.5] - 2026-07-17

- Memory-category metrics: the SDK attaches `mem.vram`, `mem.textures`, and
  `mem.buffers` (sourced from Godot `Performance` monitors) to
  `perf_heartbeat` metrics and to position-qualified events (non-empty
  `map_id`; a cached sample refreshed at heartbeat cadence -- the event path
  does no engine reads). A reading of zero or below is omitted: absent means
  not collected, never a fabricated 0. Caller-supplied metric keys always
  win, both on key collision and on capacity -- `mem.*` fills only the
  remaining slots below the 50-metric ingest cap, with `mem.vram` taking
  priority when capacity is partial.
- Deliver the final buffered events on a clean shutdown. `_ExitTree` tears the
  scene tree down synchronously, so the async `Flush()` used at teardown could
  never complete -- its awaited send resumed after the owner node (and its
  `HttpRequest` child) had already left the tree, so the last batch (typically the
  final `perf_heartbeat`) was dropped. `Shutdown()` (run from `_ExitTree` /
  predelete) now drains the buffer synchronously through a blocking `HttpClient`
  POST that needs no scene-tree node, bounded by a short (2.5s) budget so
  application quit is never hung. A batch an async flush had already dequeued but
  not confirmed is retained and resent as its OWN separate envelope (never merged
  with the buffered events) so the server's batch-hash dedup drops it if it already
  reached ingest, so an in-flight flush racing quit is recovered without
  duplicating already-delivered events. The window-close notification no longer flushes -- it can be canceled
  (`AutoAcceptQuit=false`), so the drain is deferred to the accepted-quit teardown
  instead of blocking/dropping on a cancelable event. The normal per-frame/interval
  flush path is unchanged, and the non-terminal background-pause notification keeps
  using the async flush. Godot still has no offline queue, so a send that fails
  within the budget is lost (best-effort by design).
- Stop printing a spurious native `Parameter data.tree is null` error during the
  documented `_Ready()` quickstart. On the auto-create path (no plugin autoload),
  the first flush runs while the node is briefly outside the tree, where the retry
  backoff called `Node.GetTree()`; the engine pushes that error to the console
  before returning null. The call is now guarded by `IsInsideTree()` and falls
  back to the main-loop `SceneTree` directly. Functionally unchanged (the fallback
  already recovered); only the misleading error print is gone.

## [0.1.4] - 2026-07-12

- Map/level load-time capture: `BeginMapLoad(mapName)` / `EndMapLoad()` time a
  load on a monotonic, time-scale- and pause-safe clock, and
  `ReportMapLoad(mapName, loadTimeMs)` lets self-measured loaders report a
  load time directly. Both paths emit a `map_load` auto event carrying
  `metrics["load_time_ms"]` and `attributes["map_name"]`; `map_id` is
  deliberately left empty so the event stays out of the spatial heatmap grid
  and the activation gate. `ReportMapLoad` drops (does not clamp) a NaN,
  Infinity, or negative `loadTimeMs`. Calling `BeginMapLoad` again before
  `EndMapLoad` replaces the pending measurement. Safe to call from any
  thread; fail-safe (never throws, no-op if the SDK is not initialized).
- `io.*` disk metrics: `ReportIoSample(bytes, readTimeMs, ops)` lets a game
  feed its own disk-read samples, which the SDK attaches as `io.read_bytes` /
  `io.read_time_ms` / `io.read_ops` (deltas since the previous heartbeat) to
  `perf_heartbeat` metrics. Godot exposes no built-in disk-IO counters, so
  this manual feed is the only source; the attach only happens once a sample
  has actually landed (no zero-stuffing when the feed is unused).

## [0.1.3] - 2026-07-05

- Fix a first-flush race when the SDK node is auto-created: a synchronous
  `Flush()` in the same frame as the first `TelemetrySDK.Instance` access (for
  example inside `_Ready()`) could run before the deferred `AddChild` put the
  node into the scene tree, so `HttpRequest` returned `ERR_UNCONFIGURED` and the
  batch was silently dropped. The send path now waits (bounded by the existing
  flush budget) for the owner node to enter the tree before dispatching, and the
  retry backoff falls back to the main-loop `SceneTree` when the node is not yet
  in a tree, so resumption stays on the Godot main thread.
- `Shutdown()` called from a non-main thread is now marshaled to the main
  thread (same as `Flush()`), so the final flush is no longer dropped when a
  background thread shuts the SDK down.
- Guard the send path against a freed owner node (`IsInstanceValid` checks
  before and after each await), preventing `ObjectDisposedException` noise
  during teardown.
- A `Shutdown()` in the same frame as the auto-created node's `_Ready()` no
  longer lets the deferred `_Ready` auto-init revive the shut-down instance and
  dispose the transport under an in-flight flush.

## [0.1.2] - 2026-07-05

- Prefer-IPv4-with-IPv6-fallback ingest connect (parity with the Unity SDK).
  Godot's HTTP stack has no Happy Eyeballs, so on a broken-IPv6 network (a
  global AAAA advertised via Router Advertisement with no working IPv6 route)
  an OS-resolver AAAA-first pick wedged every flush connect for the full HTTP
  timeout and the batch was dropped -- silent telemetry loss. The transport now
  resolves the endpoint per address family on Godot's native async resolver
  (polled from short awaited timers with a ~3s cap, so the game thread is never
  blocked) and points Godot's `HttpRequest` at the pinned IP literal, IPv4
  first. SNI
  and full certificate verification are preserved by overriding the TLS common
  name back to the original FQDN (`TlsOptions.Client` common-name override; the
  trusted CA bundle stays the default), and an explicit `Host: <fqdn>` header
  keeps HTTP routing on the hostname rather than the IP literal. The address
  family toggles to IPv6 only when an attempt fails at the transport level
  (status 0 -- never on a real HTTP response, and not on a local dispatch
  error), and toggles back, so broken-IPv6 networks deliver over IPv4 while
  IPv6-only networks still deliver. Loopback, IP-literal, and plain-HTTP
  endpoints pass through untouched, and a failed/timed-out resolution falls
  back to the previous hostname-URL behavior for that flush and is retried on a
  later one. Family-ordering and URL-rewrite logic lives in a pure,
  NUnit-tested `EndpointAddressPlanner`; the shared flush budget, single-flight
  guard, and backoff are unchanged.
- Bound the flush retry ladder so a wedged endpoint can no longer starve later
  flushes (F49). Godot/.NET `HttpClient` has no Happy Eyeballs, so an IPv6
  blackhole wedges the connect for the full HTTP timeout; the single-flight flush
  guard was held across all 5 retries x 30s + backoff (~2.5 min), skipping every
  later flush (heartbeats, session_end, the shutdown flush) and turning one stuck
  batch into silent total data loss for short sessions. The per-attempt HTTP
  timeout is now 10s (was 30s) and the retry budget is 3 attempts (was 5), so the
  worst-case flush wall-time is ~33s. The retry budget is a single deadline SHARED
  across all split children of one flush, and each request's timeout is capped to
  the remaining budget, so the bound is honored exactly regardless of split depth.
  Both are configurable in the Inspector via the new `HttpTimeoutSeconds` and
  `MaxRetries` exports (clamped to sane maxima of 60s / 10 attempts so a
  misconfiguration cannot recreate unbounded starvation).
- The SDK version reported via `X-SDK-Version` is now a code constant instead of
  an `[Export]` property. An exported version was captured into saved scenes /
  autoload state, so upgrading the addon kept sending the OLD version from the
  saved value; the constant always matches the installed addon.
- Add an opt-in verbose success log (F25): with the new `VerboseLogging` export
  enabled, each accepted batch logs "Flushed N events (HTTP 202)" so first-time
  integrators can positively confirm delivery client-side. Off by default.
- Annotate the engine-independent Runtime sources with C# nullable reference
  types (F23). A Godot C# addon's `.cs` files compile directly into the host
  project, so a project building with `Nullable=enable` previously saw CS86xx
  warnings from the SDK; those are now resolved except for 4 in
  `ProtobufWriter.cs`, which is kept byte-identical with the Unity SDK as a
  wire-contract file. Annotation-only; no runtime behavior change.

## [0.1.1] - 2026-06-30

- Automated profiling sessions for CI: `BeginAutomatedSession(buildId, branch,
  commit, scenario)` (and `BeginAutomatedSessionFromEnvironment()`, which reads the
  `FRAMEDASH_BUILD_ID` / `FRAMEDASH_GIT_BRANCH` / `FRAMEDASH_GIT_COMMIT` /
  `FRAMEDASH_TEST_SCENARIO` environment variables) tag every subsequent event with
  CI metadata so build-over-build performance can be compared in the dashboard and
  via `framedash perf-diff`. The build id is stamped as the first-class `build_id`
  field; branch, commit, and scenario ride in the existing attributes map as
  `ci.branch` / `ci.commit` / `ci.scenario` (no proto change). `EndAutomatedSession()`
  stops the tagging. The session tags merge into every event -- including the
  automatic `perf_heartbeat` that carries the performance metrics -- and a per-event
  attribute with the same key overrides the session value.
- Centralize per-event field clamping into a shared `FieldClamp` helper (parity
  with the Unity and UE5 SDKs): event name, map_id, build_id, position,
  platform, engine_version, and attribute/metric caps are all clamped to the
  ingest limits before buffering, so one over-limit field can no longer make the
  consumer drop the whole 202-accepted flush.
- String truncation is now surrogate-pair safe (a split astral character is
  dropped rather than leaving a lone surrogate); player_id shares the same path.
- Clamp `memory_used_bytes` to the ingest range [0, 64 GiB] (previously only the
  negative floor was applied).
- Derive FPS from the raw frame delta instead of the clamped frame time, so a
  long (>10s) frame reports its true low rate rather than 0.1 fps.

## [0.1.0] - 2026-06-14

Initial public pre-release (beta).

- Godot 4.x C# telemetry SDK: `TelemetrySDK.Initialize(...)` and
  `TelemetrySDK.Instance.Track(...)`, registered as an autoload singleton via the
  editor plugin.
- Automatic performance collection (FPS, frame time, memory, GPU/render/process
  time) and session lifecycle.
- Batched, gzip-compressed Protobuf HTTP transport with retry and batch-splitting.
- Hand-written Protobuf serialization shared with the Unity SDK (no codegen
  dependency).
