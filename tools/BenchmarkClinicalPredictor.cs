using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using DeepBridge.AI;

namespace Tools
{
    /// <summary>
    /// Petit utilitaire pour mesurer la latence d'inférence du ClinicalPredictor ONNX.
    /// Usage : appeler BenchmarkClinicalPredictor.Run() depuis un point d'entrée (ex : runner).
    /// </summary>
    public static class BenchmarkClinicalPredictor
    {
        /// <summary>
        /// Exécute 10 inférences et affiche les temps (ms) : chaque appel, min, max, moyenne.
        /// Si le modèle est absent, affiche un message et s'arrête proprement.
        /// </summary>
        public static void Run()
        {
            try
            {
                // Le constructeur par défaut de ClinicalPredictor charge "models/clinical_predictor.onnx"
                using var predictor = new ClinicalPredictor();

                if (!predictor.IsModelAvailable())
                {
                    Console.WriteLine("Modèle non disponible, benchmark annulé");
                    return;
                }

                // Préparer un input de test réaliste
                var input = new ClinicalPredictorInput
                {
                    // NASCET autour de 60-70%
                    NascentLeftCommon = 65f,
                    NascentRightCommon = 60f,
                    NascentLeftInternal = 55f,
                    NascentRightInternal = 62f,
                    NascentMax = 65f,
                    NascentMean = 60.5f,
                    NascentAsymmetry = Math.Abs(65f - 60f),

                    // Volumes de calcification (mm3)
                    CalcVolLeftMm3 = 150f,
                    CalcVolRightMm3 = 120f,
                    CalcVolTotalMm3 = 270f,
                    CalcVolAsymmetry = Math.Abs(150f - 120f),

                    // Densités HU
                    CalcDensityMeanHu = 250f,
                    CalcDensityMaxHu = 300f,

                    GradeMaxEncoded = 2f,
                    BilateralSevere = 0f,

                    // Cliniques
                    Symptomatic = 1f,
                    Age = 65f,
                    SexEncoded = 1f, // Homme
                    Hypertension = 1f,
                    Diabetes = 0f,
                    Smoking = 1f,
                    RiskScore = 25f
                };

                const int iterations = 10;
                var times = new List<long>(iterations);

                Console.WriteLine("Benchmark ONNX : démarrage des tests d'inférence...");
                for (int i = 0; i < iterations; i++)
                {
                    var sw = Stopwatch.StartNew();
                    try
                    {
                        var result = predictor.Predict(input);
                        // On ne fait rien du résultat ici, mais on peut afficher si null
                        if (result == null)
                        {
                            Console.WriteLine($"Itération {i + 1}: prédiction retournée NULL");
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Itération {i + 1}: exception pendant Predict(): {ex.Message}");
                    }
                    sw.Stop();
                    times.Add(sw.ElapsedMilliseconds);
                    Console.WriteLine($"Itération {i + 1}: {sw.ElapsedMilliseconds} ms");
                }

                if (times.Count == 0)
                {
                    Console.WriteLine("Aucune mesure recueillie.");
                    return;
                }

                double avg = 0;
                long min = long.MaxValue;
                long max = long.MinValue;
                foreach (var t in times)
                {
                    avg += t;
                    if (t < min) min = t;
                    if (t > max) max = t;
                }
                avg /= times.Count;

                Console.WriteLine();
                Console.WriteLine($"Temps moyen : {avg:F1} ms");
                Console.WriteLine($"Temps min    : {min} ms");
                Console.WriteLine($"Temps max    : {max} ms");

                if (avg < 1000.0)
                    Console.WriteLine("OK : performance sous 1 seconde");
                else
                    Console.WriteLine("ATTENTION : performance au-dessus de 1 seconde");
            }
            catch (FileNotFoundException)
            {
                Console.WriteLine("Fichier modèle introuvable, benchmark annulé.");
            }
            catch (Exception ex)
            {
                Console.WriteLine("Erreur inattendue lors du benchmark : " + ex.Message);
            }
        }
    }
}