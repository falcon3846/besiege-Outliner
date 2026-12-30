using System;
using System.Collections.Generic;
using UnityEngine;

namespace OutlinerSpace
{
    public enum OutlinerAnchorKind
    {
        None,
        ExternalBlock,
        HierarchyRow,
        GroupHeader,
        GroupMember
    }

    public class OutlinerSelectableRow
    {
        public bool IsGroupHeader;
        public string GroupId;
        public Guid RepGuid;
        public List<BlockBehaviour> Blocks;
        public List<List<BlockBehaviour>> MemberEntries;
    }

    public static class BlockSelectionHelper
    {
        // ゲーム内の選択アウトライン色（赤オレンジ系）に合わせたハイライト色
        public static readonly Color SelectedRowColor = new Color(0.96f, 0.28f, 0.03f, 0.80f);

        private const string TRANSLATE_TOOL_HUD_PATH = "HUD/TopBar/Mover/Align (Middle)/Buttons/Translate Tool";
        private static TranslateButton cachedTranslateButton = null;

        private static readonly List<BlockBehaviour> lastObservedSelection = new List<BlockBehaviour>();
        private static readonly List<BlockBehaviour> shiftBaseSelection = new List<BlockBehaviour>();
        private static readonly List<string> selectedGroupIds = new List<string>();
        private static readonly List<string> shiftBaseGroupIds = new List<string>();

        private static bool hasShiftBase = false;
        private static int selectionVersion = 0;

        private static OutlinerAnchorKind anchorKind = OutlinerAnchorKind.None;
        private static string anchorGroupId = "";
        private static Guid anchorBlockGuid = Guid.Empty;
        private static BlockBehaviour anchorRawBlock = null;
        private static string lastSelectedUserGroupId = "";

        public static int SelectionVersion
        {
            get { return selectionVersion; }
        }

        /// <summary>
        /// 最後に選択（または新規作成）したユーザーグループの ID（削除済みなら ""）
        /// </summary>
        public static string LastSelectedUserGroupId
        {
            get
            {
                if (string.IsNullOrEmpty(lastSelectedUserGroupId)) return "";
                if (OutlinerState.FindUserGroupById(lastSelectedUserGroupId) == null)
                {
                    lastSelectedUserGroupId = "";
                }
                return lastSelectedUserGroupId;
            }
        }

        public static bool IsGroupSelected(string groupId)
        {
            if (string.IsNullOrEmpty(groupId)) return false;
            return selectedGroupIds.Contains(groupId);
        }

        /// <summary>
        /// 現在選択中のユーザーグループ ID 一覧（仮想グループおよび存在しないグループは除外）
        /// </summary>
        public static List<string> GetSelectedUserGroupIds()
        {
            List<string> result = new List<string>();
            for (int i = 0; i < selectedGroupIds.Count; i++)
            {
                string id = selectedGroupIds[i];
                if (OutlinerState.FindUserGroupById(id) != null && !result.Contains(id))
                {
                    result.Add(id);
                }
            }
            return result;
        }

        /// <summary>
        /// 新規グループ作成直後に、3D 選択を維持したままそのグループを選択・リネーム対象にする
        /// </summary>
        public static void SelectCreatedGroup(string groupId)
        {
            if (OutlinerState.FindUserGroupById(groupId) == null) return;

            ResetShiftBase();
            selectedGroupIds.Clear();
            selectedGroupIds.Add(groupId);
            lastSelectedUserGroupId = groupId;
            SetGroupHeaderAnchor(groupId);
        }

        /// <summary>
        /// グループ削除後に、選択中グループ・アンカー・最後に選択したグループを整合させる
        /// </summary>
        public static void OnGroupsDeleted(List<string> deletedIds)
        {
            if (deletedIds == null || deletedIds.Count == 0) return;

            for (int i = 0; i < deletedIds.Count; i++)
            {
                string id = deletedIds[i];
                selectedGroupIds.Remove(id);
                shiftBaseGroupIds.Remove(id);

                if (anchorGroupId == id)
                {
                    ClearAnchor();
                }
                if (lastSelectedUserGroupId == id)
                {
                    lastSelectedUserGroupId = "";
                }
            }

            if (string.IsNullOrEmpty(lastSelectedUserGroupId))
            {
                lastSelectedUserGroupId = FindLastSelectedUserGroupInList();
            }
        }

