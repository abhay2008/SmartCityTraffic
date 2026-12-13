# Open-Source Traffic Simulation & Signal Control References

1. **SUMO (Simulation of Urban MObility) — Actuated & Gap-Out Traffic Light Control**
   - Eclipse SUMO documentation on delay-based and time-gap actuated traffic lights (`actuated` TLS): minimum/maximum green bounds, vehicle gap-out thresholds, detector placement upstream of stop lines, and arterial coordination/green-wave offsets.
   - URL: https://sumo.dlr.de/docs/Simulation/Traffic_Lights.html

2. **Varaiya (2013) & CityFlow — Max-Pressure / Backpressure Traffic Signal Control**
   - Varaiya, P. (2013). *Max pressure control of a network of signalized intersections*, Transportation Research Part C, 36, 177–195.
   - CityFlow open-source multi-agent traffic simulator implementing queue-differential pressure scoring $P_{ij} = x_i - x_j$ (adapted here with downstream capacity bias $1.15\,x_j$ and spillback attenuation $s_{\text{spill}}(j)$ for congested exit links).
   - URL: https://github.com/cityflow-project/CityFlow

3. **Intelligent Driver Model (IDM) Car-Following**
   - Treiber, M., Hennecke, A., & Helbing, D. (2000). *Congested traffic states in empirical observations and microscopic simulations*, Physical Review E, 62(2), 1805–1824.
   - Continuous acceleration formulation using desired speed $v_0$, desired time headway $T$, minimum gap $s_0$, maximum acceleration $a$, comfortable deceleration $b$, and acceleration exponent $\delta = 4$, extended with virtual obstacles for red/amber stop lines, roundabout gap acceptance, and downstream junction-box spillback prevention.

4. **Procedural Road Ribbon & Curbed Junction Geometry**
   - Arc-length parameterized cubic/Catmull-Rom spline sampling (`BuildArcLengthTable` / `SampleAtDistance`) to extrude uniform-width asphalt ribbons, lane markings, raised curbs, sidewalks, and filleted corner curb returns without texture stretching or Z-fighting.
