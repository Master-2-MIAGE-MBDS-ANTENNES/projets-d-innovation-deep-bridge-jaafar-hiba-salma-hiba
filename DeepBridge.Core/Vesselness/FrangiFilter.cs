// DeepBridge.Core/Vesselness/FrangiFilter.cs
using System;
using System.Threading.Tasks;

namespace DeepBridge.Core.Vesselness
{
    public static class FrangiFilter
    {
        // ── Point d'entrée public ─────────────────────────────────

        /// <summary>
        /// Applique le filtre de Frangi multiscale sur un volume 3D normalisé [0,1].
        /// </summary>
        /// <param name="volume">Volume normalisé [0,1] (sortie de HUProcessor)</param>
        /// <param name="spacingMm">Spacing physique [Z,Y,X] en mm</param>
        /// <param name="parameters">Paramètres Frangi (null = ForCarotids())</param>
        /// <returns>Carte de Vesselness float[,,] ∈ [0,1]</returns>
        public static float[,,] Apply(
            float[,,] volume,
            double[] spacingMm,
            FrangiParameters? parameters = null)
        {
            var p = parameters ?? FrangiParameters.ForCarotids();

            int D = volume.GetLength(0);
            int H = volume.GetLength(1);
            int W = volume.GetLength(2);

            // Volume résultat initialisé à 0
            float[,,] result = new float[D, H, W];

            double[] sigmas = p.GetSigmasMm();
            Console.WriteLine($"[Frangi] {sigmas.Length} échelles : {sigmas[0]}mm → {sigmas[^1]}mm");

            foreach (double sigma in sigmas)
            {
                Console.Write($"  σ={sigma:F1}mm... ");
                var sw = System.Diagnostics.Stopwatch.StartNew();

                // 1. Lissage Gaussien à cette échelle
                float[,,] smoothed = GaussianKernel.Apply(volume, sigma, spacingMm);

                // 2. Calcul Hessien (6 composantes)
                float[][,,] H_mat = HessianComputer.Compute(smoothed, sigma, spacingMm);

                // 3. Score Vesselness pour chaque voxel, max sur les échelles
                Parallel.For(0, D, z => {
                    for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                    {
                        // Extraire les 6 composantes Hessien
                        double hxx = H_mat[HessianComputer.XX][z,y,x];
                        double hyy = H_mat[HessianComputer.YY][z,y,x];
                        double hzz = H_mat[HessianComputer.ZZ][z,y,x];
                        double hxy = H_mat[HessianComputer.XY][z,y,x];
                        double hxz = H_mat[HessianComputer.XZ][z,y,x];
                        double hyz = H_mat[HessianComputer.YZ][z,y,x];

                        // Décomposer en valeurs propres triées par magnitude
                        // FIX: Le solveur retourne les valeurs propres triées par VALEUR, mais l'algorithme de Frangi
                        // requiert un tri par MAGNITUDE ABSOLUE (|λ1| ≤ |λ2| ≤ |λ3|). Sans ce tri, le score est presque toujours 0.
                        var (e1, e2, e3) = EigenSolver3x3.Solve(hxx, hyy, hzz, hxy, hxz, hyz);
                        var eigenValues = new[] { e1, e2, e3 };
                        Array.Sort(eigenValues, (a, b) => Math.Abs(a).CompareTo(Math.Abs(b)));
                        double l1 = eigenValues[0];
                        double l2 = eigenValues[1];
                        double l3 = eigenValues[2];

                        // Calculer le score et garder le maximum
                        float score = ComputeScore(l1, l2, l3, p);
                        if (score > result[z, y, x])
                            result[z, y, x] = score;
                    }
                });

                sw.Stop();
                Console.WriteLine($"OK ({sw.Elapsed.TotalSeconds:F1}s)");
            }

            Console.WriteLine("[Frangi] Terminé.");
            return result;
        }

        // ── Calcul du score Vesselness ────────────────────────────

        /// <summary>
        /// Formule de Vesselness de Frangi 1998.
        /// Valeurs propres triées : |λ1| ≤ |λ2| ≤ |λ3|
        /// Pour vaisseaux CLAIRS (angio-CT) : λ2 et λ3 doivent être négatifs.
        /// </summary>
        public static float ComputeScore(
            double l1, double l2, double l3,
            FrangiParameters p)
        {
            // ── Condition de signe ────────────────────────────────
            // Pour vaisseaux clairs : λ2 < 0 ET λ3 < 0
            // (courbure négative = structure brillante)
            if (p.BrightVessels)
            {
                if (l2 > 0.0 || l3 > 0.0) return 0f;
            }
            else
            {
                if (l2 < 0.0 || l3 < 0.0) return 0f;
            }

            // Éviter la division par zéro
            if (Math.Abs(l3) < 1e-10) return 0f;

            // ── Trois mesures géométriques ────────────────────────

            // RA = |λ2| / |λ3| : distingue tubes (RA≈1) des plans (RA≈0)
            double RA = Math.Abs(l2) / Math.Abs(l3);

            // RB = |λ1| / √(|λ2|·|λ3|) : distingue tubes (RB≈0) des blobs
            double RB = Math.Abs(l1) / Math.Sqrt(Math.Abs(l2) * Math.Abs(l3) + 1e-10);

            // S = ||H||_F = √(λ1²+λ2²+λ3²) : norme de Frobenius (force du signal)
            double S  = Math.Sqrt(l1*l1 + l2*l2 + l3*l3);

            // ── Formule de Vesselness ─────────────────────────────
            double alpha2 = 2.0 * p.Alpha * p.Alpha;
            double beta2  = 2.0 * p.Beta  * p.Beta;
            double c2     = 2.0 * p.C     * p.C;

            double vesselness =
                (1.0 - Math.Exp(-(RA * RA) / alpha2))   // penalise les plans
              * Math.Exp(-(RB * RB) / beta2)            // penalise les blobs
              * (1.0 - Math.Exp(-(S  * S)  / c2));      // ignore le bruit

            return (float)Math.Max(0.0, vesselness);
        }
    }
}
