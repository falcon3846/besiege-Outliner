using System;
using System.Collections.Generic;
using System.Text;
using Modding;

namespace OutlinerSpace
{
    public static class OutlinerSaveHelper
    {
        private const string FILE_EXTENSION = ".outliner.txt";
        private const int AUTO_LOAD_DELAY_FRAMES = 2;
        private const int SCENE_RESTORE_DELAY_FRAMES = 3;
        private const int MAX_WAIT_FOR_BLOCKS_FRAMES = 30;

        private static bool pendingAutoLoad = false;
        private static bool pendingPreferDisk = false;
        private static string pendingMachineName = null;
        private static int pendingDelayFrames = 0;
        private static int pendingWaitBlockFrames = 0;
        private static Guid lastObservedCoreGuid = Guid.Empty;

        private class EmptySlotEntry
        {
            public int OriginalIndex;
            public OutlinerChildRef Child;
        }

        private class SortableChildEntry
        {
            public int MinBsgIndex;
            public int OriginalIndex;
            public OutlinerChildRef Child;
        }

        /// <summary>
        /// Events.OnMachineLoaded から呼び出し（必ずディスクから読み込み直す）
        /// </summary>
        public static void ScheduleAutoLoad(string loadedMachineName)
        {
            pendingAutoLoad = true;
            pendingPreferDisk = true;
            pendingMachineName = loadedMachineName;
            pendingDelayFrames = AUTO_LOAD_DELAY_FRAMES;
            pendingWaitBlockFrames = 0;
        }

        /// <summary>
        /// プレイ可能シーン入場時（サンドボックス等での直前機体自動ロード対応）
        /// </summary>
        public static void ScheduleSceneAutoRestore()
        {
            // 明示的な OnMachineLoaded 予約がある場合はそちらを優先する
            if (pendingAutoLoad && pendingPreferDisk) return;

            pendingAutoLoad = true;
            pendingPreferDisk = false;
            pendingMachineName = null;
            pendingDelayFrames = SCENE_RESTORE_DELAY_FRAMES;
            pendingWaitBlockFrames = 0;
            lastObservedCoreGuid = Guid.Empty;
        }

        /// <summary>
        /// 非プレイ可能シーン（タイトル等）へ抜けた際の整理（未保存データの引き継ぎのため CurrentData は保持）
        /// </summary>
        public static void ResetForUnplayableScene()
        {
            pendingAutoLoad = false;
            pendingPreferDisk = false;
            pendingMachineName = null;
            pendingDelayFrames = 0;
            pendingWaitBlockFrames = 0;
            lastObservedCoreGuid = Guid.Empty;
            BlockSelectionHelper.ClearAllState();
        }

        /// <summary>
        /// OutlinerController.Update() から毎フレーム呼ぶ
        /// </summary>
        public static void Tick()
        {
            if (StatMaster.levelSimulating || !Mod.CanUseMod()) return;

            Machine machine = Machine.Active();
            if (machine == null || machine.BuildingBlocks == null) return;

            if (pendingAutoLoad)
            {
                if (pendingDelayFrames > 0)
                {
                    pendingDelayFrames--;
                    return;
                }

                // シーン入場直後でまだ機体ブロックが生成途中の場合は少し待つ
                if (machine.BuildingBlocks.Count == 0 && pendingWaitBlockFrames < MAX_WAIT_FOR_BLOCKS_FRAMES)
                {
                    pendingWaitBlockFrames++;
                    return;
                }

                pendingAutoLoad = false;
                bool preferDisk = pendingPreferDisk;
                string targetName = pendingMachineName;
                pendingPreferDisk = false;
                pendingMachineName = null;
                pendingWaitBlockFrames = 0;

                RestoreForActiveMachine(targetName, preferDisk);
                return;
            }

            Guid currentCoreGuid = FindPrimaryCoreGuid(machine.BuildingBlocks);
            if (lastObservedCoreGuid == Guid.Empty)
            {
                if (currentCoreGuid != Guid.Empty)
                {
                    RestoreForActiveMachine(null, false);
                }
                return;
            }

            if (currentCoreGuid != lastObservedCoreGuid)
            {
                // 全消去（ゴミ箱）や OnMachineLoaded を経由しない機体切替に対応
                RestoreForActiveMachine(null, false);
                return;
            }

            // 未保存のまま別シーンへ移動しても引き継げるよう、現在の CoreGuid を同期維持
            if (currentCoreGuid != Guid.Empty && OutlinerState.CurrentData.CoreGuid == Guid.Empty)
            {
                OutlinerState.CurrentData.CoreGuid = currentCoreGuid;
                if (string.IsNullOrEmpty(OutlinerState.CurrentData.MachineName) && !string.IsNullOrEmpty(machine.Name))
                {
                    OutlinerState.CurrentData.MachineName = machine.Name;
                }
            }
        }

