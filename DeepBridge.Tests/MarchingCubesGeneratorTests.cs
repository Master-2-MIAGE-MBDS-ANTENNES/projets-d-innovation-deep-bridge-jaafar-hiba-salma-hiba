using System.Windows.Media.Media3D;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using DeepBridge.Visualization;

namespace DeepBridge.Tests
{
    [TestClass]
    public class MarchingCubesGeneratorTests
    {
        [TestMethod]
        public void GenerateMesh_NullMask_ReturnsEmptyMesh()
        {
            // Arrange
            var generator = new MarchingCubesGenerator();

            // Act
            var mesh = generator.GenerateMesh(null, 1.0, 1.0, 1.0);

            // Assert
            Assert.IsNotNull(mesh);
            Assert.AreEqual(0, mesh.Positions.Count);
        }

        [TestMethod]
        public void GenerateMesh_SingleVoxel_GeneratesCube()
        {
            // Arrange
            var generator = new MarchingCubesGenerator();
            bool[,,] mask = new bool[3, 3, 3]; // 1 solid voxel in the middle
            mask[1, 1, 1] = true;

            // Act
            var mesh = generator.GenerateMesh(mask, 1.0, 1.0, 1.0);

            // Assert
            Assert.IsNotNull(mesh);
            // 6 faces * 4 vertices = 24 vertices for a single cube
            Assert.AreEqual(24, mesh.Positions.Count);
            // 6 faces * 2 triangles * 3 indices = 36 indices
            Assert.AreEqual(36, mesh.TriangleIndices.Count);
        }
    }
}
