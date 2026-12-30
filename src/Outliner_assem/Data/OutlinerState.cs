using System;
using System.Collections.Generic;

namespace OutlinerSpace
{
    public class ResolvedGroupEntry
    {
        public OutlinerGroupData Group;
        public List<List<BlockBehaviour>> MemberEntries = new List<List<BlockBehaviour>>();
        public List<int> PlacementIndices = new List<int>();
    }

    public class ResolvedHierarchyRow
    {
        public bool IsFolder;
        public int Depth;
        public string ParentFolderId;
        public int IndexInParent;
        public bool ContainsCoreBlock;
        public OutlinerFolderData Folder;
        public List<BlockBehaviour> BlockEntry;
        public int PlacementIndex;
        public List<List<BlockBehaviour>> DescendantEntries = new List<List<BlockBehaviour>>();
    }

    public static class OutlinerState
    {
        public const string UNGROUPED_GROUP_ID = "__ungrouped__";
        public const string UNGROUPED_GROUP_NAME = "ungrouped";

        private static OutlinerMachineData currentData = new OutlinerMachineData();
        private static int dataVersion = 1;

        private static readonly OutlinerGroupData ungroupedGroup = CreateUngroupedGroup();

        public static OutlinerMachineData CurrentData
        {
            get
            {
                if (currentData == null)
                {
                    currentData = new OutlinerMachineData();
                }
                return currentData;
            }
        }

        public static int DataVersion
        {
            get { return dataVersion; }
        }

        public static void SetCurrentData(OutlinerMachineData data)
        {
            currentData = (data != null) ? data : new OutlinerMachineData();
            MarkDirty();
        }

        public static void MarkDirty()
        {
            dataVersion++;
        }

        // ------------------------------------------------------------------
        // コアブロック先頭正規化（フォルダ格納を許可しつつ物理先頭を維持）
        // ------------------------------------------------------------------

        public static Guid FindPrimaryCoreGuid(List<List<BlockBehaviour>> logicalEntries)
        {
            if (logicalEntries == null) return Guid.Empty;

            for (int i = 0; i < logicalEntries.Count; i++)
            {
                List<BlockBehaviour> entry = logicalEntries[i];
                if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                if (entry[0].BlockID == 0 && entry[0].Guid != Guid.Empty)
                {
                    return entry[0].Guid;
                }
            }
            return Guid.Empty;
        }

        /// <summary>
        /// コアブロックを所属フォルダ（またはルート）の先頭に置き、
        /// その親フォルダの祖先チェーンもルートまで各階層の先頭に揃える。
        /// これにより BuildingBlocks[0] を動かさずにコアブロックを任意の階層フォルダへ入れられる。
        /// </summary>
        public static void NormalizeCoreAtTreeFront(OutlinerMachineData data, Guid coreGuid)
        {
            if (data == null || coreGuid == Guid.Empty) return;

            string coreParentId = null;
            foreach (KeyValuePair<string, List<OutlinerChildRef>> pair in data.ChildrenByParent)
            {
                List<OutlinerChildRef> list = pair.Value;
                if (list == null) continue;

                for (int i = list.Count - 1; i >= 0; i--)
                {
                    OutlinerChildRef item = list[i];
                    if (item != null && !item.IsFolder && item.BlockGuid == coreGuid)
                    {
                        if (coreParentId == null)
                        {
                            coreParentId = pair.Key;
                        }
                        list.RemoveAt(i);
                    }
                }
            }

            if (string.IsNullOrEmpty(coreParentId) || !HasFolderInData(data, coreParentId))
            {
                coreParentId = "";
            }

            OutlinerChildRef coreRef = new OutlinerChildRef();
            coreRef.IsFolder = false;
            coreRef.BlockGuid = coreGuid;
            data.GetOrCreateChildren(coreParentId).Insert(0, coreRef);

            string currentFolder = coreParentId;
            HashSet<string> visited = new HashSet<string>();
            int guard = 0;

            while (!string.IsNullOrEmpty(currentFolder) && guard < 128)
            {
                guard++;
                if (!visited.Add(currentFolder)) break;

                string foundParent = null;
                OutlinerChildRef foundRef = null;

                foreach (KeyValuePair<string, List<OutlinerChildRef>> pair in data.ChildrenByParent)
                {
                    List<OutlinerChildRef> list = pair.Value;
                    if (list == null) continue;

                    for (int i = list.Count - 1; i >= 0; i--)
                    {
                        OutlinerChildRef item = list[i];
                        if (item != null && item.IsFolder && item.FolderId == currentFolder)
                        {
                            if (foundParent == null)
                            {
                                foundParent = pair.Key;
                                foundRef = item;
                            }
                            list.RemoveAt(i);
                        }
                    }
                }

                if (foundParent == null)
                {
                    foundParent = "";
                    foundRef = new OutlinerChildRef();
                    foundRef.IsFolder = true;
                    foundRef.FolderId = currentFolder;
                }

                data.GetOrCreateChildren(foundParent).Insert(0, foundRef);
                currentFolder = foundParent;
            }
        }

        private static bool HasFolderInData(OutlinerMachineData data, string folderId)
        {
            if (data == null || string.IsNullOrEmpty(folderId)) return false;

            List<OutlinerFolderData> folders = data.Folders;
            for (int i = 0; i < folders.Count; i++)
            {
                OutlinerFolderData f = folders[i];
                if (f != null && f.Id == folderId)
                {
                    return true;
                }
            }
            return false;
        }

