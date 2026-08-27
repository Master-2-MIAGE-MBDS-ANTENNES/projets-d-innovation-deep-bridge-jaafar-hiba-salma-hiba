using DeepBridge.Core.Models;

namespace DeepBridge.Processing.Quantification
{
    public interface IStenosisCalculator
    {
        StenosisResult3D Calculate(bool[,,] mask, double spacingX, double spacingY, double spacingZ);
    }
}
