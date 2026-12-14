using UnityEngine;

namespace SmartCityTraffic.Core
{
    public enum SignalAspect { Red, Amber, Green }

    public enum ControlAlgorithmMode
    {
        FixedTimeBaseline,
        WebsterActuatedLocal,
        SmartBengaluruMPGW
    }

    public enum BengaluruScenario
    {
        NormalDay,
        MorningRushInbound,
        EveningPeakOutbound,
        RainSlowdown
    }

    public enum IndianVehicleClass
    {
        TwoWheeler,     // IRC:106 PCU = 0.50
        AutoRickshaw,   // IRC:106 PCU = 0.75
        CarCab,         // IRC:106 PCU = 1.00
        BMTCBus,        // IRC:106 PCU = 2.50
        AmbulanceEVP    // Emergency Vehicle Preemption (priority)
    }

    public struct VehicleSpec
    {
        public IndianVehicleClass Class;
        public float PcuWeight;
        public float LengthM;
        public float WidthM;
        public float HeightM;
        public float MaxSpeedMps;
        public float AccelMps2;
        public Color BodyColor;
        public bool IsPriority;
    }

    /// <summary>
    /// Official IRC:106 / IRC:64 Indian Urban Arterial PCU & geometry presets
    /// for Bengaluru mixed traffic simulation (Left-Hand Traffic).
    /// </summary>
    public static class IndianTrafficSpecs
    {
        public const float LaneWidthM = 3.5f;
        public const float UrbanSatFlowPcuPerSecPerLane = 1500f / 3600f; // 0.4167 PCU/s/lane
        public const float EffectivePcuHeadwayM = 6.5f;

        public static VehicleSpec GetSpec(IndianVehicleClass cls)
        {
            switch (cls)
            {
                case IndianVehicleClass.TwoWheeler:
                    return new VehicleSpec
                    {
                        Class = cls, PcuWeight = 0.50f, LengthM = 2.0f, WidthM = 0.75f, HeightM = 1.15f,
                        MaxSpeedMps = 13.5f, AccelMps2 = 3.2f, BodyColor = new Color(0.18f, 0.22f, 0.28f)
                    };
                case IndianVehicleClass.AutoRickshaw:
                    return new VehicleSpec
                    {
                        Class = cls, PcuWeight = 0.75f, LengthM = 2.7f, WidthM = 1.40f, HeightM = 1.75f,
                        MaxSpeedMps = 10.5f, AccelMps2 = 2.2f, BodyColor = new Color(0.12f, 0.58f, 0.24f) // Green/Yellow auto
                    };
                case IndianVehicleClass.BMTCBus:
                    return new VehicleSpec
                    {
                        Class = cls, PcuWeight = 2.50f, LengthM = 10.5f, WidthM = 2.45f, HeightM = 3.1f,
                        MaxSpeedMps = 9.5f, AccelMps2 = 1.3f, BodyColor = new Color(0.10f, 0.44f, 0.85f) // BMTC Vajra Blue
                    };
                case IndianVehicleClass.AmbulanceEVP:
                    return new VehicleSpec
                    {
                        Class = cls, PcuWeight = 1.50f, LengthM = 5.4f, WidthM = 2.05f, HeightM = 2.45f,
                        MaxSpeedMps = 16.5f, AccelMps2 = 3.0f, BodyColor = Color.white, IsPriority = true
                    };
                default: // CarCab
                    return new VehicleSpec
                    {
                        Class = IndianVehicleClass.CarCab, PcuWeight = 1.00f, LengthM = 4.2f, WidthM = 1.75f, HeightM = 1.48f,
                        MaxSpeedMps = 12.8f, AccelMps2 = 2.5f, BodyColor = new Color(0.86f, 0.86f, 0.90f)
                    };
            }
        }
    }
}
