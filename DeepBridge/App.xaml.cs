using System.Configuration;
using System.Data;
using System.Windows;
using FellowOakDicom;

namespace DeepBridge
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        public App()
        {
            new DicomSetupBuilder().Build();
            InitializeComponent();
            // Optionnel : Configurer des paramètres globaux ou des services ici
        }

    }

}