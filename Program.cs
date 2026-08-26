using System;
using DeepBridge.Core.Models;

class Program
{
    static void Main()
    {
        Console.WriteLine("carotide");

        var meta = new ClinicalMetadata { Age = 70, Sex = "M", Symptomatic = true };
        Console.WriteLine($"Age={meta.Age}, Symptomatic={meta.Symptomatic}");
    }
}