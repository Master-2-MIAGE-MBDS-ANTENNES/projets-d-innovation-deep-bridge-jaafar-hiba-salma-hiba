// DeepBridge.Core/Vesselness/EigenSolver3x3.cs
using System;

namespace DeepBridge.Core.Vesselness
{
    /// <summary>
    /// Calcule les 3 valeurs propres d'une matrice symétrique 3x3
    /// en utilisant la méthode analytique de Cardano.
    /// Retourne (λ1, λ2, λ3) triées par MAGNITUDE : |λ1| ≤ |λ2| ≤ |λ3|.
    ///
    /// Référence : Smith (1961), Kopp (2008).
    /// Plus rapide que MathNet.Numerics sur ce cas 3x3 spécifique.
    /// </summary>
    public static class EigenSolver3x3
    {
        /// <summary>
        /// Décompose la matrice symétrique 3x3 :
        /// [ xx xy xz ]
        /// [ xy yy yz ]
        /// [ xz yz zz ]
        /// </summary>
        public static (double L1, double L2, double L3) Solve(
            double xx, double yy, double zz,
            double xy, double xz, double yz)
        {
            // Cas particulier : matrice presque diagonale (pas de termes croisés)
            double offDiagNorm = xy*xy + xz*xz + yz*yz;
            if (offDiagNorm < 1e-14)
                return SortByMagnitude(xx, yy, zz);

            // Coefficients du polynôme caractéristique de Cardano
            double q  = (xx + yy + zz) / 3.0;
            double p2 = (xx-q)*(xx-q) + (yy-q)*(yy-q) + (zz-q)*(zz-q)
                      + 2.0 * offDiagNorm;
            double p  = Math.Sqrt(p2 / 6.0);

            if (p < 1e-14) return SortByMagnitude(q, q, q);

            // Matrice B = (A - qI) / p
            double bxx = (xx - q) / p;
            double byy = (yy - q) / p;
            double bzz = (zz - q) / p;
            double bxy = xy / p;
            double bxz = xz / p;
            double byz = yz / p;

            // Demi-déterminant de B (déterminant divisé par 2)
            double r = (
                bxx * (byy * bzz - byz * byz)
              - bxy * (bxy * bzz - byz * bxz)
              + bxz * (bxy * byz - byy * bxz)
            ) / 2.0;

            // Clamp numérique pour éviter acos de valeurs hors [-1,1]
            r = Math.Clamp(r, -1.0, 1.0);

            double phi = Math.Acos(r) / 3.0;

            // Les 3 valeurs propres (avant tri)
            double eig1 = q + 2.0 * p * Math.Cos(phi);
            double eig3 = q + 2.0 * p * Math.Cos(phi + 2.0 * Math.PI / 3.0);
            double eig2 = 3.0 * q - eig1 - eig3;  // trace = somme des VP

            return SortByMagnitude(eig1, eig2, eig3);
        }

        // Tri par magnitude croissante : |L1| ≤ |L2| ≤ |L3|
        private static (double, double, double) SortByMagnitude(double a, double b, double c)
        {
            // Tri à bulle simple (3 éléments = 3 comparaisons max)
            if (Math.Abs(a) > Math.Abs(b)) (a, b) = (b, a);
            if (Math.Abs(b) > Math.Abs(c)) (b, c) = (c, b);
            if (Math.Abs(a) > Math.Abs(b)) (a, b) = (b, a);
            return (a, b, c);
        }
    }
}
