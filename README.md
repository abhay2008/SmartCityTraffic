# Smart City Adaptive & Networked Traffic Signalling System

An interactive **Smart City Traffic Simulation & Adaptive Signal Control Showcase** built in **Unity 6 (`6000.7.0f1`)** using **Unity MCP (`CoplayDev/unity-mcp`)** and deterministic procedural C# generation. The simulation models a compact, non-grid urban district with curved arterials, 4-way crossings, T-junctions, a yield-on-entry roundabout, strategic one-way corridors, microscopic IDM vehicle physics, dual 3D/2D tactical views, and live-swappable signal control algorithms (**Fixed-Time**, **Local Adaptive**, and **Networked Smart City**).

---

## Table of Contents

1. [Project Highlights](#project-highlights)
2. [Storage & Repository Layout](#storage--repository-layout)
3. [How It Was Implemented (Unity MCP + Procedural Pipeline)](#how-it-was-implemented-unity-mcp--procedural-pipeline)
4. [Assembly Architecture](#assembly-architecture)
5. [Non-Grid City & Road Network Topology](#non-grid-city--road-network-topology)
6. [Streetscape, Vehicles & Signal Hardware](#streetscape-vehicles--signal-hardware)
7. [Vehicle AI & Traffic Physics](#vehicle-ai--traffic-physics)
8. [Adaptive & Networked Signal Control Algorithms](#adaptive--networked-signal-control-algorithms)
9. [Dual Camera Modes, Tactical Map & Runtime UI](#dual-camera-modes-tactical-map--runtime-ui)
10. [Verification & Benchmark Results](#verification--benchmark-results)
11. [Getting Started & Running in Unity](#getting-started--running-in-unity)

---

## Project Highlights

- **100% Procedural & Deterministic**: One-click `SmartCity > Rebuild Scene` (`SmartCitySceneRebuilder.RebuildAll()`) regenerates all materials, prefabs, road splines, streetscape meshes, signal gantries, cameras, and UI Canvas with zero external asset-store dependencies.
- **Non-Grid Urban District**: 3 signalized 4-way crossings (`J4_A`, `J4_B`, `J4_C`), 2 signalized T-junctions (`JT_1`, `JT_2`), 1 unsignalized yield-on-entry roundabout (`RB_1`), 4 one-way corridors, and 4 boundary gates.
- **Microscopic IDM Driving + Yielding**: Continuous Intelligent Driver Model (IDM) car-following, stop-line braking, roundabout gap acceptance with anti-deadlock protection, turn-blockage clearance, and junction box spillback guards.
- **Live-Swappable `ITrafficController` Modes**: Switch seamlessly at runtime between `Fixed-Time`, `Local Adaptive`, and `Networked Smart` (Green Wave platoon feed-forward + Max-Pressure backpressure + roundabout saturation throttling).
- **3D Perspective & 2D Tactical Map (`Tab`)**: Smooth 3D orbit/pan/zoom/WASD + vehicle-follow camera and a crisp 2D orthographic map featuring stop-line bars, one-way chevrons, lane queue density strips, and quadratic Bezier V2I communication arcs.
- **Verified Automated Test Suite**: **28/28 EditMode** tests and **3/3 PlayMode** integration & benchmark tests passing with **0 Console errors and 0 Console warnings**.

---

## Storage & Repository Layout

All project assets, documentation, references, and Unity files reside on the external EVM SSD under `/Volumes/EVM_SSD/SmartCityTraffic/`:

```text
/Volumes/EVM_SSD/SmartCityTraffic/
├── README.md
├── .gitignore
├── Docs/
│   ├── ARCHITECTURE.md                  # System architecture, topology, and runtime constraints
│   └── SIGNAL_ALGORITHMS.md             # Mathematical formulation of detection & signal control
├── References/
│   └── TRAFFIC_CONTROL_REFERENCES.md    # SUMO, Varaiya/CityFlow Max-Pressure, IDM, spline citations
└── UnityProject/                        # Unity 6000.7.0f1 project root
    ├── Packages/manifest.json           # Includes com.coplaydev.unity-mcp, com.unity.ugui, test-framework
    └── Assets/SmartCityTraffic/
        ├── Materials/                   # Procedural Built-in RP materials (Standard, Unlit/Color, Sprites/Default)
        ├── Prefabs/                     # CompactCar, Sedan, VanBus, SignalGantry, StreetLight, Tree, RoadSigns
        ├── Scenes/
        │   ├── SmartCity.unity          # Main generated simulation scene
        │   └── SmartCity_Meshes.asset   # Serialized procedural streetscape mesh bundle
        ├── Scripts/
        │   ├── RoadNetwork/             # Graph, splines, lanes, connectors, loop detectors, roundabout
        │   ├── Signals/                 # ConflictMatrix, SignalPhase, SignalController, ITrafficController
        │   ├── Algorithms/              # FixedTime, LocalAdaptive, NetworkedSmart, MovementDemandHelper
        │   ├── TrafficAI/               # VehicleAgent (IDM), RoutePlanner, TrafficSpawner, Metrics
        │   ├── Camera/                  # CityCameraController, JunctionPicker, TacticalMapOverlay
        │   ├── UI/                      # DashboardUIController, JunctionInspectorPanel, UiStyleHelper
        │   └── Editor/                  # SmartCitySceneRebuilder, ProceduralStreetscapeMeshBuilder, Factory
        └── Tests/
            ├── EditMode/                # 28 unit tests (topology, safety invariants, scoring)
            └── PlayMode/                # 3 integration & benchmark tests (integrity, camera/UI, adaptive vs fixed)
```

---

## How It Was Implemented (Unity MCP + Procedural Pipeline)

1. **Unity MCP Integration**:
   - Connected Unity `6000.7.0f1` via `CoplayDev/unity-mcp` (`com.coplaydev.unity-mcp` v10.3.0) over local HTTP transport (`http://127.0.0.1:8080/mcp`) backed by `mcpforunityserver`.
   - Unity MCP was used directly to inspect the active render pipeline (**Built-in Render Pipeline**, Forward, Gamma), create/validate C# scripts and `.asmdef` files, execute `SmartCity > Rebuild Scene`, inspect hierarchy/console logs, and run both EditMode and PlayMode test suites.
2. **Deterministic Scene Reconstruction (`SmartCitySceneRebuilder.cs`)**:
   - Invoking `SmartCity > Rebuild Scene` runs `MaterialAndPrefabFactory.EnsureAllAssets()`, creates a clean scene, configures directional sun lighting and skybox, builds the `RoadGraph` via `CityTopologyBuilder`, extrudes all road/curb/sidewalk/marking/building meshes via `ProceduralStreetscapeMeshBuilder` into `SmartCity_Meshes.asset`, places 16 cantilevered signal gantries, wires `TrafficControllerManager`, `SimulationMetricsManager`, `TrafficSpawner`, `MainCamera`, `TacticalMapOverlay`, and `DashboardCanvas`, and saves `SmartCity.unity`.
3. **Deterministic Fixed-Timestep Simulation**:
   - Vehicle kinematics (`VehicleAgent`) and signal/controller logic (`SignalController`, `TrafficControllerManager`) execute in `FixedUpdate()` (`Time.fixedDeltaTime = 0.02 s`) with clamped sub-steps (`<= 0.02 s` in `VehicleAgent`), ensuring repeatable behavior across `0.5x`, `1x`, `2x`, and `4x` time scales.

---

## Assembly Architecture

Runtime code is partitioned into 6 `.asmdef` assemblies with `"autoReferenced": false` forming a strict acyclic dependency DAG:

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
- `SmartCityTraffic.Tests.EditMode` (`Editor`-only) and `SmartCityTraffic.Tests.PlayMode` (all platforms) verify topology, safety invariants, UI/camera interaction, and multi-mode simulation benchmarks.

---

## Non-Grid City & Road Network Topology

The compact district spans `X ∈ [-148, +148]`, `Z ∈ [-86, +98]` on the XZ plane (`Y = 0`) using right-hand traffic (`LaneWidth = 3.5 m`):

### Junctions & Roundabout

| Node ID | Type | Coordinates `(X, Y, Z)` | Clearance Radius | Notes |
| :--- | :--- | :--- | :--- | :--- |
| `J4_A` | Signalized 4-Way | `(-76, 0, -18)` | `12.5 m` | West arterial gateway (`Gate_W` ↔ `J4_B`, `JT_1` ↔ `Seg_Bypass_SW`) |
| `J4_B` | Signalized 4-Way | `(-6, 0, -8)` | `12.5 m` | Central angled/offset hub (`J4_A` ↔ `J4_C`, `RB_1` ↔ `JT_2`) |
| `J4_C` | Signalized 4-Way | `(74, 0, -20)` | `12.5 m` | East arterial gateway (`J4_B` ↔ `Gate_E`, receives `Seg_Relief_NE` & `Seg_Loop_SE`) |
| `JT_1` | Signalized T-Junction | `(-64, 0, 44)` | `10.5 m` | Northwest feeder hub (`Seg_Feeder_NW` in, `RB_1` ↔ `J4_A`) |
| `JT_2` | Signalized T-Junction | `(6, 0, -68)` | `10.5 m` | Southern bypass hub (`J4_B`, `Seg_Bypass_SW` in, `Seg_Loop_SE` out) |
| `RB_1` | Unsignalized Roundabout | `(20, 0, 48)` | `17.5 m` | `10.0 m` center island, `14.0 m` CCW ring (4 arc lanes), yield-on-entry |

### Strategic One-Way Corridors & Boundary Gates

- **4 One-Way Segments**:
  - `Seg_Bypass_SW` (`J4_A → JT_2`, 2 lanes) — southwestern bypass
  - `Seg_Loop_SE` (`JT_2 → J4_C`, 2 lanes) — southeastern one-way loop
  - `Seg_Feeder_NW` (`Gate_NW → JT_1`, 1 lane) — northwest one-way feeder
  - `Seg_Relief_NE` (`RB_1 → J4_C`, 1 lane) — northeast relief link from roundabout
- **4 Boundary Gates**: `Gate_W` `(-146, 0, -22)`, `Gate_E` `(146, 0, -22)`, `Gate_NW` `(-140, 0, 48)` (1-way spawner), `Gate_N` `(20, 0, 96)`.
- **Spline & Graph Model**: `RoadSplineUtility` builds arc-length-parameterized Catmull-Rom/cubic tables (`BuildArcLengthTable` / `SampleAtDistance`) for smooth `LaneSegment` curves and explicit `JunctionConnector` turn/through arcs.

---

## Streetscape, Vehicles & Signal Hardware

- **Road & Streetscape Meshes (`ProceduralStreetscapeMeshBuilder.cs`)**:
  - Dark asphalt ribbons with dashed lane dividers, solid edge lines, double yellow/white centerlines on two-way corridors, thick stop bars, zebra crosswalks, and MUTCD-style directional lane & one-way pavement arrows.
  - Raised curbs, textured sidewalks, rounded corner curb returns at junctions, a landscaped `RB_1` center island, streetlights, one-way/yield road signs, trees/greenery, and varied low-to-mid-poly urban blocks with recessed/lit windows, storefronts, roof parapets, and HVAC details.
- **Vehicles (`VehicleAgent` + `VehicleVisuals`)**:
  - Three archetypes: `CompactCar`, `Sedan`, and `VanBus` in varied paint colors.
  - Functional emissive **headlights**, **brake lights** (activated during deceleration/stop), and **blinking turn signals** (activated within `22.0 m` of a turning connector).
- **Signal Hardware (`SignalHardwareVisuals`)**:
  - Cantilevered signal poles/gantries at all **16 signalized approaches** across `J4_A`, `J4_B`, `J4_C`, `JT_1`, and `JT_2`, with high-contrast Red, Amber, and Green emissive lenses plus glowing stop-line bars.

---

## Vehicle AI & Traffic Physics

- **Intelligent Driver Model (IDM)** (`VehicleAgent.cs`):
  - `IdmTimeHeadway = 1.1 s`, `IdmMaxAccel = 2.4 m/s²`, `IdmComfortDecel = 2.8 m/s²`, `IdmMinGap = 1.8 m`, `IdmMaxDecel = -6.5 m/s²`, `StopBarOffsetMeters = 0.4 m`.
  - Virtual obstacles represent red/amber stop bars, ahead vehicles on the current/next lane or connector, and roundabout yield lines.
- **Roundabout Yielding (`RoundaboutRing.cs`)**:
  - Entering vehicles yield to circulating ring traffic using `criticalGapMeters = 15.0 m` and `criticalTtcSeconds = 2.1 s`, with a `deadlockWaitThresholdSeconds = 18.0 s` / `deadlockImmediateClearMeters = 8.5 m` fallback to prevent permanent entry starvation.
- **Junction Clearance & Spillback Guard**:
  - Vehicles past the stop bar clear the intersection safely; vehicles stop behind the stop bar if the target outgoing lane exceeds `SpillbackOccupancyThreshold = 0.90`.
  - Head-of-lane turn blockage detection flags vehicles waiting on protected/permitted turns so adaptive controllers prioritize clearing blocked approaches.
- **Dynamic Spawning (`TrafficSpawner.cs`)**:
  - Default `50.0 veh/min`, `1.85x` rush-hour multiplier, `140` max active vehicles, seeded (`randomSeed = 42`) for reproducible benchmarks, and `RoutePlanner` shortest-path routing respecting one-way constraints.

---

## Adaptive & Networked Signal Control Algorithms

All controllers implement `ITrafficController` and share virtual `LoopDetector` telemetry and `SignalController` safety enforcement.

### Virtual Sensors & Safety Envelope
- **Loop Detectors (`LoopDetector.cs`)**:
  - **Stop-line zone** `[length - 28 m, length]`: queue count $q_l$, occupancy $\rho_l \in [0, 1]$, max wait $W_{\max,l}$, cumulative wait, and time since last detection.
  - **Upstream arrival zone** `[max(0, length - 45 m), max(0, length - 20 m)]`: exponential moving average arrival rate $\lambda_l$ (`veh/s`) and incoming platoon ETAs.
- **Safety Envelope (`SignalController` + `ConflictMatrix`)**:
  - `minGreen = 5.0 s`, `maxGreen = 28.0 s`, `amberDuration = 2.5 s`, `allRedDuration = 1.2 s`.
  - Mandatory `Green → Amber → AllRed → NextPhase.Green` sequence; `ConflictMatrix.DoConnectorsConflict(a, b)` prevents conflicting movements from ever sharing green.

### Three Switchable Control Modes

1. **Fixed-Time Baseline (`FixedTimeController.cs`)**:
   - Deterministic round-robin phase cycling (`16.0 s` main arterial phases, `10.0 s` minor/protected-turn phases).
2. **Local Adaptive (`LocalAdaptiveController.cs`)**:
   - Scores every phase $p$ using stop-line queues, occupancy, arrival rate, movement-aware demand (`MovementDemandHelper`), and an exponential anti-starvation wait penalty:
     $$\text{Score}(p) = \sum_{l \in \text{InLanes}(p)} \left( 1.0\,q_l + 4.0\,\rho_l + 1.5\,\lambda_l \right) + 0.35 \left( e^{0.08 \min(W_{\max}(p), 45)} - 1 \right)$$
   - Enforces `minGreen`, supports early **gap-out** when active queue clears (`> 2.2 s` gap) and competing demand exists, and forces **max-out** at `28.0 s`.
3. **Networked Smart City (`NetworkedSmartController.cs`)**:
   - Runs a `0.25 s` V2I message bus (`TrafficControllerManager`):
     - **Upstream → Downstream Platoon Feed-Forward (Green Wave)**: Emits `PlatoonFeedForward(platoonSize, etaSeconds)` along shared corridors. Target downstream phases with `etaSeconds <= 9.0 s` receive a bonus $\Delta_{\text{platoon}} = 1.4 \cdot \text{platoonSize} \cdot (1 - \text{eta}/10.0)$ and suppress early gap-out when a platoon is `<= 4.0 s` away on an uncongested link.
     - **Downstream → Upstream Backpressure (Max-Pressure Spillback Prevention)**: Computes $P_{ij} = \max(0, x_i - 1.15\,x_j)$ with spillback attenuation $s_{\text{spill}}(j) = 0.15$ when downstream occupancy $\rho_j \ge 0.80$, preventing upstream junctions from feeding full links.
     - **Roundabout Saturation Throttling (`RB_1`)**: When `RB_1` ring occupancy $\rho_{\text{ring}} \ge 0.55$, `RB_1` broadcasts `RoundaboutThrottle` to `J4_B` and `JT_1`, attenuating only `RB_1`-bound movements by $(1 - 0.75\,\tau)$ while leaving East-West mainline arterial through-traffic unthrottled.

---

## Dual Camera Modes, Tactical Map & Runtime UI

- **3D Perspective Mode (`CityCameraController.cs`)**:
  - Orbit, pan, zoom, WASD fly-camera, 6 quick-focus junction presets (`J4_A`, `J4_B`, `J4_C`, `JT_1`, `JT_2`, `RB_1`), and click-to-follow vehicle cam (`Esc` clears follow/selection).
- **2D Top-Down Orthographic Map (`Tab` or UI Button)**:
  - Frames the full network (`OrthoSize = 144`, pan/zoom enabled) clear of open HUD panels.
  - **`TacticalMapOverlay.cs`**: Color-coded stop-line signal bars, 2D-only `OneWayChevrons` (`Sprites/Default` alpha), translucent real-time lane queue density strips, and elevated 16-point quadratic Bezier `CommArrows` visualizing live V2I messages.
- **Runtime HUD (`DashboardUIController.cs` & `JunctionInspectorPanel.cs`)**:
  - Collapsible `1920x1080` Canvas with View Mode toggle, Junction Quick-Jump buttons, live Algorithm Selector (`Fixed-Time` | `Local Adaptive` | `Networked Smart`), Time Scale (`0.5x`, `1x`, `2x`, `4x`), Spawn Rate slider, Rush Hour toggle, Reset Metrics, live telemetry (active vehicles, throughput `veh/min`, avg wait, max wait, avg speed), and a clickable **Junction Inspector** showing active phase, countdown/extension status, per-lane queues, demand score, and neighbor V2I messages.

---

## Verification & Benchmark Results

Verified on **Unity `6000.7.0f1`** with **0 Console errors and 0 Console warnings**:

- **EditMode Test Suite (`SmartCityTraffic.Tests.EditMode`)**: **28 / 28 PASSED** (`2.75 s`)
  - `RoadNetworkTopologyTests`, `SignalConflictAndSafetyTests`, `AlgorithmScoringTests`, `RegressionAndEdgeCaseTests`
- **PlayMode Test Suite (`SmartCityTraffic.Tests.PlayMode`)**: **3 / 3 PASSED** (`24.87 s`)
  - `SimulationIntegrityPlayModeTests`: `SimTime = 90.0 s`, `Completed = 47`, `AvgWait = 21.41 s`, `MaxWait = 56.70 s`, zero errors/deadlocks.
  - `ViewCameraAndUIPlayModeTests`: Verified `Tab` & UI view toggles, junction presets, slider non-overlap, `J4_B` inspector bounds, and 3D-hidden/2D-active one-way chevrons.
  - `AdaptiveVsFixedBenchmarkPlayModeTests`:
    | Control Mode | Avg Wait (s) | Max Wait (s) | Completed Vehicles | Relative Avg Wait |
    | :--- | :---: | :---: | :---: | :---: |
    | **Fixed-Time Baseline** | `32.03 s` | `84.06 s` | `49` | `1.000x` |
    | **Local Adaptive** | `24.66 s` | `69.48 s` | `70` | `0.770x` (`-23.0%`) |
    | **Networked Smart** | `24.54 s` | `74.08 s` | `69` | `0.766x` (`-23.4%`) |

---

## Getting Started & Running in Unity

1. **Prerequisites**:
   - **Unity `6000.7.0f1`** (Unity 6)
   - Optional (for agentic editing): `CoplayDev/unity-mcp` (`mcpforunityserver` v10.3.0)
2. **Open the Project**:
   - Open `/Volumes/EVM_SSD/SmartCityTraffic/UnityProject` in Unity `6000.7.0f1`.
3. **Rebuild or Run**:
   - Open `Assets/SmartCityTraffic/Scenes/SmartCity.unity` (or run **`SmartCity > Rebuild Scene`** from the top menu bar to deterministically regenerate the scene, prefabs, and materials).
   - Press **Play** to start the simulation, press **`Tab`** to switch between 3D View and 2D Tactical Map, click any junction to open the **Junction Inspector**, and switch control modes live in the top-left HUD.
