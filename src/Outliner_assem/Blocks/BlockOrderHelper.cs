using System;
using System.Collections.Generic;
using Modding;

namespace OutlinerSpace
{
    public static class BlockOrderHelper
    {
        private class BlockSnapshot
        {
            public BlockBehaviour OriginalBlock;
            public Guid Guid;
            public int BlockId;
            public string Name;
            public BlockInfo Info;
            public BlockSkinLoader.SkinPack.Skin SavedSkin;
            public bool WasHidden;
        }

        private struct SurfaceIndexRange
        {
            public int MinIndex;
            public int MaxIndex;
        }

        /// <summary>
        /// 階層ツリーの並び順に合わせて、マシン本体の BuildingBlocks 設置順を差分組み替えする
        /// </summary>
        public static bool SyncMachineOrderToHierarchy()
        {
            if (!Mod.IsEditingAvailable()) return false;
            if (!Mod.CanUseMod()) return false;

            Machine machine = Mod.GetLocalMachine();
            if (machine == null || machine.BuildingBlocks == null) return false;

            List<BlockBehaviour> rawCurrent = machine.BuildingBlocks;
            if (rawCurrent.Count <= 1) return false;

            List<BlockBehaviour> currentBlocks = new List<BlockBehaviour>(rawCurrent.Count);
            Dictionary<BlockBehaviour, int> currentIndexMap = new Dictionary<BlockBehaviour, int>();
            for (int i = 0; i < rawCurrent.Count; i++)
            {
                BlockBehaviour bb = rawCurrent[i];
                if (bb == null || currentIndexMap.ContainsKey(bb)) continue;

                currentIndexMap.Add(bb, currentBlocks.Count);
                currentBlocks.Add(bb);
            }

            if (currentBlocks.Count <= 1) return false;

            List<BlockBehaviour> desiredBlocks = BuildDesiredPhysicalOrder(currentBlocks, currentIndexMap);
            if (desiredBlocks.Count != currentBlocks.Count) return false;

            int firstDiff = FindFirstDiffIndex(currentBlocks, desiredBlocks);
            if (firstDiff < 0) return false;

            // 共有ノード／辺を持つサーフェスが分断されないよう開始位置を調整
            firstDiff = ExpandFirstDiffForSharedSurfaces(desiredBlocks, firstDiff);

            List<BlockSnapshot> snapshots = new List<BlockSnapshot>(desiredBlocks.Count - firstDiff);
            HashSet<Guid> hiddenGuids = new HashSet<Guid>();

            for (int i = firstDiff; i < desiredBlocks.Count; i++)
            {
                BlockBehaviour bb = desiredBlocks[i];
                if (bb == null || bb.BlockID == 0) continue;

                BlockInfo info = BlockInfo.FromBlockBehaviour(bb);
                if (info == null)
                {
                    ModConsole.Log("Outliner : BlockInfo 取得失敗のため設置順変更を中断しました。");
                    return false;
                }

                BlockSnapshot snap = new BlockSnapshot();
                snap.OriginalBlock = bb;
                snap.Guid = (info.Guid != Guid.Empty) ? info.Guid : bb.Guid;
                snap.BlockId = bb.BlockID;
                snap.Name = (bb.name != null) ? bb.name : "";
                snap.Info = info;
                snap.SavedSkin = (bb.VisualController != null) ? bb.VisualController.selectedSkin : null;
                snap.WasHidden = BlockVisibilityHelper.IsHidden(bb);
                snapshots.Add(snap);

                if (snap.WasHidden && snap.Guid != Guid.Empty)
                {
                    hiddenGuids.Add(snap.Guid);
                }
            }

            if (snapshots.Count == 0) return false;

            List<Guid> prevSelectedGuids = CaptureSelectedGuids();

            if (AdvancedBlockEditor.Instance != null && AdvancedBlockEditor.Instance.selectionController != null)
            {
                AdvancedBlockEditor.Instance.selectionController.DeselectAll(addToUndo: false);
            }

            for (int i = 0; i < snapshots.Count; i++)
            {
                if (snapshots[i].WasHidden)
                {
                    BlockVisibilityHelper.ForgetBlockRecord(snapshots[i].OriginalBlock);
                }
            }

            // サーフェスの参照切れを防ぐため Surface(73) → Edge(72) → Node(71) → その他の順で削除
            RemoveSnapshotsByBlockId(machine, snapshots, 73);
            RemoveSnapshotsByBlockId(machine, snapshots, 72);
            RemoveSnapshotsByBlockId(machine, snapshots, 71);
            RemoveOtherSnapshots(machine, snapshots);

            int recreatedCount = 0;
            List<BlockBehaviour> recreatedToHide = new List<BlockBehaviour>();
            bool hasSurfaceParts = false;

            bool prevLoadingState = machine.isLoadingInfo;
            try
            {
                machine.isLoadingInfo = true;

                for (int i = 0; i < snapshots.Count; i++)
                {
                    BlockSnapshot snap = snapshots[i];

                    BlockBehaviour alreadyExists;
                    if (snap.Guid != Guid.Empty && machine.GetBlock(snap.Guid, out alreadyExists) && alreadyExists != null)
                    {
                        continue;
                    }

                    BlockBehaviour recreated;
                    bool ok = machine.AddBlock(snap.Info, out recreated);
                    if (!ok || recreated == null)
                    {
                        ModConsole.Log("Outliner : 再設置に失敗 / ID=" + snap.BlockId + " Name=" + snap.Name);
                        continue;
                    }

                    if (recreated.VisualController != null)
                    {
                        recreated.VisualController.PlaceFromBlockInfo(snap.Info);
                        if (recreated.VisualController.selectedSkin == null)
                        {
                            if (snap.SavedSkin != null)
                            {
                                recreated.VisualController.selectedSkin = snap.SavedSkin;
                            }
                            else
                            {
                                recreated.VisualController.PlaceFromBlock(recreated);
                            }
                        }
                    }

                    if (snap.BlockId == 71 || snap.BlockId == 72 || snap.BlockId == 73)
                    {
                        hasSurfaceParts = true;
                        if (machine.nodeController != null)
                        {
                            machine.nodeController.Refresh(recreated);
                        }
                    }

                    recreatedCount++;
                    if (snap.WasHidden || (recreated.Guid != Guid.Empty && hiddenGuids.Contains(recreated.Guid)))
                    {
                        recreatedToHide.Add(recreated);
                    }
                }
            }
            finally
            {
                machine.isLoadingInfo = prevLoadingState;
            }

            // ビルドサーフェスの辺・頂点リンクとメッシュ／コライダーを再構築
            if (hasSurfaceParts && machine.nodeController != null)
            {
                machine.nodeController.RefreshBlocks(true, true);
            }

            // メッシュ再構築後に非表示状態と選択状態を復元
            if (recreatedToHide.Count > 0)
            {
                BlockVisibilityHelper.HideRecreatedBlocks(recreatedToHide);
            }

            RestoreSelectionByGuids(machine, prevSelectedGuids);

            return recreatedCount > 0;
        }