        // ------------------------------------------------------------------
        // 階層フォルダ操作・ドラッグ移動
        // ------------------------------------------------------------------

        public static OutlinerFolderData FindFolderById(string folderId)
        {
            if (string.IsNullOrEmpty(folderId)) return null;

            List<OutlinerFolderData> folders = CurrentData.Folders;
            for (int i = 0; i < folders.Count; i++)
            {
                OutlinerFolderData f = folders[i];
                if (f != null && f.Id == folderId)
                {
                    return f;
                }
            }
            return null;
        }

        public static OutlinerFolderData CreateFolder(
            string parentFolderId,
            List<Guid> memberGuids,
            List<BlockBehaviour> allBlocks)
        {
            List<List<BlockBehaviour>> logicalEntries = BlockSelectionHelper.BuildLogicalEntries(allBlocks);
            Guid primaryCoreGuid = FindPrimaryCoreGuid(logicalEntries);
            EnsureHierarchySynced(logicalEntries);

            OutlinerFolderData folder = new OutlinerFolderData();
            folder.Id = "folder_" + Guid.NewGuid().ToString("N");
            folder.Name = GenerateNextFolderName();
            folder.IsExpanded = true;
            CurrentData.Folders.Add(folder);

            OutlinerFolderData explicitParent = FindFolderById(parentFolderId);
            if (explicitParent != null)
            {
                explicitParent.IsExpanded = true;
                CurrentData.AddChildFolder(explicitParent.Id, folder.Id);
                NormalizeCoreAtTreeFront(CurrentData, primaryCoreGuid);
                MarkDirty();
                return folder;
            }

            List<Guid> movableGuids = new List<Guid>();
            if (memberGuids != null)
            {
                for (int i = 0; i < memberGuids.Count; i++)
                {
                    Guid g = memberGuids[i];
                    if (g != Guid.Empty && !movableGuids.Contains(g))
                    {
                        movableGuids.Add(g);
                    }
                }
            }

            if (movableGuids.Count == 0)
            {
                CurrentData.AddChildFolder("", folder.Id);
                NormalizeCoreAtTreeFront(CurrentData, primaryCoreGuid);
                MarkDirty();
                return folder;
            }

            string insertParentId;
            int insertIndex;
            if (!TryFindBlockLocation(movableGuids[0], out insertParentId, out insertIndex))
            {
                insertParentId = "";
                insertIndex = CurrentData.GetOrCreateChildren("").Count;
            }

            HashSet<Guid> movableSet = new HashSet<Guid>(movableGuids);
            foreach (KeyValuePair<string, List<OutlinerChildRef>> pair in CurrentData.ChildrenByParent)
            {
                List<OutlinerChildRef> list = pair.Value;
                if (list == null) continue;

                for (int i = list.Count - 1; i >= 0; i--)
                {
                    OutlinerChildRef item = list[i];
                    if (item == null || item.IsFolder) continue;

                    if (movableSet.Contains(item.BlockGuid))
                    {
                        list.RemoveAt(i);
                        if (pair.Key == insertParentId && i < insertIndex)
                        {
                            insertIndex--;
                        }
                    }
                }
            }

            List<OutlinerChildRef> targetParentList = CurrentData.GetOrCreateChildren(insertParentId);
            if (insertIndex < 0) insertIndex = 0;
            if (insertIndex > targetParentList.Count) insertIndex = targetParentList.Count;

            OutlinerChildRef folderRef = new OutlinerChildRef();
            folderRef.IsFolder = true;
            folderRef.FolderId = folder.Id;
            targetParentList.Insert(insertIndex, folderRef);

            for (int i = 0; i < movableGuids.Count; i++)
            {
                CurrentData.AddChildBlock(folder.Id, movableGuids[i]);
            }

            NormalizeCoreAtTreeFront(CurrentData, primaryCoreGuid);
            MarkDirty();
            return folder;
        }

        public static int DeleteFolders(List<string> folderIds)
        {
            if (folderIds == null || folderIds.Count == 0) return 0;

            int removed = 0;
            for (int i = 0; i < folderIds.Count; i++)
            {
                if (DeleteFolderInternal(folderIds[i]))
                {
                    removed++;
                }
            }

            if (removed > 0)
            {
                MarkDirty();
            }
            return removed;
        }

        public static bool RenameFolder(string folderId, string newName)
        {
            OutlinerFolderData folder = FindFolderById(folderId);
            if (folder == null) return false;

            string cleaned = (newName != null)
                ? newName.Replace("\r", "").Replace("\n", "").Trim()
                : "";
            if (string.IsNullOrEmpty(cleaned)) return false;

            if (folder.Name == cleaned) return true;

            folder.Name = cleaned;
            MarkDirty();
            return true;
        }

        public static bool CanDropIntoHierarchyParent(HashSet<string> movingFolderIds, string targetParentId)
        {
            if (string.IsNullOrEmpty(targetParentId)) return true;
            if (movingFolderIds == null || movingFolderIds.Count == 0) return true;
            if (movingFolderIds.Contains(targetParentId)) return false;

            Dictionary<string, string> parentByFolder;
            Dictionary<Guid, string> parentByBlock;
            BuildParentMaps(out parentByFolder, out parentByBlock);

            return !HasAncestorInSet(targetParentId, movingFolderIds, parentByFolder);
        }