        /// <summary>
        /// Events.OnMachineSave から呼び出し（バニラの保存・別名保存に連動）
        /// </summary>
        public static void OnMachineSave(string savedMachineName)
        {
            if (StatMaster.levelSimulating) return;

            Machine machine = Machine.Active();
            if (machine == null || machine.BuildingBlocks == null) return;

            Guid coreGuid = FindPrimaryCoreGuid(machine.BuildingBlocks);
            if (coreGuid == Guid.Empty)
            {
                ModConsole.Log("Outliner : コアブロックが存在しないため .outliner.txt の保存をスキップしました。");
                return;
            }

            string targetName = !string.IsNullOrEmpty(savedMachineName)
                ? savedMachineName
                : (!string.IsNullOrEmpty(machine.Name) ? machine.Name : "Untitled");

            lastObservedCoreGuid = coreGuid;

            OutlinerMachineData saveData = BuildCleanDataForSave(OutlinerState.CurrentData, machine, targetName, coreGuid);
            string fileName = BuildFileName(targetName, coreGuid);

            try
            {
                string serialized = saveData.Serialize();
                using (var writer = Modding.ModIO.CreateText(fileName, true))
                {
                    writer.Write(serialized);
                }

                OutlinerState.CurrentData.MachineName = targetName;
                OutlinerState.CurrentData.CoreGuid = coreGuid;

                ModConsole.Log(
                    "Outliner : [保存] " + fileName +
                    " (フォルダ=" + saveData.Folders.Count + " / グループ=" + saveData.Groups.Count + ")"
                );
            }
            catch (Exception e)
            {
                ModConsole.Log("Outliner : [保存失敗] " + fileName + " / " + e.Message);
            }
        }

        public static void LoadForActiveMachine(string overrideMachineName)
        {
            RestoreForActiveMachine(overrideMachineName, true);
        }

        private static void RestoreForActiveMachine(string overrideMachineName, bool preferDisk)
        {
            Machine machine = Machine.Active();
            if (machine == null || machine.BuildingBlocks == null) return;

            string targetName = !string.IsNullOrEmpty(overrideMachineName)
                ? overrideMachineName
                : (!string.IsNullOrEmpty(machine.Name) ? machine.Name : "Untitled");

            Guid coreGuid = FindPrimaryCoreGuid(machine.BuildingBlocks);
            lastObservedCoreGuid = coreGuid;

            BlockVisibilityHelper.ClearHiddenRecords();
            RenameWindowController.Close();
            BlockSelectionHelper.ClearAllState();

            if (coreGuid == Guid.Empty)
            {
                ResetToFreshState(targetName, Guid.Empty);
                return;
            }

            // シーン移動時の自動復元：同一 CoreGuid の編集データがメモリにあればそのまま引き継ぐ
            OutlinerMachineData existing = OutlinerState.CurrentData;
            if (!preferDisk && existing != null && existing.CoreGuid == coreGuid && HasUserStructure(existing))
            {
                OutlinerMachineData carried = ReconcileWithMachine(existing, machine, targetName, coreGuid);
                OutlinerState.SetCurrentData(carried);
                ListController.RequestRebuild();
                GroupListController.RequestRebuild();
                GroupActionController.ForceRefreshButtonLabel();
                return;
            }

            string rawText;
            string matchedFileName;
            if (!TryReadMachineFile(targetName, coreGuid, out rawText, out matchedFileName))
            {
                ResetToFreshState(targetName, coreGuid);
                return;
            }

            OutlinerMachineData loaded = OutlinerMachineData.Deserialize(rawText);
            if (loaded == null || (loaded.CoreGuid != Guid.Empty && loaded.CoreGuid != coreGuid))
            {
                ModConsole.Log("Outliner : CoreGuid 不一致のため初期状態で読み込みます: " + matchedFileName);
                ResetToFreshState(targetName, coreGuid);
                return;
            }

            OutlinerMachineData reconciled = ReconcileWithMachine(loaded, machine, targetName, coreGuid);
            OutlinerState.SetCurrentData(reconciled);
            ListController.RequestRebuild();
            GroupListController.RequestRebuild();
            GroupActionController.ForceRefreshButtonLabel();

            ModConsole.Log(
                "Outliner : [読込] " + matchedFileName +
                " (フォルダ=" + reconciled.Folders.Count + " / グループ=" + reconciled.Groups.Count + ")"
            );
        }

