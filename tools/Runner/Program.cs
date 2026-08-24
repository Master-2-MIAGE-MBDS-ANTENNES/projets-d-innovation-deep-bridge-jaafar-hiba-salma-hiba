using System;
using DeepBridge.Core.Models;

class Program
{
    static void Main()
    {
        // Affiche le texte demandé
        Console.WriteLine("carotide");

        // Exemple simple d'utilisation du modèle ClinicalMetadata
        var meta = new ClinicalMetadata
        {
            Age = 72,
            Sex = "M",
            Symptomatic = true,
            Hypertension = true,
            Diabetes = false,
            Smoking = null
        };

        Console.WriteLine($"Age={meta.Age}, Sex={meta.Sex}, Symptomatic={meta.Symptomatic}");
    }
}