        public static List<OutlinerChildRef> FilterEffectiveHierarchyMoves(
            List<OutlinerChildRef> rawItems,
            List<BlockBehaviour> allBlocks)
        {
            List<OutlinerChildRef> result = new List<OutlinerChildRef>();
            if (rawItems == null || rawItems.Count == 0) return result;

            Dictionary<string, string> parentByFolder;
            Dictionary<Guid, string> parentByBlock;
            BuildParentMaps(out parentByFolder, out parentByBlock);

            HashSet<string> movingFolderIds = new HashSet<string>();
            for (int i = 0; i < rawItems.Count; i++)
            {
                OutlinerChildRef item = rawItems[i];
                if (item != null && item.IsFolder && !string.IsNullOrEmpty(item.FolderId))
                {
                    if (FindFolderById(item.FolderId) != null)
                    {
                        movingFolderIds.Add(item.FolderId);
                    }
                }
            }

            HashSet<string> addedFolders = new HashSet<string>();
            HashSet<Guid> addedBlocks = new HashSet<Guid>();

            for (int i = 0; i < rawItems.Count; i++)
            {
                OutlinerChildRef item = rawItems[i];
                if (item == null) continue;

                if (item.IsFolder)
                {
                    string fid = item.FolderId;
                    if (string.IsNullOrEmpty(fid) || !movingFolderIds.Contains(fid) || addedFolders.Contains(fid))
                    {
                        continue;
                    }

                    string parentId;
                    if (parentByFolder.TryGetValue(fid, out parentId) &&
                        !string.IsNullOrEmpty(parentId) &&
                        (movingFolderIds.Contains(parentId) || HasAncestorInSet(parentId, movingFolderIds, parentByFolder)))
                    {
                        continue;
                    }

                    addedFolders.Add(fid);
                    OutlinerChildRef copy = new OutlinerChildRef();
                    copy.IsFolder = true;
                    copy.FolderId = fid;
                    result.Add(copy);
                }
                else
                {
                    Guid guid = item.BlockGuid;
                    if (guid == Guid.Empty || addedBlocks.Contains(guid))
                    {
                        continue;
                    }

                    string parentId;
                    if (parentByBlock.TryGetValue(guid, out parentId) &&
                        !string.IsNullOrEmpty(parentId) &&
                        (movingFolderIds.Contains(parentId) || HasAncestorInSet(parentId, movingFolderIds, parentByFolder)))
                    {
                        continue;
                    }

                    addedBlocks.Add(guid);
                    OutlinerChildRef copy = new OutlinerChildRef();
                    copy.IsFolder = false;
                    copy.BlockGuid = guid;
                    result.Add(copy);
                }
            }

            return result;
        }

        public static bool MoveHierarchyItems(
            List<OutlinerChildRef> rawItems,
            string targetParentId,
            int targetIndex,
            bool expandTargetFolder,
            List<BlockBehaviour> allBlocks)
        {
            if (rawItems == null || rawItems.Count == 0) return false;
            if (targetParentId == null) targetParentId = "";

            List<List<BlockBehaviour>> logicalEntries = BlockSelectionHelper.BuildLogicalEntries(allBlocks);
            Guid primaryCoreGuid = FindPrimaryCoreGuid(logicalEntries);
            EnsureHierarchySynced(logicalEntries);

            List<OutlinerChildRef> effectiveMoves = FilterEffectiveHierarchyMoves(rawItems, allBlocks);
            if (effectiveMoves.Count == 0) return false;

            HashSet<string> movingFolders = new HashSet<string>();
            HashSet<Guid> movingBlocks = new HashSet<Guid>();
            for (int i = 0; i < effectiveMoves.Count; i++)
            {
                if (effectiveMoves[i].IsFolder)
                {
                    movingFolders.Add(effectiveMoves[i].FolderId);
                }
                else
                {
                    movingBlocks.Add(effectiveMoves[i].BlockGuid);
                }
            }

            if (!string.IsNullOrEmpty(targetParentId))
            {
                if (FindFolderById(targetParentId) == null) return false;
                if (!CanDropIntoHierarchyParent(movingFolders, targetParentId)) return false;
            }

            List<OutlinerChildRef> targetList = CurrentData.GetOrCreateChildren(targetParentId);
            int insertIndex = targetIndex;
            if (insertIndex < 0 || insertIndex > targetList.Count)
            {
                insertIndex = targetList.Count;
            }

            foreach (KeyValuePair<string, List<OutlinerChildRef>> pair in CurrentData.ChildrenByParent)
            {
                List<OutlinerChildRef> list = pair.Value;
                if (list == null) continue;

                for (int i = list.Count - 1; i >= 0; i--)
                {
                    OutlinerChildRef item = list[i];
                    if (item == null) continue;

                    bool match = item.IsFolder
                        ? movingFolders.Contains(item.FolderId)
                        : movingBlocks.Contains(item.BlockGuid);

                    if (!match) continue;

                    list.RemoveAt(i);
                    if (pair.Key == targetParentId && i < insertIndex)
                    {
                        insertIndex--;
                    }
                }
            }

            if (insertIndex < 0) insertIndex = 0;
            if (insertIndex > targetList.Count) insertIndex = targetList.Count;

            for (int i = 0; i < effectiveMoves.Count; i++)
            {
                targetList.Insert(insertIndex + i, effectiveMoves[i]);
            }

            if (expandTargetFolder && !string.IsNullOrEmpty(targetParentId))
            {
                OutlinerFolderData targetFolder = FindFolderById(targetParentId);
                if (targetFolder != null)
                {
                    targetFolder.IsExpanded = true;
                }
            }

            // コアブロックをフォルダに入れたまま物理先頭（Index 0）を維持する
            NormalizeCoreAtTreeFront(CurrentData, primaryCoreGuid);

            MarkDirty();
            return true;
        }