        private static bool HasUserStructure(OutlinerMachineData data)
        {
            if (data == null) return false;
            return (data.Folders != null && data.Folders.Count > 0) ||
                   (data.Groups != null && data.Groups.Count > 0);
        }

        private static bool TryReadMachineFile(
            string machineName,
            Guid coreGuid,
            out string rawText,
            out string matchedFileName)
        {
            rawText = null;
            matchedFileName = BuildFileName(machineName, coreGuid);

            // 1. <マシン名>_<CoreGuid>.outliner.txt の完全一致を最優先で読込
            try
            {
                string direct = Modding.ModIO.ReadAllText(matchedFileName, true);
                if (!string.IsNullOrEmpty(direct))
                {
                    rawText = direct;
                    return true;
                }
            }
            catch (Exception)
            {
            }

            // 2. シーン自動復元等でマシン名が異なる場合、_<CoreGuid>.outliner.txt 末尾一致で検索
            string suffix = "_" + coreGuid.ToString("N") + FILE_EXTENSION;
            string[] files = null;
            try
            {
                files = Modding.ModIO.GetFiles("", true);
            }
            catch (Exception)
            {
                return false;
            }

            if (files == null || files.Length == 0) return false;

            for (int i = 0; i < files.Length; i++)
            {
                string entry = files[i];
                if (string.IsNullOrEmpty(entry)) continue;

                string fileOnly = ExtractFileNameOnly(entry);
                if (!fileOnly.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;

                try
                {
                    string content = Modding.ModIO.ReadAllText(fileOnly, true);
                    if (!string.IsNullOrEmpty(content))
                    {
                        rawText = content;
                        matchedFileName = fileOnly;
                        return true;
                    }
                }
                catch (Exception)
                {
                }
            }

            return false;
        }

        private static string ExtractFileNameOnly(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";

            int lastSlash = path.LastIndexOf('/');
            int lastBackslash = path.LastIndexOf('\\');
            int idx = (lastSlash > lastBackslash) ? lastSlash : lastBackslash;
            return (idx >= 0) ? path.Substring(idx + 1) : path;
        }

        private static void ResetToFreshState(string machineName, Guid coreGuid)
        {
            BlockVisibilityHelper.ClearHiddenRecords();
            RenameWindowController.Close();
            BlockSelectionHelper.ClearAllState();

            OutlinerMachineData fresh = new OutlinerMachineData();
            fresh.MachineName = (machineName != null) ? machineName : "";
            fresh.CoreGuid = coreGuid;
            OutlinerState.SetCurrentData(fresh);

            ListController.RequestRebuild();
            GroupListController.RequestRebuild();
            GroupActionController.ForceRefreshButtonLabel();
        }

        // ------------------------------------------------------------------
        // 保存前クリーンアップ
        // ------------------------------------------------------------------

        private static OutlinerMachineData BuildCleanDataForSave(
            OutlinerMachineData source,
            Machine machine,
            string machineName,
            Guid coreGuid)
        {
            OutlinerMachineData copy = new OutlinerMachineData();
            copy.Version = (source != null) ? source.Version : 1;
            copy.MachineName = machineName;
            copy.CoreGuid = coreGuid;

            if (source == null) return copy;

            List<List<BlockBehaviour>> logicalEntries = BlockSelectionHelper.BuildLogicalEntries(machine.BuildingBlocks);
            HashSet<Guid> activeRepGuids = new HashSet<Guid>();
            for (int i = 0; i < logicalEntries.Count; i++)
            {
                List<BlockBehaviour> entry = logicalEntries[i];
                if (entry != null && entry.Count > 0 && entry[0] != null && entry[0].Guid != Guid.Empty)
                {
                    activeRepGuids.Add(entry[0].Guid);
                }
            }

            Dictionary<string, OutlinerFolderData> folderMap = new Dictionary<string, OutlinerFolderData>();
            for (int i = 0; i < source.Folders.Count; i++)
            {
                OutlinerFolderData f = source.Folders[i];
                if (f == null || string.IsNullOrEmpty(f.Id) || folderMap.ContainsKey(f.Id)) continue;

                OutlinerFolderData fc = new OutlinerFolderData();
                fc.Id = f.Id;
                fc.Name = f.Name;
                fc.IsExpanded = f.IsExpanded;
                copy.Folders.Add(fc);
                folderMap.Add(fc.Id, fc);
            }

            HashSet<string> visitedFolders = new HashSet<string>();
            HashSet<Guid> visitedBlocks = new HashSet<Guid>();
            CopySanitizedSubtree(source, copy, "", folderMap, activeRepGuids, visitedFolders, visitedBlocks);

            for (int i = 0; i < copy.Folders.Count; i++)
            {
                OutlinerFolderData f = copy.Folders[i];
                if (visitedFolders.Contains(f.Id)) continue;

                visitedFolders.Add(f.Id);
                copy.AddChildFolder("", f.Id);
                CopySanitizedSubtree(source, copy, f.Id, folderMap, activeRepGuids, visitedFolders, visitedBlocks);
            }

            List<OutlinerChildRef> rootList = copy.GetOrCreateChildren("");
            for (int i = 0; i < logicalEntries.Count; i++)
            {
                List<BlockBehaviour> entry = logicalEntries[i];
                if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                Guid repGuid = entry[0].Guid;
                if (repGuid == Guid.Empty || visitedBlocks.Contains(repGuid)) continue;

                visitedBlocks.Add(repGuid);
                OutlinerChildRef bRef = new OutlinerChildRef();
                bRef.IsFolder = false;
                bRef.BlockGuid = repGuid;
                if (repGuid == coreGuid)
                {
                    rootList.Insert(0, bRef);
                }
                else
                {
                    rootList.Add(bRef);
                }
            }

            OutlinerState.NormalizeCoreAtTreeFront(copy, coreGuid);

            for (int i = 0; i < source.Groups.Count; i++)
            {
                OutlinerGroupData g = source.Groups[i];
                if (g == null || g.IsVirtual || string.IsNullOrEmpty(g.Id)) continue;

                OutlinerGroupData gc = new OutlinerGroupData();
                gc.Id = g.Id;
                gc.Name = g.Name;
                gc.IsExpanded = g.IsExpanded;
                gc.IsVirtual = false;

                for (int j = 0; j < g.BlockGuids.Count; j++)
                {
                    Guid bg = g.BlockGuids[j];
                    if (activeRepGuids.Contains(bg) && !gc.BlockGuids.Contains(bg))
                    {
                        gc.BlockGuids.Add(bg);
                    }
                }
                copy.Groups.Add(gc);
            }

            return copy;
        }

        // ------------------------------------------------------------------
        // ロード時リコンサイル（8 ステップ＋トップダウン最小破壊）
        // ------------------------------------------------------------------

        private static OutlinerMachineData ReconcileWithMachine(
            OutlinerMachineData loaded,
            Machine machine,
            string machineName,
            Guid coreGuid)
        {
            List<List<BlockBehaviour>> logicalEntries = BlockSelectionHelper.BuildLogicalEntries(machine.BuildingBlocks);
            Dictionary<Guid, int> bsgIndexByGuid = new Dictionary<Guid, int>();
            HashSet<Guid> activeRepGuids = new HashSet<Guid>();

            for (int i = 0; i < logicalEntries.Count; i++)
            {
                List<BlockBehaviour> entry = logicalEntries[i];
                if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                Guid repGuid = entry[0].Guid;
                if (repGuid != Guid.Empty && !bsgIndexByGuid.ContainsKey(repGuid))
                {
                    bsgIndexByGuid.Add(repGuid, i);
                    activeRepGuids.Add(repGuid);
                }
            }

            int recordedBlocks = 0;
            int matchedBlocks = 0;
            CountRecordedMatches(loaded, activeRepGuids, out recordedBlocks, out matchedBlocks);
            if (recordedBlocks > 0 && matchedBlocks == 0)
            {
                ModConsole.Log("Outliner : 一致するブロック Guid が 0 件のため、別機体として初期化します。");
                OutlinerMachineData fallback = new OutlinerMachineData();
                fallback.MachineName = machineName;
                fallback.CoreGuid = coreGuid;
                return fallback;
            }

            OutlinerMachineData clean = new OutlinerMachineData();
            clean.Version = loaded.Version;
            clean.MachineName = machineName;
            clean.CoreGuid = coreGuid;

            Dictionary<string, OutlinerFolderData> folderMap = new Dictionary<string, OutlinerFolderData>();
            for (int i = 0; i < loaded.Folders.Count; i++)
            {
                OutlinerFolderData f = loaded.Folders[i];
                if (f == null || string.IsNullOrEmpty(f.Id) || folderMap.ContainsKey(f.Id)) continue;

                OutlinerFolderData fc = new OutlinerFolderData();
                fc.Id = f.Id;
                fc.Name = string.IsNullOrEmpty(f.Name) ? "Folder" : f.Name;
                fc.IsExpanded = f.IsExpanded;
                clean.Folders.Add(fc);
                folderMap.Add(fc.Id, fc);
            }

            HashSet<string> visitedFolders = new HashSet<string>();
            HashSet<Guid> visitedBlocks = new HashSet<Guid>();
            CopySanitizedSubtree(loaded, clean, "", folderMap, activeRepGuids, visitedFolders, visitedBlocks);

            for (int i = 0; i < clean.Folders.Count; i++)
            {
                OutlinerFolderData f = clean.Folders[i];
                if (visitedFolders.Contains(f.Id)) continue;

                visitedFolders.Add(f.Id);
                clean.AddChildFolder("", f.Id);
                CopySanitizedSubtree(loaded, clean, f.Id, folderMap, activeRepGuids, visitedFolders, visitedBlocks);
            }

            for (int i = 0; i < logicalEntries.Count; i++)
            {
                List<BlockBehaviour> entry = logicalEntries[i];
                if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                Guid repGuid = entry[0].Guid;
                if (repGuid == Guid.Empty || visitedBlocks.Contains(repGuid)) continue;

                visitedBlocks.Add(repGuid);
                clean.AddChildBlock("", repGuid);
            }
            OutlinerState.NormalizeCoreAtTreeFront(clean, coreGuid);

            ResolveDiscontinuitiesTopDown(clean, "", bsgIndexByGuid, 0);
            SortAllChildrenByBsgOrder(clean, bsgIndexByGuid, coreGuid);
            OutlinerState.NormalizeCoreAtTreeFront(clean, coreGuid);

            for (int i = 0; i < loaded.Groups.Count; i++)
            {
                OutlinerGroupData g = loaded.Groups[i];
                if (g == null || g.IsVirtual || string.IsNullOrEmpty(g.Id)) continue;

                OutlinerGroupData gc = new OutlinerGroupData();
                gc.Id = g.Id;
                gc.Name = string.IsNullOrEmpty(g.Name) ? "Group" : g.Name;
                gc.IsExpanded = g.IsExpanded;
                gc.IsVirtual = false;

                for (int j = 0; j < g.BlockGuids.Count; j++)
                {
                    Guid bg = g.BlockGuids[j];
                    if (activeRepGuids.Contains(bg) && !gc.BlockGuids.Contains(bg))
                    {
                        gc.BlockGuids.Add(bg);
                    }
                }
                clean.Groups.Add(gc);
            }

            return clean;
        }

        private static void ResolveDiscontinuitiesTopDown(
            OutlinerMachineData data,
            string parentId,
            Dictionary<Guid, int> bsgIndexByGuid,
            int depthGuard)
        {
            if (depthGuard > 128) return;

            List<OutlinerChildRef> children;
            if (!data.ChildrenByParent.TryGetValue(parentId, out children) || children == null)
            {
                return;
            }

            for (int i = 0; i < children.Count; i++)
            {
                OutlinerChildRef item = children[i];
                if (item == null || !item.IsFolder || string.IsNullOrEmpty(item.FolderId)) continue;

                string folderId = item.FolderId;
                List<int> indices = new List<int>();
                CollectDescendantBsgIndices(data, folderId, bsgIndexByGuid, indices, 0);

                if (indices.Count >= 2)
                {
                    indices.Sort();
                    HashSet<int> keepSet = SelectLargestContiguousRun(indices);
                    if (keepSet != null && keepSet.Count < indices.Count)
                    {
                        List<OutlinerChildRef> promoted = new List<OutlinerChildRef>();
                        ExtractEvictedChildren(data, folderId, keepSet, bsgIndexByGuid, promoted, 0);
                        for (int p = 0; p < promoted.Count; p++)
                        {
                            children.Add(promoted[p]);
                        }
                    }
                }

                ResolveDiscontinuitiesTopDown(data, folderId, bsgIndexByGuid, depthGuard + 1);
            }
        }

        private static HashSet<int> SelectLargestContiguousRun(List<int> sortedIndices)
        {
            if (sortedIndices == null || sortedIndices.Count == 0) return null;

            int bestStart = 0;
            int bestLen = 1;
            int curStart = 0;
            int curLen = 1;

            for (int i = 1; i < sortedIndices.Count; i++)
            {
                if (sortedIndices[i] == sortedIndices[i - 1] + 1)
                {
                    curLen++;
                }
                else
                {
                    if (curLen > bestLen)
                    {
                        bestStart = curStart;
                        bestLen = curLen;
                    }
                    curStart = i;
                    curLen = 1;
                }
            }

            if (curLen > bestLen)
            {
                bestStart = curStart;
                bestLen = curLen;
            }

            if (bestLen == sortedIndices.Count) return null;

            HashSet<int> keep = new HashSet<int>();
            for (int i = bestStart; i < bestStart + bestLen; i++)
            {
                keep.Add(sortedIndices[i]);
            }
            return keep;
        }

        private static void ExtractEvictedChildren(
            OutlinerMachineData data,
            string folderId,
            HashSet<int> keepSet,
            Dictionary<Guid, int> bsgIndexByGuid,
            List<OutlinerChildRef> promoted,
            int depthGuard)
        {
            if (depthGuard > 128) return;

            List<OutlinerChildRef> list;
            if (!data.ChildrenByParent.TryGetValue(folderId, out list) || list == null)
            {
                return;
            }

            int i = 0;
            while (i < list.Count)
            {
                OutlinerChildRef child = list[i];
                if (child == null)
                {
                    list.RemoveAt(i);
                    continue;
                }

                if (!child.IsFolder)
                {
                    int idx;
                    if (!bsgIndexByGuid.TryGetValue(child.BlockGuid, out idx) || !keepSet.Contains(idx))
                    {
                        list.RemoveAt(i);
                        promoted.Add(child);
                        continue;
                    }
                    i++;
                }
                else
                {
                    List<int> subIndices = new List<int>();
                    CollectDescendantBsgIndices(data, child.FolderId, bsgIndexByGuid, subIndices, 0);

                    if (subIndices.Count == 0)
                    {
                        i++;
                        continue;
                    }

                    int inKeepCount = 0;
                    for (int k = 0; k < subIndices.Count; k++)
                    {
                        if (keepSet.Contains(subIndices[k]))
                        {
                            inKeepCount++;
                        }
                    }

                    if (inKeepCount == subIndices.Count)
                    {
                        i++;
                    }
                    else if (inKeepCount == 0)
                    {
                        list.RemoveAt(i);
                        promoted.Add(child);
                    }
                    else
                    {
                        ExtractEvictedChildren(data, child.FolderId, keepSet, bsgIndexByGuid, promoted, depthGuard + 1);
                        i++;
                    }
                }
            }
        }

        private static void SortAllChildrenByBsgOrder(
            OutlinerMachineData data,
            Dictionary<Guid, int> bsgIndexByGuid,
            Guid coreGuid)
        {
            List<string> parentKeys = new List<string>(data.ChildrenByParent.Keys);
            for (int k = 0; k < parentKeys.Count; k++)
            {
                string parentId = parentKeys[k];
                List<OutlinerChildRef> list = data.ChildrenByParent[parentId];
                if (list == null || list.Count <= 1) continue;

                List<SortableChildEntry> nonEmpty = new List<SortableChildEntry>();
                List<EmptySlotEntry> emptySlots = new List<EmptySlotEntry>();

                for (int i = 0; i < list.Count; i++)
                {
                    OutlinerChildRef child = list[i];
                    if (child == null) continue;

                    int minIdx;
                    if (TryGetChildMinBsgIndex(data, child, bsgIndexByGuid, out minIdx))
                    {
                        SortableChildEntry se = new SortableChildEntry();
                        se.MinBsgIndex = minIdx;
                        se.OriginalIndex = i;
                        se.Child = child;
                        nonEmpty.Add(se);
                    }
                    else
                    {
                        EmptySlotEntry es = new EmptySlotEntry();
                        es.OriginalIndex = i;
                        es.Child = child;
                        emptySlots.Add(es);
                    }
                }

                for (int i = 1; i < nonEmpty.Count; i++)
                {
                    SortableChildEntry key = nonEmpty[i];
                    int j = i - 1;
                    while (j >= 0 && nonEmpty[j].MinBsgIndex > key.MinBsgIndex)
                    {
                        nonEmpty[j + 1] = nonEmpty[j];
                        j--;
                    }
                    nonEmpty[j + 1] = key;
                }

                List<OutlinerChildRef> sorted = new List<OutlinerChildRef>(list.Count);
                for (int i = 0; i < nonEmpty.Count; i++)
                {
                    sorted.Add(nonEmpty[i].Child);
                }

                bool hasCoreAtRootTop = (parentId == "" && coreGuid != Guid.Empty &&
                    sorted.Count > 0 && !sorted[0].IsFolder && sorted[0].BlockGuid == coreGuid);

                for (int i = 0; i < emptySlots.Count; i++)
                {
                    int insertPos = emptySlots[i].OriginalIndex;
                    if (hasCoreAtRootTop && insertPos < 1) insertPos = 1;
                    if (insertPos > sorted.Count) insertPos = sorted.Count;
                    sorted.Insert(insertPos, emptySlots[i].Child);
                }

                data.ChildrenByParent[parentId] = sorted;
            }
        }

        private static bool TryGetChildMinBsgIndex(
            OutlinerMachineData data,
            OutlinerChildRef child,
            Dictionary<Guid, int> bsgIndexByGuid,
            out int minIndex)
        {
            minIndex = int.MaxValue;
            if (child == null) return false;

            if (!child.IsFolder)
            {
                return bsgIndexByGuid.TryGetValue(child.BlockGuid, out minIndex);
            }

            List<int> indices = new List<int>();
            CollectDescendantBsgIndices(data, child.FolderId, bsgIndexByGuid, indices, 0);
            if (indices.Count == 0) return false;

            int min = indices[0];
            for (int i = 1; i < indices.Count; i++)
            {
                if (indices[i] < min) min = indices[i];
            }
            minIndex = min;
            return true;
        }

        private static void CollectDescendantBsgIndices(
            OutlinerMachineData data,
            string folderId,
            Dictionary<Guid, int> bsgIndexByGuid,
            List<int> destination,
            int depthGuard)
        {
            if (depthGuard > 128) return;

            List<OutlinerChildRef> list;
            if (!data.ChildrenByParent.TryGetValue(folderId, out list) || list == null)
            {
                return;
            }

            for (int i = 0; i < list.Count; i++)
            {
                OutlinerChildRef child = list[i];
                if (child == null) continue;

                if (child.IsFolder)
                {
                    CollectDescendantBsgIndices(data, child.FolderId, bsgIndexByGuid, destination, depthGuard + 1);
                }
                else
                {
                    int idx;
                    if (bsgIndexByGuid.TryGetValue(child.BlockGuid, out idx))
                    {
                        destination.Add(idx);
                    }
                }
            }
        }

        private static void CopySanitizedSubtree(
            OutlinerMachineData source,
            OutlinerMachineData dest,
            string parentId,
            Dictionary<string, OutlinerFolderData> validFolders,
            HashSet<Guid> activeRepGuids,
            HashSet<string> visitedFolders,
            HashSet<Guid> visitedBlocks)
        {
            List<OutlinerChildRef> srcList;
            if (!source.ChildrenByParent.TryGetValue(parentId, out srcList) || srcList == null)
            {
                return;
            }

            for (int i = 0; i < srcList.Count; i++)
            {
                OutlinerChildRef item = srcList[i];
                if (item == null) continue;

                if (item.IsFolder)
                {
                    if (string.IsNullOrEmpty(item.FolderId)) continue;
                    if (!validFolders.ContainsKey(item.FolderId)) continue;
                    if (visitedFolders.Contains(item.FolderId)) continue;

                    visitedFolders.Add(item.FolderId);
                    dest.AddChildFolder(parentId, item.FolderId);
                    CopySanitizedSubtree(source, dest, item.FolderId, validFolders, activeRepGuids, visitedFolders, visitedBlocks);
                }
                else
                {
                    if (item.BlockGuid == Guid.Empty) continue;
                    if (!activeRepGuids.Contains(item.BlockGuid)) continue;
                    if (visitedBlocks.Contains(item.BlockGuid)) continue;

                    visitedBlocks.Add(item.BlockGuid);
                    dest.AddChildBlock(parentId, item.BlockGuid);
                }
            }
        }

        private static void EnsureCoreAtRootTop(OutlinerMachineData data, Guid coreGuid)
        {
            if (data == null || coreGuid == Guid.Empty) return;

            foreach (KeyValuePair<string, List<OutlinerChildRef>> pair in data.ChildrenByParent)
            {
                List<OutlinerChildRef> list = pair.Value;
                if (list == null) continue;

                for (int i = list.Count - 1; i >= 0; i--)
                {
                    OutlinerChildRef item = list[i];
                    if (item != null && !item.IsFolder && item.BlockGuid == coreGuid)
                    {
                        list.RemoveAt(i);
                    }
                }
            }

            OutlinerChildRef coreRef = new OutlinerChildRef();
            coreRef.IsFolder = false;
            coreRef.BlockGuid = coreGuid;
            data.GetOrCreateChildren("").Insert(0, coreRef);
        }

        private static void CountRecordedMatches(
            OutlinerMachineData data,
            HashSet<Guid> activeRepGuids,
            out int recordedBlocks,
            out int matchedBlocks)
        {
            recordedBlocks = 0;
            matchedBlocks = 0;
            if (data == null) return;

            HashSet<Guid> seen = new HashSet<Guid>();
            foreach (KeyValuePair<string, List<OutlinerChildRef>> pair in data.ChildrenByParent)
            {
                List<OutlinerChildRef> list = pair.Value;
                if (list == null) continue;

                for (int i = 0; i < list.Count; i++)
                {
                    OutlinerChildRef item = list[i];
                    if (item == null || item.IsFolder || item.BlockGuid == Guid.Empty) continue;
                    if (!seen.Add(item.BlockGuid)) continue;

                    recordedBlocks++;
                    if (activeRepGuids.Contains(item.BlockGuid)) matchedBlocks++;
                }
            }

            for (int i = 0; i < data.Groups.Count; i++)
            {
                OutlinerGroupData g = data.Groups[i];
                if (g == null || g.IsVirtual) continue;

                for (int j = 0; j < g.BlockGuids.Count; j++)
                {
                    Guid bg = g.BlockGuids[j];
                    if (bg == Guid.Empty || !seen.Add(bg)) continue;

                    recordedBlocks++;
                    if (activeRepGuids.Contains(bg)) matchedBlocks++;
                }
            }
        }

        private static Guid FindPrimaryCoreGuid(List<BlockBehaviour> blocks)
        {
            if (blocks == null) return Guid.Empty;

            for (int i = 0; i < blocks.Count; i++)
            {
                BlockBehaviour bb = blocks[i];
                if (bb != null && bb.BlockID == 0 && bb.Guid != Guid.Empty)
                {
                    return bb.Guid;
                }
            }
            return Guid.Empty;
        }

        private static string BuildFileName(string machineName, Guid coreGuid)
        {
            return SanitizeFileName(machineName) + "_" + coreGuid.ToString("N") + FILE_EXTENSION;
        }

        private static string SanitizeFileName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "Untitled";

            string invalidChars = "\\/:*?\"<>|";
            StringBuilder sb = new StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                sb.Append(invalidChars.IndexOf(c) >= 0 ? '_' : c);
            }

            string result = sb.ToString().Trim();
            return string.IsNullOrEmpty(result) ? "Untitled" : result;
        }
    }
}