        private static int ExpandFirstDiffForSharedSurfaces(List<BlockBehaviour> desiredBlocks, int firstDiff)
        {
            if (firstDiff <= 1) return firstDiff;

            Dictionary<BlockBehaviour, int> desiredIndex = new Dictionary<BlockBehaviour, int>();
            for (int i = 0; i < desiredBlocks.Count; i++)
            {
                if (desiredBlocks[i] != null && !desiredIndex.ContainsKey(desiredBlocks[i]))
                {
                    desiredIndex.Add(desiredBlocks[i], i);
                }
            }

            // 各サーフェスの構成パーツが占めるインデックス範囲 [MinIndex, MaxIndex] を事前計算
            List<SurfaceIndexRange> surfaceRanges = new List<SurfaceIndexRange>();
            HashSet<BlockBehaviour> tempParts = new HashSet<BlockBehaviour>();

            for (int i = 0; i < desiredBlocks.Count; i++)
            {
                BuildSurface surface = desiredBlocks[i] as BuildSurface;
                if (surface == null) continue;

                tempParts.Clear();
                BlockSelectionHelper.CollectSurfaceParts(surface, tempParts);

                int minIdx = i;
                int maxIdx = i;
                foreach (BlockBehaviour p in tempParts)
                {
                    int idx;
                    if (desiredIndex.TryGetValue(p, out idx))
                    {
                        if (idx < minIdx) minIdx = idx;
                        if (idx > maxIdx) maxIdx = idx;
                    }
                }

                SurfaceIndexRange range = new SurfaceIndexRange();
                range.MinIndex = minIdx;
                range.MaxIndex = maxIdx;
                surfaceRanges.Add(range);
            }

            if (surfaceRanges.Count == 0) return firstDiff;

            bool expanded = true;
            while (expanded && firstDiff > 1)
            {
                expanded = false;
                for (int i = 0; i < surfaceRanges.Count; i++)
                {
                    SurfaceIndexRange range = surfaceRanges[i];
                    if (range.MaxIndex >= firstDiff && range.MinIndex < firstDiff)
                    {
                        firstDiff = (range.MinIndex < 1) ? 1 : range.MinIndex;
                        expanded = true;
                    }
                }
            }

            return firstDiff;
        }