        public static List<ResolvedHierarchyRow> BuildResolvedHierarchy(List<BlockBehaviour> allBlocks)
        {
            List<ResolvedHierarchyRow> rows = new List<ResolvedHierarchyRow>();
            List<List<BlockBehaviour>> logicalEntries = BlockSelectionHelper.BuildLogicalEntries(allBlocks);
            Guid primaryCoreGuid = FindPrimaryCoreGuid(logicalEntries);

            Dictionary<Guid, List<BlockBehaviour>> entryByGuid = new Dictionary<Guid, List<BlockBehaviour>>();
            Dictionary<Guid, int> placementByGuid = new Dictionary<Guid, int>();

            for (int i = 0; i < logicalEntries.Count; i++)
            {
                List<BlockBehaviour> entry = logicalEntries[i];
                if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                Guid repGuid = entry[0].Guid;
                if (!entryByGuid.ContainsKey(repGuid))
                {
                    entryByGuid.Add(repGuid, entry);
                    placementByGuid.Add(repGuid, i + 1);
                }
            }

            EnsureHierarchySynced(logicalEntries);

            Dictionary<string, OutlinerFolderData> folderMap = new Dictionary<string, OutlinerFolderData>();
            List<OutlinerFolderData> folders = CurrentData.Folders;
            for (int i = 0; i < folders.Count; i++)
            {
                OutlinerFolderData f = folders[i];
                if (f != null && !string.IsNullOrEmpty(f.Id) && !folderMap.ContainsKey(f.Id))
                {
                    folderMap.Add(f.Id, f);
                }
            }

            HashSet<string> visitedFolders = new HashSet<string>();
            HashSet<Guid> visitedBlocks = new HashSet<Guid>();
            List<List<BlockBehaviour>> rootSink = new List<List<BlockBehaviour>>();

            CollectHierarchyRows(
                "",
                0,
                true,
                primaryCoreGuid,
                folderMap,
                entryByGuid,
                placementByGuid,
                visitedFolders,
                visitedBlocks,
                rows,
                rootSink
            );

            return rows;
        }

        public static List<List<BlockBehaviour>> BuildFlattenedHierarchyEntries(List<BlockBehaviour> allBlocks)
        {
            List<List<BlockBehaviour>> result = new List<List<BlockBehaviour>>();
            List<List<BlockBehaviour>> logicalEntries = BlockSelectionHelper.BuildLogicalEntries(allBlocks);

            Dictionary<Guid, List<BlockBehaviour>> entryByGuid = new Dictionary<Guid, List<BlockBehaviour>>();
            for (int i = 0; i < logicalEntries.Count; i++)
            {
                List<BlockBehaviour> entry = logicalEntries[i];
                if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                Guid repGuid = entry[0].Guid;
                if (!entryByGuid.ContainsKey(repGuid))
                {
                    entryByGuid.Add(repGuid, entry);
                }
            }

            EnsureHierarchySynced(logicalEntries);

            Dictionary<string, OutlinerFolderData> folderMap = new Dictionary<string, OutlinerFolderData>();
            List<OutlinerFolderData> folders = CurrentData.Folders;
            for (int i = 0; i < folders.Count; i++)
            {
                OutlinerFolderData f = folders[i];
                if (f != null && !string.IsNullOrEmpty(f.Id) && !folderMap.ContainsKey(f.Id))
                {
                    folderMap.Add(f.Id, f);
                }
            }

            HashSet<string> visitedFolders = new HashSet<string>();
            HashSet<Guid> visitedBlocks = new HashSet<Guid>();

            CollectFlattenedEntries("", folderMap, entryByGuid, visitedFolders, visitedBlocks, result);

            for (int i = 0; i < logicalEntries.Count; i++)
            {
                List<BlockBehaviour> entry = logicalEntries[i];
                if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                Guid repGuid = entry[0].Guid;
                if (repGuid != Guid.Empty && visitedBlocks.Contains(repGuid)) continue;

                if (repGuid != Guid.Empty) visitedBlocks.Add(repGuid);
                result.Add(entry);
            }

            return result;
        }

        private static void CollectFlattenedEntries(
            string parentId,
            Dictionary<string, OutlinerFolderData> folderMap,
            Dictionary<Guid, List<BlockBehaviour>> entryByGuid,
            HashSet<string> visitedFolders,
            HashSet<Guid> visitedBlocks,
            List<List<BlockBehaviour>> destination)
        {
            List<OutlinerChildRef> children;
            if (!CurrentData.ChildrenByParent.TryGetValue(parentId, out children) || children == null)
            {
                return;
            }

            for (int i = 0; i < children.Count; i++)
            {
                OutlinerChildRef item = children[i];
                if (item == null) continue;

                if (item.IsFolder)
                {
                    if (string.IsNullOrEmpty(item.FolderId) || visitedFolders.Contains(item.FolderId))
                    {
                        continue;
                    }
                    if (!folderMap.ContainsKey(item.FolderId))
                    {
                        continue;
                    }

                    visitedFolders.Add(item.FolderId);
                    CollectFlattenedEntries(item.FolderId, folderMap, entryByGuid, visitedFolders, visitedBlocks, destination);
                }
                else
                {
                    Guid blockGuid = item.BlockGuid;
                    if (blockGuid == Guid.Empty || visitedBlocks.Contains(blockGuid))
                    {
                        continue;
                    }

                    List<BlockBehaviour> entry;
                    if (!entryByGuid.TryGetValue(blockGuid, out entry))
                    {
                        continue;
                    }

                    visitedBlocks.Add(blockGuid);
                    destination.Add(entry);
                }
            }
        }

