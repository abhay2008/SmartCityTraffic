# Central Bengaluru Smart Traffic Signalling System (Unity Drop-In Package)

This package contains a complete, real-world **Central Bengaluru CBD** road network (fetched from OpenStreetMap Overpass API), strict **Indian Left-Hand Traffic (LHT)** driving & signal geometry, a geo-aligned **Google Maps / OSM map tile overlay**, and our researched **BATCS-MP-GW** adaptive + networked traffic control algorithm.

## Drop-In Installation (EVM SSD Unity Project)
1. Unzip this archive anywhere temporary, then copy the `Assets/SmartCityTraffic/` folder directly into your Unity project on the EVM SSD:
   `<EVM_SSD_MOUNT>/SmartCityTraffic/UnityProject/Assets/SmartCityTraffic/`
   *(Allow overwriting or merge with existing folders.)*
2. Copy `config.example.json` to `<EVM_SSD_MOUNT>/SmartCityTraffic/config.json`.
   - **Google Maps Overlay (Optional)**: Paste your Google Maps Static API key into `"googleMapsApiKey"` inside `config.json`.
   - **Zero-Config Fallback**: If you leave `googleMapsApiKey` blank, the overlay automatically loads high-res OpenStreetMap / CartoDB tiles and caches them locally in `<EVM_SSD_MOUNT>/SmartCityTraffic/TileCache/`.
3. Open Unity, wait for C# scripts to compile, then click the top menu:
   **`SmartCity > Rebuild Bengaluru CBD Scene`**
4. Press **Play**:
   - Press **`Tab`** to switch between **2D Tactical Map View** (overlaid directly on Central Bengaluru) and **3D City View**.
   - Use **WASD + Mouse Scroll** to pan/zoom, and **Right-Click Drag** to orbit in 3D.
   - Switch live between **Fixed-Time**, **Webster Actuated**, and **BATCS MP-GW** in the top-left Command HUD, spawn an **Ambulance (EVP)**, or click **Export CSV** to save benchmark runs to `<EVM_SSD_MOUNT>/SmartCityTraffic/Docs/Benchmarks/`.
