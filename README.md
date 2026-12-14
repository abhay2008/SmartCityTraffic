# Smart City Adaptive & Networked Traffic Signalling System (Central Bengaluru CBD — LHT)

An interactive **Smart City Traffic Simulation & SOTA Adaptive Signal Control Platform** built in **Unity 6 (`6000.7.0f1`)** using **Unity MCP (`CoplayDev/unity-mcp`)** and deterministic procedural C# generation. The simulation models the real **Central Bengaluru CBD** road network (`12.9742° N, 77.6035° E` — MG Road, Kasturba Road, Residency Road, Richmond Road, St. Mark's Road, Brigade Road, Lavelle Road, Vittal Mallya Road, Queen's Road, Cubbon Road, Cubbon Park, Anil Kumble Circle, Trinity Circle, Cash Pharmacy Jn, Richmond Circle, Queen's Circle, Hudson Circle, and Neelakantan Circle) under strict **Indian Left-Hand Traffic (LHT)** rules with a geo-aligned **Google Maps / OSM / CartoDB Dark** ground overlay, mixed **IRC:106 PCU** traffic (Two-Wheelers, Auto-Rickshaws, Cars/Cabs, BMTC Buses, Emergency Ambulance EVP), and live-swappable SOTA signal controllers (**Fixed-Time**, **Local Adaptive**, and **Networked Smart City**).

---

## Table of Contents