        private static bool CollectHierarchyRows(
            string parentId,
            int depth,
            bool isVisibleBranch,
            Guid primaryCoreGuid,
            Dictionary<string, OutlinerFolderData> folderMap,
            Dictionary<Guid, List<BlockBehaviour>> entryByGuid,
            Dictionary<Guid, int> placementByGuid,
            HashSet<string> visitedFolders,
            HashSet<Guid> visitedBlocks,
            List<ResolvedHierarchyRow> rows,
            List<List<BlockBehaviour>> parentDescendants)
        {
            List<OutlinerChildRef> children;
            if (!CurrentData.ChildrenByParent.TryGetValue(parentId, out children) || children == null)
            {
                return false;
            }

            bool branchHasCore = false;

            for (int i = 0; i < children.Count; i++)
            {
                OutlinerChildRef item = children[i];
                if (item == null) continue;

                if (item.IsFolder)
                {
                    if (string.IsNullOrEmpty(item.FolderId) || visitedFolders.Contains(item.FolderId))
                    {
                        continue;
                    }

                    OutlinerFolderData folder;
                    if (!folderMap.TryGetValue(item.FolderId, out folder))
                    {
                        continue;
                    }

                    visitedFolders.Add(folder.Id);

                    ResolvedHierarchyRow folderRow = new ResolvedHierarchyRow();
                    folderRow.IsFolder = true;
                    folderRow.Depth = depth;
                    folderRow.ParentFolderId = parentId;
                    folderRow.IndexInParent = i;
                    folderRow.Folder = folder;

                    if (isVisibleBranch)
                    {
                        rows.Add(folderRow);
                    }

                    bool childHasCore = CollectHierarchyRows(
                        folder.Id,
                        depth + 1,
                        isVisibleBranch && folder.IsExpanded,
                        primaryCoreGuid,
                        folderMap,
                        entryByGuid,
                        placementByGuid,
                        visitedFolders,
                        visitedBlocks,
                        rows,
                        folderRow.DescendantEntries
                    );

                    folderRow.ContainsCoreBlock = childHasCore;
                    if (childHasCore) branchHasCore = true;

                    for (int k = 0; k < folderRow.DescendantEntries.Count; k++)
                    {
                        parentDescendants.Add(folderRow.DescendantEntries[k]);
                    }
                }
                else
                {
                    Guid blockGuid = item.BlockGuid;
                    if (blockGuid == Guid.Empty || visitedBlocks.Contains(blockGuid))
                    {
                        continue;
                    }

                    List<BlockBehaviour> entry;
                    if (!entryByGuid.TryGetValue(blockGuid, out entry))
                    {
                        continue;
                    }

                    visitedBlocks.Add(blockGuid);
                    parentDescendants.Add(entry);

                    bool isPrimaryCore = (primaryCoreGuid != Guid.Empty && blockGuid == primaryCoreGuid);
                    if (isPrimaryCore) branchHasCore = true;

                    if (isVisibleBranch)
                    {
                        ResolvedHierarchyRow blockRow = new ResolvedHierarchyRow();
                        blockRow.IsFolder = false;
                        blockRow.Depth = depth;
                        blockRow.ParentFolderId = parentId;
                        blockRow.IndexInParent = i;
                        blockRow.ContainsCoreBlock = isPrimaryCore;
                        blockRow.BlockEntry = entry;
                        blockRow.PlacementIndex = placementByGuid[blockGuid];
                        rows.Add(blockRow);
                    }
                }
            }

            return branchHasCore;
        }

        private static void BuildParentMaps(
            out Dictionary<string, string> parentByFolder,
            out Dictionary<Guid, string> parentByBlock)
        {
            parentByFolder = new Dictionary<string, string>();
            parentByBlock = new Dictionary<Guid, string>();

            foreach (KeyValuePair<string, List<OutlinerChildRef>> pair in CurrentData.ChildrenByParent)
            {
                List<OutlinerChildRef> list = pair.Value;
                if (list == null) continue;

                for (int i = 0; i < list.Count; i++)
                {
                    OutlinerChildRef item = list[i];
                    if (item == null) continue;

                    if (item.IsFolder)
                    {
                        if (!string.IsNullOrEmpty(item.FolderId) && !parentByFolder.ContainsKey(item.FolderId))
                        {
                            parentByFolder.Add(item.FolderId, pair.Key);
                        }
                    }
                    else if (item.BlockGuid != Guid.Empty && !parentByBlock.ContainsKey(item.BlockGuid))
                    {
                        parentByBlock.Add(item.BlockGuid, pair.Key);
                    }
                }
            }
        }

        private static bool HasAncestorInSet(
            string folderId,
            HashSet<string> targetSet,
            Dictionary<string, string> parentByFolder)
        {
            string current = folderId;
            int guard = 0;
            while (!string.IsNullOrEmpty(current) && guard < 128)
            {
                guard++;
                string parent;
                if (!parentByFolder.TryGetValue(current, out parent) || string.IsNullOrEmpty(parent))
                {
                    return false;
                }
                if (targetSet.Contains(parent))
                {
                    return true;
                }
                current = parent;
            }
            return false;
        }

