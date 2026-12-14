using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace SmartCityTraffic.TrafficAI
{
    [DisallowMultipleComponent]
    [NoAutoStaticsCleanup]
    public class VehicleVisuals : MonoBehaviour
    {
        public static readonly Color[] UrbanPaintPalette =
        {
            new Color(0.227f, 0.431f, 0.647f, 1f), // Slate Blue (#3A6EA5)
            new Color(0.722f, 0.231f, 0.231f, 1f), // Crimson Red (#B83B3B)
            new Color(0.761f, 0.780f, 0.808f, 1f), // Silver Mist (#C2C7CE)
            new Color(0.180f, 0.490f, 0.420f, 1f), // Emerald Teal (#2E7D6B)
            new Color(0.831f, 0.608f, 0.208f, 1f), // Warm Ochre (#D49B35)
            new Color(0.231f, 0.251f, 0.282f, 1f)  // Charcoal Graphite (#3B4048)
        };

        private static readonly Color HeadlightColor = new Color(1.0f, 0.969f, 0.839f, 1f); // #FFF7D6
        private static readonly Color BrakeActiveColor = new Color(1.0f, 0.133f, 0.133f, 1f); // #FF2222
        private static readonly Color BrakeIdleColor = new Color(0.28f, 0.05f, 0.05f, 1f);
        private static readonly Color SignalActiveColor = new Color(1.0f, 0.667f, 0.0f, 1f); // #FFAA00
        private static readonly Color SignalIdleColor = new Color(0.24f, 0.16f, 0.02f, 1f);

        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        [Header("Renderer References (Auto-Resolved if Unassigned)")]
        public Renderer[] bodyRenderers;
        public Renderer[] headlightRenderers;
        public Renderer[] brakeLightRenderers;
        public Renderer[] leftSignalRenderers;
        public Renderer[] rightSignalRenderers;

        [Header("Paint Selection")]
        public int paintColorIndex = -1;
        public bool isEmergencyVehicle;

        private MaterialPropertyBlock _mpb;
        private bool _initialized;
        private bool _lastBrakeState;
        private bool _lastLeftBlinkState;
        private bool _lastRightBlinkState;
        private bool _lastSirenPhase;
        private bool _hasAppliedInitialState;

        private void Awake()
        {
            EnsureInitialized();
        }

        public void EnsureInitialized()
        {
            if (_mpb == null)
            {
                _mpb = new MaterialPropertyBlock();
            }

            if (_initialized)
            {
                return;
            }

            AutoResolveRenderersIfNeeded();

            if (paintColorIndex < 0)
            {
                paintColorIndex = Mathf.Abs(GetEntityId().GetHashCode()) % UrbanPaintPalette.Length;
            }

            ApplyPaintColor(paintColorIndex);
            ApplyHeadlights();
            ApplyBrakeLights(false);
            ApplySignalRenderers(leftSignalRenderers, false);
            ApplySignalRenderers(rightSignalRenderers, false);

            _initialized = true;
        }

        public void ConfigureArchetypeStyle(SmartCityTraffic.RoadNetwork.VehicleArchetype archetype, int colorIndex)
        {
            EnsurePropertyBlock();
            isEmergencyVehicle = archetype == SmartCityTraffic.RoadNetwork.VehicleArchetype.Ambulance;
            if (archetype == SmartCityTraffic.RoadNetwork.VehicleArchetype.AutoRickshaw)
            {
                ApplyColorToRenderers(bodyRenderers, new Color(0.14f, 0.56f, 0.24f, 1f), Color.black); // Bengaluru green-yellow auto
            }
            else if (archetype == SmartCityTraffic.RoadNetwork.VehicleArchetype.BmtcBus)
            {
                ApplyColorToRenderers(bodyRenderers, new Color(0.12f, 0.45f, 0.78f, 1f), Color.black); // BMTC Vajra/City blue
            }
            else if (archetype == SmartCityTraffic.RoadNetwork.VehicleArchetype.Ambulance)
            {
                ApplyColorToRenderers(bodyRenderers, new Color(0.96f, 0.96f, 0.98f, 1f), new Color(0.12f, 0.02f, 0.02f, 1f));
            }
            else if (colorIndex >= 0)
            {
                ApplyPaintColor(colorIndex);
            }
        }

        public void ApplyPaintColor(int colorIndex)
        {
            EnsurePropertyBlock();
            paintColorIndex = ((colorIndex % UrbanPaintPalette.Length) + UrbanPaintPalette.Length) % UrbanPaintPalette.Length;
            Color paint = UrbanPaintPalette[paintColorIndex];
            ApplyColorToRenderers(bodyRenderers, paint, Color.black);
        }

        public void UpdateVisuals(float speedMps, float accelerationMps2, bool leftSignalActive, bool rightSignalActive, float simTime)
        {
            EnsureInitialized();

            bool brakeOn = accelerationMps2 < -0.5f || speedMps <= 0.25f;

            // 2.0 Hz blink (2 full cycles/sec, 50% duty cycle)
            bool blinkPhaseOn = Mathf.Repeat(simTime * 2.0f, 1.0f) < 0.5f;
            bool leftOn = leftSignalActive && blinkPhaseOn;
            bool rightOn = rightSignalActive && blinkPhaseOn;

            if (!_hasAppliedInitialState || brakeOn != _lastBrakeState)
            {
                ApplyBrakeLights(brakeOn);
                _lastBrakeState = brakeOn;
            }

            if (!_hasAppliedInitialState || leftOn != _lastLeftBlinkState)
            {
                ApplySignalRenderers(leftSignalRenderers, leftOn);
                _lastLeftBlinkState = leftOn;
            }

            if (!_hasAppliedInitialState || rightOn != _lastRightBlinkState)
            {
                ApplySignalRenderers(rightSignalRenderers, rightOn);
                _lastRightBlinkState = rightOn;
            }

            _hasAppliedInitialState = true;
        }

        private void ApplyHeadlights()
        {
            ApplyColorToRenderers(headlightRenderers, HeadlightColor, HeadlightColor * 1.4f);
        }

        private void ApplyBrakeLights(bool active)
        {
            Color baseCol = active ? BrakeActiveColor : BrakeIdleColor;
            Color emission = active ? BrakeActiveColor * 1.6f : Color.black;
            ApplyColorToRenderers(brakeLightRenderers, baseCol, emission);
        }

        private void ApplySignalRenderers(Renderer[] renderers, bool active)
        {
            Color baseCol = active ? SignalActiveColor : SignalIdleColor;
            Color emission = active ? SignalActiveColor * 1.6f : Color.black;
            ApplyColorToRenderers(renderers, baseCol, emission);
        }

        private void ApplyColorToRenderers(Renderer[] renderers, Color color, Color emissionColor)
        {
            if (renderers == null || renderers.Length == 0)
            {
                return;
            }

            EnsurePropertyBlock();

            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null)
                {
                    continue;
                }

                r.GetPropertyBlock(_mpb);
                _mpb.SetColor(ColorId, color);
                _mpb.SetColor(EmissionColorId, emissionColor);
                r.SetPropertyBlock(_mpb);
            }
        }

        private void AutoResolveRenderersIfNeeded()
        {
            bool needBody = bodyRenderers == null || bodyRenderers.Length == 0;
            bool needHead = headlightRenderers == null || headlightRenderers.Length == 0;
            bool needBrake = brakeLightRenderers == null || brakeLightRenderers.Length == 0;
            bool needLeft = leftSignalRenderers == null || leftSignalRenderers.Length == 0;
            bool needRight = rightSignalRenderers == null || rightSignalRenderers.Length == 0;

            if (!needBody && !needHead && !needBrake && !needLeft && !needRight)
            {
                return;
            }

            Renderer[] allRenderers = GetComponentsInChildren<Renderer>(true);
            List<Renderer> bodies = needBody ? new List<Renderer>(4) : null;
            List<Renderer> heads = needHead ? new List<Renderer>(2) : null;
            List<Renderer> brakes = needBrake ? new List<Renderer>(2) : null;
            List<Renderer> lefts = needLeft ? new List<Renderer>(2) : null;
            List<Renderer> rights = needRight ? new List<Renderer>(2) : null;

            for (int i = 0; i < allRenderers.Length; i++)
            {
                Renderer r = allRenderers[i];
                if (r == null)
                {
                    continue;
                }

                string n = r.gameObject.name.ToLowerInvariant();

                if (needHead && n.Contains("headlight"))
                {
                    heads.Add(r);
                }
                else if (needBrake && (n.Contains("brakelight") || n.Contains("taillight") || n.Contains("brake")))
                {
                    brakes.Add(r);
                }
                else if (needLeft && (n.Contains("leftsignal") || n.Contains("signal_l") || n.Contains("blinker_l") || n.Contains("turnsignal_l")))
                {
                    lefts.Add(r);
                }
                else if (needRight && (n.Contains("rightsignal") || n.Contains("signal_r") || n.Contains("blinker_r") || n.Contains("turnsignal_r")))
                {
                    rights.Add(r);
                }
                else if (needBody && (n.Contains("body") || n.Contains("chassis")))
                {
                    bodies.Add(r);
                }
            }

            if (needBody && bodies.Count == 0 && allRenderers.Length > 0)
            {
                // Fallback: treat root renderer or first unassigned mesh renderer as body.
                Renderer rootRenderer = GetComponent<Renderer>();
                bodies.Add(rootRenderer != null ? rootRenderer : allRenderers[0]);
            }

            if (needBody) bodyRenderers = bodies.ToArray();
            if (needHead) headlightRenderers = heads.ToArray();
            if (needBrake) brakeLightRenderers = brakes.ToArray();
            if (needLeft) leftSignalRenderers = lefts.ToArray();
            if (needRight) rightSignalRenderers = rights.ToArray();
        }

        private void EnsurePropertyBlock()
        {
            if (_mpb == null)
            {
                _mpb = new MaterialPropertyBlock();
            }
        }
    }
}
