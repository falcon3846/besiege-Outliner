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
        HierarchyFolder,
        GroupHeader,
        GroupMember,
        SortHeader,
        SortMember
    }

    public class SortSelectableRow
    {
        public bool IsBucketHeader;
        public string BucketKey;
        public Guid RepGuid;
        public List<BlockBehaviour> Blocks;
        public List<List<BlockBehaviour>> MemberEntries;
    }

    public class OutlinerSelectableRow
    {
        public bool IsGroupHeader;
        public string GroupId;
        public Guid RepGuid;
        public List<BlockBehaviour> Blocks;
        public List<List<BlockBehaviour>> MemberEntries;
    }

    public class HierarchySelectableRow
    {
        public bool IsFolder;
        public string FolderId;
        public Guid RepGuid;
        public List<BlockBehaviour> Blocks;
        public List<List<BlockBehaviour>> MemberEntries;
    }

    public static class BlockSelectionHelper
    {
        public static readonly Color SelectedRowColor = new Color(0.96f, 0.28f, 0.03f, 0.80f);

        private const string TRANSLATE_TOOL_HUD_PATH = "HUD/TopBar/Mover/Align (Middle)/Buttons/Translate Tool";
        private static TranslateButton cachedTranslateButton = null;

        private static readonly List<BlockBehaviour> lastObservedSelection = new List<BlockBehaviour>();
        private static readonly List<BlockBehaviour> shiftBaseSelection = new List<BlockBehaviour>();
        private static readonly List<string> selectedGroupIds = new List<string>();
        private static readonly List<string> shiftBaseGroupIds = new List<string>();
        private static readonly List<string> selectedFolderIds = new List<string>();
        private static readonly List<string> shiftBaseFolderIds = new List<string>();
        private static readonly List<string> selectedSortBucketKeys = new List<string>();
        private static readonly List<string> shiftBaseSortBucketKeys = new List<string>();
        

        private static bool hasShiftBase = false;
        private static int selectionVersion = 0;

        private static OutlinerAnchorKind anchorKind = OutlinerAnchorKind.None;
        private static string anchorGroupId = "";
        private static string anchorFolderId = "";
        private static Guid anchorBlockGuid = Guid.Empty;
        private static BlockBehaviour anchorRawBlock = null;
        private static string lastSelectedUserGroupId = "";
        private static string lastSelectedFolderId = "";
        private static string anchorSortBucketKey = "";

        public static int SelectionVersion
        {
            get { return selectionVersion; }
        }

        public static string LastSelectedUserGroupId
        {
            get
            {
                if (string.IsNullOrEmpty(lastSelectedUserGroupId) ||
                    !selectedGroupIds.Contains(lastSelectedUserGroupId) ||
                    OutlinerState.FindUserGroupById(lastSelectedUserGroupId) == null)
                {
                    lastSelectedUserGroupId = FindLastSelectedUserGroupInList();
                }
                return lastSelectedUserGroupId;
            }
        }

        public static string LastSelectedFolderId
        {
            get
            {
                if (string.IsNullOrEmpty(lastSelectedFolderId) ||
                    !selectedFolderIds.Contains(lastSelectedFolderId) ||
                    OutlinerState.FindFolderById(lastSelectedFolderId) == null)
                {
                    lastSelectedFolderId = FindLastSelectedFolderInList();
                }
                return lastSelectedFolderId;
            }
        }

        public static bool IsGroupSelected(string groupId)
        {
            if (string.IsNullOrEmpty(groupId)) return false;
            return selectedGroupIds.Contains(groupId);
        }

        public static bool IsFolderSelected(string folderId)
        {
            if (string.IsNullOrEmpty(folderId)) return false;
            return selectedFolderIds.Contains(folderId);
        }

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

        public static List<string> GetSelectedFolderIds()
        {
            List<string> result = new List<string>();
            for (int i = 0; i < selectedFolderIds.Count; i++)
            {
                string id = selectedFolderIds[i];
                if (OutlinerState.FindFolderById(id) != null && !result.Contains(id))
                {
                    result.Add(id);
                }
            }
            return result;
        }

        public static void SelectCreatedGroup(string groupId)
        {
            if (OutlinerState.FindUserGroupById(groupId) == null) return;

            ResetShiftBase();
            selectedGroupIds.Clear();
            selectedGroupIds.Add(groupId);
            lastSelectedUserGroupId = groupId;
            SetGroupHeaderAnchor(groupId);
        }

        public static void SelectCreatedFolder(string folderId)
        {
            if (OutlinerState.FindFolderById(folderId) == null) return;

            ResetShiftBase();
            selectedFolderIds.Clear();
            selectedFolderIds.Add(folderId);
            lastSelectedFolderId = folderId;
            SetHierarchyFolderAnchor(folderId);
        }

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

        public static void OnFoldersDeleted(List<string> deletedIds)
        {
            if (deletedIds == null || deletedIds.Count == 0) return;

            for (int i = 0; i < deletedIds.Count; i++)
            {
                string id = deletedIds[i];
                selectedFolderIds.Remove(id);
                shiftBaseFolderIds.Remove(id);

                if (anchorFolderId == id)
                {
                    ClearAnchor();
                }
                if (lastSelectedFolderId == id)
                {
                    lastSelectedFolderId = "";
                }
            }

            if (string.IsNullOrEmpty(lastSelectedFolderId))
            {
                lastSelectedFolderId = FindLastSelectedFolderInList();
            }
        }

        public static List<List<BlockBehaviour>> BuildLogicalEntries(List<BlockBehaviour> allBlocks)
        {
            List<List<BlockBehaviour>> entries = new List<List<BlockBehaviour>>();
            if (allBlocks == null) return entries;

            HashSet<BlockBehaviour> surfaceOwnedParts = new HashSet<BlockBehaviour>();
            HashSet<Guid> seenGuids = new HashSet<Guid>();

            for (int i = 0; i < allBlocks.Count; i++)
            {
                BlockBehaviour bb = allBlocks[i];
                if (bb == null || bb.gameObject == null) continue;

                BuildSurface surface = bb as BuildSurface;
                if (surface == null) continue;

                CollectSurfaceParts(surface, surfaceOwnedParts);
            }

            for (int i = 0; i < allBlocks.Count; i++)
            {
                BlockBehaviour b = allBlocks[i];
                if (b == null || b.gameObject == null) continue;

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

        public static void CollectSurfaceParts(BuildSurface surface, HashSet<BlockBehaviour> destination)
        {
            if (surface == null || destination == null) return;

            if (surface.nodes != null)
            {
                foreach (BlockBehaviour node in surface.nodes)
                {
                    if (node != null)
                    {
                        destination.Add(node);
                    }
                }
            }

            if (surface.edges != null)
            {
                foreach (BlockBehaviour edge in surface.edges)
                {
                    if (edge != null)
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

        public static List<Guid> GetSelectedLogicalRepGuids()
        {
            Machine machine = Mod.GetLocalMachine();
            if (machine == null || machine.BuildingBlocks == null)
            {
                return new List<Guid>();
            }
            return GetSelectedLogicalRepGuids(machine.BuildingBlocks);
        }

        public static List<Guid> GetSelectedLogicalRepGuids(List<BlockBehaviour> allBlocks)
        {
            List<Guid> result = new List<Guid>();
            if (allBlocks == null || allBlocks.Count == 0) return result;

            HashSet<BlockBehaviour> selectedSet = BuildSelectedSet();
            if (selectedSet.Count == 0) return result;

            HashSet<Guid> addedGuids = new HashSet<Guid>();
            List<List<BlockBehaviour>> entries = BuildLogicalEntries(allBlocks);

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
                    if (repGuid != Guid.Empty && addedGuids.Add(repGuid))
                    {
                        result.Add(repGuid);
                    }
                }
            }

            return result;
        }

        public static void SyncExternalSelection()
        {
            List<BlockBehaviour> current = GetCurrentSelection();
            if (current == null)
            {
                if (lastObservedSelection.Count > 0)
                {
                    lastObservedSelection.Clear();
                    selectedGroupIds.Clear();
                    selectedFolderIds.Clear();
                    selectedSortBucketKeys.Clear();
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
            selectedFolderIds.Clear();
            selectedSortBucketKeys.Clear();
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
                anchorFolderId = "";
                anchorBlockGuid = newlyAdded.Guid;
                anchorRawBlock = newlyAdded;
            }
        }

        public static int SelectBlocks(List<BlockBehaviour> targets)
        {
            if (!Mod.IsEditingAvailable()) return 0;
            if (AdvancedBlockEditor.Instance == null || AdvancedBlockEditor.Instance.selectionController == null)
            {
                return 0;
            }

            List<ISelectable> entities = new List<ISelectable>();
            if (targets != null && targets.Count > 0)
            {
                HashSet<ISelectable> seen = new HashSet<ISelectable>();
                for (int i = 0; i < targets.Count; i++)
                {
                    BlockBehaviour bb = targets[i];
                    if (bb == null || BlockVisibilityHelper.IsHidden(bb)) continue;

                    ISelectable selectable = bb as ISelectable;
                    if (selectable != null && seen.Add(selectable))
                    {
                        entities.Add(selectable);
                    }
                }
            }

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

        public static void HandleHierarchyListClick(int clickedIndex, List<HierarchySelectableRow> rows)
        {
            if (!Mod.IsEditingAvailable()) return;
            if (rows == null || clickedIndex < 0 || clickedIndex >= rows.Count) return;

            HierarchySelectableRow clicked = rows[clickedIndex];
            if (clicked == null) return;

            if (!clicked.IsFolder)
            {
                if (clicked.Blocks == null || clicked.Blocks.Count == 0 || clicked.Blocks[0] == null)
                {
                    return;
                }
                if (BlockVisibilityHelper.IsEntryHidden(clicked.Blocks))
                {
                    return;
                }
            }

            selectedGroupIds.Clear();
            selectedSortBucketKeys.Clear();

            if (IsShiftHeld())
            {
                int anchorIndex = FindHierarchyListAnchorIndex(rows);
                if (anchorIndex >= 0)
                {
                    EnsureShiftBaseCaptured();
                    List<BlockBehaviour> nextSelection = CopyNonNullList(shiftBaseSelection);
                    CopyStringListInto(shiftBaseFolderIds, selectedFolderIds);

                    int start = (anchorIndex < clickedIndex) ? anchorIndex : clickedIndex;
                    int end = (anchorIndex > clickedIndex) ? anchorIndex : clickedIndex;
                    bool bothFolders = rows[anchorIndex].IsFolder && clicked.IsFolder;

                    for (int i = start; i <= end; i++)
                    {
                        HierarchySelectableRow r = rows[i];
                        if (r == null) continue;

                        if (!r.IsFolder)
                        {
                            AddUniqueVisibleBlocks(r.Blocks, nextSelection);
                        }
                        else if (bothFolders || i == anchorIndex || i == clickedIndex)
                        {
                            AddSelectedFolderId(r.FolderId);
                            AddUniqueVisibleGroupEntries(r.MemberEntries, nextSelection);
                        }
                    }

                    if (clicked.IsFolder)
                    {
                        RememberFolderSelection(clicked.FolderId);
                    }

                    SelectBlocks(nextSelection);
                    return;
                }
            }

            if (IsCtrlHeld())
            {
                ResetShiftBase();
                List<BlockBehaviour> nextSelection = CopyCurrentSelection();

                if (!clicked.IsFolder)
                {
                    selectedFolderIds.Clear();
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
                        else if (!BlockVisibilityHelper.IsHidden(bb) && !nextSelection.Contains(bb))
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
                }
                else
                {
                    List<BlockBehaviour> visibleBlocks = new List<BlockBehaviour>();
                    List<BlockBehaviour> visibleReps = new List<BlockBehaviour>();
                    CollectVisibleGroupBlocks(clicked.MemberEntries, visibleBlocks, visibleReps);

                    bool isFolderMarked = selectedFolderIds.Contains(clicked.FolderId);
                    bool allRepsSelected = (visibleReps.Count > 0);
                    for (int i = 0; i < visibleReps.Count; i++)
                    {
                        if (!nextSelection.Contains(visibleReps[i]))
                        {
                            allRepsSelected = false;
                            break;
                        }
                    }

                    bool shouldDeselect = (visibleBlocks.Count == 0)
                        ? isFolderMarked
                        : (isFolderMarked || allRepsSelected);

                    if (shouldDeselect)
                    {
                        selectedFolderIds.Remove(clicked.FolderId);

                        for (int i = 0; i < visibleBlocks.Count; i++)
                        {
                            nextSelection.Remove(visibleBlocks[i]);
                        }

                        if (visibleBlocks.Count > 0)
                        {
                            SelectBlocks(nextSelection);
                        }

                        if (anchorKind == OutlinerAnchorKind.HierarchyFolder &&
                            anchorFolderId == clicked.FolderId)
                        {
                            ClearAnchor();
                        }

                        if (lastSelectedFolderId == clicked.FolderId)
                        {
                            lastSelectedFolderId = FindLastSelectedFolderInList();
                        }
                    }
                    else
                    {
                        AddSelectedFolderId(clicked.FolderId);
                        RememberFolderSelection(clicked.FolderId);

                        for (int i = 0; i < visibleBlocks.Count; i++)
                        {
                            if (!nextSelection.Contains(visibleBlocks[i]))
                            {
                                nextSelection.Add(visibleBlocks[i]);
                            }
                        }

                        if (visibleBlocks.Count > 0)
                        {
                            SelectBlocks(nextSelection);
                        }

                        SetHierarchyFolderAnchor(clicked.FolderId);
                    }
                }
                return;
            }

            ResetShiftBase();
            List<BlockBehaviour> current = CopyCurrentSelection();
            if (!clicked.IsFolder)
            {
                selectedFolderIds.Clear();

                if (IsExactSelection(current, clicked.Blocks))
                {
                    ClearAnchor();
                    SelectBlocks(null);
                    return;
                }

                SetBlockAnchor(OutlinerAnchorKind.HierarchyRow, "", clicked.Blocks[0]);
                SelectBlocks(clicked.Blocks);
            }
            else
            {
                List<BlockBehaviour> visibleBlocks = new List<BlockBehaviour>();
                List<BlockBehaviour> unusedReps = new List<BlockBehaviour>();
                CollectVisibleGroupBlocks(clicked.MemberEntries, visibleBlocks, unusedReps);

                bool isOnlyThisFolderSelected =
                    (selectedFolderIds.Count == 1 && selectedFolderIds[0] == clicked.FolderId);

                if (visibleBlocks.Count == 0)
                {
                    if (isOnlyThisFolderSelected && current.Count == 0)
                    {
                        selectedFolderIds.Clear();
                        ClearAnchor();
                        return;
                    }

                    selectedFolderIds.Clear();
                    AddSelectedFolderId(clicked.FolderId);
                    RememberFolderSelection(clicked.FolderId);
                    SetHierarchyFolderAnchor(clicked.FolderId);
                    SelectBlocks(null);
                    return;
                }

                if ((isOnlyThisFolderSelected || selectedFolderIds.Count == 0) &&
                    IsExactSelection(current, visibleBlocks))
                {
                    selectedFolderIds.Clear();
                    ClearAnchor();
                    SelectBlocks(null);
                    return;
                }

                selectedFolderIds.Clear();
                AddSelectedFolderId(clicked.FolderId);
                RememberFolderSelection(clicked.FolderId);
                SetHierarchyFolderAnchor(clicked.FolderId);
                SelectBlocks(visibleBlocks);
            }
        }

        public static void HandleGroupListClick(int clickedIndex, List<OutlinerSelectableRow> rows)
        {
            if (!Mod.IsEditingAvailable()) return;
            if (rows == null || clickedIndex < 0 || clickedIndex >= rows.Count) return;

            OutlinerSelectableRow clicked = rows[clickedIndex];
            if (clicked == null) return;

            if (!clicked.IsGroupHeader)
            {
                if (clicked.Blocks == null || clicked.Blocks.Count == 0 || clicked.Blocks[0] == null)
                {
                    return;
                }
                if (BlockVisibilityHelper.IsEntryHidden(clicked.Blocks))
                {
                    return;
                }
            }

            selectedFolderIds.Clear();
            selectedSortBucketKeys.Clear();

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
                            AddUniqueVisibleBlocks(r.Blocks, nextSelection);
                        }
                        else if (bothGroupHeaders || i == anchorIndex || i == clickedIndex)
                        {
                            AddSelectedGroupId(r.GroupId);
                            AddUniqueVisibleGroupEntries(r.MemberEntries, nextSelection);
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
                        else if (!BlockVisibilityHelper.IsHidden(bb) && !nextSelection.Contains(bb))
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
                    List<BlockBehaviour> visibleBlocks = new List<BlockBehaviour>();
                    List<BlockBehaviour> visibleReps = new List<BlockBehaviour>();
                    CollectVisibleGroupBlocks(clicked.MemberEntries, visibleBlocks, visibleReps);

                    bool isGroupMarked = selectedGroupIds.Contains(clicked.GroupId);
                    bool allRepsSelected = (visibleReps.Count > 0);
                    for (int i = 0; i < visibleReps.Count; i++)
                    {
                        if (!nextSelection.Contains(visibleReps[i]))
                        {
                            allRepsSelected = false;
                            break;
                        }
                    }

                    bool shouldDeselect = (visibleBlocks.Count == 0)
                        ? isGroupMarked
                        : (isGroupMarked || allRepsSelected);

                    if (shouldDeselect)
                    {
                        selectedGroupIds.Remove(clicked.GroupId);

                        for (int i = 0; i < visibleBlocks.Count; i++)
                        {
                            nextSelection.Remove(visibleBlocks[i]);
                        }

                        if (visibleBlocks.Count > 0)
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

                        for (int i = 0; i < visibleBlocks.Count; i++)
                        {
                            if (!nextSelection.Contains(visibleBlocks[i]))
                            {
                                nextSelection.Add(visibleBlocks[i]);
                            }
                        }

                        if (visibleBlocks.Count > 0)
                        {
                            SelectBlocks(nextSelection);
                        }

                        SetGroupHeaderAnchor(clicked.GroupId);
                    }
                }
                return;
            }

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
                List<BlockBehaviour> visibleBlocks = new List<BlockBehaviour>();
                List<BlockBehaviour> unusedReps = new List<BlockBehaviour>();
                CollectVisibleGroupBlocks(clicked.MemberEntries, visibleBlocks, unusedReps);

                bool isOnlyThisGroupSelected =
                    (selectedGroupIds.Count == 1 && selectedGroupIds[0] == clicked.GroupId);

                if (visibleBlocks.Count == 0)
                {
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
                    IsExactSelection(current, visibleBlocks))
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
                SelectBlocks(visibleBlocks);
            }
        }

        private static void AddSelectedGroupId(string groupId)
        {
            if (string.IsNullOrEmpty(groupId)) return;

            selectedGroupIds.Remove(groupId);
            selectedGroupIds.Add(groupId);
        }

        private static void AddSelectedFolderId(string folderId)
        {
            if (string.IsNullOrEmpty(folderId)) return;

            selectedFolderIds.Remove(folderId);
            selectedFolderIds.Add(folderId);
        }

        private static void RememberUserGroupSelection(string groupId)
        {
            if (OutlinerState.FindUserGroupById(groupId) != null)
            {
                lastSelectedUserGroupId = groupId;
            }
        }

        private static void RememberFolderSelection(string folderId)
        {
            if (OutlinerState.FindFolderById(folderId) != null)
            {
                lastSelectedFolderId = folderId;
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

        private static string FindLastSelectedFolderInList()
        {
            for (int i = selectedFolderIds.Count - 1; i >= 0; i--)
            {
                if (OutlinerState.FindFolderById(selectedFolderIds[i]) != null)
                {
                    return selectedFolderIds[i];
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
                if (bb != null && !BlockVisibilityHelper.IsHidden(bb))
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

        private static int FindHierarchyListAnchorIndex(List<HierarchySelectableRow> rows)
        {
            if (anchorKind == OutlinerAnchorKind.None || anchorKind == OutlinerAnchorKind.GroupHeader)
            {
                return -1;
            }

            if (anchorKind == OutlinerAnchorKind.HierarchyFolder)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    HierarchySelectableRow r = rows[i];
                    if (r != null && r.IsFolder && r.FolderId == anchorFolderId)
                    {
                        return i;
                    }
                }
                return -1;
            }

            for (int i = 0; i < rows.Count; i++)
            {
                HierarchySelectableRow r = rows[i];
                if (r == null || r.IsFolder) continue;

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

        private static int FindGroupAnchorIndex(List<OutlinerSelectableRow> rows)
        {
            if (anchorKind == OutlinerAnchorKind.None || anchorKind == OutlinerAnchorKind.HierarchyFolder)
            {
                return -1;
            }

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
            CopyStringListInto(selectedFolderIds, shiftBaseFolderIds);
            CopyStringListInto(selectedSortBucketKeys, shiftBaseSortBucketKeys);
            hasShiftBase = true;
        }

        private static void ResetShiftBase()
        {
            hasShiftBase = false;
            shiftBaseSelection.Clear();
            shiftBaseGroupIds.Clear();
            shiftBaseFolderIds.Clear();
            shiftBaseSortBucketKeys.Clear();
        }

        private static void SetBlockAnchor(OutlinerAnchorKind kind, string groupId, BlockBehaviour rep)
        {
            anchorKind = kind;
            anchorGroupId = (groupId != null) ? groupId : "";
            anchorFolderId = "";
            anchorBlockGuid = (rep != null) ? rep.Guid : Guid.Empty;
            anchorRawBlock = rep;
        }

        private static void SetGroupHeaderAnchor(string groupId)
        {
            anchorKind = OutlinerAnchorKind.GroupHeader;
            anchorGroupId = (groupId != null) ? groupId : "";
            anchorFolderId = "";
            anchorBlockGuid = Guid.Empty;
            anchorRawBlock = null;
        }

        private static void SetHierarchyFolderAnchor(string folderId)
        {
            anchorKind = OutlinerAnchorKind.HierarchyFolder;
            anchorGroupId = "";
            anchorFolderId = (folderId != null) ? folderId : "";
            anchorBlockGuid = Guid.Empty;
            anchorRawBlock = null;
        }

        private static void ClearAnchor()
        {
            anchorKind = OutlinerAnchorKind.None;
            anchorGroupId = "";
            anchorFolderId = "";
            anchorSortBucketKey = "";
            anchorBlockGuid = Guid.Empty;
            anchorRawBlock = null;
        }

        private static void CollectVisibleGroupBlocks(
            List<List<BlockBehaviour>> memberEntries,
            List<BlockBehaviour> groupBlocks,
            List<BlockBehaviour> repBlocks)
        {
            if (memberEntries == null) return;

            for (int i = 0; i < memberEntries.Count; i++)
            {
                List<BlockBehaviour> entry = memberEntries[i];
                if (entry == null || entry.Count == 0 || entry[0] == null) continue;
                if (BlockVisibilityHelper.IsEntryHidden(entry)) continue;

                if (!repBlocks.Contains(entry[0]))
                {
                    repBlocks.Add(entry[0]);
                }

                AddUniqueVisibleBlocks(entry, groupBlocks);
            }
        }

        private static void AddUniqueVisibleGroupEntries(
            List<List<BlockBehaviour>> memberEntries,
            List<BlockBehaviour> destination)
        {
            if (memberEntries == null) return;

            for (int i = 0; i < memberEntries.Count; i++)
            {
                AddUniqueVisibleBlocks(memberEntries[i], destination);
            }
        }

        private static void AddUniqueVisibleBlocks(List<BlockBehaviour> source, List<BlockBehaviour> destination)
        {
            if (source == null || destination == null) return;

            for (int i = 0; i < source.Count; i++)
            {
                BlockBehaviour bb = source[i];
                if (bb != null && !BlockVisibilityHelper.IsHidden(bb) && !destination.Contains(bb))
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
        public static void ClearAllState()
        {
            lastObservedSelection.Clear();
            selectedGroupIds.Clear();
            selectedFolderIds.Clear();
            selectedSortBucketKeys.Clear();
            lastSelectedUserGroupId = "";
            lastSelectedFolderId = "";
            ResetShiftBase();
            ClearAnchor();
            selectionVersion++;
        }

        public static bool IsSortBucketSelected(string bucketKey)
        {
            if (string.IsNullOrEmpty(bucketKey)) return false;
            return selectedSortBucketKeys.Contains(bucketKey);
        }

        public static void ClearSortSelection()
        {
            selectedSortBucketKeys.Clear();
            shiftBaseSortBucketKeys.Clear();
            if (anchorKind == OutlinerAnchorKind.SortHeader || anchorKind == OutlinerAnchorKind.SortMember)
            {
                ClearAnchor();
            }
        }

        public static void HandleSortListClick(int clickedIndex, List<SortSelectableRow> rows)
        {
            if (!Mod.IsEditingAvailable()) return;
            if (rows == null || clickedIndex < 0 || clickedIndex >= rows.Count) return;

            SortSelectableRow clicked = rows[clickedIndex];
            if (clicked == null) return;

            if (!clicked.IsBucketHeader)
            {
                if (clicked.Blocks == null || clicked.Blocks.Count == 0 || clicked.Blocks[0] == null)
                {
                    return;
                }
                if (BlockVisibilityHelper.IsEntryHidden(clicked.Blocks))
                {
                    return;
                }
            }

            selectedGroupIds.Clear();
            selectedFolderIds.Clear();

            if (IsShiftHeld())
            {
                int anchorIndex = FindSortAnchorIndex(rows);
                if (anchorIndex >= 0)
                {
                    EnsureShiftBaseCaptured();
                    List<BlockBehaviour> nextSelection = CopyNonNullList(shiftBaseSelection);
                    CopyStringListInto(shiftBaseSortBucketKeys, selectedSortBucketKeys);

                    int start = (anchorIndex < clickedIndex) ? anchorIndex : clickedIndex;
                    int end = (anchorIndex > clickedIndex) ? anchorIndex : clickedIndex;
                    bool bothHeaders = rows[anchorIndex].IsBucketHeader && clicked.IsBucketHeader;

                    for (int i = start; i <= end; i++)
                    {
                        SortSelectableRow r = rows[i];
                        if (r == null) continue;

                        if (!r.IsBucketHeader)
                        {
                            AddUniqueVisibleBlocks(r.Blocks, nextSelection);
                        }
                        else if (bothHeaders || i == anchorIndex || i == clickedIndex)
                        {
                            AddSelectedSortBucketKey(r.BucketKey);
                            AddUniqueVisibleGroupEntries(r.MemberEntries, nextSelection);
                        }
                    }

                    SelectBlocks(nextSelection);
                    return;
                }
            }

            if (IsCtrlHeld())
            {
                ResetShiftBase();
                List<BlockBehaviour> nextSelection = CopyCurrentSelection();

                if (!clicked.IsBucketHeader)
                {
                    selectedSortBucketKeys.Clear();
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
                        else if (!BlockVisibilityHelper.IsHidden(bb) && !nextSelection.Contains(bb))
                        {
                            nextSelection.Add(bb);
                        }
                    }

                    SelectBlocks(nextSelection);

                    if (!alreadySelected)
                    {
                        SetSortMemberAnchor(clicked.BucketKey, rep);
                    }
                    else if (anchorKind == OutlinerAnchorKind.SortMember &&
                             anchorSortBucketKey == clicked.BucketKey &&
                             anchorBlockGuid == rep.Guid)
                    {
                        ClearAnchor();
                    }
                }
                else
                {
                    List<BlockBehaviour> visibleBlocks = new List<BlockBehaviour>();
                    List<BlockBehaviour> visibleReps = new List<BlockBehaviour>();
                    CollectVisibleGroupBlocks(clicked.MemberEntries, visibleBlocks, visibleReps);

                    bool isMarked = selectedSortBucketKeys.Contains(clicked.BucketKey);
                    bool allRepsSelected = (visibleReps.Count > 0);
                    for (int i = 0; i < visibleReps.Count; i++)
                    {
                        if (!nextSelection.Contains(visibleReps[i]))
                        {
                            allRepsSelected = false;
                            break;
                        }
                    }

                    bool shouldDeselect = (visibleBlocks.Count == 0) ? isMarked : (isMarked || allRepsSelected);

                    if (shouldDeselect)
                    {
                        selectedSortBucketKeys.Remove(clicked.BucketKey);
                        for (int i = 0; i < visibleBlocks.Count; i++)
                        {
                            nextSelection.Remove(visibleBlocks[i]);
                        }
                        if (visibleBlocks.Count > 0)
                        {
                            SelectBlocks(nextSelection);
                        }
                        if (anchorKind == OutlinerAnchorKind.SortHeader &&
                            anchorSortBucketKey == clicked.BucketKey)
                        {
                            ClearAnchor();
                        }
                    }
                    else
                    {
                        AddSelectedSortBucketKey(clicked.BucketKey);
                        for (int i = 0; i < visibleBlocks.Count; i++)
                        {
                            if (!nextSelection.Contains(visibleBlocks[i]))
                            {
                                nextSelection.Add(visibleBlocks[i]);
                            }
                        }
                        if (visibleBlocks.Count > 0)
                        {
                            SelectBlocks(nextSelection);
                        }
                        SetSortHeaderAnchor(clicked.BucketKey);
                    }
                }
                return;
            }

            ResetShiftBase();
            List<BlockBehaviour> current = CopyCurrentSelection();
            if (!clicked.IsBucketHeader)
            {
                selectedSortBucketKeys.Clear();

                if (IsExactSelection(current, clicked.Blocks))
                {
                    ClearAnchor();
                    SelectBlocks(null);
                    return;
                }

                SetSortMemberAnchor(clicked.BucketKey, clicked.Blocks[0]);
                SelectBlocks(clicked.Blocks);
            }
            else
            {
                List<BlockBehaviour> visibleBlocks = new List<BlockBehaviour>();
                List<BlockBehaviour> unusedReps = new List<BlockBehaviour>();
                CollectVisibleGroupBlocks(clicked.MemberEntries, visibleBlocks, unusedReps);

                bool isOnlyThisSelected =
                    (selectedSortBucketKeys.Count == 1 && selectedSortBucketKeys[0] == clicked.BucketKey);

                if (visibleBlocks.Count == 0)
                {
                    if (isOnlyThisSelected && current.Count == 0)
                    {
                        selectedSortBucketKeys.Clear();
                        ClearAnchor();
                        return;
                    }
                    selectedSortBucketKeys.Clear();
                    AddSelectedSortBucketKey(clicked.BucketKey);
                    SetSortHeaderAnchor(clicked.BucketKey);
                    SelectBlocks(null);
                    return;
                }

                if ((isOnlyThisSelected || selectedSortBucketKeys.Count == 0) &&
                    IsExactSelection(current, visibleBlocks))
                {
                    selectedSortBucketKeys.Clear();
                    ClearAnchor();
                    SelectBlocks(null);
                    return;
                }

                selectedSortBucketKeys.Clear();
                AddSelectedSortBucketKey(clicked.BucketKey);
                SetSortHeaderAnchor(clicked.BucketKey);
                SelectBlocks(visibleBlocks);
            }
        }

        private static void AddSelectedSortBucketKey(string bucketKey)
        {
            if (string.IsNullOrEmpty(bucketKey)) return;
            selectedSortBucketKeys.Remove(bucketKey);
            selectedSortBucketKeys.Add(bucketKey);
        }

        private static int FindSortAnchorIndex(List<SortSelectableRow> rows)
        {
            if (anchorKind == OutlinerAnchorKind.None ||
                anchorKind == OutlinerAnchorKind.GroupHeader ||
                anchorKind == OutlinerAnchorKind.HierarchyFolder)
            {
                return -1;
            }

            if (anchorKind == OutlinerAnchorKind.SortHeader)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    SortSelectableRow r = rows[i];
                    if (r != null && r.IsBucketHeader && r.BucketKey == anchorSortBucketKey)
                    {
                        return i;
                    }
                }
                return -1;
            }

            if (anchorKind == OutlinerAnchorKind.SortMember)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    SortSelectableRow r = rows[i];
                    if (r != null && !r.IsBucketHeader &&
                        r.BucketKey == anchorSortBucketKey &&
                        r.RepGuid == anchorBlockGuid)
                    {
                        return i;
                    }
                }
                return -1;
            }

            for (int i = 0; i < rows.Count; i++)
            {
                SortSelectableRow r = rows[i];
                if (r == null || r.IsBucketHeader) continue;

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

        private static void SetSortHeaderAnchor(string bucketKey)
        {
            anchorKind = OutlinerAnchorKind.SortHeader;
            anchorGroupId = "";
            anchorFolderId = "";
            anchorSortBucketKey = (bucketKey != null) ? bucketKey : "";
            anchorBlockGuid = Guid.Empty;
            anchorRawBlock = null;
        }

        private static void SetSortMemberAnchor(string bucketKey, BlockBehaviour rep)
        {
            anchorKind = OutlinerAnchorKind.SortMember;
            anchorGroupId = "";
            anchorFolderId = "";
            anchorSortBucketKey = (bucketKey != null) ? bucketKey : "";
            anchorBlockGuid = (rep != null) ? rep.Guid : Guid.Empty;
            anchorRawBlock = rep;
        }

    }


}