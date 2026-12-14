using System.Collections.Generic;
using SmartCityTraffic.Core;
using SmartCityTraffic.RoadNetwork;
using SmartCityTraffic.Signals;
using UnityEngine;

namespace SmartCityTraffic.TrafficAI
{
    /// <summary>
    /// Spawns mixed Indian CBD fleet (2W 45%, Auto 15%, Cars 32%, BMTC Buses 8%)
    /// and updates virtual PCU loop detectors on every signalized Bengaluru approach.
    /// </summary>
    public class BengaluruTrafficSpawner : MonoBehaviour
    {
        public int MaxActiveVehicles = 160;
        [Range(0.2f, 5f)] public float SpawnRatePerSec = 2.2f;

        private float _spawnAccum;
        private float _sensorTimer;
        private readonly List<LHTVehicleAgent> _agents = new List<LHTVehicleAgent>();

        private void Update()
        {
            var net = BengaluruRoadNetwork.Instance;
            if (net == null || net.EntryLinks.Count == 0) return;

            for (int i = _agents.Count - 1; i >= 0; i--)
                if (_agents[i] == null) _agents.RemoveAt(i);

            if (NetworkCoordinator.Instance != null)
                NetworkCoordinator.Instance.ActiveVehicles = _agents.Count;

            float mult = GetScenarioDemandMultiplier();
            _spawnAccum += SpawnRatePerSec * mult * Time.deltaTime;
            while (_spawnAccum >= 1f && _agents.Count < MaxActiveVehicles)
            {
                _spawnAccum -= 1f;
                SpawnVehicle(PickIndianVehicleClass());
            }

            _sensorTimer += Time.deltaTime;
            if (_sensorTimer >= 0.5f)
            {
                _sensorTimer = 0f;
                UpdateVirtualLoopDetectors();
            }
        }

        public void SpawnAmbulanceEVP()
        {
            SpawnVehicle(IndianVehicleClass.AmbulanceEVP);
        }

        private void SpawnVehicle(IndianVehicleClass cls)
        {
            var net = BengaluruRoadNetwork.Instance;
            var startLink = net.EntryLinks[Random.Range(0, net.EntryLinks.Count)];
            var spec = IndianTrafficSpecs.GetSpec(cls);

            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = $"Veh_{cls}_{_agents.Count}";
            go.transform.localScale = new Vector3(spec.WidthM, spec.HeightM, spec.LengthM);
            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard")) { color = spec.BodyColor };
            go.GetComponent<Renderer>().material = mat;

            var agent = go.AddComponent<LHTVehicleAgent>();
            agent.Initialize(spec, startLink);
            _agents.Add(agent);
        }

        private void UpdateVirtualLoopDetectors()
        {
            var net = BengaluruRoadNetwork.Instance;
            var coord = NetworkCoordinator.Instance;
            if (net == null) return;

            foreach (var lk in net.LinksById.Values)
            {
                if (lk.ApproachRef != null)
                {
                    lk.ApproachRef.QueuePcu = 0f;
                    lk.ApproachRef.MaxWaitS = 0f;
                    lk.ApproachRef.HasEmergency = false;
                    lk.ApproachRef.HasBus = false;
                }
            }

            var linkPcuTotals = new Dictionary<string, float>();
            foreach (var ag in _agents)
            {
                if (ag == null || ag.CurrentLink == null) continue;
                string lid = ag.CurrentLink.LinkId;
                linkPcuTotals[lid] = (linkPcuTotals.TryGetValue(lid, out float cur) ? cur : 0f) + ag.Spec.PcuWeight;

                var app = ag.CurrentLink.ApproachRef;
                if (app != null)
                {
                    if (ag.CurrentSpeed < 3.5f) app.QueuePcu += ag.Spec.PcuWeight;
                    if (ag.WaitTimeOnLink > app.MaxWaitS) app.MaxWaitS = ag.WaitTimeOnLink;
                    if (ag.Spec.Class == IndianVehicleClass.AmbulanceEVP) app.HasEmergency = true;
                    if (ag.Spec.Class == IndianVehicleClass.BMTCBus) app.HasBus = true;
                }
            }

            if (coord != null)
            {
                foreach (var kv in linkPcuTotals)
                {
                    if (net.LinksById.TryGetValue(kv.Key, out var lk))
                        coord.ReportLinkOccupancy(kv.Key, kv.Value / Mathf.Max(1f, lk.CapacityPcu));
                }
            }
        }

        private static IndianVehicleClass PickIndianVehicleClass()
        {
            float r = Random.value;
            if (r < 0.45f) return IndianVehicleClass.TwoWheeler;
            if (r < 0.60f) return IndianVehicleClass.AutoRickshaw;
            if (r < 0.92f) return IndianVehicleClass.CarCab;
            return IndianVehicleClass.BMTCBus;
        }

        private static float GetScenarioDemandMultiplier()
        {
            if (NetworkCoordinator.Instance == null) return 1f;
            switch (NetworkCoordinator.Instance.ActiveScenario)
            {
                case BengaluruScenario.MorningRushInbound: return 1.55f;
                case BengaluruScenario.EveningPeakOutbound: return 1.70f;
                case BengaluruScenario.RainSlowdown: return 1.25f;
                default: return 1.0f;
            }
        }
    }
}