        private static void EnsureHierarchySynced(List<List<BlockBehaviour>> logicalEntries)
        {
            HashSet<string> referencedFolders = new HashSet<string>();
            HashSet<Guid> registeredBlocks = new HashSet<Guid>();

            foreach (KeyValuePair<string, List<OutlinerChildRef>> pair in CurrentData.ChildrenByParent)
            {
                List<OutlinerChildRef> list = pair.Value;
                if (list == null) continue;

                for (int i = 0; i < list.Count; i++)
                {
                    OutlinerChildRef item = list[i];
                    if (item == null) continue;

                    if (item.IsFolder)
                    {
                        if (!string.IsNullOrEmpty(item.FolderId))
                        {
                            referencedFolders.Add(item.FolderId);
                        }
                    }
                    else if (item.BlockGuid != Guid.Empty)
                    {
                        registeredBlocks.Add(item.BlockGuid);
                    }
                }
            }

            List<OutlinerChildRef> rootChildren = CurrentData.GetOrCreateChildren("");

            Guid primaryCoreGuid = FindPrimaryCoreGuid(logicalEntries);
            for (int i = 0; i < logicalEntries.Count; i++)
            {
                List<BlockBehaviour> entry = logicalEntries[i];
                if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                Guid repGuid = entry[0].Guid;
                if (repGuid == Guid.Empty || registeredBlocks.Contains(repGuid)) continue;

                registeredBlocks.Add(repGuid);
                OutlinerChildRef blockRef = new OutlinerChildRef();
                blockRef.IsFolder = false;
                blockRef.BlockGuid = repGuid;

                if (repGuid == primaryCoreGuid)
                {
                    rootChildren.Insert(0, blockRef);
                }
                else
                {
                    rootChildren.Add(blockRef);
                }
            }

            List<OutlinerFolderData> folders = CurrentData.Folders;
            for (int i = 0; i < folders.Count; i++)
            {
                OutlinerFolderData f = folders[i];
                if (f == null || string.IsNullOrEmpty(f.Id)) continue;
                if (referencedFolders.Contains(f.Id)) continue;

                referencedFolders.Add(f.Id);
                CurrentData.AddChildFolder("", f.Id);
            }

            NormalizeCoreAtTreeFront(CurrentData, primaryCoreGuid);
        }

        private static bool DeleteFolderInternal(string folderId)
        {
            OutlinerFolderData folder = FindFolderById(folderId);
            if (folder == null) return false;

            List<OutlinerChildRef> children;
            if (CurrentData.ChildrenByParent.TryGetValue(folderId, out children))
            {
                CurrentData.ChildrenByParent.Remove(folderId);
            }
            else
            {
                children = null;
            }

            List<OutlinerChildRef> parentList = null;
            int folderIndex = -1;

            foreach (KeyValuePair<string, List<OutlinerChildRef>> pair in CurrentData.ChildrenByParent)
            {
                List<OutlinerChildRef> list = pair.Value;
                if (list == null) continue;

                for (int i = 0; i < list.Count; i++)
                {
                    OutlinerChildRef item = list[i];
                    if (item != null && item.IsFolder && item.FolderId == folderId)
                    {
                        parentList = list;
                        folderIndex = i;
                        break;
                    }
                }

                if (parentList != null) break;
            }

            if (parentList != null)
            {
                parentList.RemoveAt(folderIndex);
                if (children != null && children.Count > 0)
                {
                    for (int i = 0; i < children.Count; i++)
                    {
                        if (children[i] != null)
                        {
                            parentList.Insert(folderIndex + i, children[i]);
                        }
                    }
                }
            }
            else if (children != null && children.Count > 0)
            {
                List<OutlinerChildRef> rootChildren = CurrentData.GetOrCreateChildren("");
                for (int i = 0; i < children.Count; i++)
                {
                    if (children[i] != null)
                    {
                        rootChildren.Add(children[i]);
                    }
                }
            }

            CurrentData.Folders.Remove(folder);
            return true;
        }

        private static bool TryFindBlockLocation(Guid blockGuid, out string parentId, out int index)
        {
            foreach (KeyValuePair<string, List<OutlinerChildRef>> pair in CurrentData.ChildrenByParent)
            {
                List<OutlinerChildRef> list = pair.Value;
                if (list == null) continue;

                for (int i = 0; i < list.Count; i++)
                {
                    OutlinerChildRef item = list[i];
                    if (item != null && !item.IsFolder && item.BlockGuid == blockGuid)
                    {
                        parentId = pair.Key;
                        index = i;
                        return true;
                    }
                }
            }

            parentId = "";
            index = -1;
            return false;
        }

        private static string GenerateNextFolderName()
        {
            List<OutlinerFolderData> folders = CurrentData.Folders;
            int index = 1;
            while (true)
            {
                string candidate = "Folder " + index;
                bool exists = false;
                for (int i = 0; i < folders.Count; i++)
                {
                    OutlinerFolderData f = folders[i];
                    if (f != null && string.Equals(f.Name, candidate, StringComparison.OrdinalIgnoreCase))
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists)
                {
                    return candidate;
                }
                index++;
            }
        }

        // ------------------------------------------------------------------
        // グループ操作・ドラッグ移動
        // ------------------------------------------------------------------

        public static OutlinerGroupData FindUserGroupById(string groupId)
        {
            if (string.IsNullOrEmpty(groupId) || groupId == UNGROUPED_GROUP_ID)
            {
                return null;
            }

            List<OutlinerGroupData> groups = CurrentData.Groups;
            for (int i = 0; i < groups.Count; i++)
            {
                OutlinerGroupData g = groups[i];
                if (g != null && !g.IsVirtual && g.Id == groupId)
                {
                    return g;
                }
            }
            return null;
        }

