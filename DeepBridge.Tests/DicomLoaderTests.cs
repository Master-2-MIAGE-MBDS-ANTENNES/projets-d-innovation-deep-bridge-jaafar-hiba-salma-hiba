using Microsoft.VisualStudio.TestTools.UnitTesting;
using DeepBridge.Core.Models;
using DeepBridge.Core.Services;
using System.IO;
using System.Collections.Generic;
using System;

namespace DeepBridge.Tests
{
    [TestClass]
    public class DicomLoaderTests
    {
        private string _testFolder;

        [TestInitialize]
        public void Setup()
        {
            _testFolder = Path.Combine(Path.GetTempPath(), "DeepBridgeTestDicomDir");
            if (Directory.Exists(_testFolder))
            {
                Directory.Delete(_testFolder, true);
            }
            Directory.CreateDirectory(_testFolder);
        }

        [TestCleanup]
        public void Cleanup()
        {
            if (Directory.Exists(_testFolder))
            {
                Directory.Delete(_testFolder, true);
            }
        }

        [TestMethod]
        [ExpectedException(typeof(Exception), AllowDerivedTypes = true)]
        public void LoadFullVolume_DirectoryDoesNotExist_ThrowsException()
        {
            var loader = new DicomLoader();
            loader.LoadFullVolume("NonExistentDirectory_12345");
        }

        [TestMethod]
        [ExpectedException(typeof(Exception), AllowDerivedTypes = true)]
        public void LoadFullVolume_EmptyDirectory_ThrowsException()
        {
            var loader = new DicomLoader();
            loader.LoadFullVolume(_testFolder);
        }

        [TestMethod]
        public void LoadFullVolume_InvalidFiles_AreIgnored()
        {
            // Creation d'un faux fichier texte
            File.WriteAllText(Path.Combine(_testFolder, "fake.txt"), "This is not a DICOM file");

            var loader = new DicomLoader();
            
            try
            {
                loader.LoadFullVolume(_testFolder);
                Assert.Fail("Devrait lever une exception car aucun DICOM valide");
            }
            catch (Exception ex)
            {
                Assert.IsTrue(ex.Message.Contains("Aucun fichier DICOM image trouvé") || ex.Message.Contains("Aucun fichier DICOM valide trouvé"), 
                    "Message d'exception inattendu");
            }
        }
    }
}