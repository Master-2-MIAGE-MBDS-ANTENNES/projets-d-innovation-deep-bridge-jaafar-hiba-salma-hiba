using System;
using System.Collections.Generic;
using System.Linq;

namespace DeepBridge.Processing
{
    public class CenterlineNode
    {
        public int Z { get; set; }
        public double Y { get; set; }
        public double X { get; set; }
        
        /// <summary>Number of voxels in this cross-section slice.</summary>
        public int AreaVoxels { get; set; }
    }

    public class VesselCenterline
    {
        public string Side { get; set; } = "Unknown";
        public List<CenterlineNode> Nodes { get; set; } = new List<CenterlineNode>();
    }

    /// <summary>
    /// Extracts the centerline for the carotids from a binary vessel mask.
    /// Uses a slice-by-slice centroid algorithm, which is highly efficient 
    /// and robust for primarily vertical tubular structures like carotid arteries.
    /// </summary>
    public class CenterlineExtractor
    {
        public List<VesselCenterline> Extract(bool[,,] mask)
        {
            int D = mask.GetLength(0);
            int H = mask.GetLength(1);
            int W = mask.GetLength(2);

            // 1. Identify distinct connected components to separate Left and Right carotids
            var components = FindComponents(mask, D, H, W);
            
            var results = new List<VesselCenterline>();

            foreach (var comp in components)
            {
                var centerline = new VesselCenterline();
                
                // Group voxels by Z-slice
                var slices = comp.GroupBy(v => v.z).OrderByDescending(g => g.Key).ToList();

                foreach (var slice in slices)
                {
                    int z = slice.Key;
                    int count = slice.Count();
                    double sumY = slice.Sum(v => v.y);
                    double sumX = slice.Sum(v => v.x);

                    centerline.Nodes.Add(new CenterlineNode
                    {
                        Z = z,
                        Y = sumY / count,
                        X = sumX / count,
                        AreaVoxels = count
                    });
                }

                // Determine side based on average X coordinate
                if (centerline.Nodes.Count > 0)
                {
                    double avgX = centerline.Nodes.Average(n => n.X);
                    centerline.Side = avgX < (W / 2.0) ? "Right" : "Left"; // Radiological convention (Right is on the left side of the image)
                    results.Add(centerline);
                }
            }

            return results;
        }

        private List<List<(int z, int y, int x)>> FindComponents(bool[,,] mask, int D, int H, int W)
        {
            bool[,,] visited = new bool[D, H, W];
            var components = new List<List<(int z, int y, int x)>>();

            int[] dz = { -1, 1, 0, 0, 0, 0 };
            int[] dy = { 0, 0, -1, 1, 0, 0 };
            int[] dx = { 0, 0, 0, 0, -1, 1 };

            for (int z = 0; z < D; z++)
            {
                for (int y = 0; y < H; y++)
                {
                    for (int x = 0; x < W; x++)
                    {
                        if (mask[z, y, x] && !visited[z, y, x])
                        {
                            var voxels = new List<(int z, int y, int x)>();
                            var queue = new Queue<(int z, int y, int x)>();
                            
                            queue.Enqueue((z, y, x));
                            visited[z, y, x] = true;

                            while (queue.Count > 0)
                            {
                                var current = queue.Dequeue();
                                voxels.Add(current);

                                for (int i = 0; i < 6; i++)
                                {
                                    int nz = current.z + dz[i];
                                    int ny = current.y + dy[i];
                                    int nx = current.x + dx[i];

                                    if (nz >= 0 && nz < D && ny >= 0 && ny < H && nx >= 0 && nx < W)
                                    {
                                        if (mask[nz, ny, nx] && !visited[nz, ny, nx])
                                        {
                                            visited[nz, ny, nx] = true;
                                            queue.Enqueue((nz, ny, nx));
                                        }
                                    }
                                }
                            }
                            components.Add(voxels);
                        }
                    }
                }
            }

            // Keep the two largest components (assuming they are the two carotids)
            return components.OrderByDescending(c => c.Count).Take(2).ToList();
        }
    }
}