        /// <summary>
        /// BuildingBlocks の設置順を保ったまま、
        /// 通常ブロックは1個、BuildSurface は配下の Node / Edge をまとめた1塊として返す
        /// </summary>
        public static List<List<BlockBehaviour>> BuildLogicalEntries(List<BlockBehaviour> allBlocks)
        {
            List<List<BlockBehaviour>> entries = new List<List<BlockBehaviour>>();
            if (allBlocks == null) return entries;

            List<BlockBehaviour> surfaceOwnedParts = new List<BlockBehaviour>();
            HashSet<Guid> seenGuids = new HashSet<Guid>();

            // 先に全 BuildSurface が所有している Node / Edge を把握しておく
            for (int i = 0; i < allBlocks.Count; i++)
            {
                BlockBehaviour bb = allBlocks[i];
                if (bb == null || bb.gameObject == null) continue;

                BuildSurface surface = bb as BuildSurface;
                if (surface == null) continue;

                CollectSurfaceParts(surface, surfaceOwnedParts);
            }

            // BuildingBlocks の並び順（設置順）に論理エントリを構築
            for (int i = 0; i < allBlocks.Count; i++)
            {
                BlockBehaviour b = allBlocks[i];
                if (b == null || b.gameObject == null) continue;

                // 同一 Guid の重複混入のみ除外する（別 Guid の複数コアブロックは保持）
                if (b.Guid != Guid.Empty && seenGuids.Contains(b.Guid))
                {
                    continue;
                }

                BuildSurface surface = b as BuildSurface;
                if (surface != null)
                {
                    if (b.Guid != Guid.Empty) seenGuids.Add(b.Guid);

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

                if (b.Guid != Guid.Empty) seenGuids.Add(b.Guid);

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

        public static List<BlockBehaviour> GetCurrentSelection()
        {
            if (AdvancedBlockEditor.Instance == null || AdvancedBlockEditor.Instance.selectionController == null)
            {
                return null;
            }
            return AdvancedBlockEditor.Instance.selectionController.MachineSelection;
        }

        public static HashSet<BlockBehaviour> BuildSelectedSet()
        {
            HashSet<BlockBehaviour> set = new HashSet<BlockBehaviour>();
            List<BlockBehaviour> selected = GetCurrentSelection();
            if (selected == null) return set;

            for (int i = 0; i < selected.Count; i++)
            {
                BlockBehaviour bb = selected[i];
                if (bb != null)
                {
                    set.Add(bb);
                }
            }
            return set;
        }

        /// <summary>
        /// 現在選択中のブロックに対応する論理エントリの代表 Guid 一覧（設置順・重複なし）を返す
        /// </summary>
        public static List<Guid> GetSelectedLogicalRepGuids()
        {
            List<Guid> result = new List<Guid>();
            HashSet<BlockBehaviour> selectedSet = BuildSelectedSet();
            if (selectedSet.Count == 0) return result;

            Machine machine = Machine.Active();
            if (machine == null || machine.BuildingBlocks == null) return result;

            List<List<BlockBehaviour>> entries = BuildLogicalEntries(machine.BuildingBlocks);
            for (int i = 0; i < entries.Count; i++)
            {
                List<BlockBehaviour> entry = entries[i];
                if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                bool hit = false;
                for (int j = 0; j < entry.Count; j++)
                {
                    if (entry[j] != null && selectedSet.Contains(entry[j]))
                    {
                        hit = true;
                        break;
                    }
                }

                if (hit)
                {
                    Guid repGuid = entry[0].Guid;
                    if (repGuid != Guid.Empty && !result.Contains(repGuid))
                    {
                        result.Add(repGuid);
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// 3D ビュー側（UI 外）で起きた選択変化を検知してアンカーを更新する
        /// </summary>
        public static void SyncExternalSelection()
        {
            List<BlockBehaviour> current = GetCurrentSelection();
            if (current == null)
            {
                if (lastObservedSelection.Count > 0)
                {
                    lastObservedSelection.Clear();
                    selectedGroupIds.Clear();
                    ResetShiftBase();
                    ClearAnchor();
                    selectionVersion++;
                }
                return;
            }

            bool changed = (current.Count != lastObservedSelection.Count);
            if (!changed)
            {
                for (int i = 0; i < current.Count; i++)
                {
                    if (current[i] != lastObservedSelection[i])
                    {
                        changed = true;
                        break;
                    }
                }
            }

            if (!changed) return;

            BlockBehaviour newlyAdded = null;
            for (int i = current.Count - 1; i >= 0; i--)
            {
                BlockBehaviour bb = current[i];
                if (bb != null && !lastObservedSelection.Contains(bb))
                {
                    newlyAdded = bb;
                    break;
                }
            }

            CopyListInto(current, lastObservedSelection);
            selectedGroupIds.Clear();
            ResetShiftBase();
            selectionVersion++;

            if (current.Count == 0)
            {
                ClearAnchor();
            }
            else if (newlyAdded != null)
            {
                anchorKind = OutlinerAnchorKind.ExternalBlock;
                anchorGroupId = "";
                anchorBlockGuid = newlyAdded.Guid;
                anchorRawBlock = newlyAdded;
            }
        }

        public static int SelectBlocks(List<BlockBehaviour> targets)
        {
            if (StatMaster.levelSimulating) return 0;
            if (AdvancedBlockEditor.Instance == null || AdvancedBlockEditor.Instance.selectionController == null)
            {
                return 0;
            }

            List<ISelectable> entities = new List<ISelectable>();
            if (targets != null)
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ISelectable selectable = targets[i] as ISelectable;
                    if (selectable != null && !entities.Contains(selectable))
                    {
                        entities.Add(selectable);
                    }
                }
            }

            // ブロックを選択するときだけ、移動／回転／スケール以外のモードから移動モードへ切り替える
            if (entities.Count > 0)
            {
                EnsureTransformToolActive();
            }

            var sc = AdvancedBlockEditor.Instance.selectionController;
            sc.DeselectAll(addToUndo: false);

            if (entities.Count > 0)
            {
                List<ISelectable> before = new List<ISelectable>();
                sc.Select(before, entities);
            }

            // UI 由来の選択変更を即座に記録し、直後の SyncExternalSelection での誤検知を防ぐ
            CaptureCurrentSelectionInto(lastObservedSelection);
            selectionVersion++;

            return (sc.MachineSelection != null) ? sc.MachineSelection.Count : 0;
        }

        private static void EnsureTransformToolActive()
        {
            StatMaster.Tool currentTool = StatMaster.Mode.selectedTool;
            if (currentTool == StatMaster.Tool.Translate ||
                currentTool == StatMaster.Tool.Rotate ||
                currentTool == StatMaster.Tool.Scale)
            {
                return;
            }

            TranslateButton translateButton = GetTranslateButton();
            if (translateButton != null && translateButton.enabled)
            {
                translateButton.OnClicked();
                if (StatMaster.Mode.selectedTool == StatMaster.Tool.Translate)
                {
                    return;
                }
            }

            // フォールバック
            StatMaster.Mode.selectedTool = StatMaster.Tool.Translate;
        }

        private static TranslateButton GetTranslateButton()
        {
            if (cachedTranslateButton != null)
            {
                return cachedTranslateButton;
            }

            Transform t = UIController.FindHudObject(TRANSLATE_TOOL_HUD_PATH);
            if (t != null)
            {
                cachedTranslateButton = t.GetComponent<TranslateButton>();
            }

            if (cachedTranslateButton == null)
            {
                cachedTranslateButton = UnityEngine.Object.FindObjectOfType<TranslateButton>();
            }

            return cachedTranslateButton;
        }

        public static void HandleHierarchyClick(int clickedIndex, List<List<BlockBehaviour>> rowEntries)
        {
            if (StatMaster.levelSimulating) return;
            if (rowEntries == null || clickedIndex < 0 || clickedIndex >= rowEntries.Count) return;

            List<BlockBehaviour> clickedGroup = rowEntries[clickedIndex];
            if (clickedGroup == null || clickedGroup.Count == 0 || clickedGroup[0] == null) return;

            selectedGroupIds.Clear();

            if (IsShiftHeld())
            {
                int anchorIndex = FindHierarchyAnchorIndex(rowEntries);
                if (anchorIndex >= 0)
                {
                    EnsureShiftBaseCaptured();
                    List<BlockBehaviour> nextSelection = CopyNonNullList(shiftBaseSelection);

                    int start = (anchorIndex < clickedIndex) ? anchorIndex : clickedIndex;
                    int end = (anchorIndex > clickedIndex) ? anchorIndex : clickedIndex;
                    for (int i = start; i <= end; i++)
                    {
                        AddUniqueBlocks(rowEntries[i], nextSelection);
                    }

                    SelectBlocks(nextSelection);
                    return;
                }
            }

            if (IsCtrlHeld())
            {
                ResetShiftBase();
                List<BlockBehaviour> nextSelection = CopyCurrentSelection();
                BlockBehaviour rep = clickedGroup[0];
                bool alreadySelected = nextSelection.Contains(rep);

                for (int i = 0; i < clickedGroup.Count; i++)
                {
                    BlockBehaviour bb = clickedGroup[i];
                    if (bb == null) continue;

                    if (alreadySelected)
                    {
                        nextSelection.Remove(bb);
                    }
                    else if (!nextSelection.Contains(bb))
                    {
                        nextSelection.Add(bb);
                    }
                }

                SelectBlocks(nextSelection);

                if (!alreadySelected)
                {
                    SetBlockAnchor(OutlinerAnchorKind.HierarchyRow, "", rep);
                }
                else if (anchorBlockGuid == rep.Guid &&
                    (anchorKind == OutlinerAnchorKind.HierarchyRow ||
                     anchorKind == OutlinerAnchorKind.GroupMember ||
                     anchorKind == OutlinerAnchorKind.ExternalBlock))
                {
                    ClearAnchor();
                }
                return;
            }

            // 通常クリック：その項目だけが選択中なら解除、それ以外は単一選択＋アンカー更新
            ResetShiftBase();
            List<BlockBehaviour> current = CopyCurrentSelection();
            if (IsExactSelection(current, clickedGroup))
            {
                ClearAnchor();
                SelectBlocks(null);
                return;
            }

            SetBlockAnchor(OutlinerAnchorKind.HierarchyRow, "", clickedGroup[0]);
            SelectBlocks(clickedGroup);
        }

        public static void HandleGroupListClick(int clickedIndex, List<OutlinerSelectableRow> rows)
        {
            if (StatMaster.levelSimulating) return;
            if (rows == null || clickedIndex < 0 || clickedIndex >= rows.Count) return;

            OutlinerSelectableRow clicked = rows[clickedIndex];
            if (clicked == null) return;

            if (!clicked.IsGroupHeader)
            {
                if (clicked.Blocks == null || clicked.Blocks.Count == 0 || clicked.Blocks[0] == null)
                {
                    return;
                }
            }

            if (IsShiftHeld())
            {
                int anchorIndex = FindGroupAnchorIndex(rows);
                if (anchorIndex >= 0)
                {
                    EnsureShiftBaseCaptured();
                    List<BlockBehaviour> nextSelection = CopyNonNullList(shiftBaseSelection);
                    CopyStringListInto(shiftBaseGroupIds, selectedGroupIds);

                    int start = (anchorIndex < clickedIndex) ? anchorIndex : clickedIndex;
                    int end = (anchorIndex > clickedIndex) ? anchorIndex : clickedIndex;
                    bool bothGroupHeaders = rows[anchorIndex].IsGroupHeader && clicked.IsGroupHeader;

                    for (int i = start; i <= end; i++)
                    {
                        OutlinerSelectableRow r = rows[i];
                        if (r == null) continue;

                        if (!r.IsGroupHeader)
                        {
                            AddUniqueBlocks(r.Blocks, nextSelection);
                        }
                        else if (bothGroupHeaders || i == anchorIndex || i == clickedIndex)
                        {
                            AddSelectedGroupId(r.GroupId);
                            AddUniqueGroupEntries(r.MemberEntries, nextSelection);
                        }
                    }

                    if (clicked.IsGroupHeader)
                    {
                        RememberUserGroupSelection(clicked.GroupId);
                    }

                    SelectBlocks(nextSelection);
                    return;
                }
            }

            if (IsCtrlHeld())
            {
                ResetShiftBase();
                List<BlockBehaviour> nextSelection = CopyCurrentSelection();

                if (!clicked.IsGroupHeader)
                {
                    selectedGroupIds.Clear();
                    BlockBehaviour rep = clicked.Blocks[0];
                    bool alreadySelected = nextSelection.Contains(rep);

                    for (int i = 0; i < clicked.Blocks.Count; i++)
                    {
                        BlockBehaviour bb = clicked.Blocks[i];
                        if (bb == null) continue;

                        if (alreadySelected)
                        {
                            nextSelection.Remove(bb);
                        }
                        else if (!nextSelection.Contains(bb))
                        {
                            nextSelection.Add(bb);
                        }
                    }

                    SelectBlocks(nextSelection);

                    if (!alreadySelected)
                    {
                        SetBlockAnchor(OutlinerAnchorKind.GroupMember, clicked.GroupId, rep);
                    }
                    else if (anchorKind == OutlinerAnchorKind.GroupMember &&
                             anchorGroupId == clicked.GroupId &&
                             anchorBlockGuid == rep.Guid)
                    {
                        ClearAnchor();
                    }
                }
                else
                {
                    List<BlockBehaviour> groupBlocks = new List<BlockBehaviour>();
                    List<BlockBehaviour> repBlocks = new List<BlockBehaviour>();
                    CollectGroupBlocks(clicked.MemberEntries, groupBlocks, repBlocks);

                    bool isGroupMarked = selectedGroupIds.Contains(clicked.GroupId);
                    bool allRepsSelected = (repBlocks.Count > 0);
                    for (int i = 0; i < repBlocks.Count; i++)
                    {
                        if (!nextSelection.Contains(repBlocks[i]))
                        {
                            allRepsSelected = false;
                            break;
                        }
                    }

                    bool shouldDeselect = (groupBlocks.Count == 0)
                        ? isGroupMarked
                        : (isGroupMarked || allRepsSelected);

                    if (shouldDeselect)
                    {
                        selectedGroupIds.Remove(clicked.GroupId);

                        for (int i = 0; i < groupBlocks.Count; i++)
                        {
                            nextSelection.Remove(groupBlocks[i]);
                        }

                        if (groupBlocks.Count > 0)
                        {
                            SelectBlocks(nextSelection);
                        }

                        if (anchorKind == OutlinerAnchorKind.GroupHeader &&
                            anchorGroupId == clicked.GroupId)
                        {
                            ClearAnchor();
                        }

                        if (lastSelectedUserGroupId == clicked.GroupId)
                        {
                            lastSelectedUserGroupId = FindLastSelectedUserGroupInList();
                        }
                    }
                    else
                    {
                        AddSelectedGroupId(clicked.GroupId);
                        RememberUserGroupSelection(clicked.GroupId);

                        for (int i = 0; i < groupBlocks.Count; i++)
                        {
                            if (!nextSelection.Contains(groupBlocks[i]))
                            {
                                nextSelection.Add(groupBlocks[i]);
                            }
                        }

                        if (groupBlocks.Count > 0)
                        {
                            SelectBlocks(nextSelection);
                        }

                        SetGroupHeaderAnchor(clicked.GroupId);
                    }
                }
                return;
            }

            // 通常クリック：その項目／グループだけが選択中なら解除、それ以外は選択＋アンカー更新
            ResetShiftBase();
            List<BlockBehaviour> current = CopyCurrentSelection();
            if (!clicked.IsGroupHeader)
            {
                selectedGroupIds.Clear();

                if (IsExactSelection(current, clicked.Blocks))
                {
                    ClearAnchor();
                    SelectBlocks(null);
                    return;
                }

                SetBlockAnchor(OutlinerAnchorKind.GroupMember, clicked.GroupId, clicked.Blocks[0]);
                SelectBlocks(clicked.Blocks);
            }
            else
            {
                List<BlockBehaviour> groupBlocks = new List<BlockBehaviour>();
                List<BlockBehaviour> unusedReps = new List<BlockBehaviour>();
                CollectGroupBlocks(clicked.MemberEntries, groupBlocks, unusedReps);

                bool isOnlyThisGroupSelected =
                    (selectedGroupIds.Count == 1 && selectedGroupIds[0] == clicked.GroupId);

                if (groupBlocks.Count == 0)
                {
                    // 空グループのトグル選択
                    if (isOnlyThisGroupSelected && current.Count == 0)
                    {
                        selectedGroupIds.Clear();
                        ClearAnchor();
                        return;
                    }

                    selectedGroupIds.Clear();
                    AddSelectedGroupId(clicked.GroupId);
                    RememberUserGroupSelection(clicked.GroupId);
                    SetGroupHeaderAnchor(clicked.GroupId);
                    SelectBlocks(null);
                    return;
                }

                if ((isOnlyThisGroupSelected || selectedGroupIds.Count == 0) &&
                    IsExactSelection(current, groupBlocks))
                {
                    selectedGroupIds.Clear();
                    ClearAnchor();
                    SelectBlocks(null);
                    return;
                }

                selectedGroupIds.Clear();
                AddSelectedGroupId(clicked.GroupId);
                RememberUserGroupSelection(clicked.GroupId);
                SetGroupHeaderAnchor(clicked.GroupId);
                SelectBlocks(groupBlocks);
            }
        }

        private static void AddSelectedGroupId(string groupId)
        {
            if (string.IsNullOrEmpty(groupId)) return;

            selectedGroupIds.Remove(groupId);
            selectedGroupIds.Add(groupId);
        }

        private static void RememberUserGroupSelection(string groupId)
        {
            if (OutlinerState.FindUserGroupById(groupId) != null)
            {
                lastSelectedUserGroupId = groupId;
            }
        }

        private static string FindLastSelectedUserGroupInList()
        {
            for (int i = selectedGroupIds.Count - 1; i >= 0; i--)
            {
                if (OutlinerState.FindUserGroupById(selectedGroupIds[i]) != null)
                {
                    return selectedGroupIds[i];
                }
            }
            return "";
        }

        private static bool IsExactSelection(List<BlockBehaviour> current, List<BlockBehaviour> targetBlocks)
        {
            if (current == null || targetBlocks == null) return false;

            HashSet<BlockBehaviour> targetSet = new HashSet<BlockBehaviour>();
            for (int i = 0; i < targetBlocks.Count; i++)
            {
                BlockBehaviour bb = targetBlocks[i];
                if (bb != null)
                {
                    targetSet.Add(bb);
                }
            }

            if (targetSet.Count == 0) return false;

            HashSet<BlockBehaviour> currentSet = new HashSet<BlockBehaviour>();
            for (int i = 0; i < current.Count; i++)
            {
                BlockBehaviour bb = current[i];
                if (bb != null)
                {
                    currentSet.Add(bb);
                }
            }

            if (currentSet.Count != targetSet.Count) return false;

            foreach (BlockBehaviour bb in targetSet)
            {
                if (!currentSet.Contains(bb))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsCtrlHeld()
        {
            return Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        }

        private static bool IsShiftHeld()
        {
            return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        }

        private static int FindHierarchyAnchorIndex(List<List<BlockBehaviour>> rowEntries)
        {
            if (anchorKind == OutlinerAnchorKind.None || anchorKind == OutlinerAnchorKind.GroupHeader)
            {
                return -1;
            }

            for (int i = 0; i < rowEntries.Count; i++)
            {
                List<BlockBehaviour> entry = rowEntries[i];
                if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                if (entry[0].Guid == anchorBlockGuid)
                {
                    return i;
                }
                if (anchorKind == OutlinerAnchorKind.ExternalBlock &&
                    anchorRawBlock != null &&
                    entry.Contains(anchorRawBlock))
                {
                    return i;
                }
            }
            return -1;
        }

        private static int FindGroupAnchorIndex(List<OutlinerSelectableRow> rows)
        {
            if (anchorKind == OutlinerAnchorKind.None) return -1;

            if (anchorKind == OutlinerAnchorKind.GroupHeader)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    OutlinerSelectableRow r = rows[i];
                    if (r != null && r.IsGroupHeader && r.GroupId == anchorGroupId)
                    {
                        return i;
                    }
                }
                return -1;
            }

            if (anchorKind == OutlinerAnchorKind.GroupMember)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    OutlinerSelectableRow r = rows[i];
                    if (r != null && !r.IsGroupHeader &&
                        r.GroupId == anchorGroupId &&
                        r.RepGuid == anchorBlockGuid)
                    {
                        return i;
                    }
                }
                return -1;
            }

            for (int i = 0; i < rows.Count; i++)
            {
                OutlinerSelectableRow r = rows[i];
                if (r == null || r.IsGroupHeader) continue;

                if (r.RepGuid == anchorBlockGuid)
                {
                    return i;
                }
                if (anchorKind == OutlinerAnchorKind.ExternalBlock &&
                    anchorRawBlock != null &&
                    r.Blocks != null &&
                    r.Blocks.Contains(anchorRawBlock))
                {
                    return i;
                }
            }
            return -1;
        }

        private static void EnsureShiftBaseCaptured()
        {
            if (hasShiftBase) return;

            CaptureCurrentSelectionInto(shiftBaseSelection);
            CopyStringListInto(selectedGroupIds, shiftBaseGroupIds);
            hasShiftBase = true;
        }

        private static void ResetShiftBase()
        {
            hasShiftBase = false;
            shiftBaseSelection.Clear();
            shiftBaseGroupIds.Clear();
        }

        private static void SetBlockAnchor(OutlinerAnchorKind kind, string groupId, BlockBehaviour rep)
        {
            anchorKind = kind;
            anchorGroupId = (groupId != null) ? groupId : "";
            anchorBlockGuid = (rep != null) ? rep.Guid : Guid.Empty;
            anchorRawBlock = rep;
        }

        private static void SetGroupHeaderAnchor(string groupId)
        {
            anchorKind = OutlinerAnchorKind.GroupHeader;
            anchorGroupId = (groupId != null) ? groupId : "";
            anchorBlockGuid = Guid.Empty;
            anchorRawBlock = null;
        }

        private static void ClearAnchor()
        {
            anchorKind = OutlinerAnchorKind.None;
            anchorGroupId = "";
            anchorBlockGuid = Guid.Empty;
            anchorRawBlock = null;
        }

        private static void CollectGroupBlocks(
            List<List<BlockBehaviour>> memberEntries,
            List<BlockBehaviour> groupBlocks,
            List<BlockBehaviour> repBlocks)
        {
            if (memberEntries == null) return;

            for (int i = 0; i < memberEntries.Count; i++)
            {
                List<BlockBehaviour> entry = memberEntries[i];
                if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                if (!repBlocks.Contains(entry[0]))
                {
                    repBlocks.Add(entry[0]);
                }

                AddUniqueBlocks(entry, groupBlocks);
            }
        }

        private static void AddUniqueGroupEntries(List<List<BlockBehaviour>> memberEntries, List<BlockBehaviour> destination)
        {
            if (memberEntries == null) return;

            for (int i = 0; i < memberEntries.Count; i++)
            {
                AddUniqueBlocks(memberEntries[i], destination);
            }
        }

        private static void AddUniqueBlocks(List<BlockBehaviour> source, List<BlockBehaviour> destination)
        {
            if (source == null || destination == null) return;

            for (int i = 0; i < source.Count; i++)
            {
                BlockBehaviour bb = source[i];
                if (bb != null && !destination.Contains(bb))
                {
                    destination.Add(bb);
                }
            }
        }

        private static void CaptureCurrentSelectionInto(List<BlockBehaviour> destination)
        {
            List<BlockBehaviour> current = GetCurrentSelection();
            CopyListInto(current, destination);
        }

        private static void CopyListInto(List<BlockBehaviour> source, List<BlockBehaviour> destination)
        {
            destination.Clear();
            if (source == null) return;

            for (int i = 0; i < source.Count; i++)
            {
                BlockBehaviour bb = source[i];
                if (bb != null)
                {
                    destination.Add(bb);
                }
            }
        }

        private static void CopyStringListInto(List<string> source, List<string> destination)
        {
            destination.Clear();
            if (source == null) return;

            for (int i = 0; i < source.Count; i++)
            {
                string s = source[i];
                if (!string.IsNullOrEmpty(s))
                {
                    destination.Add(s);
                }
            }
        }

        private static List<BlockBehaviour> CopyNonNullList(List<BlockBehaviour> source)
        {
            List<BlockBehaviour> copy = new List<BlockBehaviour>();
            CopyListInto(source, copy);
            return copy;
        }

        private static List<BlockBehaviour> CopyCurrentSelection()
        {
            List<BlockBehaviour> copy = new List<BlockBehaviour>();
            CaptureCurrentSelectionInto(copy);
            return copy;
        }
    }
}