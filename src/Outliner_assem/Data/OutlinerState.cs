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

        // 仮想グループ「ungrouped」の開閉状態を維持するためインスタンスを保持する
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
        // 階層フォルダ操作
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

        /// <summary>
        /// 階層フォルダを作成する。
        /// parentFolderId 指定時はその中に空フォルダを作成、未指定で memberGuids があれば該当ブロックをまとめる。
        /// </summary>
        public static OutlinerFolderData CreateFolder(
            string parentFolderId,
            List<Guid> memberGuids,
            List<BlockBehaviour> allBlocks)
        {
            List<List<BlockBehaviour>> logicalEntries = BlockSelectionHelper.BuildLogicalEntries(allBlocks);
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
                MarkDirty();
                return folder;
            }

            // スタートブロック（ID:0）はルート先頭固定のためフォルダ移動対象から外す
            HashSet<Guid> coreGuids = CollectCoreBlockGuids(logicalEntries);
            List<Guid> movableGuids = new List<Guid>();
            if (memberGuids != null)
            {
                for (int i = 0; i < memberGuids.Count; i++)
                {
                    Guid g = memberGuids[i];
                    if (g != Guid.Empty && !coreGuids.Contains(g) && !movableGuids.Contains(g))
                    {
                        movableGuids.Add(g);
                    }
                }
            }

            if (movableGuids.Count == 0)
            {
                CurrentData.AddChildFolder("", folder.Id);
                MarkDirty();
                return folder;
            }

            // 最初の選択ブロックがある親・位置へ新フォルダを挿入し、選択ブロックを中へ移す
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

            MarkDirty();
            return folder;
        }

        /// <summary>
        /// 指定されたフォルダを削除し、中身（子フォルダ・ブロック）を親階層へ展開する
        /// </summary>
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

        /// <summary>
        /// 階層タブ描画用のフラット行リスト（深さ・配下ブロック一覧付き）を構築する
        /// </summary>
        public static List<ResolvedHierarchyRow> BuildResolvedHierarchy(List<BlockBehaviour> allBlocks)
        {
            List<ResolvedHierarchyRow> rows = new List<ResolvedHierarchyRow>();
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

        private static void CollectHierarchyRows(
            string parentId,
            int depth,
            bool isVisibleBranch,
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

                    OutlinerFolderData folder;
                    if (!folderMap.TryGetValue(item.FolderId, out folder))
                    {
                        continue;
                    }

                    visitedFolders.Add(folder.Id);

                    ResolvedHierarchyRow folderRow = new ResolvedHierarchyRow();
                    folderRow.IsFolder = true;
                    folderRow.Depth = depth;
                    folderRow.Folder = folder;

                    if (isVisibleBranch)
                    {
                        rows.Add(folderRow);
                    }

                    CollectHierarchyRows(
                        folder.Id,
                        depth + 1,
                        isVisibleBranch && folder.IsExpanded,
                        folderMap,
                        entryByGuid,
                        placementByGuid,
                        visitedFolders,
                        visitedBlocks,
                        rows,
                        folderRow.DescendantEntries
                    );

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

                    if (isVisibleBranch)
                    {
                        ResolvedHierarchyRow blockRow = new ResolvedHierarchyRow();
                        blockRow.IsFolder = false;
                        blockRow.Depth = depth;
                        blockRow.BlockEntry = entry;
                        blockRow.PlacementIndex = placementByGuid[blockGuid];
                        rows.Add(blockRow);
                    }
                }
            }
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

            // 未登録のブロックをルートへ補完（スタートブロックはルート先頭を維持）
            Guid primaryCoreGuid = Guid.Empty;
            for (int i = 0; i < logicalEntries.Count; i++)
            {
                List<BlockBehaviour> entry = logicalEntries[i];
                if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                BlockBehaviour rep = entry[0];
                Guid repGuid = rep.Guid;
                if (repGuid == Guid.Empty) continue;

                if (primaryCoreGuid == Guid.Empty && rep.BlockID == 0)
                {
                    primaryCoreGuid = repGuid;
                }

                if (registeredBlocks.Contains(repGuid)) continue;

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

            // スタートブロックがフォルダ内や先頭以外へ移っていた場合はルート先頭へ戻す
            if (primaryCoreGuid != Guid.Empty)
            {
                bool alreadyAtRootTop = (rootChildren.Count > 0 &&
                    rootChildren[0] != null &&
                    !rootChildren[0].IsFolder &&
                    rootChildren[0].BlockGuid == primaryCoreGuid);

                if (!alreadyAtRootTop)
                {
                    foreach (KeyValuePair<string, List<OutlinerChildRef>> pair in CurrentData.ChildrenByParent)
                    {
                        List<OutlinerChildRef> list = pair.Value;
                        if (list == null) continue;

                        for (int i = list.Count - 1; i >= 0; i--)
                        {
                            OutlinerChildRef item = list[i];
                            if (item != null && !item.IsFolder && item.BlockGuid == primaryCoreGuid)
                            {
                                list.RemoveAt(i);
                            }
                        }
                    }

                    OutlinerChildRef coreRef = new OutlinerChildRef();
                    coreRef.IsFolder = false;
                    coreRef.BlockGuid = primaryCoreGuid;
                    rootChildren.Insert(0, coreRef);
                }
            }

            // どの ITEM からも参照されていない孤立フォルダをルート末尾へ接続
            List<OutlinerFolderData> folders = CurrentData.Folders;
            for (int i = 0; i < folders.Count; i++)
            {
                OutlinerFolderData f = folders[i];
                if (f == null || string.IsNullOrEmpty(f.Id)) continue;
                if (referencedFolders.Contains(f.Id)) continue;

                referencedFolders.Add(f.Id);
                CurrentData.AddChildFolder("", f.Id);
            }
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

        private static HashSet<Guid> CollectCoreBlockGuids(List<List<BlockBehaviour>> logicalEntries)
        {
            HashSet<Guid> coreGuids = new HashSet<Guid>();
            for (int i = 0; i < logicalEntries.Count; i++)
            {
                List<BlockBehaviour> entry = logicalEntries[i];
                if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                if (entry[0].BlockID == 0 && entry[0].Guid != Guid.Empty)
                {
                    coreGuids.Add(entry[0].Guid);
                }
            }
            return coreGuids;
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
        // グループ操作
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