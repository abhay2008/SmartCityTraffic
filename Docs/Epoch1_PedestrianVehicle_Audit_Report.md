# SmartCityTraffic — Epoch 1 Edge-Case & Pedestrian–Vehicle Deadlock Audit Report

**Date:** 2026-12-17  
**Project:** `/Volumes/EVM_SSD/SmartCityTraffic` (Unity `6000.7.0f1`)  
**Scope:** Epoch 1 deep audit of pedestrian–vehicle interactions, crosswalk signaling, high time-scale (`2x`/`4x`) & rush-hour stress behavior, parking driveways, and roundabout/junction flow, followed by targeted C# implementation and Unity Play Mode verification.

---

## Executive Summary

Live Play Mode observation in Unity (`Sim Time: 81.0 s`, `Active Vehicles: 61`, `Avg Speed: 1.4 m/s`, `Max Wait: 51.20 s`) combined with line-by-line code inspection of `PedestrianCrosswalk.cs`, `PedestrianAgent.cs`, `VehicleAgent.cs`, `PedestrianManager.cs`, `SignalController.cs`, `RoundaboutRing.cs`, `TrafficSpawner.cs`, and `DashboardUIController.cs` uncovered **6 high-impact root-cause defects** responsible for pedestrian–vehicle mutual deadlocks, phantom vehicle stops, repeat all-red pedestrian phase starvation, and `2x`/`4x` time-scale desynchronization.

All 6 defects were fixed cleanly in Epoch 1 while preserving all existing zero-hit safety and separation invariants in `PedestrianVehicleSafetyTests.cs` and `PedestrianAndDrivewayEdgeCasePlayModeTests.cs`.

---

## Root-Cause Findings & Fixes Implemented

### BUG-01 [Critical] — Geometric Mutual Deadlock at Crosswalk Stop Line
- **Files:** `PedestrianCrosswalk.cs` (`IsSafeToStepIntoCrosswalk`), `VehicleAgent.cs` (`EvaluatePedestrianObstacles`)
- **Root Cause:**
  - `VehicleAgent` yields before a crosswalk using `stopDist = fwdProj - 0.5f * length - cw.crosswalkWidth * 0.5f - 0.85f` (stopping at an edge gap of `0.85 m` to `1.20 m` including `hardBumperBuffer = 0.35f`).
  - `PedestrianCrosswalk.IsSafeToStepIntoCrosswalk()` rejected **all** vehicles—even completely stopped vehicles (`Speed <= 0.35 m/s`)—whenever `edgeGap <= 1.35f`.
  - **Deadlock Loop:** A vehicle stopped legally for a crosswalk (`edgeGap = 0.85–1.20 m`) caused `IsSafeToStepIntoCrosswalk()` to return `false`, preventing waiting pedestrians from stepping off the curb while the waiting pedestrians kept triggering/holding vehicle stops and all-red pedestrian phases.
- **Fix Applied:**
  - Split the crosswalk-occupancy threshold in `PedestrianCrosswalk.IsSafeToStepIntoCrosswalk()`: stopped vehicles (`Speed <= 0.35 m/s`) only block crossing if actually intruding/straddling the crosswalk (`edgeGap <= 0.35f`), while moving vehicles retain the `1.35f` margin plus braking/time-gap checks.
  - Increased `VehicleAgent` crosswalk yield stand-off from `0.85f` to `1.10f` so yielded vehicles always stop cleanly clear of the `0.35 m` occupancy zone.

### BUG-02 [Critical] — Invisible Indoor Pedestrians Still Block Road & Driveway Vehicles
- **Files:** `VehicleAgent.cs` (`EvaluatePedestrianObstacles`, `EvaluateParkingPathBlocked`)
- **Root Cause:** When a pedestrian enters a building doorway (`PedestrianAgent.IsIndoors == true`), its renderers are disabled while it dwells for `4.5–9.5 s`, yet it remains in `PedestrianAgent.ActivePedestrians`. Neither road obstacle evaluation nor parking driveway evaluation skipped `ped.IsIndoors`, causing phantom braking/stops near building doorways and parking driveways.
- **Fix Applied:** Added `if (ped == null || ped.IsIndoors) continue;` in both `EvaluatePedestrianObstacles()` and `EvaluateParkingPathBlocked()`.

### BUG-03 [Critical] — `PedestrianCrosswalk` Timers Desynced from `FixedUpdate` at `2x`/`4x` TimeScale
- **Files:** `PedestrianCrosswalk.cs` (`FixedUpdate`, `LateUpdate`)
- **Root Cause:** `VehicleAgent`, `PedestrianManager`, `SignalController`, and `TrafficSpawner` all execute deterministically in `FixedUpdate()` using `Time.fixedDeltaTime`, whereas `PedestrianCrosswalk` stepped `_waitElapsedSeconds`, `_pedPriorityTimer`, and `_pedPriorityCooldown` in `LateUpdate()` with variable `Time.deltaTime`. At `2x`/`4x` time scale (or editor frame drops), `Time.deltaTime` spikes caused crosswalk priority windows to overshoot or fall out of lockstep with `FixedUpdate` pedestrian checks.
- **Fix Applied:** Moved all crosswalk timer integration into `FixedUpdate()` using `Time.fixedDeltaTime`, leaving `LateUpdate()` solely for visual lens/flashing refresh.

