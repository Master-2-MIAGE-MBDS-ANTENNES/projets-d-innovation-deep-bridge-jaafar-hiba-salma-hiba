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
        public string Segment { get; set; } = "Internal"; // "Internal" (ICA) | "External" (ECA) | "Common" (CCA)
        public List<CenterlineNode> Nodes { get; set; } = new List<CenterlineNode>();
    }

    /// <summary>
    /// Extracts the centerline for the carotids from a binary vessel mask.
    /// Uses a slice-by-slice centroid algorithm, which is highly efficient 
    /// and robust for primarily vertical tubular structures like carotid arteries.
    /// Distinguishes between Internal (ICA) and External (ECA) carotid branches.
    /// </summary>
    public class CenterlineExtractor
    {
        public List<VesselCenterline> Extract(bool[,,] mask)
        {
            int D = mask.GetLength(0);
            int H = mask.GetLength(1);
            int W = mask.GetLength(2);

            // 1. Identify distinct connected components (up to 4 to capture bilateral bifurcations: Left/Right ICA & ECA)
            var components = FindComponents(mask, D, H, W);
            
            var rawCenterlines = new List<VesselCenterline>();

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
                    rawCenterlines.Add(centerline);
                }
            }

            // 2. Classify Internal vs External for each side (Left / Right)
            var results = new List<VesselCenterline>();

            foreach (var sideGroup in rawCenterlines.GroupBy(c => c.Side))
            {
                var sideList = sideGroup.ToList();
                if (sideList.Count == 1)
                {
                    // Single vessel on this side -> Primary carotid pathway (Internal)
                    sideList[0].Segment = "Internal";
                    results.Add(sideList[0]);
                }
                else
                {
                    // Multiple branches on the same side (Bifurcation into ICA and ECA):
                    // Anatomical criteria:
                    // 1. ICA extends higher craniocaudally (higher max Z, entering skull base / carotid canal).
                    // 2. ICA is situated more posteriorly (larger Y in typical radiological axial CT).
                    // Sort descending by: Max Z slice (cranial height), then average Y (posterior position).
                    var sorted = sideList
                        .OrderByDescending(c => c.Nodes.Max(n => n.Z))
                        .ThenByDescending(c => c.Nodes.Average(n => n.Y))
                        .ToList();

                    sorted[0].Segment = "Internal"; // Primary ICA
                    results.Add(sorted[0]);

                    for (int i = 1; i < sorted.Count; i++)
                    {
                        sorted[i].Segment = "External"; // ECA branch
                        results.Add(sorted[i]);
                    }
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

                            // Only keep components with meaningful volume (>= 15 voxels)
                            if (voxels.Count >= 15)
                            {
                                components.Add(voxels);
                            }
                        }
                    }
                }
            }

            // Keep up to the 4 largest components (allowing bilateral bifurcations: Left/Right ICA and ECA)
            return components.OrderByDescending(c => c.Count).Take(4).ToList();
        }
    }
}
