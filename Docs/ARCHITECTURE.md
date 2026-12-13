# Smart City Adaptive & Networked Traffic Signalling — Architecture

## 1. Storage & Directory Layout

All project files live under `/Volumes/EVM_SSD/SmartCityTraffic/`:

- `UnityProject/` — Unity `6000.7.0f1` project root (`Assets/`, `Packages/`, `ProjectSettings/`).
- `Docs/` — System architecture and signal algorithm reference documents.
- `References/` — Open-source traffic simulation and control citations.

Inside `UnityProject/Assets/SmartCityTraffic/`:

```text
Assets/SmartCityTraffic/
├── Materials/                  # Procedural .mat assets (Built-in RP: Standard, Unlit/Color, Sprites/Default)
├── Prefabs/                    # Procedural .prefab assets (CompactCar, Sedan, VanBus, SignalGantry, StreetLight, Tree, RoadSigns)
├── Scenes/
│   └── SmartCity.unity         # Deterministically generated scene
├── Scripts/
│   ├── RoadNetwork/            # SmartCityTraffic.RoadNetwork (0 internal deps)
│   ├── Signals/                # SmartCityTraffic.Signals (refs: RoadNetwork)
│   ├── Algorithms/             # SmartCityTraffic.Algorithms (refs: RoadNetwork, Signals)
│   ├── TrafficAI/              # SmartCityTraffic.TrafficAI (refs: RoadNetwork, Signals)
│   ├── Camera/                 # SmartCityTraffic.CameraSystem (refs: RoadNetwork, Signals, Algorithms, TrafficAI)
│   ├── UI/                     # SmartCityTraffic.UI (refs: RoadNetwork, Signals, Algorithms, TrafficAI, CameraSystem, UnityEngine.UI)
│   └── Editor/                 # SmartCityTraffic.Editor (Editor-only; refs: all 6 runtime assemblies)
└── Tests/
    ├── EditMode/               # SmartCityTraffic.Tests.EditMode (Editor-only; TestRunner + NUnit + runtime + Editor)
    └── PlayMode/               # SmartCityTraffic.Tests.PlayMode (All platforms; UnityEngine.TestRunner + NUnit + runtime + UnityEngine.UI)
```

## 2. Assembly Definition DAG

Runtime assemblies compile with `"autoReferenced": false` in a strict acyclic DAG:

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

- `SmartCityTraffic.Editor` references all 6 runtime assemblies (`includePlatforms: ["Editor"]`).
- `SmartCityTraffic.Tests.EditMode` tests topology, conflict safety, and algorithm scoring in EditMode.
- `SmartCityTraffic.Tests.PlayMode` tests end-to-end simulation integrity, camera/UI controls, and adaptive vs. fixed-time benchmarks in PlayMode.

## 3. Verified Unity Runtime Constraints

- **Render Pipeline**: Built-in Render Pipeline (Forward, Gamma color space). Shaders are restricted to `"Standard"`, `"Unlit/Color"`, and `"Sprites/Default"`.
- **Input & UI**: Legacy Input Manager (`UnityEngine.Input`) and `UnityEngine.UI` (`Text`, `Button`, `Slider`, `Toggle`) using built-in runtime fonts (`LegacyRuntime.ttf` / `Arial.ttf`).
- **Determinism**: Traffic AI (`VehicleAgent`) and signal stepping (`SignalController`, `TrafficControllerManager`) step deterministically in `FixedUpdate()` (`Time.fixedDeltaTime = 0.02 s`) with clamped sub-steps (`<= 0.05 s`) so `4x` time scale remains stable.

## 4. Non-Grid City Topology

The district spans `X in [-148, +148]`, `Z in [-86, +98]` on the XZ ground plane (`Y = 0`), right-hand traffic:

- **Signalized 4-Way Crossings**:
  - `J4_A` `(-76, 0, -18)`: W (`Gate_W`), E (`J4_B`), N (`JT_1`), S (`Seg_Bypass_SW` 1-way OUT)
  - `J4_B` `(-6, 0, -8)`: Angled/offset hub connecting W (`J4_A`), E (`J4_C`), N (`RB_1`), S (`JT_2`)
  - `J4_C` `(74, 0, -20)`: W (`J4_B`), E (`Gate_E`), N (`Seg_Relief_NE` 1-way IN), S (`Seg_Loop_SE` 1-way IN)
- **Signalized T-Junctions**:
  - `JT_1` `(-64, 0, 44)`: W (`Seg_Feeder_NW` 1-way IN), E (`RB_1`), S (`J4_A`)
  - `JT_2` `(6, 0, -68)`: N (`J4_B`), W (`Seg_Bypass_SW` 1-way IN), E (`Seg_Loop_SE` 1-way OUT)
- **Unsignalized Yield-on-Entry Roundabout**:
  - `RB_1` `(20, 0, 48)`: `10.0 m` center island, `14.0 m` CCW circulating ring (`4` arc `LaneSegment`s), `17.5 m` outer apron; arms: W (`JT_1`), N (`Gate_N`), SW (`J4_B`), SE (`Seg_Relief_NE` 1-way OUT).
- **4 Strategic One-Way Corridors**:
  - `Seg_Bypass_SW` (`J4_A -> JT_2`, 2 lanes)
  - `Seg_Loop_SE` (`JT_2 -> J4_C`, 2 lanes)
  - `Seg_Feeder_NW` (`Gate_NW -> JT_1`, 1 lane)
  - `Seg_Relief_NE` (`RB_1 -> J4_C`, 1 lane)
- **4 Boundary Gates**: `Gate_W`, `Gate_E`, `Gate_NW` (1-way spawner), `Gate_N`.

## 5. Camera, Tactical Map & UI

- **3D Perspective Mode**: Orbit, pan, zoom, WASD fly-camera, 6 junction focus presets (`J4_A`, `J4_B`, `J4_C`, `JT_1`, `JT_2`, `RB_1`), and click-to-follow vehicle (`Esc` clears).
- **2D Orthographic Tactical Map**: `Tab` or UI button toggle frames `(0, 120, 6)` at `orthographicSize = 98` showing the entire network on one screen with color-coded stop-line bars, one-way chevrons, lane queue density highlights, and animated inter-junction communication arrows.
- **Dashboard & Junction Inspector**: Collapsible `1920x1080` Canvas HUD with live algorithm selector (`Fixed-Time`, `Local Adaptive`, `Networked Smart`), time scale (`0.5x`/`1x`/`2x`/`4x`), spawn rate slider, rush-hour spike toggle, metrics reset, live telemetry (active vehicles, throughput, avg/max wait across active + completed vehicles, avg speed), and per-junction phase/queue/neighbor message inspector.

## 6. Deterministic Rebuild Workflow

1. Open `/Volumes/EVM_SSD/SmartCityTraffic/UnityProject` in Unity `6000.7.0f1`.
2. Run menu item **`SmartCity > Rebuild Scene`** (`SmartCitySceneRebuilder.RebuildAll()`).
3. The rebuilder regenerates `Materials/`, `Prefabs/`, and `Scenes/SmartCity.unity`, wires all serialized references, adds `SmartCity.unity` to `EditorBuildSettings`, and leaves zero Console errors or warnings.