        private static List<BlockBehaviour> BuildDesiredPhysicalOrder(
            List<BlockBehaviour> currentBlocks,
            Dictionary<BlockBehaviour, int> currentIndexMap)
        {
            List<List<BlockBehaviour>> flatEntries = OutlinerState.BuildFlattenedHierarchyEntries(currentBlocks);
            List<BlockBehaviour> desired = new List<BlockBehaviour>(currentBlocks.Count);
            HashSet<BlockBehaviour> added = new HashSet<BlockBehaviour>();

            for (int i = 0; i < flatEntries.Count; i++)
            {
                List<BlockBehaviour> entry = flatEntries[i];
                if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                BuildSurface surface = entry[0] as BuildSurface;
                if (surface != null)
                {
                    List<BlockBehaviour> nodes = new List<BlockBehaviour>();
                    List<BlockBehaviour> edges = new List<BlockBehaviour>();
                    List<BlockBehaviour> others = new List<BlockBehaviour>();

                    for (int j = 1; j < entry.Count; j++)
                    {
                        BlockBehaviour part = entry[j];
                        if (part == null || part == surface) continue;

                        if (part.BlockID == 71)
                        {
                            nodes.Add(part);
                        }
                        else if (part.BlockID == 72)
                        {
                            edges.Add(part);
                        }
                        else
                        {
                            others.Add(part);
                        }
                    }

                    SortByOriginalIndex(nodes, currentIndexMap);
                    SortByOriginalIndex(edges, currentIndexMap);
                    SortByOriginalIndex(others, currentIndexMap);

                    AppendUnique(nodes, desired, added);
                    AppendUnique(edges, desired, added);
                    AppendUnique(others, desired, added);

                    if (added.Add(surface))
                    {
                        desired.Add(surface);
                    }
                }
                else
                {
                    AppendUnique(entry, desired, added);
                }
            }

            for (int i = 0; i < currentBlocks.Count; i++)
            {
                BlockBehaviour bb = currentBlocks[i];
                if (bb != null && added.Add(bb))
                {
                    desired.Add(bb);
                }
            }

            return desired;
        }

        private static int FindFirstDiffIndex(List<BlockBehaviour> a, List<BlockBehaviour> b)
        {
            int count = (a.Count < b.Count) ? a.Count : b.Count;
            for (int i = 0; i < count; i++)
            {
                if (a[i] != b[i])
                {
                    return i;
                }
            }
            return (a.Count != b.Count) ? count : -1;
        }

