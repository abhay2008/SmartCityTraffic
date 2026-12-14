# Signal Control & Adaptive/Networked Algorithms (BATCS-MP-GW)

## 1. Virtual Detection, IRC:106 PCU Weighting & Safety Invariants

- **Virtual Loop Detectors (`LoopDetector`)**: Computed deterministically from `LaneSegment`-registered vehicle positions (`distanceAlongLane`) rather than physics colliders:
  - Stop-line zone: `[length - 28 m, length]` (reports stopped/slow queue count $q_l$, PCU-weighted queue $q^{\text{PCU}}_l$, total PCU $x^{\text{PCU}}_l$, occupancy $\rho_l \in [0, 1]$, max wait $W_{\max,l}$, emergency/bus flags, and time since last detection).
  - Upstream arrival zone: `[max(0, length - 45 m), max(0, length - 20 m)]` (tracks EMA arrival rate $\lambda_l$ in `veh/s`, clamped to `[0, 1.5]`, over a `6 s` window, plus incoming platoon PCU and ETAs).
- **IRC:106 Indian Mixed-Traffic PCU Weights (`IPriorityRoadVehicle` / `VehicleAgent`)**:
  - Two-Wheeler: `0.50 PCU`
  - Auto-Rickshaw (3W): `0.75 PCU`
  - Car / Cab: `1.00 PCU`
  - BMTC Bus: `2.50 PCU` (`IsBusPriority = true`)
  - Ambulance: `1.50 PCU` (`IsEmergencyPriority = true`)
- **Safety Envelope (`SignalController` + `ConflictMatrix`)**:
  - `minGreen = 5.0 s`, `maxGreen = 28.0 s` (dynamically capped to `11.0–24.0 s` under competing demand), `amberDuration = 2.5 s`, `allRedDuration = 1.2 s`.
  - Mandatory transition sequence: `Green -> Amber -> AllRed -> nextPhase.Green`.
  - `ConflictMatrix.DoConnectorsConflict(a, b)` enforces conflict-free Left-Hand Traffic (LHT) protected right-turn phases across all junctions.

## 2. Mode 1: Fixed-Time Baseline (`FixedTimeController`)

- Cycles sequentially through phases `0 -> 1 -> ... -> N - 1` using each phase's static `fixedGreenDuration` (`16.0 s` for main arterial phases, `10.0 s` for minor or protected right-turn phases).
- Ignores loop detector telemetry and inter-junction messages; serves as the deterministic control baseline.

## 3. Mode 2: Local Adaptive (`LocalAdaptiveController`)

Evaluates every phase $p$ using movement-aware IRC:106 PCU queues, lane occupancy, arrival rate, BMTC Bus TSP bonus (`+2.2`), head-of-lane blocker clearance, and an exponential anti-starvation wait term:

$$\text{Score}(p) = \sum_{l \in \text{InLanes}(p)} \left( 1.0\,q^{\text{PCU}}_l + 4.0\,\rho_l + 1.5\,\lambda_l + B_{\text{bus}}(l) + B_{\text{blocker}}(l) \right) + 0.35 \left( e^{0.08 \min(W_{\max}(p), 45)} - 1 \right)$$

### Switching, EVP & Dynamic Max-Green Policy

1. **Ambulance EVP Preemption**: If a competing phase has an unblocked emergency vehicle and `phaseElapsed >= 4.0 s` (safety minimum green), immediately trigger transition to that phase.
2. Never switch normally while `phaseElapsed < minGreen` (`5.0 s`).
3. **Dynamic Max-Green**: When competing phases hold queued demand, `maxGreen` scales smoothly between `10.5–15.0 s` (minor phases) or `15.0–24.0 s` (arterial phases) by active-to-competing pressure ratio.
4. Once `phaseElapsed >= minGreen`, switch on **Gap-Out** (`activeQueue == 0` and idle `> 2.2 s` with competing score `> 0.25`, or competing wait `>= 30 s`), **Hard Anti-Starvation**, or **Max-Out**.

## 4. Mode 3: Networked Smart City — BATCS-MP-GW (`NetworkedSmartController`)

Extends movement-aware PCU scoring with `0.25 s` inter-junction message bus coordination (`TrafficControllerManager`):

### 4.1 Capacity-Normalized Finite-Storage Max-Pressure & Smooth Spillback Damping

- For each movement connector $(i \to j)$ in phase $p$, let $C_i, C_j$ be the physical PCU storage capacities of incoming lane $i$ and outgoing lane $j$, with normalized saturation ratios $u_i = \text{clamp}_{[0,1]}(\max(\rho_i, x^{\text{PCU}}_i / C_i))$ and $u_j = \text{clamp}_{[0,1]}(\max(\rho_j, x^{\text{PCU}}_j / C_j))$:
  $$P_{ij} = \max(0, u_i - 1.15\,u_j) \cdot C_i \cdot (1 - 0.35\,u_j)$$
- Instead of a discontinuous cliff, downstream spillback damping applies a $C^1$-smooth Hermite ramp over $\rho_j \in [0.65, 0.88]$ from `1.0` down to `0.15` (`ComputeSmoothSpillbackDamping`), suppressing spillback before gridlock forms.
- **Phase-Switch Lost-Time Hysteresis**: While the active phase still serves a real queue (`activeQueue >= 2` or `activeQueuePcu >= 1.5`) and its downstream link is uncongested, its effective comparison score is multiplied by `1.12x` to prevent premature switching that wastes `3.7 s` (`2.5 s` amber + `1.2 s` all-red) of transition lost time.
- **Priority**: Includes BMTC Bus TSP (`+4.5 PCU` bonus) and Ambulance EVP preemption after `4.0 s` safety min-green.

### 4.2 Upstream-to-Downstream Platoon Feed-Forward (Green Wave)

- Upstream intersections emit `PlatoonFeedForward` messages with `(platoonSize, platoonPcu, etaSeconds)` toward downstream signalized junctions along shared corridors.
- For `etaSeconds <= 9.0 s`, downstream target phases receive a movement-filtered arrival bonus:
  $$\Delta_{\text{platoon}} = 1.4 \cdot \text{platoonPcu} \cdot \left(1 - \frac{\text{eta}}{10.0}\right)$$
- When an active-phase platoon is `<= 4.0 s` away and its downstream outgoing lane has occupancy `< 0.75`, early gap-out is suppressed to carry the platoon cleanly through the green wave.

### 4.3 Topology-Agnostic Multi-Roundabout Throttling

- Every `RoundaboutRing` in the active `RoadGraph` (e.g., `RB_1` in Compact LHT or Anil Kumble / Hudson / MG Road circles in Bengaluru CBD) monitors its clockwise circulating occupancy $\rho_{\text{ring}}$ and broadcasts `RoundaboutThrottle` with $\tau \in [0, 1]$ to its upstream feeder junctions.
- Feeder junctions resolve destination roundabouts dynamically via `msg.senderNodeId` and `RoadGraph.GetIntersection(outLane.toNodeId)`, attenuating ONLY roundabout-bound connectors by $(1 - 0.75\,\tau)$ and accelerating gap-out (`1.2 s`) when non-roundabout demand is empty—never throttling mainline through traffic.

### 4.4 Live Controller Hot-Swap

- `TrafficControllerManager.SetControlMode(ControlMode)` swaps the active `ITrafficController` without resetting active vehicles or metrics. Switching away from `NetworkedSmart` immediately clears cached `NeighborMessage` buffers across all `IntersectionNode`s and the message bus.