        public static OutlinerGroupData CreateGroup(List<Guid> memberGuids)
        {
            OutlinerGroupData group = new OutlinerGroupData();
            group.Id = "group_" + Guid.NewGuid().ToString("N");
            group.Name = GenerateNextGroupName();
            group.IsExpanded = true;
            group.IsVirtual = false;

            if (memberGuids != null)
            {
                for (int i = 0; i < memberGuids.Count; i++)
                {
                    Guid g = memberGuids[i];
                    if (g != Guid.Empty && !group.BlockGuids.Contains(g))
                    {
                        group.BlockGuids.Add(g);
                    }
                }
            }

            CurrentData.Groups.Add(group);
            MarkDirty();
            return group;
        }

        public static bool DeleteGroup(string groupId)
        {
            if (string.IsNullOrEmpty(groupId) || groupId == UNGROUPED_GROUP_ID)
            {
                return false;
            }

            List<OutlinerGroupData> groups = CurrentData.Groups;
            for (int i = 0; i < groups.Count; i++)
            {
                OutlinerGroupData g = groups[i];
                if (g != null && !g.IsVirtual && g.Id == groupId)
                {
                    groups.RemoveAt(i);
                    MarkDirty();
                    return true;
                }
            }
            return false;
        }

        public static int DeleteGroups(List<string> groupIds)
        {
            if (groupIds == null || groupIds.Count == 0) return 0;

            HashSet<string> targetSet = new HashSet<string>();
            for (int i = 0; i < groupIds.Count; i++)
            {
                string id = groupIds[i];
                if (!string.IsNullOrEmpty(id) && id != UNGROUPED_GROUP_ID)
                {
                    targetSet.Add(id);
                }
            }

            if (targetSet.Count == 0) return 0;

            List<OutlinerGroupData> groups = CurrentData.Groups;
            int removed = 0;
            for (int i = groups.Count - 1; i >= 0; i--)
            {
                OutlinerGroupData g = groups[i];
                if (g != null && !g.IsVirtual && targetSet.Contains(g.Id))
                {
                    groups.RemoveAt(i);
                    removed++;
                }
            }

            if (removed > 0)
            {
                MarkDirty();
            }
            return removed;
        }

        public static bool RenameGroup(string groupId, string newName)
        {
            OutlinerGroupData group = FindUserGroupById(groupId);
            if (group == null) return false;

            string cleaned = (newName != null)
                ? newName.Replace("\r", "").Replace("\n", "").Trim()
                : "";
            if (string.IsNullOrEmpty(cleaned)) return false;

            if (group.Name == cleaned) return true;

            group.Name = cleaned;
            MarkDirty();
            return true;
        }

        public static bool ReorderUserGroups(List<string> groupIdsToMove, int targetUserGroupIndex)
        {
            if (groupIdsToMove == null || groupIdsToMove.Count == 0) return false;

            HashSet<string> moveSet = new HashSet<string>();
            for (int i = 0; i < groupIdsToMove.Count; i++)
            {
                string id = groupIdsToMove[i];
                if (!string.IsNullOrEmpty(id) && id != UNGROUPED_GROUP_ID)
                {
                    moveSet.Add(id);
                }
            }
            if (moveSet.Count == 0) return false;

            List<OutlinerGroupData> groups = CurrentData.Groups;
            List<OutlinerGroupData> moving = new List<OutlinerGroupData>();
            for (int i = 0; i < groups.Count; i++)
            {
                OutlinerGroupData g = groups[i];
                if (g != null && !g.IsVirtual && moveSet.Contains(g.Id))
                {
                    moving.Add(g);
                }
            }
            if (moving.Count == 0) return false;

            int insertIndex = targetUserGroupIndex;
            if (insertIndex < 0) insertIndex = 0;
            if (insertIndex > groups.Count) insertIndex = groups.Count;

            for (int i = groups.Count - 1; i >= 0; i--)
            {
                OutlinerGroupData g = groups[i];
                if (g != null && !g.IsVirtual && moveSet.Contains(g.Id))
                {
                    groups.RemoveAt(i);
                    if (i < insertIndex)
                    {
                        insertIndex--;
                    }
                }
            }

            if (insertIndex < 0) insertIndex = 0;
            if (insertIndex > groups.Count) insertIndex = groups.Count;

            for (int i = 0; i < moving.Count; i++)
            {
                groups.Insert(insertIndex + i, moving[i]);
            }

            MarkDirty();
            return true;
        }

