using System.Collections.Generic;
using UnityEngine;
using SmartCityTraffic.RoadNetwork;

namespace SmartCityTraffic.Signals
{
    [DisallowMultipleComponent]
    public class SignalHardwareVisuals : MonoBehaviour
    {
        private static readonly int ColorPropertyId = Shader.PropertyToID("_Color");
        private static readonly int EmissionColorPropertyId = Shader.PropertyToID("_EmissionColor");

        private static readonly Color RedOnColor = new Color(1.0f, 0.14f, 0.14f, 1.0f);
        private static readonly Color AmberOnColor = new Color(1.0f, 0.72f, 0.08f, 1.0f);
        private static readonly Color GreenOnColor = new Color(0.12f, 0.95f, 0.32f, 1.0f);
        private static readonly Color LensOffColor = new Color(0.11f, 0.12f, 0.14f, 1.0f);
        private static readonly Color RedBarColor = new Color(0.95f, 0.18f, 0.18f, 1.0f);
        private static readonly Color AmberBarColor = new Color(1.0f, 0.72f, 0.08f, 1.0f);
        private static readonly Color GreenBarColor = new Color(0.15f, 0.92f, 0.35f, 1.0f);

        [Header("Control Links")]
        public SignalController signalController;
        public LaneSegment controlledLane;
        public List<LaneSegment> controlledLanes = new List<LaneSegment>();
        public List<JunctionConnector> trackedConnectors = new List<JunctionConnector>();

        [Header("Hardware Renderers")]
        public Renderer redLensRenderer;
        public Renderer amberLensRenderer;
        public Renderer greenLensRenderer;
        public Renderer overheadBeaconRenderer;
        public Renderer stopLineGlowBarRenderer;

        [Header("Visual Tuning")]
        public float emissionIntensity = 2.2f;

        private MaterialPropertyBlock _propBlock;
        private SignalAspect _currentDisplayedAspect = SignalAspect.Red;
        private bool _hasAppliedState;

        private void Awake()
        {
            ResolveTrackedConnectors();
        }

        private void Start()
        {
            ResolveTrackedConnectors();
            RefreshFromLinkedState(forceUpdate: true);
        }

        private void LateUpdate()
        {
            RefreshFromLinkedState(forceUpdate: false);
        }

        public void ResolveTrackedConnectors()
        {
            if (trackedConnectors == null)
            {
                trackedConnectors = new List<JunctionConnector>();
            }

            if (trackedConnectors.Count > 0)
            {
                return;
            }

            if (signalController == null || signalController.intersectionNode == null)
            {
                return;
            }

            List<JunctionConnector> nodeConnectors = signalController.intersectionNode.connectors;
            for (int i = 0; i < nodeConnectors.Count; i++)
            {
                JunctionConnector c = nodeConnectors[i];
                if (c == null)
                {
                    continue;
                }

                if (IsControlledLane(c.incomingLane))
                {
                    trackedConnectors.Add(c);
                }
            }
        }

        public void RefreshFromLinkedState(bool forceUpdate = false)
        {
            SignalAspect targetAspect = EvaluateApproachAspect();
            if (forceUpdate || !_hasAppliedState || targetAspect != _currentDisplayedAspect)
            {
                SetSignalState(targetAspect);
            }
        }

        public void SetSignalState(SignalAspect aspect)
        {
            if (_propBlock == null)
            {
                _propBlock = new MaterialPropertyBlock();
            }

            _currentDisplayedAspect = aspect;
            _hasAppliedState = true;

            ApplyLens(redLensRenderer, aspect == SignalAspect.Red, RedOnColor);
            ApplyLens(amberLensRenderer, aspect == SignalAspect.Amber, AmberOnColor);
            ApplyLens(greenLensRenderer, aspect == SignalAspect.Green, GreenOnColor);

            Color activeColor = aspect switch
            {
                SignalAspect.Green => GreenOnColor,
                SignalAspect.Amber => AmberOnColor,
                _ => RedOnColor
            };

            Color barColor = aspect switch
            {
                SignalAspect.Green => GreenBarColor,
                SignalAspect.Amber => AmberBarColor,
                _ => RedBarColor
            };

            if (overheadBeaconRenderer != null)
            {
                _propBlock.Clear();
                _propBlock.SetColor(ColorPropertyId, activeColor);
                _propBlock.SetColor(EmissionColorPropertyId, activeColor * emissionIntensity);
                overheadBeaconRenderer.SetPropertyBlock(_propBlock);
            }

            if (stopLineGlowBarRenderer != null)
            {
                _propBlock.Clear();
                _propBlock.SetColor(ColorPropertyId, barColor);
                _propBlock.SetColor(EmissionColorPropertyId, barColor * (emissionIntensity * 0.65f));
                stopLineGlowBarRenderer.SetPropertyBlock(_propBlock);
            }
        }

        private SignalAspect EvaluateApproachAspect()
        {
            if (trackedConnectors != null && trackedConnectors.Count > 0)
            {
                bool anyGreen = false;
                bool anyAmber = false;
                for (int i = 0; i < trackedConnectors.Count; i++)
                {
                    JunctionConnector c = trackedConnectors[i];
                    if (c == null)
                    {
                        continue;
                    }

                    SignalAspect aspect = c.EffectiveAspect;
                    if (aspect == SignalAspect.Green)
                    {
                        anyGreen = true;
                        break;
                    }

                    if (aspect == SignalAspect.Amber)
                    {
                        anyAmber = true;
                    }
                }

                if (anyGreen) return SignalAspect.Green;
                if (anyAmber) return SignalAspect.Amber;
                return SignalAspect.Red;
            }

            if (signalController != null)
            {
                return signalController.CurrentAspect;
            }

            return SignalAspect.Red;
        }

        private bool IsControlledLane(LaneSegment lane)
        {
            if (lane == null)
            {
                return false;
            }

            if (controlledLane == lane)
            {
                return true;
            }

            if (controlledLanes != null)
            {
                for (int i = 0; i < controlledLanes.Count; i++)
                {
                    if (controlledLanes[i] == lane)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private void ApplyLens(Renderer lensRenderer, bool isLit, Color onColor)
        {
            if (lensRenderer == null)
            {
                return;
            }

            _propBlock.Clear();
            if (isLit)
            {
                _propBlock.SetColor(ColorPropertyId, onColor);
                _propBlock.SetColor(EmissionColorPropertyId, onColor * emissionIntensity);
            }
            else
            {
                _propBlock.SetColor(ColorPropertyId, LensOffColor);
                _propBlock.SetColor(EmissionColorPropertyId, Color.black);
            }

            lensRenderer.SetPropertyBlock(_propBlock);
        }
    }
}