        private static void SortByOriginalIndex(
            List<BlockBehaviour> list,
            Dictionary<BlockBehaviour, int> indexMap)
        {
            for (int i = 1; i < list.Count; i++)
            {
                BlockBehaviour key = list[i];
                int keyIdx = GetIndexOrMax(key, indexMap);
                int j = i - 1;
                while (j >= 0 && GetIndexOrMax(list[j], indexMap) > keyIdx)
                {
                    list[j + 1] = list[j];
                    j--;
                }
                list[j + 1] = key;
            }
        }

        private static int GetIndexOrMax(BlockBehaviour bb, Dictionary<BlockBehaviour, int> indexMap)
        {
            int idx;
            if (bb != null && indexMap.TryGetValue(bb, out idx))
            {
                return idx;
            }
            return int.MaxValue;
        }

        private static void AppendUnique(
            List<BlockBehaviour> source,
            List<BlockBehaviour> destination,
            HashSet<BlockBehaviour> added)
        {
            for (int i = 0; i < source.Count; i++)
            {
                BlockBehaviour bb = source[i];
                if (bb != null && added.Add(bb))
                {
                    destination.Add(bb);
                }
            }
        }

        private static void RemoveSnapshotsByBlockId(
            Machine machine,
            List<BlockSnapshot> snapshots,
            int blockId)
        {
            for (int i = snapshots.Count - 1; i >= 0; i--)
            {
                BlockSnapshot snap = snapshots[i];
                if (snap.BlockId == blockId)
                {
                    RemoveSnapshotBlock(machine, snap);
                }
            }
        }

        private static void RemoveOtherSnapshots(
            Machine machine,
            List<BlockSnapshot> snapshots)
        {
            for (int i = snapshots.Count - 1; i >= 0; i--)
            {
                BlockSnapshot snap = snapshots[i];
                if (snap.BlockId != 71 && snap.BlockId != 72 && snap.BlockId != 73)
                {
                    RemoveSnapshotBlock(machine, snap);
                }
            }
        }

        private static void RemoveSnapshotBlock(Machine machine, BlockSnapshot snap)
        {
            BlockBehaviour target = null;
            if (snap.Guid != Guid.Empty)
            {
                machine.GetBlock(snap.Guid, out target);
            }
            if (target == null)
            {
                target = snap.OriginalBlock;
            }
            if (target != null)
            {
                machine.RemoveBlock(target);
            }
        }

        private static List<Guid> CaptureSelectedGuids()
        {
            List<Guid> guids = new List<Guid>();
            List<BlockBehaviour> current = BlockSelectionHelper.GetCurrentSelection();
            if (current == null || current.Count == 0) return guids;

            HashSet<Guid> seen = new HashSet<Guid>();
            for (int i = 0; i < current.Count; i++)
            {
                BlockBehaviour bb = current[i];
                if (bb == null || bb.Guid == Guid.Empty) continue;
                if (BlockVisibilityHelper.IsHidden(bb)) continue;

                if (seen.Add(bb.Guid))
                {
                    guids.Add(bb.Guid);
                }
            }
            return guids;
        }

        private static void RestoreSelectionByGuids(Machine machine, List<Guid> selectedGuids)
        {
            if (selectedGuids == null || selectedGuids.Count == 0) return;

            List<BlockBehaviour> targets = new List<BlockBehaviour>();
            for (int i = 0; i < selectedGuids.Count; i++)
            {
                BlockBehaviour bb;
                if (machine.GetBlock(selectedGuids[i], out bb) && bb != null && !BlockVisibilityHelper.IsHidden(bb))
                {
                    targets.Add(bb);
                }
            }

            if (targets.Count > 0)
            {
                BlockSelectionHelper.SelectBlocks(targets);
            }
        }
    }
}