using System;
using System.Collections.Generic;
using Modding;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OutlinerSpace
{
    public static class GroupListController
    {
        private const string GROUP_SCROLL_PATH = "MainPanel/GroupTab/ScrollView";
        private const string VIEWPORT_REL_PATH = "Viewport";
        private const string CONTENT_REL_PATH = "Viewport/Content";
        private const float BOTTOM_PADDING = 6f;
        private const float MEMBER_INDENT_X = 16f;

        private class RowData
        {
            public bool IsGroupHeader;
            public bool IsVirtualGroup;
            public OutlinerGroupData Group;
            public string GroupId;
            public int UserGroupIndex;
            public List<List<BlockBehaviour>> MemberEntries;
            public List<BlockBehaviour> BlockEntry;
            public BlockBehaviour Rep;
            public Guid RepGuid;
            public int PlacementIndex;
            public string CachedLabel;
        }

        private class UserGroupSpan
        {
            public int UserGroupIndex;
            public float TopY;
            public float BottomY;
        }

        private static RectTransform scrollViewRect;
        private static ScrollRect scrollRect;
        private static RectTransform viewportRect;
        private static RectTransform contentRect;
        private static GameObject scrollBackdrop;
        private static RectTransform insertLineRect;

        private static readonly VirtualRowPool rowPool = new VirtualRowPool();
        private static readonly List<RowData> rows = new List<RowData>();
        private static readonly List<VirtualRowLayout> rowLayouts = new List<VirtualRowLayout>();
        private static readonly List<OutlinerGroupData> activeGroups = new List<OutlinerGroupData>();
        private static readonly List<OutlinerSelectableRow> selectableRows = new List<OutlinerSelectableRow>();
        private static readonly List<UserGroupSpan> userGroupSpans = new List<UserGroupSpan>();

        // ドラッグ状態
        private static bool isDragging = false;
        private static bool draggingGroupHeaders = false;
        private static string dragSourceGroupId = "";
        private static readonly List<string> draggedGroupIds = new List<string>();
        private static readonly HashSet<string> draggedGroupIdSet = new HashSet<string>();
        private static readonly List<Guid> draggedBlockGuids = new List<Guid>();
        private static readonly HashSet<Guid> draggedBlockGuidSet = new HashSet<Guid>();
        private static PointerEventData lastDragEventData = null;

        private static bool hasValidDrop = false;
        private static bool dropIntoGroup = false;
        private static int dropTargetUserGroupIndex = -1;
        private static string dropTargetGroupId = "";
        private static Guid dropAnchorGuid = Guid.Empty;
        private static bool dropInsertAfter = false;

        private static int lastStructureSignature = 0;
        private static int lastDataVersion = -1;
        private static bool forceRebuild = true;
        private static int lastVisualSelectionVersion = -1;
        private static int lastVisualVisibilityVersion = -1;
        private static bool visualsDirty = true;

        public static bool NeedsImmediateRefresh
        {
            get { return forceRebuild; }
        }

        public static void BindUI(Transform projectRoot)
        {
            ClearUI();
            if (projectRoot == null) return;

            Transform svTransform = projectRoot.Find(GROUP_SCROLL_PATH);
            if (svTransform == null)
            {
                ModConsole.Log("Outliner : '" + GROUP_SCROLL_PATH + "' が見つかりません。");
                return;
            }
            scrollViewRect = svTransform.GetComponent<RectTransform>();
            scrollRect = svTransform.GetComponent<ScrollRect>();

            Transform vpTransform = svTransform.Find(VIEWPORT_REL_PATH);
            if (vpTransform != null)
            {
                viewportRect = vpTransform.GetComponent<RectTransform>();
            }

            Transform contentTransform = svTransform.Find(CONTENT_REL_PATH);
            if (contentTransform == null)
            {
                ModConsole.Log("Outliner : GroupTab 内に 'Viewport/Content' が見つかりません。");
                return;
            }

            contentRect = contentTransform.GetComponent<RectTransform>();
            if (contentRect == null) return;

            ElementTemplates.ConfigureScrollViewLayout(svTransform, viewportRect, contentRect);
            contentRect.pivot = new Vector2(contentRect.pivot.x, 1f);
            ElementTemplates.DestroyAllChildren(contentRect);
            scrollBackdrop = ElementTemplates.InstantiateScrollBackdrop(contentRect, "ScrollBackdrop");
            insertLineRect = DragDropHelper.CreateInsertLine(contentRect, "GroupInsertLine");

            rowPool.Configure(
                contentRect,
                viewportRect,
                scrollViewRect,
                "GroupRow",
                true,
                OnRowClicked,
                OnRowHideClicked,
                OnRowExpandClicked,
                OnRowFocusClicked,
                OnRowBeginDrag,
                OnRowDrag,
                OnRowEndDrag,
                OnRowCancelDrag,
                BindPooledRow,
                UpdatePooledRowVisual
            );

            forceRebuild = true;
            RefreshIfNeeded(null);
        }

        public static void ClearUI()
        {
            CancelDrag();
            rowPool.Clear();
            ClearDataLists();
            ElementTemplates.DestroyGameObjectSafe(scrollBackdrop);
            scrollBackdrop = null;
            if (insertLineRect != null)
            {
                ElementTemplates.DestroyGameObjectSafe(insertLineRect.gameObject);
                insertLineRect = null;
            }
            scrollViewRect = null;
            scrollRect = null;
            viewportRect = null;
            contentRect = null;
            lastStructureSignature = 0;
            lastDataVersion = -1;
            forceRebuild = true;
            lastVisualSelectionVersion = -1;
            lastVisualVisibilityVersion = -1;
            visualsDirty = true;
        }

        public static void RequestRebuild()
        {
            forceRebuild = true;
        }

        public static void GetExpandAllState(out bool hasContainers, out bool anyExpanded)
        {
            hasContainers = false;
            anyExpanded = false;

            for (int i = 0; i < activeGroups.Count; i++)
            {
                OutlinerGroupData g = activeGroups[i];
                if (g == null) continue;

                hasContainers = true;
                if (g.IsExpanded)
                {
                    anyExpanded = true;
                    break;
                }
            }
        }

        public static void ToggleExpandAll()
        {
            bool hasContainers;
            bool anyExpanded;
            GetExpandAllState(out hasContainers, out anyExpanded);
            if (!hasContainers) return;

            bool nextExpanded = !anyExpanded;
            bool changed = false;
            for (int i = 0; i < activeGroups.Count; i++)
            {
                OutlinerGroupData g = activeGroups[i];
                if (g != null && g.IsExpanded != nextExpanded)
                {
                    g.IsExpanded = nextExpanded;
                    changed = true;
                }
            }

            if (changed)
            {
                OutlinerState.MarkDirty();
                RequestRebuild();
            }
        }

        public static void Tick(List<BlockBehaviour> blocks)
        {
            if (contentRect == null || !ElementTemplates.HasBlockTemplate || !ElementTemplates.HasFileTemplate)
            {
                return;
            }
            if (!Mod.CanUseMod()) return;

            if (isDragging)
            {
                if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1))
                {
                    CancelDrag();
                }
                else if (lastDragEventData != null &&
                         DragDropHelper.UpdateEdgeAutoScroll(scrollRect, viewportRect, contentRect, lastDragEventData))
                {
                    rowPool.UpdateViewport();
                    UpdateDropPreview(lastDragEventData);
                }
                else
                {
                    rowPool.UpdateViewport();
                }

                UpdateRowVisuals(true);
                return;
            }

            if (blocks != null)
            {
                RefreshIfNeeded(blocks);
            }
            rowPool.UpdateViewport();
            UpdateRowVisuals(false);
        }

        private static void RefreshIfNeeded(List<BlockBehaviour> blocks)
        {
            if (contentRect == null || !ElementTemplates.HasBlockTemplate || !ElementTemplates.HasFileTemplate)
            {
                return;
            }

            List<BlockBehaviour> sourceBlocks = blocks;
            if (sourceBlocks == null)
            {
                Machine machine = Mod.GetLocalMachine();
                if (machine == null || machine.BuildingBlocks == null) return;
                sourceBlocks = machine.BuildingBlocks;
            }

            int signature = ElementTemplates.ComputeStructureSignature(sourceBlocks);
            int version = OutlinerState.DataVersion;

            if (!forceRebuild && signature == lastStructureSignature && version == lastDataVersion)
            {
                return;
            }

            lastStructureSignature = signature;
            lastDataVersion = version;
            forceRebuild = false;
            RebuildGroupList(sourceBlocks);
        }

        private static void RebuildGroupList(List<BlockBehaviour> allBlocks)
        {
            ClearDataLists();

            List<ResolvedGroupEntry> groups = OutlinerState.BuildResolvedGroups(allBlocks);
            RowMetrics fileMetrics = ElementTemplates.FileMetrics;
            RowMetrics blockMetrics = ElementTemplates.BlockMetrics;
            float spacing = ElementTemplates.RowSpacing;
            float cursorY = ElementTemplates.TopPadding;
            int userGroupCounter = 0;

            for (int i = 0; i < groups.Count; i++)
            {
                ResolvedGroupEntry resolved = groups[i];
                if (resolved == null || resolved.Group == null) continue;

                OutlinerGroupData group = resolved.Group;
                int memberCount = resolved.MemberEntries.Count;
                int currentUserGroupIndex = group.IsVirtual ? -1 : userGroupCounter++;
                activeGroups.Add(group);

                float groupTopY = cursorY;
                float groupBottomY = groupTopY + fileMetrics.Height;
                cursorY = groupBottomY + spacing;

                UserGroupSpan span = null;
                if (!group.IsVirtual)
                {
                    span = new UserGroupSpan();
                    span.UserGroupIndex = currentUserGroupIndex;
                    span.TopY = groupTopY;
                    span.BottomY = groupBottomY;
                    userGroupSpans.Add(span);
                }

                RowData groupData = new RowData();
                groupData.IsGroupHeader = true;
                groupData.IsVirtualGroup = group.IsVirtual;
                groupData.Group = group;
                groupData.GroupId = group.Id;
                groupData.UserGroupIndex = currentUserGroupIndex;
                groupData.MemberEntries = resolved.MemberEntries;
                rows.Add(groupData);

                VirtualRowLayout groupLayout = new VirtualRowLayout();
                groupLayout.IsFileRow = true;
                groupLayout.TopY = groupTopY;
                groupLayout.BottomY = groupBottomY;
                groupLayout.IndentX = 0f;
                rowLayouts.Add(groupLayout);

                OutlinerSelectableRow groupSelRow = new OutlinerSelectableRow();
                groupSelRow.IsGroupHeader = true;
                groupSelRow.GroupId = group.Id;
                groupSelRow.MemberEntries = resolved.MemberEntries;
                selectableRows.Add(groupSelRow);

                if (!group.IsExpanded) continue;

                for (int j = 0; j < memberCount; j++)
                {
                    List<BlockBehaviour> entry = resolved.MemberEntries[j];
                    if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                    int placementIndex = resolved.PlacementIndices[j];
                    BlockBehaviour rep = entry[0];

                    float blockTopY = cursorY;
                    float blockBottomY = blockTopY + blockMetrics.Height;
                    cursorY = blockBottomY + spacing;

                    if (span != null)
                    {
                        span.BottomY = blockBottomY;
                    }

                    RowData memberData = new RowData();
                    memberData.IsGroupHeader = false;
                    memberData.IsVirtualGroup = group.IsVirtual;
                    memberData.Group = group;
                    memberData.GroupId = group.Id;
                    memberData.UserGroupIndex = currentUserGroupIndex;
                    memberData.BlockEntry = entry;
                    memberData.Rep = rep;
                    memberData.RepGuid = rep.Guid;
                    memberData.PlacementIndex = placementIndex;
                    rows.Add(memberData);

                    VirtualRowLayout memberLayout = new VirtualRowLayout();
                    memberLayout.IsFileRow = false;
                    memberLayout.TopY = blockTopY;
                    memberLayout.BottomY = blockBottomY;
                    memberLayout.IndentX = MEMBER_INDENT_X;
                    rowLayouts.Add(memberLayout);

                    OutlinerSelectableRow memberSelRow = new OutlinerSelectableRow();
                    memberSelRow.IsGroupHeader = false;
                    memberSelRow.GroupId = group.Id;
                    memberSelRow.RepGuid = rep.Guid;
                    memberSelRow.Blocks = entry;
                    selectableRows.Add(memberSelRow);
                }
            }

            float minHeight = ElementTemplates.GetMinContentHeight(viewportRect, scrollViewRect);
            float neededHeight = cursorY + BOTTOM_PADDING;
            float finalHeight = (neededHeight > minHeight) ? neededHeight : minHeight;
            contentRect.sizeDelta = new Vector2(contentRect.sizeDelta.x, finalHeight);
            ClampContentScrollPosition(finalHeight, minHeight);

            if (scrollBackdrop != null)
            {
                scrollBackdrop.transform.SetAsFirstSibling();
            }

            lastVisualSelectionVersion = BlockSelectionHelper.SelectionVersion;
            lastVisualVisibilityVersion = BlockVisibilityHelper.VisibilityVersion;
            visualsDirty = false;

            HashSet<BlockBehaviour> selectedSet = BlockSelectionHelper.BuildSelectedSet();
            rowPool.SetLayoutsAndRefresh(rowLayouts, selectedSet);
        }

        private static void ClampContentScrollPosition(float contentHeight, float viewportHeight)
        {
            if (contentRect == null) return;
            if (!Mathf.Approximately(contentRect.anchorMin.y, 1f) || !Mathf.Approximately(contentRect.anchorMax.y, 1f))
            {
                return;
            }

            float maxScroll = Mathf.Max(0f, contentHeight - viewportHeight);
            Vector2 pos = contentRect.anchoredPosition;
            float clampedY = Mathf.Clamp(pos.y, 0f, maxScroll);
            if (!Mathf.Approximately(pos.y, clampedY))
            {
                contentRect.anchoredPosition = new Vector2(pos.x, clampedY);
            }
        }

        // ------------------------------------------------------------------
        // 仮想プール行コールバック
        // ------------------------------------------------------------------

        private static void BindPooledRow(int dataIndex, PooledRowItem item)
        {
            if (dataIndex < 0 || dataIndex >= rows.Count || item == null) return;

            RowData data = rows[dataIndex];
            if (data == null) return;

            if (data.CachedLabel == null)
            {
                if (data.IsGroupHeader)
                {
                    int cnt = (data.MemberEntries != null) ? data.MemberEntries.Count : 0;
                    data.CachedLabel = data.Group.Name + " (" + cnt + ")";
                }
                else
                {
                    int partCount = (data.BlockEntry != null) ? data.BlockEntry.Count : 1;
                    data.CachedLabel = ElementTemplates.FormatBlockLabel(data.PlacementIndex, data.Rep, partCount);
                }
            }

            if (item.LabelText != null && item.LabelText.text != data.CachedLabel)
            {
                item.LabelText.text = data.CachedLabel;
            }

            if (data.IsGroupHeader && item.ExpandIconRect != null && data.Group != null)
            {
                float angleZ = data.Group.IsExpanded ? 0f : UIController.COLLAPSED_ICON_ANGLE_Z;
                Vector3 euler = item.ExpandIconRect.localEulerAngles;
                if (!Mathf.Approximately(euler.z, angleZ))
                {
                    item.ExpandIconRect.localEulerAngles = new Vector3(0f, 0f, angleZ);
                }
            }
        }

        private static void UpdatePooledRowVisual(
            int dataIndex,
            PooledRowItem item,
            HashSet<BlockBehaviour> selectedSet)
        {
            if (dataIndex < 0 || dataIndex >= rows.Count || item == null) return;

            RowData data = rows[dataIndex];
            if (data == null) return;

            if (data.IsGroupHeader)
            {
                bool isExplicitSelected = BlockSelectionHelper.IsGroupSelected(data.GroupId);
                bool isDropTarget = isDragging && hasValidDrop && dropIntoGroup && dropTargetGroupId == data.GroupId;

                if (!ElementTemplates.UpdateContainerHeaderVisual(
                    data.MemberEntries,
                    isExplicitSelected,
                    isDropTarget,
                    item.BackgroundImage,
                    item.NormalColor,
                    item.LabelText,
                    item.NormalTextColor,
                    item.HideButton,
                    selectedSet))
                {
                    forceRebuild = true;
                }

                bool isDraggedRow = isDragging && draggingGroupHeaders && draggedGroupIdSet.Contains(data.GroupId);
                DragDropHelper.SetRowDraggedVisual(item.RowObject, isDraggedRow);
            }
            else
            {
                if (!ElementTemplates.UpdateBlockRowVisual(
                    data.BlockEntry,
                    item.BackgroundImage,
                    item.NormalColor,
                    item.LabelText,
                    item.NormalTextColor,
                    item.HideButton,
                    selectedSet))
                {
                    forceRebuild = true;
                }

                bool isDraggedRow = isDragging &&
                                    !draggingGroupHeaders &&
                                    data.GroupId == dragSourceGroupId &&
                                    draggedBlockGuidSet.Contains(data.RepGuid);
                DragDropHelper.SetRowDraggedVisual(item.RowObject, isDraggedRow);
            }
        }

        private static void OnRowClicked(int dataIndex)
        {
            if (dataIndex < 0 || dataIndex >= selectableRows.Count) return;

            BlockSelectionHelper.HandleGroupListClick(dataIndex, selectableRows);
            visualsDirty = true;
        }

        private static void OnRowHideClicked(int dataIndex)
        {
            if (dataIndex < 0 || dataIndex >= rows.Count) return;

            RowData data = rows[dataIndex];
            if (data == null) return;

            if (data.IsGroupHeader)
            {
                bool nextHide = !ElementTemplates.AreAllEntriesHidden(data.MemberEntries);
                BlockVisibilityHelper.SetGroupHidden(data.MemberEntries, nextHide);
            }
            else
            {
                bool nextHide = !BlockVisibilityHelper.IsEntryHidden(data.BlockEntry);
                BlockVisibilityHelper.SetEntryHidden(data.BlockEntry, nextHide);
            }
        }

        private static void OnRowExpandClicked(int dataIndex)
        {
            if (dataIndex < 0 || dataIndex >= rows.Count) return;

            RowData data = rows[dataIndex];
            if (data == null || !data.IsGroupHeader || data.Group == null) return;

            data.Group.IsExpanded = !data.Group.IsExpanded;
            RequestRebuild();
        }

        private static void OnRowFocusClicked(int dataIndex)
        {
            if (dataIndex < 0 || dataIndex >= rows.Count) return;

            RowData data = rows[dataIndex];
            if (data == null || data.IsGroupHeader || data.Rep == null) return;

            CameraHelper.FocusBlock(data.Rep);
        }

        // ------------------------------------------------------------------
        // ドラッグ＆ドロップ
        // ------------------------------------------------------------------

        private static void OnRowBeginDrag(int rowIndex, PointerEventData eventData)
        {
            if (!Mod.IsEditingAvailable() || !Mod.CanUseMod()) return;
            if (rowIndex < 0 || rowIndex >= rows.Count) return;

            RowData grabbed = rows[rowIndex];
            if (grabbed == null) return;

            draggedGroupIds.Clear();
            draggedGroupIdSet.Clear();
            draggedBlockGuids.Clear();
            draggedBlockGuidSet.Clear();
            dragSourceGroupId = grabbed.GroupId;

            if (grabbed.IsGroupHeader)
            {
                if (grabbed.IsVirtualGroup) return;

                draggingGroupHeaders = true;
                if (BlockSelectionHelper.IsGroupSelected(grabbed.GroupId))
                {
                    List<string> selectedGroups = BlockSelectionHelper.GetSelectedUserGroupIds();
                    for (int i = 0; i < selectedGroups.Count; i++)
                    {
                        if (draggedGroupIdSet.Add(selectedGroups[i]))
                        {
                            draggedGroupIds.Add(selectedGroups[i]);
                        }
                    }
                }
                else if (draggedGroupIdSet.Add(grabbed.GroupId))
                {
                    draggedGroupIds.Add(grabbed.GroupId);
                }

                if (draggedGroupIds.Count == 0) return;
            }
            else
            {
                draggingGroupHeaders = false;
                List<Guid> selectedGuids = BlockSelectionHelper.GetSelectedLogicalRepGuids();
                HashSet<Guid> selectedSet = new HashSet<Guid>(selectedGuids);

                if (selectedSet.Contains(grabbed.RepGuid))
                {
                    for (int i = 0; i < rows.Count; i++)
                    {
                        RowData m = rows[i];
                        if (m != null && !m.IsGroupHeader &&
                            m.GroupId == dragSourceGroupId &&
                            selectedSet.Contains(m.RepGuid) &&
                            draggedBlockGuidSet.Add(m.RepGuid))
                        {
                            draggedBlockGuids.Add(m.RepGuid);
                        }
                    }
                    for (int i = 0; i < selectedGuids.Count; i++)
                    {
                        if (draggedBlockGuidSet.Add(selectedGuids[i]))
                        {
                            draggedBlockGuids.Add(selectedGuids[i]);
                        }
                    }
                }
                else if (grabbed.RepGuid != Guid.Empty && draggedBlockGuidSet.Add(grabbed.RepGuid))
                {
                    draggedBlockGuids.Add(grabbed.RepGuid);
                }

                if (draggedBlockGuids.Count == 0) return;
            }

            rowPool.PinRow(rowIndex);
            isDragging = true;
            lastDragEventData = eventData;
            hasValidDrop = false;
            dropIntoGroup = false;
            DragDropHelper.SetDragging(true);
            UpdateDropPreview(eventData);
            UpdateRowVisuals(true);
        }

        private static void OnRowDrag(int rowIndex, PointerEventData eventData)
        {
            if (!isDragging) return;
            lastDragEventData = eventData;
            UpdateDropPreview(eventData);
        }

        private static void OnRowEndDrag(int rowIndex, PointerEventData eventData)
        {
            if (!isDragging) return;

            UpdateDropPreview(eventData);

            bool shouldCommit = hasValidDrop;
            bool wasGroupDrag = draggingGroupHeaders;
            int targetGroupIdx = dropTargetUserGroupIndex;
            string sourceId = dragSourceGroupId;
            string targetId = dropTargetGroupId;
            Guid anchorGuid = dropAnchorGuid;
            bool insertAfter = dropInsertAfter;
            bool expandTarget = dropIntoGroup;
            bool isAddMode = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            List<string> groupIdsCopy = new List<string>(draggedGroupIds);
            List<Guid> blockGuidsCopy = new List<Guid>(draggedBlockGuids);

            CancelDrag();

            if (!shouldCommit) return;

            bool changed;
            if (wasGroupDrag)
            {
                changed = OutlinerState.ReorderUserGroups(groupIdsCopy, targetGroupIdx);
            }
            else
            {
                if (isAddMode && targetId == OutlinerState.UNGROUPED_GROUP_ID)
                {
                    return;
                }

                string effectiveSourceId = isAddMode ? "" : sourceId;
                changed = OutlinerState.MoveBlocksInGroups(
                    blockGuidsCopy,
                    effectiveSourceId,
                    targetId,
                    anchorGuid,
                    insertAfter,
                    expandTarget
                );
            }

            if (changed)
            {
                RequestRebuild();
            }
        }

        private static void OnRowCancelDrag(int rowIndex)
        {
            CancelDrag();
        }

        private static void CancelDrag()
        {
            isDragging = false;
            draggingGroupHeaders = false;
            dragSourceGroupId = "";
            hasValidDrop = false;
            dropIntoGroup = false;
            dropTargetUserGroupIndex = -1;
            dropTargetGroupId = "";
            dropAnchorGuid = Guid.Empty;
            dropInsertAfter = false;
            lastDragEventData = null;
            draggedGroupIds.Clear();
            draggedGroupIdSet.Clear();
            draggedBlockGuids.Clear();
            draggedBlockGuidSet.Clear();
            rowPool.UnpinAll();
            DragDropHelper.SetDragging(false);
            DragDropHelper.HideInsertLine(insertLineRect);
            visualsDirty = true;
        }

        private static void UpdateDropPreview(PointerEventData eventData)
        {
            hasValidDrop = false;
            dropIntoGroup = false;
            dropTargetUserGroupIndex = -1;
            dropTargetGroupId = "";
            dropAnchorGuid = Guid.Empty;
            dropInsertAfter = false;

            if (!isDragging || rows.Count == 0)
            {
                DragDropHelper.HideInsertLine(insertLineRect);
                return;
            }

            float yFromTop;
            if (!DragDropHelper.TryGetContentYFromTop(contentRect, eventData, out yFromTop))
            {
                DragDropHelper.HideInsertLine(insertLineRect);
                return;
            }

            float halfSpacing = ElementTemplates.RowSpacing * 0.5f;

            // ユーザーグループ見出しの並び替え
            if (draggingGroupHeaders)
            {
                if (userGroupSpans.Count == 0)
                {
                    DragDropHelper.HideInsertLine(insertLineRect);
                    return;
                }

                int targetIdx = userGroupSpans.Count;
                float lineY = userGroupSpans[userGroupSpans.Count - 1].BottomY + halfSpacing;

                for (int i = 0; i < userGroupSpans.Count; i++)
                {
                    UserGroupSpan s = userGroupSpans[i];
                    if (yFromTop <= s.BottomY + halfSpacing)
                    {
                        float midY = (s.TopY + s.BottomY) * 0.5f;
                        if (yFromTop < midY)
                        {
                            targetIdx = s.UserGroupIndex;
                            lineY = s.TopY - halfSpacing;
                        }
                        else
                        {
                            targetIdx = s.UserGroupIndex + 1;
                            lineY = s.BottomY + halfSpacing;
                        }
                        break;
                    }
                }

                hasValidDrop = true;
                dropTargetUserGroupIndex = targetIdx;
                DragDropHelper.ShowInsertLine(insertLineRect, ElementTemplates.FileMetrics, lineY, 0f);
                return;
            }

            // ブロック行のグループ間移動・並び替え（二分探索）
            int hitIdx = rowPool.FindRowIndexAtY(yFromTop, halfSpacing);
            if (hitIdx < 0 || hitIdx >= rows.Count)
            {
                hitIdx = rows.Count - 1;
            }

            RowData hitRow = rows[hitIdx];
            VirtualRowLayout hitLayout = rowLayouts[hitIdx];

            if (hitRow.IsVirtualGroup)
            {
                if (dragSourceGroupId == OutlinerState.UNGROUPED_GROUP_ID)
                {
                    DragDropHelper.HideInsertLine(insertLineRect);
                    return;
                }

                hasValidDrop = true;
                dropIntoGroup = true;
                dropTargetGroupId = OutlinerState.UNGROUPED_GROUP_ID;
                DragDropHelper.HideInsertLine(insertLineRect);
                return;
            }

            if (hitRow.IsGroupHeader)
            {
                hasValidDrop = true;
                dropIntoGroup = true;
                dropTargetGroupId = hitRow.GroupId;
                dropAnchorGuid = Guid.Empty;
                DragDropHelper.HideInsertLine(insertLineRect);
                return;
            }

            float height = Mathf.Max(1f, hitLayout.BottomY - hitLayout.TopY);
            float rel = Mathf.Clamp01((yFromTop - hitLayout.TopY) / height);

            hasValidDrop = true;
            dropIntoGroup = false;
            dropTargetGroupId = hitRow.GroupId;
            dropAnchorGuid = hitRow.RepGuid;
            dropInsertAfter = (rel >= 0.5f);

            float memberLineY = dropInsertAfter ? (hitLayout.BottomY + halfSpacing) : (hitLayout.TopY - halfSpacing);
            DragDropHelper.ShowInsertLine(insertLineRect, ElementTemplates.BlockMetrics, memberLineY, MEMBER_INDENT_X);
        }

        // ------------------------------------------------------------------
        // 表示更新・クリア
        // ------------------------------------------------------------------

        private static void UpdateRowVisuals(bool force)
        {
            if (rows.Count == 0) return;

            int selVer = BlockSelectionHelper.SelectionVersion;
            int visVer = BlockVisibilityHelper.VisibilityVersion;
            if (!force &&
                !visualsDirty &&
                selVer == lastVisualSelectionVersion &&
                visVer == lastVisualVisibilityVersion)
            {
                return;
            }

            lastVisualSelectionVersion = selVer;
            lastVisualVisibilityVersion = visVer;
            visualsDirty = false;

            HashSet<BlockBehaviour> selectedSet = BlockSelectionHelper.BuildSelectedSet();
            rowPool.UpdateVisibleVisuals(selectedSet);
        }

        private static void ClearDataLists()
        {
            rows.Clear();
            rowLayouts.Clear();
            activeGroups.Clear();
            selectableRows.Clear();
            userGroupSpans.Clear();
        }
    }
}