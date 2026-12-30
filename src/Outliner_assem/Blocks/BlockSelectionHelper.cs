using System.Collections.Generic;

namespace OutlinerSpace
{
    public static class BlockSelectionHelper
    {
        /// <summary>
        /// BuildingBlocks の設置順を保ったまま、
        /// 通常ブロックは1個、BuildSurface は配下の Node / Edge をまとめた1塊として返す
        /// </summary>
        public static List<List<BlockBehaviour>> BuildLogicalEntries(List<BlockBehaviour> allBlocks)
        {
            List<List<BlockBehaviour>> entries = new List<List<BlockBehaviour>>();
            if (allBlocks == null) return entries;

            List<BlockBehaviour> surfaceOwnedParts = new List<BlockBehaviour>();

            // 先に全 BuildSurface が所有している Node / Edge を把握しておく
            for (int i = 0; i < allBlocks.Count; i++)
            {
                BuildSurface surface = allBlocks[i] as BuildSurface;
                if (surface == null) continue;

                CollectSurfaceParts(surface, surfaceOwnedParts);
            }

            // BuildingBlocks の並び順（設置順）に論理エントリを構築
            for (int i = 0; i < allBlocks.Count; i++)
            {
                BlockBehaviour b = allBlocks[i];
                if (b == null) continue;

                BuildSurface surface = b as BuildSurface;
                if (surface != null)
                {
                    List<BlockBehaviour> surfaceGroup = new List<BlockBehaviour>();
                    surfaceGroup.Add(surface);
                    CollectSurfaceParts(surface, surfaceGroup);
                    entries.Add(surfaceGroup);
                    continue;
                }

                // いずれかの BuildSurface に属する Node(71) / Edge(72) は単独項目としては出さない
                if ((b.BlockID == 71 || b.BlockID == 72) && surfaceOwnedParts.Contains(b))
                {
                    continue;
                }

                List<BlockBehaviour> singleGroup = new List<BlockBehaviour>();
                singleGroup.Add(b);
                entries.Add(singleGroup);
            }

            return entries;
        }

        public static void CollectSurfaceParts(BuildSurface surface, List<BlockBehaviour> destination)
        {
            if (surface == null || destination == null) return;

            if (surface.nodes != null)
            {
                foreach (BlockBehaviour node in surface.nodes)
                {
                    if (node != null && !destination.Contains(node))
                    {
                        destination.Add(node);
                    }
                }
            }

            if (surface.edges != null)
            {
                foreach (BlockBehaviour edge in surface.edges)
                {
                    if (edge != null && !destination.Contains(edge))
                    {
                        destination.Add(edge);
                    }
                }
            }
        }
    }
}