# TranSimCS Bug Review Report

## Summary
I reviewed the codebase with priority on junction/intersection preview distortion and facility snapping, then scanned broader risk areas (tools/modes, road-node editing flow, spline/geometry handling, save/load, and update-loop concurrency).

Confirmed issues found: **7**
- **Fixed:** 4 (targeted, low-risk)
- **Documented only (not fixed):** 3 (higher-risk architectural/runtime behavior)

Build/test verification:
- Attempted to run: `dotnet --version && dotnet build TranSimCS.sln -v minimal`
- Result: **not run** because `dotnet` is not installed in this environment (`dotnet: command not found`)
- Therefore compilation/tests are **not verified** in this pass.

---

## Issue 1 — Intersection/Junction preview strips can be geometrically distorted vs final build
- **Severity:** High
- **File:line:** `TranSimCS/Mode/ModeJunction.cs:163-176` (plus helper logic at `:233-243`)
- **Symptom:** Previewed junction strips can curve/widen incorrectly (especially where planned strips force backward node ends or use non-default spline weights), so the visual preview differs from what gets built.
- **Root cause:** Preview generation used each node's raw tangent/lateral only, ignoring forced end direction resolution (`NodeEnd.Forward/Backward`) and planned spline weights (`StartWeight`/`EndWeight`) that the real builder applies to final `RoadStrip` geometry.
- **Fix status:** **Fixed**
  - Preview now resolves per-end direction (forced end if present, otherwise facing-based), flips tangents for backward ends, derives laterals from resolved tangents, and applies planned spline weights to control handles before sampling.

## Issue 2 — Facility socket snapping connected the preview socket, not the placed module socket
- **Severity:** Critical
- **File:line:** `TranSimCS/Mode/ModeBuilding.cs:124-132`
- **Symptom:** After placing a snapped facility, socket metadata on the placed module could be missing/incorrect because the code linked `LastSnapResult.CandidateSocket` (from preview object) instead of the equivalent socket on the newly created world module.
- **Root cause:** Snap calculation runs on `PreviewModule`, but placement instantiates a new `FacilityModule`; connection assignment referenced stale preview socket instances.
- **Fix status:** **Fixed**
  - Placement now maps candidate socket by `SocketId` onto `newModule.Sockets` and writes linkage on that placed socket.

## Issue 3 — Connector module creation can throw NullReferenceException
- **Severity:** High
- **File:line:** `TranSimCS/Facilities/FacilityModule.cs:91-93`
- **Symptom:** Creating/configuring module types without storage (e.g., `Connector`) can crash.
- **Root cause:** `ConfigureModuleDefaults` unconditionally executed `Storage.Capacity *= ...` even when `Storage == null`.
- **Fix status:** **Fixed**
  - Added null guard before scaling storage capacity.

## Issue 4 — Loading paths did not clear previous path registry first
- **Severity:** Medium
- **File:line:** `TranSimCS/Worlds/TSWorld.Serializer.cs:92-99`, `TranSimCS/Worlds/Paths/PathSystem.cs:115-122`
- **Symptom:** Re-loading into an existing `TSWorld` instance could leave stale paths mixed with newly loaded ones.
- **Root cause:** `LoadJsonData` clears nodes/segments/buildings/etc., but path storage had no clear step before rehydrating `paths` array.
- **Fix status:** **Fixed**
  - Added `PathSystem.Clear()` and invoked `Paths.Clear()` before reading serialized paths.

## Issue 5 — Save/load world replacement can leave partial state on parse failure
- **Severity:** Medium
- **File:line:** `TranSimCS/Worlds/TSWorld.Serializer.cs:57-103`
- **Symptom:** If load fails mid-stream, some stacks may already be cleared/repopulated while others are not, leaving an inconsistent in-memory world.
- **Root cause:** Incremental in-place deserialization with per-section clear/reload and no transaction/rollback semantics.
- **Fix status:** **Not fixed (documented only)**
  - Requires architectural change (staging world + swap-on-success or transactional load), which is beyond safe minimal edit scope.

## Issue 6 — Update loop may fail if stack mutates during enumeration
- **Severity:** High
- **File:line:** `TranSimCS/Worlds/Stack/UpdateLoopTracker.cs:19`
- **Symptom:** Potential `InvalidOperationException` or skipped updates if objects are added/removed while iterating `stack.data` in `OnUpdate`.
- **Root cause:** Direct foreach enumeration over mutable container without snapshot/lock.
- **Fix status:** **Not fixed (documented only)**
  - A robust fix needs coordinated threading/update policy across world stacks; changing to ad-hoc locking/snapshot here alone may hide deeper ordering issues.

## Issue 7 — Facility preview ghost material assignment does not affect generated preview mesh
- **Severity:** Low (annoyance)
- **File:line:** `TranSimCS/Mode/ModeBuilding.cs:156-162`
- **Symptom:** Preview material bin selection is computed, but preview geometry generation does not route through that bin directly; ghost coloring feedback may not match intended snap state.
- **Root cause:** `previewBin` is acquired but unused; `PreviewModule.GenerateGeometry(target)` emits using module mesh materials.
- **Fix status:** **Not fixed (documented only)**
  - Cosmetic rendering-path cleanup is possible, but would require changing how building meshes are emitted/material-overridden; skipped to avoid side effects in this targeted bugfix pass.

---

## Modified files (relative to repo root)
- `TranSimCS/Facilities/FacilityModule.cs`
- `TranSimCS/Mode/ModeBuilding.cs`
- `TranSimCS/Mode/ModeJunction.cs`
- `TranSimCS/Worlds/Paths/PathSystem.cs`
- `TranSimCS/Worlds/TSWorld.Serializer.cs`