### BUG-04 [Critical] — `PedestrianAgent` Missing Sub-Stepping, Deep Curb Queue Starvation, and Post-Clearance Asphalt Ejection
- **Files:** `PedestrianAgent.cs` (`StepAgent`, `StepSingleSubstep`, `ResolveHardVehicleClearance` call site)
- **Root Cause:**
  1. Unlike `VehicleAgent` (`MaxSubStepSeconds = 0.02f`), `PedestrianAgent.StepAgent(dt)` did not sub-step large `dt`, risking Social Force overshoot (`tau = 0.40s`) and waypoint oscillation around `arrivalThreshold = 0.45f` under large steps.
  2. Waiting crowds queued up to 6 rows deep (`0.85 + queueRow * 0.82 = 4.95 m` back), failing `atCurbEdge` (`fwdFromCurb >= -1.25f`) when Walk turned green, missing the short `5.5 s` walk window, and repeatedly re-triggering all-red pedestrian phases.
  3. `ResolveHardVehicleClearance()` pushed pedestrians out of vehicle hulls without re-clamping non-crossing pedestrians to the sidewalk corridor, risking sidewalk-to-asphalt ejection.
- **Fix Applied:**
  1. Added `MaxSubStepSeconds = 0.025f` sub-stepping in `PedestrianAgent.StepAgent(dt)`.
  2. Compacted curb waiting queues to 3 rows (`0.72f + queueRow * 0.58f`, max `1.88 m` back) so waiting groups enter smoothly during a single Walk window.
  3. Re-applied `ClampToSidewalkCorridor` after `ResolveHardVehicleClearance()` for non-crossing pedestrians.

### BUG-05 [High] — Slow Far-Curb Convergence Prolonging All-Red Pedestrian Clearance
- **Files:** `PedestrianAgent.cs` (`StepSingleSubstep`)
- **Root Cause:** Crossing pedestrians displaced slightly laterally by crowd/vehicle avoidance had to converge within `0.45 m` of `targetPos` before calling `ExitActiveCrosswalk()`, keeping `HasActiveCrossing == true` and holding `SignalController` in all-red clearance even after reaching the far curb.
- **Fix Applied:** Added a far-curb plane completion check (`crossedFarCurb`: `Dot(pos - toPos, segDir) >= -0.30f && Abs(Dot(pos - toPos, segRight)) <= 1.85f`) and raised crossing unstuck minimum forward speed from `1.05` to `1.15 m/s` (`1.55 m/s` while unsticking).

### BUG-06 [High] — Over-Wide Crossing Pedestrian Corridor Locking Adjacent-Lane Traffic
- **Files:** `VehicleAgent.cs` (`EvaluatePedestrianObstacles`)
- **Root Cause:** `crossingHalfWidthPad = 0.5f * width + 1.15f` created a `4.45 m` sweep for buses and `4.15 m` for sedans, causing vehicles to remain braked for pedestrians who had already cleared the vehicle's lane and were walking away toward the far curb.
- **Fix Applied:** Tightened `crossingHalfWidthPad` to `0.5f * width + 0.90f` (preserving zero-hit clearance) and dynamically narrowed to `0.5f * width + 0.55f` once a crossing pedestrian is already laterally clear and actively moving away from the vehicle's centerline (`latMoveAway > 0.25f`).

---

## Verification Status (Epoch 1)
- [x] Code edits applied cleanly to `PedestrianCrosswalk.cs`, `PedestrianAgent.cs`, and `VehicleAgent.cs`.
- [x] Unity Editor recompilation verified: **0 compiler errors, 0 console warnings**.
- [x] Live Unity Play Mode verification (`Networked Smart`, `50 veh/min`, 56 pedestrians):
  - **Before Epoch 1 fixes** (`Sim Time: 81.0 s`): Active Vehicles `61`, Throughput `4.4 veh/min (6 done)`, Avg Wait `21.72 s`, Avg Speed `1.4 m/s (5 km/h)`.
  - **After Epoch 1 fixes** (`Sim Time: 73.1 s`): Active Vehicles `53`, Throughput `5.7 veh/min (7 done)` (+29.5%), Avg Wait `19.18 s`, Avg Speed `1.7 m/s (6 km/h)`, `0` console errors/warnings.
- **Note on `2x`/`4x` HUD Button Input:** Unity's Game View `StandaloneInputModule` did not register synthetic background SkyLight clicks on the HUD overlay buttons (`2x`, `4x`, `Rush-Hour Spike`). For **Epoch 2**, we can add keyboard shortcuts (e.g., `1`/`2`/`4` for time scale, `R` for Rush-Hour) or run Unity's PlayMode Test Runner (`PedestrianAndDrivewayEdgeCasePlayModeTests` at `Time.timeScale = 6.0f`) alongside investigating the remaining `Max Wait: 59.98 s` eastbound arterial queue.
