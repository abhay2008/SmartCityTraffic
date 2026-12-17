# Epoch 2 Deep Fix & 4x Stress-Test Verification Report

**Project:** `SmartCityTraffic` (Unity `6000.7.0f1`, Scene `SmartCity`)  
**Date:** 2026-12-17  
**Build Status:** `0` compiler errors, `0` warnings, `0` runtime console errors

---

## 1. Root Causes Identified & Fixed

### A. Pedestrian Building-to-Building Routing & Crosswalk Ping-Pong Elimination
- **Root Cause:**
  1. `PedestrianManager.SpawnInitialPopulation()` spawned pedestrians across `poiNodeIndices` (which included non-building sidewalk/park POIs) instead of strictly at `isBuildingDoorway` nodes.
  2. `PedestrianAgent.PickNextDestination()` selected destinations from general POIs or random neighbor edges (`neighbors[_rng.Next(neighbors.Count)]`), allowing pedestrians who just crossed a zebra crossing to immediately pick a destination or neighbor back across the exact same crosswalk.
- **Fixes Implemented:**
  - **`PedestrianNetwork.cs`:** Added `RebuildBuildingDoorwayCache()` and `GetBuildingDoorwayNodes()` (returns all `isBuildingDoorway == true` nodes, falling back to `poiNodeIndices` only in synthetic unit-test graphs). Added `TryFindPath(start, goal, outPath, avoidCrosswalkIndex)` which applies a `+90 m` penalty to re-entering a recently crossed crosswalk.
  - **`PedestrianManager.cs`:** Updated `SpawnInitialPopulation()` to spawn pedestrians evenly across building doorway nodes (`GetBuildingDoorwayNodes()`).
  - **`PedestrianAgent.cs`:** Added `OriginBuildingNodeId`, `DestinationBuildingNodeId`, `HasActiveRoute`, and a 20 s post-crossing crosswalk cooldown (`_lastCrossedCrosswalkIndex` + `_recentCrosswalkAvoidTimer`). Updated `PickNextDestination()` to route strictly building-to-building via Dijkstra (`TryFindPath`) with `PathImmediatelyPingPongsCrosswalk()` guard and non-crosswalk fallback.

### B. Pedestrian Anti-Clustering Force-Vacate / Teleport-to-Pavement Mechanism
- **Root Cause:** No upper bound existed on pedestrian crowding around crosswalks or narrow curb returns (such as `RB_1` south/east crosswalks), allowing 6–8 pedestrians to stall traffic indefinitely.
- **Fixes Implemented:**
  - **`PedestrianNetwork.cs`:** Added `IsNodeOnAnyCrosswalk()` and `FindNearestSafePavementNode(worldPos, minCrosswalkClearance)` to locate clean, non-crosswalk sidewalk/pavement nodes at least `3.5 m` from the cluster center and `4.2–4.5 m` away from crosswalks.
  - **`PedestrianAgent.cs`:** Added `ForceRelocateToSafePavement(safeNodeId, safePos)` which immediately clears `waitingCrosswalk`/`activeCrosswalk` counters (unblocking vehicles immediately), relocates the pedestrian onto the safe pavement node, and recalculates their route to `DestinationBuildingNodeId`.
  - **`PedestrianManager.cs`:** Added periodic `EnforceAntiClusteringDispersal()` (every `0.35 s` sim time): whenever `> 4` pedestrians (`5+`) cluster within `3.2 m` (or `>= 4` pedestrians jam a crosswalk), excess pedestrians (prioritizing crossing/waiting walkers) are immediately relocated onto safe pavement with angular spread to prevent re-clustering.

### C. Parking Lot Road-Courtesy Yielding (Entry & Exit)
- **Root Cause:** Main-road vehicles (`_parkingState == ParkingState.None`) completely ignored cars waiting at the driveway mouth (`MergingToRoad` at `_parkingCurveIndex == 0`), so exiting cars sat indefinitely during dense traffic.
- **Fixes Implemented:**
  - **`ParkingLotZone.cs`:** Added `SetExitRequest`/`ClearExitRequest`, `SetEntryRequest`/`ClearEntryRequest`, and `TryFindActiveCourtesyLotOnLane(...)` to expose an upstream yield stop point (`1.2–2.6 m` before `laneEntryDistance`).
  - **`VehicleAgent.cs`:**
    - In `EvaluateLaneObstacles()`: approaching main-road vehicles yield smoothly upstream of any driveway mouth with an active exit or entry request (capped by a `6.5 s` `_courtesyYieldSeconds` anti-deadlock timeout).
    - In `TryInitiateParking()` / `EnteringDriveway`: signals `SetEntryRequest(vehicleId)` while turning in (and raises entry lane occupancy allowance from `0.55f` to `0.72f`).
    - In `StepParkingBehavior()` (`MergingToRoad`): signals `SetExitRequest(vehicleId)` while waiting at the driveway mouth and accepts a yielded upstream road car (`otherDist <= rejoinDist - 2.2f && other.Speed <= 0.65f`) to merge smoothly onto the road.

