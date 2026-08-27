using System;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace DeepBridge.Visualization
{
    public class MarchingCubesGenerator
    {
        public MeshGeometry3D GenerateMesh(bool[,,] mask, double spacingX, double spacingY, double spacingZ)
        {
            var mesh = new MeshGeometry3D();
            if (mask == null) return mesh;

            int D = mask.GetLength(0);
            int H = mask.GetLength(1);
            int W = mask.GetLength(2);

            var positions = new Point3DCollection();
            var indices = new Int32Collection();
            
            int vertexCount = 0;

            for (int z = 1; z < D - 1; z++)
            {
                for (int y = 1; y < H - 1; y++)
                {
                    for (int x = 1; x < W - 1; x++)
                    {
                        if (mask[z, y, x])
                        {
                            bool left   = !mask[z, y, x - 1];
                            bool right  = !mask[z, y, x + 1];
                            bool top    = !mask[z, y - 1, x];
                            bool bottom = !mask[z, y + 1, x];
                            bool front  = !mask[z - 1, y, x];
                            bool back   = !mask[z + 1, y, x];

                            if (left || right || top || bottom || front || back)
                            {
                                double px = x * spacingX;
                                double py = y * spacingY;
                                double pz = z * spacingZ;
                                double hx = spacingX / 2.0;
                                double hy = spacingY / 2.0;
                                double hz = spacingZ / 2.0;

                                AddCube(positions, indices, ref vertexCount, px, py, pz, hx, hy, hz, left, right, top, bottom, front, back);
                            }
                        }
                    }
                }
            }

            mesh.Positions = positions;
            mesh.TriangleIndices = indices;
            
            return mesh;
        }

        private void AddCube(Point3DCollection positions, Int32Collection indices, ref int vCount, 
            double x, double y, double z, double hx, double hy, double hz,
            bool left, bool right, bool top, bool bottom, bool front, bool back)
        {
            Point3D p0 = new Point3D(x - hx, y - hy, z - hz);
            Point3D p1 = new Point3D(x + hx, y - hy, z - hz);
            Point3D p2 = new Point3D(x + hx, y + hy, z - hz);
            Point3D p3 = new Point3D(x - hx, y + hy, z - hz);
            Point3D p4 = new Point3D(x - hx, y - hy, z + hz);
            Point3D p5 = new Point3D(x + hx, y - hy, z + hz);
            Point3D p6 = new Point3D(x + hx, y + hy, z + hz);
            Point3D p7 = new Point3D(x - hx, y + hy, z + hz);

            if (front)  AddFace(positions, indices, ref vCount, p0, p1, p2, p3);
            if (back)   AddFace(positions, indices, ref vCount, p7, p6, p5, p4);
            if (left)   AddFace(positions, indices, ref vCount, p4, p0, p3, p7);
            if (right)  AddFace(positions, indices, ref vCount, p1, p5, p6, p2);
            if (top)    AddFace(positions, indices, ref vCount, p3, p2, p6, p7);
            if (bottom) AddFace(positions, indices, ref vCount, p4, p5, p1, p0);
        }

        private void AddFace(Point3DCollection positions, Int32Collection indices, ref int vCount, Point3D a, Point3D b, Point3D c, Point3D d)
        {
            positions.Add(a);
            positions.Add(b);
            positions.Add(c);
            positions.Add(d);
            
            indices.Add(vCount);
            indices.Add(vCount + 1);
            indices.Add(vCount + 2);
            
            indices.Add(vCount);
            indices.Add(vCount + 2);
            indices.Add(vCount + 3);
            
            vCount += 4;
        }
    }
}