        public static bool MoveBlocksInGroups(
            List<Guid> blockGuidsToMove,
            string sourceGroupId,
            string targetGroupId,
            Guid anchorGuid,
            bool insertAfter,
            bool expandTarget)
        {
            if (blockGuidsToMove == null || blockGuidsToMove.Count == 0) return false;

            List<Guid> uniqueMoves = new List<Guid>();
            for (int i = 0; i < blockGuidsToMove.Count; i++)
            {
                Guid g = blockGuidsToMove[i];
                if (g != Guid.Empty && !uniqueMoves.Contains(g))
                {
                    uniqueMoves.Add(g);
                }
            }
            if (uniqueMoves.Count == 0) return false;

            HashSet<Guid> moveSet = new HashSet<Guid>(uniqueMoves);

            if (targetGroupId == UNGROUPED_GROUP_ID)
            {
                OutlinerGroupData src = FindUserGroupById(sourceGroupId);
                if (src == null) return false;

                bool removedAny = false;
                for (int i = src.BlockGuids.Count - 1; i >= 0; i--)
                {
                    if (moveSet.Contains(src.BlockGuids[i]))
                    {
                        src.BlockGuids.RemoveAt(i);
                        removedAny = true;
                    }
                }

                if (removedAny)
                {
                    MarkDirty();
                }
                return removedAny;
            }

            OutlinerGroupData targetGroup = FindUserGroupById(targetGroupId);
            if (targetGroup == null) return false;

            if (!string.IsNullOrEmpty(sourceGroupId) && sourceGroupId != targetGroupId)
            {
                OutlinerGroupData srcGroup = FindUserGroupById(sourceGroupId);
                if (srcGroup != null)
                {
                    for (int i = srcGroup.BlockGuids.Count - 1; i >= 0; i--)
                    {
                        if (moveSet.Contains(srcGroup.BlockGuids[i]))
                        {
                            srcGroup.BlockGuids.RemoveAt(i);
                        }
                    }
                }
            }

            int insertIndex = targetGroup.BlockGuids.Count;
            if (anchorGuid != Guid.Empty)
            {
                int foundIdx = targetGroup.BlockGuids.IndexOf(anchorGuid);
                if (foundIdx >= 0)
                {
                    insertIndex = insertAfter ? (foundIdx + 1) : foundIdx;
                }
            }

            for (int i = targetGroup.BlockGuids.Count - 1; i >= 0; i--)
            {
                if (moveSet.Contains(targetGroup.BlockGuids[i]))
                {
                    targetGroup.BlockGuids.RemoveAt(i);
                    if (i < insertIndex)
                    {
                        insertIndex--;
                    }
                }
            }

            if (insertIndex < 0) insertIndex = 0;
            if (insertIndex > targetGroup.BlockGuids.Count) insertIndex = targetGroup.BlockGuids.Count;

            for (int i = 0; i < uniqueMoves.Count; i++)
            {
                targetGroup.BlockGuids.Insert(insertIndex + i, uniqueMoves[i]);
            }

            if (expandTarget)
            {
                targetGroup.IsExpanded = true;
            }

            MarkDirty();
            return true;
        }

        public static List<ResolvedGroupEntry> BuildResolvedGroups(List<BlockBehaviour> allBlocks)
        {
            List<ResolvedGroupEntry> result = new List<ResolvedGroupEntry>();
            List<List<BlockBehaviour>> logicalEntries = BlockSelectionHelper.BuildLogicalEntries(allBlocks);

            Dictionary<Guid, List<BlockBehaviour>> entryByGuid = new Dictionary<Guid, List<BlockBehaviour>>();
            Dictionary<Guid, int> placementByGuid = new Dictionary<Guid, int>();

            for (int i = 0; i < logicalEntries.Count; i++)
            {
                List<BlockBehaviour> entry = logicalEntries[i];
                if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                Guid repGuid = entry[0].Guid;
                if (!entryByGuid.ContainsKey(repGuid))
                {
                    entryByGuid.Add(repGuid, entry);
                    placementByGuid.Add(repGuid, i + 1);
                }
            }

            HashSet<Guid> assignedGuids = new HashSet<Guid>();
            List<OutlinerGroupData> userGroups = CurrentData.Groups;

            for (int i = 0; i < userGroups.Count; i++)
            {
                OutlinerGroupData g = userGroups[i];
                if (g == null || g.IsVirtual) continue;

                ResolvedGroupEntry resolved = new ResolvedGroupEntry();
                resolved.Group = g;

                HashSet<Guid> seenInGroup = new HashSet<Guid>();
                for (int j = 0; j < g.BlockGuids.Count; j++)
                {
                    Guid blockGuid = g.BlockGuids[j];
                    if (seenInGroup.Contains(blockGuid)) continue;

                    List<BlockBehaviour> entry;
                    if (!entryByGuid.TryGetValue(blockGuid, out entry)) continue;

                    seenInGroup.Add(blockGuid);
                    assignedGuids.Add(blockGuid);
                    resolved.MemberEntries.Add(entry);
                    resolved.PlacementIndices.Add(placementByGuid[blockGuid]);
                }

                result.Add(resolved);
            }

            ResolvedGroupEntry ungroupedResolved = new ResolvedGroupEntry();
            ungroupedResolved.Group = ungroupedGroup;

            for (int i = 0; i < logicalEntries.Count; i++)
            {
                List<BlockBehaviour> entry = logicalEntries[i];
                if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                Guid repGuid = entry[0].Guid;
                if (assignedGuids.Contains(repGuid)) continue;

                ungroupedResolved.MemberEntries.Add(entry);
                ungroupedResolved.PlacementIndices.Add(i + 1);
            }

            if (ungroupedResolved.MemberEntries.Count > 0)
            {
                result.Add(ungroupedResolved);
            }

            return result;
        }

        private static string GenerateNextGroupName()
        {
            List<OutlinerGroupData> groups = CurrentData.Groups;
            int index = 1;
            while (true)
            {
                string candidate = "Group " + index;
                bool exists = false;
                for (int i = 0; i < groups.Count; i++)
                {
                    OutlinerGroupData g = groups[i];
                    if (g != null && string.Equals(g.Name, candidate, StringComparison.OrdinalIgnoreCase))
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists)
                {
                    return candidate;
                }
                index++;
            }
        }

        private static OutlinerGroupData CreateUngroupedGroup()
        {
            OutlinerGroupData g = new OutlinerGroupData();
            g.Id = UNGROUPED_GROUP_ID;
            g.Name = UNGROUPED_GROUP_NAME;
            g.IsExpanded = true;
            g.IsVirtual = true;
            return g;
        }
    }
}