1. [Project Highlights](#project-highlights)
2. [Storage & Repository Layout](#storage--repository-layout)
3. [How It Was Implemented (Unity MCP + Procedural Pipeline)](#how-it-was-implemented-unity-mcp--procedural-pipeline)
4. [Assembly Architecture](#assembly-architecture)
5. [Real-World Central Bengaluru CBD Road Network (LHT)](#real-world-central-bengaluru-cbd-road-network-lht)
6. [Geo-Aligned Map Overlay & Tile Caching](#geo-aligned-map-overlay--tile-caching)
7. [Streetscape, IRC:106 Vehicles & LHT Signal Hardware](#streetscape-irc106-vehicles--lht-signal-hardware)
8. [Vehicle AI & Traffic Physics](#vehicle-ai--traffic-physics)
9. [SOTA Adaptive & Networked Signal Control Algorithms](#sota-adaptive--networked-signal-control-algorithms)
10. [Dual Camera Modes, Tactical Map & Runtime Dashboard](#dual-camera-modes-tactical-map--runtime-dashboard)
11. [Verification & Benchmark Results](#verification--benchmark-results)
12. [Getting Started & Running in Unity](#getting-started--running-in-unity)

---

## Project Highlights

- **Real-World Central Bengaluru CBD + Compact Sandbox**:
  - `SmartCity > Rebuild Scene` builds the full **Central Bengaluru CBD (`BengaluruCBD`)** offline-deterministically from [`bengaluru_cbd_network.json`](UnityProject/Assets/SmartCityTraffic/Resources/Data/bengaluru_cbd_network.json) (**292 nodes**, **377 major corridors**, **353 one-way corridors**, **36 signalized intersections**, **Neelakantan Circle** clockwise roundabout, and **Cubbon Park** greenery polygon).
  - `SmartCity > Rebuild Compact District (LHT)` rebuilds the compact 6-junction synthetic non-grid testbed (`J4_A`, `J4_B`, `J4_C`, `JT_1`, `JT_2`, `RB_1`) also converted to **LHT**.
- **Strict Indian Left-Hand Traffic (LHT)**:
  - Forward lanes offset left of centerline (`-(laneIdx + 0.5) * 3.5 m`); outermost left lanes serve nearside left turns while innermost center lanes serve protected offside right turns.
  - Clockwise roundabouts (`RoundaboutRing.isClockwise = true`) yielding to traffic approaching from the **right**.
  - Left-curb cantilevered signal gantries extending rightward across incoming LHT approaches, left-curb One-Way/Yield signs, and LHT pavement markings.
- **SOTA Adaptive & Networked Signalling Upgrades**:
  - **Capacity-normalized finite-storage backpressure**: normalizes downstream link queues into physical occupancy $\rho_j \in [0, 1]$ and remaining PCU storage so short 40 m CBD links protect against spillback early while long 220 m arterials remain open.
  - **Smooth spillback damping ramp (`0.65 -> 0.88`) + lost-time hysteresis (`1.12x`)**: eliminates controller chatter near saturation and avoids wasting `3.7 s` (`2.5 s` amber + `1.2 s` all-red) on marginal phase switches.
  - **Topology-agnostic multi-roundabout throttling**: dynamically matches any `RoundaboutThrottle` broadcaster in `incomingMessages` rather than hardcoding `"RB_1"`.
  - **Dynamic max-green scaling (`11 s – 24 s`)** proportional to active vs. competing demand pressure, bounded by hard anti-starvation ceilings (`_unservedSeconds` / `StarvationOverrideWaitSeconds`).
  - **IRC:106 PCU weighting + EVP/TSP**: mixed Bengaluru fleet (**Two-Wheeler `0.50` PCU**, **Auto-Rickshaw `0.75` PCU**, **Car/Cab `1.00` PCU**, **BMTC Bus `2.50` PCU**, **Ambulance `1.25` PCU**) with Bus Transit Signal Priority (`+4.5` PCU) and rolling **Ambulance Emergency Vehicle Preemption (EVP)** after `4.0 s`.
- **Geo-Aligned Map Overlay & Command Dashboard**:
  - Meter-accurate ENU Web Mercator map tile ground plane supporting **Google Maps** (`Roadmap`, `Satellite`) via local [`config.example.json`](config.example.json) / gitignored `config.json`, **OpenStreetMap**, **CartoDB Dark**, opacity slider, **Road Incident click-to-block**, **Traffic Scenario presets**, **Spawn Ambulance (EVP)**, and **CSV benchmark export**.
- **Verified Automated Test Suite**: **30 / 30 EditMode** tests and **3 / 3 PlayMode** integration, UI, and benchmark tests passing with **0 Console errors and 0 Console warnings**.

---

## Storage & Repository Layout

All project files, tile caches, and benchmark CSV exports stay strictly on the external EVM SSD under `/Volumes/EVM_SSD/SmartCityTraffic/`:

```text
/Volumes/EVM_SSD/SmartCityTraffic/
├── README.md
├── .gitignore                           # Excludes config.json, TileCache/, Unity Library/Temp/Logs
├── config.example.json                  # Template for Google Maps API key & cache settings
├── TileCache/                           # Runtime raster tile cache (gitignored)
├── Docs/
│   ├── ARCHITECTURE.md                  # System architecture, topology, and runtime constraints
│   ├── SIGNAL_ALGORITHMS.md             # Mathematical formulation of detection & signal control
│   └── Benchmarks/                      # Exported CSV benchmark runs
├── References/
│   └── ...                              # Open-source / Bengaluru reference material
└── UnityProject/                        # Unity 6000.7.0f1 project root (Built-in RP)
    ├── Packages/manifest.json           # Includes com.coplaydev.unity-mcp, ugui, test-framework
    └── Assets/SmartCityTraffic/
        ├── Resources/Data/
        │   └── bengaluru_cbd_network.json
        ├── Materials/                   # Built-in RP Standard / Unlit / Sprites/Default materials
        ├── Prefabs/                     # CompactCar, Sedan, VanBus, SignalGantry, StreetLight, Signs
        ├── Scenes/
        │   ├── SmartCity.unity          # Rebuilt Central Bengaluru CBD LHT simulation scene
        │   └── SmartCity_Meshes.asset   # Serialized procedural streetscape mesh bundle
        ├── Scripts/
        │   ├── RoadNetwork/             # Graph, splines, BengaluruGeoProjection & loader, detectors
        │   ├── Signals/                 # ConflictMatrix, SignalPhase, JunctionPhaseBuilder, Visuals
        │   ├── Algorithms/              # FixedTime, LocalAdaptive, NetworkedSmart, MovementDemandHelper
        │   ├── TrafficAI/               # VehicleAgent (IDM+IRC:106), RoutePlanner, Spawner, Metrics
        │   ├── Camera/                  # CityCameraController, BengaluruMapOverlay, TacticalMapOverlay
        │   ├── UI/                      # DashboardUIController, JunctionInspectorPanel, UiStyleHelper
        │   └── Editor/                  # SmartCitySceneRebuilder, ProceduralStreetscapeMeshBuilder
        └── Tests/
            ├── EditMode/                # 30 unit tests (LHT topology, Bengaluru CBD, safety, SOTA scoring)
            └── PlayMode/                # 3 E2E tests (90s Bengaluru integrity, camera/UI, benchmark)
```

---

## How It Was Implemented (Unity MCP + Procedural Pipeline)

1. **Unity MCP Integration**:
   - Connected Unity **`6000.7.0f1`** via `CoplayDev/unity-mcp` (`com.coplaydev.unity-mcp` v10.3.0) over HTTP (`http://127.0.0.1:8080/mcp`) backed by `mcpforunityserver`.
   - Unity MCP directly compiled scripts, rebuilt `SmartCity.unity` via `execute_menu_item`, verified zero Console errors/warnings via `read_console`, ran EditMode and PlayMode suites via `run_tests` / `get_test_job`, and tested live Play Mode via `manage_editor`.
2. **Deterministic Scene Reconstruction (`SmartCitySceneRebuilder.cs`)**:
   - `SmartCity > Rebuild Scene` (`CityTopologyMode.BengaluruCBD`) builds the `RoadGraph` via `BengaluruTopologyLoader`, computes LHT conflict-free `SignalController` phase plans via `JunctionPhaseBuilder.BuildAutomaticLhtPhases`, generates extruded road/curb/marking/Cubbon Park/CBD building geometry via `ProceduralStreetscapeMeshBuilder`, places left-curb cantilevered `SignalHardware`, wires `BengaluruMapOverlay`, `TacticalMapOverlay`, `CityCameraController`, `TrafficControllerManager`, `SimulationMetricsManager`, `TrafficSpawner`, and `DashboardCanvas`, and saves `SmartCity.unity`.
3. **Deterministic Fixed-Timestep Simulation**:
   - `VehicleAgent`, `SignalController`, and `TrafficControllerManager` step deterministically inside `FixedUpdate()` (`Time.fixedDeltaTime = 0.02 s`) with clamped sub-steps (`<= 0.02 s`), preserving reproducible behavior across `0.5x`, `1x`, `2x`, and `4x`.

---

## Assembly Architecture

Runtime code is partitioned into 6 `.asmdef` assemblies with `"autoReferenced": false` forming a strict acyclic DAG:

```text
SmartCityTraffic.RoadNetwork
   ├──► SmartCityTraffic.Signals
   │       ├──► SmartCityTraffic.Algorithms
   │       └──► SmartCityTraffic.TrafficAI
   └─────────────────────────┬──────────────────┘
                             ▼
               SmartCityTraffic.CameraSystem
                             │
                             ▼
                   SmartCityTraffic.UI
```

- `SmartCityTraffic.Editor` (`Editor`-only) references all 6 runtime assemblies.
- `SmartCityTraffic.Tests.EditMode` and `SmartCityTraffic.Tests.PlayMode` validate both `CompactDistrictLHT` and `BengaluruCBD`.

---

## Real-World Central Bengaluru CBD Road Network (LHT)

- **Origin & Projection (`BengaluruGeoProjection.cs`)**: Tangent-plane ENU projection anchored at **`12.9742° N, 77.6035° E`** (`1 Unity unit = 1 meter`, `+X = East`, `+Z = North`), spanning roughly `X ∈ [-1654 m, +1854 m]`, `Z ∈ [-1674 m, +865 m]`.
- **Network Statistics (`bengaluru_cbd_network.json`)**:
  - **292 nodes** (`16` peripheral source gates, `14` peripheral sink gates, `36` signalized intersections, `0` trapped nodes).
  - **377 major corridors** (`trunk`, `primary`, `secondary`, and key CBD one-way links: MG Road, Brigade Road, St. Mark's Road, Residency Road, Richmond Road, Lavelle Road, Vittal Mallya Road, Kasturba Road, Queen's Road, Cubbon Road) — `353` one-way segments + `24` two-way segments.
  - **Landmarks & Camera Quick-Jump Presets**:
    - `Anil Kumble Circle` (`N_6`)
    - `Trinity Circle` (`N_90`)
    - `Cash Pharmacy Jn` (`N_74`)
    - `Richmond Circle` (`N_9`)
    - `Queen's Circle` (`N_60`)
    - `Hudson Circle` (`N_59`)
    - Plus `Neelakantan Circle` (`RoundaboutRing` clockwise LHT circulation) and **Cubbon Park** landscaped polygon.

---

## Geo-Aligned Map Overlay & Tile Caching

- **`BengaluruMapOverlay.cs`** places Web Mercator raster tiles at `Y = -0.10 m` (directly beneath road asphalt at `Y = 0.0 m`, Cubbon Park greenery at `Y = -0.04 m`, and markings at `Y = 0.015 m`) using exact `BengaluruGeoProjection.TileToLatLon` → `LatLonToUnity` bounds so roads align meter-for-meter with real streets.
- **Supported Providers**:
  - **OSM** (`OpenStreetMap`, with seamless automatic Carto Light fallback on rate limits)
  - **Dark** (`CartoDB Dark Matter`)
  - **Google Roadmap** & **Google Satellite** (via optional `googleMapsApiKey` in `/Volumes/EVM_SSD/SmartCityTraffic/config.json`)
  - **Off** + live **Opacity Slider** (`0%–100%`)
- Tiles download asynchronously and cache locally inside `/Volumes/EVM_SSD/SmartCityTraffic/TileCache/`.

---

## Streetscape, IRC:106 Vehicles & LHT Signal Hardware

- **Procedural Streetscape (`ProceduralStreetscapeMeshBuilder.cs`)**:
  - Crisp asphalt ribbons, solid white edge lines, double yellow centerlines on two-way arterials, dashed lane dividers, thick white stop bars, zebra crosswalks, directional lane turn arrows, and one-way pavement arrows.
  - Raised curbs, sidewalks, **Cubbon Park** triangulated greenery with scattered trees, stylized multi-tier CBD buildings along major arterials, streetlights, and LHT left-curb One-Way/Yield signs.
- **IRC:106 Mixed Vehicle Classes (`VehicleAgent.cs`, `TrafficSpawner.cs`)**:
  - `TwoWheeler` (`0.50 PCU`), `AutoRickshaw` (`0.75 PCU`), `CompactCar` (`1.00 PCU`), `Sedan` (`1.00 PCU`), `BmtcBus` (`2.50 PCU`), and on-demand `Ambulance` (`1.25 PCU`, emergency light bar + EVP priority).
  - Functional emissive headlights, brake lights, and left/right blinking turn indicators.
- **LHT Signal Gantries (`SmartCitySceneRebuilder.cs`)**:
  - Cantilever masts mounted on the **left** curb/shoulder with arms reaching **rightward (`+X`)** over incoming LHT lanes, carrying emissive Red/Amber/Green lenses, overhead beacons, and ground-level stop-line glow bars.

---

## Vehicle AI & Traffic Physics

- **Intelligent Driver Model (IDM)** (`VehicleAgent.cs`):
  - `IdmTimeHeadway = 1.1 s`, `IdmMaxAccel = 2.4 m/s²`, `IdmComfortDecel = 2.8 m/s²`, `IdmMinGap = 1.8 m`, `IdmMaxDecel = -6.5 m/s²`.
  - Virtual obstacles model red/amber stop bars, ahead vehicles along current/next lanes and connectors, **click-to-block road incidents**, and **Rain Slowdown** (`0.65x` desired speed).
- **Clockwise LHT Roundabout Yielding (`RoundaboutRing.cs`)**:
  - Entering vehicles yield to circulating traffic approaching from their **right** (`criticalGapMeters = 15.0 m`, `criticalTtcSeconds = 2.1 s`, with `18.0 s` anti-deadlock fallback).
- **Junction Clearance & Spillback Guard**:
  - Dynamic lane `StorageCapacityPcu` tracks physical link storage; vehicles avoid entering junctions onto congested outgoing links (`SpillbackOccupancyThreshold = 0.90`).

---

## SOTA Adaptive & Networked Signal Control Algorithms

All controllers implement `ITrafficController` and share `LoopDetector` telemetry (including IRC:106 PCU weights and EVP/TSP flags) plus `SignalController` safety enforcement (`minGreen = 5.0 s`, `maxGreen = 28.0 s`, `amberDuration = 2.5 s`, `allRedDuration = 1.2 s`, `ConflictMatrix` checks).

1. **Fixed-Time Baseline (`FixedTimeController.cs`)**:
   - Deterministic round-robin phase cycling (`16.0 s` mainline, `10.0 s` protected right / minor phases).
2. **Local Adaptive (`LocalAdaptiveController.cs`)**:
   - PCU-weighted demand scoring (`servableQueuePcu`, occupancy $\rho_l$, arrival rate $\lambda_l$, head-of-lane blocker clearance bonus, BMTC Bus TSP `+4.5 PCU`, exponential wait penalty).
   - **Lost-time hysteresis (`1.12x`)** while `activeQueue >= 2` (or `>= 1.5 PCU`), dropping immediately to `1.0x` on gap-out.
   - **Dynamic max-green scaling (`11.0 s – 24.0 s`)** based on active vs. competing demand pressure ratio + hard anti-starvation override (`_unservedSeconds` / `StarvationOverrideWaitSeconds`).
   - **Ambulance EVP preemption** once `elapsed >= 4.0 s`.
3. **Networked Smart City (`NetworkedSmartController.cs`)**:
   - Runs a `0.25 s` V2I bus (`TrafficControllerManager`):
     - **Capacity-Normalized Max-Pressure Backpressure**: compares PCU queue pressure against downstream normalized occupancy $\rho_j \in [0, 1]$ and `StorageCapacityPcu` (`maxPressure = max(0, qPcu_i - w * downstreamEquivalentQueue)`).
     - **Smooth Spillback Damping (`0.65 -> 0.88`)**: continuous smoothstep attenuation down to `0.15` across `65%–88%` downstream occupancy instead of a brittle binary cliff.
     - **Green Wave Platoon Feed-Forward**: emits `PlatoonFeedForward(platoonPcu, etaSeconds)` downstream; catches incoming platoons (`eta <= 4.0 s`) on green unless downstream approaches saturation.
     - **Topology-Agnostic Multi-Roundabout Throttling**: any node hosting a `RoundaboutRing` broadcasts `RoundaboutThrottle` when circulating occupancy `>= 0.55`, selectively attenuating inflow movements bound for that roundabout.

---

## Dual Camera Modes, Tactical Map & Runtime Dashboard

- **3D Perspective & 2D Top-Down Orthographic Map (`Tab` or HUD Button)** via `CityCameraController.cs`:
  - Full orbit/pan/zoom/WASD fly-cam + Bengaluru landmark presets + click-to-follow vehicles + click-to-inspect junctions.
  - `TacticalMapOverlay.cs` renders bold stop-line signal bars, 2D one-way chevrons, lane congestion strips, red blocked-incident strips, and quadratic Bezier V2I message pulses.
- **Command Dashboard (`DashboardUIController.cs`)**:
  - **View & Camera Presets**: 3D / 2D toggle, Overview, 6 Bengaluru landmark buttons.
  - **Algorithm Selector**: live switching (`Fixed-Time`, `Local Adaptive`, `Networked Smart`).
  - **Map Overlay Controls**: `OSM`, `Dark`, `G-Map`, `G-Sat`, `Off` + Opacity slider.
  - **Scenarios & Tools**: `Normal`, `Morning` (inbound), `Evening` (outbound), `Rain` (`0.65x`), `Ambulance EVP` spawner, `Block Road` incident toggle, `Export CSV` to `Docs/Benchmarks/`, Time Scale (`0.5x–4x`), Spawn Rate slider, and live throughput / PCU delay / spillback counters.

---

## Verification & Benchmark Results

Verified via **Unity MCP** on **Unity `6000.7.0f1`** (`SmartCity.unity` in `BengaluruCBD` LHT mode) with **0 Console errors and 0 Console warnings**:

- **EditMode Test Suite (`SmartCityTraffic.Tests.EditMode`)**: **30 / 30 PASSED** (`2.49 s`)
  - Includes `RoadNetworkTopologyTests` (LHT clockwise `RB_1` + full `BengaluruCBD` JSON graph & `ConflictMatrix` check across all signalized CBD intersections), `SignalConflictAndSafetyTests`, `AlgorithmScoringTests` (including smooth spillback damping `0.65->0.88`, multi-roundabout throttling, and Ambulance EVP preemption), and `RegressionAndEdgeCaseTests`.
- **PlayMode Test Suite (`SmartCityTraffic.Tests.PlayMode`)**: **3 / 3 PASSED** (`31.45 s`)
  - `SimulationIntegrityPlayModeTests`: `SimTime = 90.0 s`, `Completed = 27`, `Active = 190`, `AvgWait = 0.69 s`, `MaxWait = 15.32 s`, `>= 12` signalized junctions & `>= 20` one-way links traversed with zero Console issues, zero deadlocks, zero illegal turns.
  - `ViewCameraAndUIPlayModeTests`: Verified `Tab` & UI view toggles, Bengaluru landmark presets, HUD non-overlap, Inspector panel bounds, and live V2I comm arrows.
  - `AdaptiveVsFixedBenchmarkPlayModeTests` (Central Bengaluru CBD LHT, 120 s paired rush-hour runs):
    | Control Mode | Avg Wait (s) | Max Wait (s) | Completed Vehicles | Avg Speed (m/s) | Relative Avg Wait |
    | :--- | :---: | :---: | :---: | :---: | :---: |
    | **Fixed-Time Baseline** | `2.80 s` | `49.16 s` | `37` | `10.36` | `1.000x` |
    | **Local Adaptive** | `0.71 s` | `11.48 s` | `37` | `10.89` | `0.254x` (`-74.6%`) |
    | **Networked Smart** | `0.90 s` | `13.22 s` | `36` | `11.00` | `0.321x` (`-67.9%`) |

---

## Getting Started & Running in Unity

1. **Prerequisites**: **Unity `6000.7.0f1`** (optional Unity MCP: `CoplayDev/unity-mcp` v10.3.0).
2. **Optional Google Maps Overlay Key**:
   - Copy `config.example.json` to `config.json` (gitignored) and add your `googleMapsApiKey`. Without a key, **OSM** and **CartoDB Dark** work out of the box with local raster caching in `TileCache/`.
3. **Open & Run**:
   - Open `/Volumes/EVM_SSD/SmartCityTraffic/UnityProject` in Unity `6000.7.0f1`.
   - Open `Assets/SmartCityTraffic/Scenes/SmartCity.unity` (or run **`SmartCity > Rebuild Scene`** for Central Bengaluru CBD, or **`SmartCity > Rebuild Compact District (LHT)`** for the compact LHT district).
   - Press **Play**, use **`Tab`** to switch between 3D View and 2D Tactical Map, toggle **Map Overlay** layers (`OSM` / `Dark` / `G-Map` / `G-Sat`), spawn an **Ambulance (EVP)**, toggle **Incidents**, switch signal algorithms live, and click **Export CSV** to save benchmark results under `Docs/Benchmarks/`.
