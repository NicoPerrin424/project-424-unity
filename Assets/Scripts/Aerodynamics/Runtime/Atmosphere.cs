using System;

namespace Perrinn424.AerodynamicsSystem
{
    public class Atmosphere
    {
        private const double TropopauseHeight = 11000;
        private const double GasConstantRatio = 4.25587981;
        private const double SeaLevelDensity = 1.225;

        /// <summary>
        /// Density, in kg/m³
        /// </summary>
        public double Density { get; private set; }

        /// <summary>
        /// Calculates the air density at a specific geometric altitude and delta ISA temperature
        /// </summary>
        public double UpdateAtmosphere(float alt, float deltaISA)
        {
            double heightRatio = alt / TropopauseHeight;
            double standardTemperature;
            double densityRatio;
            if (heightRatio < 1)
            {
                standardTemperature = 288.15 - 71.5 * heightRatio;
                densityRatio = Math.Pow(1.0 - 0.248134652090925 * heightRatio, GasConstantRatio);
            }
            else
            {
                standardTemperature = 216.65;
                densityRatio = Math.Exp(-1.73457 * heightRatio) * 1.68338;
            }

            double standardDensity = densityRatio * SeaLevelDensity;
            Density = standardDensity / (1 + deltaISA / standardTemperature);
            return Density;
        }
    }
}
