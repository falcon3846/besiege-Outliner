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

        /// <summary>
        /// 新しいユーザーグループを作成する（memberGuids が空なら空グループを作成）
        /// </summary>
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

        /// <summary>
        /// 指定されたユーザーグループを削除する（仮想グループは無視、ブロック自体は消さない）
        /// </summary>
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

        /// <summary>
        /// 指定された複数のユーザーグループを一括削除する
        /// </summary>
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

        /// <summary>
        /// 指定されたユーザーグループの名前を変更する（次回リネーム UI 接続用）
        /// </summary>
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

        /// <summary>
        /// ユーザー作成グループと、どのグループにも未所属のブロックをまとめた仮想グループを構築する
        /// </summary>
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

            // いずれのユーザーグループにも未所属のブロックを仮想グループへまとめる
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