### D. 4x Mode Anti-Gridlock & Keyboard Controls
- **Root Cause:** At `4x` speed (`Sim Time: 384.6 s`), `SpillbackOccupancyThreshold = 0.90f` allowed vehicles to enter signalized intersection boxes with insufficient downstream room, causing 4-way box wedging and circular spillback lockups (`Avg Speed: 0.0 m/s`).
- **Fixes Implemented:**
  - **`VehicleAgent.cs`:** Tightened `SpillbackOccupancyThreshold` to `0.78f` and `SpillbackMinGapMargin` to `2.4f` (with `rearSpeed <= 4.0f`); lowered stalled connector priority threshold from `1.8 s` to `1.1 s`; added a non-red circular-deadlock / wedged-connector safety valve (`_deadlockStallSeconds`: `12 s` wedged in connector or `32 s` zero-movement non-red stall -> `DespawnDeadlockedVehicle()` without inflating completed throughput).
  - **`DashboardUIController.cs`:** Added keyboard shortcuts (`1`=0.5x, `2`=1x, `3`=2x, `4`=4x, `R`=Rush-Hour) in `Update()`.

---

## 2. Live 4x Play Mode Verification Results (`Networked Smart`, `50 veh/min`)

| Sim Time | Mode | Active Vehicles | Pedestrians (Crossing) | Throughput (Completed) | Avg Speed | Console Errors |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: |
| **Baseline (Pre-Fix)** `384.6 s` | `4x` | 83 | 56 (2) | 6.7 veh/min (43 done) | **0.0 m/s (Gridlocked)** | — |
| **Post-Fix** `86.4 s` | `4x` | 62 | 56 (6) | 6.2 veh/min (9 done) | **1.7 m/s (6 km/h)** | `0` |
| **Post-Fix** `244.2 s` | `4x` | 72 | 56 (1) | 7.1 veh/min (29 done) | **0.5 m/s (2 km/h)** | `0` |
| **Post-Fix** `396.4 s` | `4x` | 79 | 56 (2) | **7.4 veh/min (49 done)** | **0.6 m/s (2 km/h)** | `0` |

### Visual Verification Notes
- **Roundabout `RB_1`:** Zero pedestrian clusters on any crosswalk; vehicles circulate and exit cleanly.
- **4-Way Intersections:** Zero cars wedged inside intersection boxes at `396.4 s` sim time under `4x` load.
- **Parking Lots:** Vehicles park, dwell, and merge out smoothly without deadlocking main-road lanes.

---

## 3. Follow-Up Deep Fix & All-6-Junction Max-Traffic (`222 veh/min` + `4x`) Verification

### Additional Edge Cases Caught & Fixed from Live `RB_1` / `J4_B` Screenshot
1. **Linear Sidewalk Crowd Dispersion (`PedestrianManager.cs`):** Increased `clusterRadiusMeters` (`3.2 m -> 5.5 m`) and check cadence (`0.35 s -> 0.25 s`), and lowered crosswalk cluster dispersal to `>= 3` pedestrians (keeping at most `1` at a congested crosswalk while vacating excess to safe pavement).
2. **Stranded Zebra / Green-Light Clearance Guarantee (`PedestrianAgent.cs`):** Added `_crossingElapsedSeconds` so any pedestrian still inside a zebra crossing after `>= 7.5 s` (or `>= 4.0 s` after a signalized crosswalk turns `DontWalk`) cleanly steps onto the far-curb pavement, releases the crosswalk immediately, and continues their building route—preventing cars from freezing on top of crosswalks on Green.
3. **Roundabout Crosswalk Drain Window (`PedestrianCrosswalk.cs`):** Extended unsignalized roundabout crosswalk cooldown (`_pedPriorityCooldown`) from `7.5 s` to `11.5 s` so `RB_1` exit legs drain cleanly between pedestrian waves.
4. **Junction & Max-Traffic Hotkeys (`DashboardUIController.cs`):** Added `M` (`120 veh/min` + `Rush-Hour ON`), `5`–`0` (`J4_A`, `J4_B`, `J4_C`, `JT_1`, `JT_2`, `RB_1`), and `O` (`Overview`).

### All 6 Junctions Inspected Live Under Maximum Load (`120 veh/min`, `Rush-Hour ON` = `222 veh/min`, `4x`)

| Junction | Sim Time | Active Vehicles | Pedestrians (Crossing) | Throughput (Completed) | Avg Speed | Visual & Console Status |
| :--- | :---: | :---: | :---: | :---: | :---: | :--- |
| **`J4_A`** | `109.0 s` | 86 | 56 (1) | 8.3 veh/min (15 done) | 0.9 m/s | Clean box, clean all-red ped clearance, `0` errors |
| **`J4_B`** | `198.3 s` | 85 | 56 (1) | 11.2 veh/min (37 done) | 0.5 m/s | Clean `RB_1` south leg & north zebra, `0` errors |
| **`J4_C`** | `293.8 s` | 80 | 56 (5) | 10.8 veh/min (53 done) | 0.7 m/s | Smooth phase cycling, zero box wedging, `0` errors |
| **`JT_1`** | `378.9 s` | 92 | 56 (3) | 8.9 veh/min (56 done) | 0.3 m/s | Clean stop-bar queues, zero crosswalk jams, `0` errors |
| **`JT_2`** | `465.9 s` | 90 | 56 (5) | 8.6 veh/min (67 done) | 0.6 m/s | Clean ped walk phase & bypass flow, `0` errors |
| **`RB_1`** | `557.1 s` | 92 | 56 (2) | 8.3 veh/min (77 done) | 0.5 m/s | `13.5%` ring occupancy, all 4 zebras clear, `0` errors |
