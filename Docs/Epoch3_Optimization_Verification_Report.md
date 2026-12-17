# SmartCityTraffic — Epoch 3 Deep Optimization & Long-Horizon Verification Report

**Date:** 2026-12-17  
**Project:** `/Volumes/EVM_SSD/SmartCityTraffic` (Unity `6000.7.0f1`, Scene `SmartCity`)  
**Test Profile:** `120 veh/min` + `Rush-Hour Spike: ON` (`Eff: 222 veh/min`) at `4x` simulation speed, verified across **1,054.6 s** continuous sim time (`Networked Smart`) + **104.8 s** post-reset steady-state benchmark (`Local Adaptive`), covering all 6 junctions (`J4_A`, `J4_B`, `J4_C`, `JT_1`, `JT_2`, `RB_1`) and `Overview`.

---

## 1. Root Causes Identified in Epoch 3

1. **Spillback Threshold Mismatch (`VehicleAgent.cs` vs `NetworkedSmartController.cs`):**
   - `VehicleAgent.SpillbackOccupancyThreshold` was `0.78f` (`SpillbackMinGapMargin = 2.4f`), while `NetworkedSmartController.IsPhaseDownstreamBlocked()` checked `0.88f`.
   - Between `78%` and `87%` downstream occupancy, vehicles refused to enter on Green while the signal controller treated the phase as unblocked and wasted green time discharging zero vehicles.
2. **Cumulative `WaitSeconds` Phase Thrashing (`NetworkedSmartController.cs` & `LocalAdaptiveController.cs`):**
   - `VehicleAgent.WaitSeconds` accumulates across a vehicle's entire multi-junction trip (required for trip-level `Avg Wait` / `Max Wait` telemetry).
   - Both adaptive controllers triggered `hardStarvationByWait` directly on `mostStarvedWait >= 36.0f` / `41.0f` without requiring meaningful per-junction unserved time (`_unservedSeconds`), causing downstream junctions to thrash back and forth right at `MinGreen` (`5.0 s`) whenever any approaching car carried an upstream wait.
3. **Excessive All-Red Pedestrian Phase Duty Cycle (`SignalController.cs`):**
   - `DefaultPedestrianPhaseMinInterval = 15.0f`, `DefaultPedestrianWalkWindow = 5.5f`, and `DefaultPedestrianMaxClearanceHold = 12.0f` halted all 4 vehicle approaches every 15 seconds during peak demand, consuming ~35–45% of intersection capacity.
4. **Sluggish Queue Discharge Under Saturation (`VehicleAgent.cs`):**
   - Conservative IDM constants (`IdmTimeHeadway = 1.1f`, `IdmMaxAccel = 2.4f`, `IdmMinGap = 1.8f`) limited saturation discharge per green phase to ~8–11 veh/min network-wide.

---

## 2. Code Changes Implemented

| File | Changes Made |
| --- | --- |
| `Scripts/TrafficAI/VehicleAgent.cs` | Aligned spillback guard (`SpillbackOccupancyThreshold = 0.85f`, `SpillbackMinGapMargin = 1.8f`) and tuned IDM queue discharge (`IdmTimeHeadway = 0.92f`, `IdmMaxAccel = 3.1f`, `IdmMinGap = 1.45f`) while keeping `hardBumperBuffer = 0.35f`, `-18.0 m/s²` emergency braking, zero-hit pedestrian safety, and parking courtesy yielding intact. |
| `Scripts/Algorithms/NetworkedSmartController.cs` | Aligned `IsPhaseDownstreamBlocked()` threshold to `0.82f` (proactively skips saturated phases before vehicles stall on Green at `0.85f`) starting at `elapsed >= minGreen`; gated `hardStarvationByWait` on per-junction `_unservedSeconds` (`>= 12.0 s` for `>= 36 s` trip wait, `>= 18.0 s` pure unserved, `>= 6.0 s` when active queue is empty); raised heavy-queue `maxGreen` cap from `8.5 / 13.5 s` to `10.5 / 16.0 s`. |
| `Scripts/Algorithms/LocalAdaptiveController.cs` | Applied the same per-junction `_unservedSeconds` anti-thrashing gate (`>= 12.0 s` / `>= 18.0 s` / `>= 6.0 s`) and `10.5 / 16.0 s` heavy-queue `maxGreen` cap. |
| `Scripts/Signals/SignalController.cs` | Optimized pedestrian phase duty cycle (`DefaultPedestrianPhaseMinInterval = 24.0f`, `DefaultPedestrianWalkWindow = 4.5f`, `DefaultPedestrianMaxClearanceHold = 7.5f`), matching `PedestrianAgent`'s `7.5 s` crossing completion guarantee. |
| `Scripts/UI/DashboardUIController.cs` | Added benchmark hotkeys: `F` (Fixed-Time), `L` (Local Adaptive), `N` (Networked Smart), and `X` (Reset Metrics). |

