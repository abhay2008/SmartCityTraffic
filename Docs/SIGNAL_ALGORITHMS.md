# Signal Control & Adaptive/Networked Algorithms

## 1. Virtual Detection & Safety Invariants

- **Virtual Loop Detectors (`LoopDetector`)**: Computed deterministically from `LaneSegment`-registered vehicle positions (`distanceAlongLane`) rather than physics colliders:
  - Stop-line zone: `[length - 28 m, length]` (reports stopped/slow queue count $q_l$, occupancy $\rho_l \in [0, 1]$, max wait $W_{\max,l}$, cumulative wait, and time since last detection).
  - Upstream arrival zone: `[max(0, length - 45 m), max(0, length - 20 m)]` (tracks EMA arrival rate $\lambda_l$ in `veh/s`, clamped to `[0, 1.5]`, over a `6 s` window, plus incoming platoon ETAs).
- **Safety Envelope (`SignalController` + `ConflictMatrix`)**:
  - `minGreen = 5.0 s`, `maxGreen = 28.0 s`, `amberDuration = 2.5 s`, `allRedDuration = 1.2 s`.
  - Mandatory transition sequence: `Green -> Amber -> AllRed -> nextPhase.Green`.
  - `ConflictMatrix.DoConnectorsConflict(a, b)` guarantees no two conflicting movements (merging onto the same outgoing lane or intersecting within `2.4 m` from distinct incoming lanes) are simultaneously green.

## 2. Mode 1: Fixed-Time Baseline (`FixedTimeController`)

- Cycles sequentially through phases `0 -> 1 -> ... -> N - 1` using each phase's static `fixedGreenDuration` (`16.0 s` for main arterial phases, `10.0 s` for minor or protected left-turn phases).
- Ignores loop detector telemetry and inter-junction messages; serves as the deterministic control baseline.

## 3. Mode 2: Local Adaptive (`LocalAdaptiveController`)

Evaluates every phase $p$ using local stop-line queue, lane occupancy, arrival rate, and an exponential anti-starvation wait term:

$$\text{Score}(p) = \sum_{l \in \text{InLanes}(p)} \left( 1.0\,q_l + 4.0\,\rho_l + 1.5\,\lambda_l \right) + 0.35 \left( e^{0.08 \min(W_{\max}(p), 45)} - 1 \right)$$

### Switching & Gap-Out Policy

1. Never switch while `phaseElapsed < minGreen` (`5.0 s`).
2. Once `phaseElapsed >= minGreen`, switch ONLY when either:
   - **Gap-Out**: Current active stop-line queue is `0` AND `minTimeSinceLastDetection > 2.2 s` AND some competing phase $p \neq \text{current}$ has $\text{Score}(p) > 0.25$ (or another phase has $W_{\max}(p) \ge 30\text{ s}$ while active queue is `0`), OR
   - **Max-Out**: `phaseElapsed >= maxGreen` (`28.0 s`).
3. On switch, select $\arg\max_{p \neq \text{current}} \text{Score}(p)$ if $> 0.01$; otherwise hold the current green phase.

## 4. Mode 3: Networked Smart City (`NetworkedSmartController`)

Extends local demand scoring with `0.25 s` inter-junction message bus coordination (`TrafficControllerManager`):

### 4.1 Upstream-to-Downstream Platoon Feed-Forward (Green Wave)

- Upstream intersections emit `PlatoonFeedForward` messages with `(platoonSize, etaSeconds)` toward downstream intersections along shared corridors.
- For `etaSeconds <= 9.0 s`, downstream target phases receive an arrival bonus:
  $$\Delta_{\text{platoon}} = 1.4 \cdot \text{platoonSize} \cdot \left(1 - \frac{\text{eta}}{10.0}\right)$$
- When an active-phase platoon is `<= 4.0 s` away and its downstream outgoing lane is not congested, early gap-out is suppressed to carry the platoon cleanly through the green wave.

### 4.2 Downstream-to-Upstream Backpressure (Max-Pressure Spillback Prevention)

- For each movement connector $(i \to j)$ in phase $p$, with $x_i$ vehicles on incoming lane $i$ and $x_j$ vehicles on outgoing lane $j$:
  $$P_{ij} = \max(0, x_i - 1.15\,x_j)$$
  $$s_{\text{spill}}(j) = \begin{cases} 0.15 & \text{if } \rho_j \ge 0.80 \\ 1.0 & \text{otherwise} \end{cases}$$
- The pressure contribution $\sum_{(i \to j) \in p} 0.85 \cdot P_{ij} \cdot s_{\text{spill}}(j)$ prioritizes movements discharging into uncongested links while suppressing movements toward near-full downstream lanes.

### 4.3 Targeted Roundabout Saturation Throttling (`RB_1`)

- `RB_1` monitors its circulating ring occupancy $\rho_{\text{ring}}$ via `RoundaboutRing`. When $\rho_{\text{ring}} \ge 0.55$, `RB_1` broadcasts `RoundaboutThrottle` with throttle factor $\tau \in [0, 1]$ to feeder junctions `J4_B` and `JT_1`.
- Feeding junctions attenuate ONLY `RB_1`-bound connector/demand contributions (`J4_B`: `W->N`, `S->N`, and `E->N` right-turn share; `JT_1`: `W->E`, `S->E`) by $(1 - 0.75\,\tau)$ and accelerate gap-out (`1.2 s`) on phases whose non-`RB_1` demand is empty.
- Mainline East-West arterial through traffic (`J4_B` `W->E` / `E->W`) is never throttled by `RB_1`.

### 4.4 Live Controller Hot-Swap

- `TrafficControllerManager.SetControlMode(ControlMode)` swaps the active `ITrafficController` without resetting active vehicles or metrics. Switching away from `NetworkedSmart` immediately clears cached `NeighborMessage` buffers across all `IntersectionNode`s and the message bus.
