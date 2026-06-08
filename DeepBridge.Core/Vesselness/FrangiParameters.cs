using System.Collections.Generic;

namespace DeepBridge.Core.Vesselness
{
    public class FrangiParameters
    {
        public double Alpha { get; set; } = 0.5;
        public double Beta { get; set; } = 0.5;
        public double C { get; set; } = 300.0;
        public double SigmaMinMm { get; set; } = 1.0;
        public double SigmaMaxMm { get; set; } = 5.0;
        public double SigmaStepMm { get; set; } = 0.5;
        public bool BrightVessels { get; set; } = true;

        public static FrangiParameters ForCarotids() => new FrangiParameters
        {
            Alpha = 0.5, Beta = 0.5, C = 300.0,
            SigmaMinMm = 1.0, SigmaMaxMm = 5.0, SigmaStepMm = 0.5, BrightVessels = true
        };

        public static FrangiParameters FastDebug() => new FrangiParameters
        {
            Alpha = 0.5, Beta = 0.5, C = 300.0,
            SigmaMinMm = 1.0, SigmaMaxMm = 3.0, SigmaStepMm = 1.0, BrightVessels = true
        };

        public double[] GetSigmasMm()
        {
            var list = new List<double>();
            for (double s = SigmaMinMm; s <= SigmaMaxMm + 1e-9; s += SigmaStepMm) list.Add(s);
            return list.ToArray();
        }
    }
}