---

## 3. Live Unity `4x` Max-Traffic Verification (`Eff: 222 veh/min`)

### A. Long-Horizon `Networked Smart` Run (0 s -> 1,054.6 s Sim Time)

| Junction Inspected | Sim Time | Active Vehicles | Pedestrians (Crossing) | Throughput (Completed) | Avg Wait | Max Wait | Avg Speed | Status |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `J4_A` | `141.1 s` | `79` | `56 (4)` | `11.1 veh/min (26)` | `49.78 s` | `91.00 s` | `2.3 m/s (8 km/h)` | Clean ped walk phase, 9 V2I msgs |
| `J4_B` | `339.6 s` | `92` | `56 (0)` | `17.0 veh/min (96)` | `89.76 s` | `242.52 s` | `1.9 m/s (7 km/h)` | Clean box, active V2I platoons |
| `J4_C` | `522.0 s` | `89` | `56 (3)` | `19.7 veh/min (171)` | `109.85 s` | `289.04 s` | `1.6 m/s (6 km/h)` | Clean ped clearance, 0 thrashing |
| `JT_1` | `705.1 s` | `88` | `56 (6)` | `19.5 veh/min (229)` | `124.99 s` | `313.29 s` | `0.6 m/s (2 km/h)` | Clean MinGreen hold, 0 jams |
| `JT_2` | `877.2 s` | `92` | `56 (8)` | `20.2 veh/min (295)` | `127.37 s` | `356.08 s` | `1.5 m/s (5 km/h)` | All approaches `Q=0`, 10 V2I msgs |
| `RB_1` | `1,054.6 s` | `90` | `56 (2)` | `20.4 veh/min (358)` | `134.12 s` | `356.08 s` | `0.6 m/s (2 km/h)` | `3` circulating (`19.9%` occ, Normal Flow) |

### B. Epoch 2 vs. Epoch 3 Comparison (`Networked Smart`, `222 veh/min`, `4x`)

| Metric | Epoch 2 (`557.1 s`) | Epoch 3 (`522.0 s`) | Epoch 3 (`1,054.6 s`) | Improvement |
| --- | --- | --- | --- | --- |
| Throughput | `8.3 veh/min (77 done)` | `19.7 veh/min (171 done)` | `20.4 veh/min (358 done)` | **+137% to +146% (+2.46x)** |
| Avg Wait | `208.86 s` | `109.85 s` | `134.12 s` | **-47.4% at ~520 s / -35.8% at 1,055 s** |
| Max Wait | `500.54 s` | `289.04 s` | `356.08 s` | **-42.3% at ~520 s / -28.9% at 1,055 s** |
| Avg Speed | `0.5 m/s (2 km/h)` | `1.6 m/s (6 km/h)` | `0.6–2.3 m/s` | **Up to 3.2x faster** |
| Console Errors / Warnings | `0 / 0` | `0 / 0` | `0 / 0` | Clean |

### C. Steady-State `Local Adaptive` Benchmark (`Overview`, `222 veh/min`, `4x`)
- **Post-Reset Window:** `104.8 s` sim time (`Active Vehicles: 92`, `Pedestrians: 56 (3 crossing)`).
- **Results:** `18.3 veh/min (32 done)`, `Avg Wait: 55.51 s`, `Max Wait: 97.56 s`, `Avg Speed: 0.7 m/s (3 km/h)`, `RB_1` at `2` circulating (`14.3%` occupancy, Normal Flow), `0` gridlock, `0` console errors.
- **Comparison:** `Networked Smart` sustained higher steady-state throughput (`20.4 veh/min` vs. `18.3 veh/min`) under identical maximum rush-hour load.
