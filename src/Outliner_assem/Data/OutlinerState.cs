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