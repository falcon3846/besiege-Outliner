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

        private class GroupRowView
        {
            public string GroupId;
            public Image BackgroundImage;
            public Color NormalColor;
            public Text LabelText;
            public Color NormalTextColor;
            public HideButtonRefs HideButton;
            public List<List<BlockBehaviour>> MemberEntries;
        }

        private class MemberRowView
        {
            public Image BackgroundImage;
            public Color NormalColor;
            public Text LabelText;
            public Color NormalTextColor;
            public HideButtonRefs HideButton;
            public List<BlockBehaviour> Group;
        }

        private class DragRowMeta
        {
            public GameObject RowObject;
            public bool IsGroupHeader;
            public bool IsVirtualGroup;
            public string GroupId;
            public int UserGroupIndex;
            public Guid RepGuid;
            public float TopY;
            public float BottomY;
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

        private static readonly List<GameObject> activeRows = new List<GameObject>();
        private static readonly List<OutlinerGroupData> activeGroups = new List<OutlinerGroupData>();
        private static readonly List<GroupRowView> groupRowViews = new List<GroupRowView>();
        private static readonly List<MemberRowView> memberRowViews = new List<MemberRowView>();
        private static readonly List<OutlinerSelectableRow> selectableRows = new List<OutlinerSelectableRow>();
        private static readonly List<DragRowMeta> dragRows = new List<DragRowMeta>();
        private static readonly List<UserGroupSpan> userGroupSpans = new List<UserGroupSpan>();

        // ドラッグ状態
        private static bool isDragging = false;
        private static bool draggingGroupHeaders = false;
        private static string dragSourceGroupId = "";
        private static readonly List<string> draggedGroupIds = new List<string>();
        private static readonly List<Guid> draggedBlockGuids = new List<Guid>();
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

            contentRect.pivot = new Vector2(contentRect.pivot.x, 1f);
            ElementTemplates.DestroyAllChildren(contentRect);
            scrollBackdrop = ElementTemplates.InstantiateScrollBackdrop(contentRect, "ScrollBackdrop");
            insertLineRect = DragDropHelper.CreateInsertLine(contentRect, "GroupInsertLine");

            forceRebuild = true;
            RefreshIfNeeded(null);
        }

        public static void ClearUI()
        {
            CancelDrag();
            DestroyActiveRows();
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
        public static bool NeedsImmediateRefresh
        {
            get { return forceRebuild; }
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
                    UpdateDropPreview(lastDragEventData);
                }

                UpdateRowVisuals(true);
                return;
            }

            if (blocks != null)
            {
                RefreshIfNeeded(blocks);
            }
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
                Machine machine = Machine.Active();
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
            DestroyActiveRows();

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

                GameObject groupRow = ElementTemplates.InstantiateFileRow(
                    contentRect,
                    "GroupRow_" + (i + 1)
                );
                if (groupRow == null) continue;
                activeGroups.Add(group);

                float groupTopY = cursorY;
                ElementTemplates.ApplyRowRect(
                    groupRow.GetComponent<RectTransform>(),
                    fileMetrics,
                    groupTopY,
                    0f
                );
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

                Text groupText = ElementTemplates.FindRowText(groupRow.transform);
                Color groupNormalTextColor = Color.black;
                if (groupText != null)
                {
                    groupText.text = group.Name + " (" + memberCount + ")";
                    groupNormalTextColor = groupText.color;
                }

                Image groupBg = groupRow.GetComponent<Image>();
                Color groupNormalColor = (groupBg != null) ? groupBg.color : Color.clear;

                int groupRowIndex = selectableRows.Count;
                OutlinerSelectableRow groupSelRow = new OutlinerSelectableRow();
                groupSelRow.IsGroupHeader = true;
                groupSelRow.GroupId = group.Id;
                groupSelRow.MemberEntries = resolved.MemberEntries;
                selectableRows.Add(groupSelRow);

                DragRowMeta groupMeta = new DragRowMeta();
                groupMeta.RowObject = groupRow;
                groupMeta.IsGroupHeader = true;
                groupMeta.IsVirtualGroup = group.IsVirtual;
                groupMeta.GroupId = group.Id;
                groupMeta.UserGroupIndex = currentUserGroupIndex;
                groupMeta.TopY = groupTopY;
                groupMeta.BottomY = groupBottomY;
                dragRows.Add(groupMeta);

                int capturedGroupRowIndex = groupRowIndex;
                ElementTemplates.AttachRowClick(groupRow, groupBg, delegate
                {
                    BlockSelectionHelper.HandleGroupListClick(capturedGroupRowIndex, selectableRows);
                    visualsDirty = true;
                });

                DragDropHelper.AttachDragHandle(
                    groupRow.transform,
                    capturedGroupRowIndex,
                    OnRowBeginDrag,
                    OnRowDrag,
                    OnRowEndDrag,
                    OnRowCancelDrag
                );

                HideButtonRefs groupHideBtn = ElementTemplates.FindHideButton(groupRow.transform);
                if (groupHideBtn.Button != null)
                {
                    ElementTemplates.DisableNavigation(groupHideBtn.Button);

                    List<List<BlockBehaviour>> capturedMembers = resolved.MemberEntries;
                    groupHideBtn.Button.onClick.AddListener(delegate
                    {
                        bool nextHide = !ElementTemplates.AreAllEntriesHidden(capturedMembers);
                        BlockVisibilityHelper.SetGroupHidden(capturedMembers, nextHide);
                    });
                }
                ElementTemplates.ApplyHideIcons(groupHideBtn, ElementTemplates.AreAllEntriesHidden(resolved.MemberEntries));

                OutlinerGroupData capturedGroup = group;
                ElementTemplates.BindExpandButton(groupRow.transform, group.IsExpanded, delegate
                {
                    capturedGroup.IsExpanded = !capturedGroup.IsExpanded;
                    RequestRebuild();
                });

                GroupRowView groupView = new GroupRowView();
                groupView.GroupId = group.Id;
                groupView.BackgroundImage = groupBg;
                groupView.NormalColor = groupNormalColor;
                groupView.LabelText = groupText;
                groupView.NormalTextColor = groupNormalTextColor;
                groupView.HideButton = groupHideBtn;
                groupView.MemberEntries = resolved.MemberEntries;
                groupRowViews.Add(groupView);

                activeRows.Add(groupRow);

                if (!group.IsExpanded) continue;

                for (int j = 0; j < memberCount; j++)
                {
                    List<BlockBehaviour> entry = resolved.MemberEntries[j];
                    if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                    int placementIndex = resolved.PlacementIndices[j];
                    BlockBehaviour rep = entry[0];

                    GameObject blockRow = ElementTemplates.InstantiateBlockRow(
                        contentRect,
                        "GroupMemberRow_" + (i + 1) + "_" + (j + 1)
                    );
                    if (blockRow == null) continue;

                    float blockTopY = cursorY;
                    ElementTemplates.ApplyRowRect(
                        blockRow.GetComponent<RectTransform>(),
                        blockMetrics,
                        blockTopY,
                        MEMBER_INDENT_X
                    );
                    float blockBottomY = blockTopY + blockMetrics.Height;
                    cursorY = blockBottomY + spacing;

                    if (span != null)
                    {
                        span.BottomY = blockBottomY;
                    }

                    Text blockText = ElementTemplates.FindRowText(blockRow.transform);
                    Color blockNormalTextColor = Color.white;
                    if (blockText != null)
                    {
                        blockText.text = ElementTemplates.FormatBlockLabel(placementIndex, rep, entry.Count);
                        blockNormalTextColor = blockText.color;
                    }

                    Image blockBg = blockRow.GetComponent<Image>();
                    Color blockNormalColor = (blockBg != null) ? blockBg.color : Color.clear;

                    int memberRowIndex = selectableRows.Count;
                    OutlinerSelectableRow memberSelRow = new OutlinerSelectableRow();
                    memberSelRow.IsGroupHeader = false;
                    memberSelRow.GroupId = group.Id;
                    memberSelRow.RepGuid = rep.Guid;
                    memberSelRow.Blocks = entry;
                    selectableRows.Add(memberSelRow);

                    DragRowMeta memberMeta = new DragRowMeta();
                    memberMeta.RowObject = blockRow;
                    memberMeta.IsGroupHeader = false;
                    memberMeta.IsVirtualGroup = group.IsVirtual;
                    memberMeta.GroupId = group.Id;
                    memberMeta.UserGroupIndex = currentUserGroupIndex;
                    memberMeta.RepGuid = rep.Guid;
                    memberMeta.TopY = blockTopY;
                    memberMeta.BottomY = blockBottomY;
                    dragRows.Add(memberMeta);

                    int capturedMemberRowIndex = memberRowIndex;
                    BlockBehaviour capturedRep = rep;
                    ElementTemplates.AttachRowClick(blockRow, blockBg, delegate
                    {
                        BlockSelectionHelper.HandleGroupListClick(capturedMemberRowIndex, selectableRows);
                        visualsDirty = true;
                    });
                    ElementTemplates.BindChildButtonClick(blockRow.transform, "BlockButton", delegate
                    {
                        CameraHelper.FocusBlock(capturedRep);
                    });

                    DragDropHelper.AttachDragHandle(
                        blockRow.transform,
                        capturedMemberRowIndex,
                        OnRowBeginDrag,
                        OnRowDrag,
                        OnRowEndDrag,
                        OnRowCancelDrag
                    );

                    HideButtonRefs memberHideBtn = ElementTemplates.FindHideButton(blockRow.transform);
                    if (memberHideBtn.Button != null)
                    {
                        ElementTemplates.DisableNavigation(memberHideBtn.Button);

                        List<BlockBehaviour> capturedEntry = entry;
                        memberHideBtn.Button.onClick.AddListener(delegate
                        {
                            bool nextHide = !BlockVisibilityHelper.IsEntryHidden(capturedEntry);
                            BlockVisibilityHelper.SetEntryHidden(capturedEntry, nextHide);
                        });
                    }
                    ElementTemplates.ApplyHideIcons(memberHideBtn, BlockVisibilityHelper.IsEntryHidden(entry));

                    MemberRowView memberView = new MemberRowView();
                    memberView.BackgroundImage = blockBg;
                    memberView.NormalColor = blockNormalColor;
                    memberView.LabelText = blockText;
                    memberView.NormalTextColor = blockNormalTextColor;
                    memberView.HideButton = memberHideBtn;
                    memberView.Group = entry;
                    memberRowViews.Add(memberView);

                    activeRows.Add(blockRow);
                }
            }

            float minHeight = ElementTemplates.GetMinContentHeight(viewportRect, scrollViewRect);
            float neededHeight = cursorY + BOTTOM_PADDING;
            float finalHeight = (neededHeight > minHeight) ? neededHeight : minHeight;
            contentRect.sizeDelta = new Vector2(contentRect.sizeDelta.x, finalHeight);

            if (scrollBackdrop != null)
            {
                scrollBackdrop.transform.SetAsFirstSibling();
            }

            UpdateRowVisuals(true);
        }

        // ------------------------------------------------------------------
        // ドラッグ＆ドロップ
        // ------------------------------------------------------------------

        private static void OnRowBeginDrag(int rowIndex, PointerEventData eventData)
        {
            if (StatMaster.levelSimulating || !Mod.CanUseMod()) return;
            if (rowIndex < 0 || rowIndex >= dragRows.Count) return;

            DragRowMeta grabbed = dragRows[rowIndex];
            if (grabbed == null) return;

            draggedGroupIds.Clear();
            draggedBlockGuids.Clear();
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
                        if (!draggedGroupIds.Contains(selectedGroups[i]))
                        {
                            draggedGroupIds.Add(selectedGroups[i]);
                        }
                    }
                }
                else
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
                    HashSet<Guid> added = new HashSet<Guid>();
                    for (int i = 0; i < dragRows.Count; i++)
                    {
                        DragRowMeta m = dragRows[i];
                        if (m != null && !m.IsGroupHeader &&
                            m.GroupId == dragSourceGroupId &&
                            selectedSet.Contains(m.RepGuid) &&
                            added.Add(m.RepGuid))
                        {
                            draggedBlockGuids.Add(m.RepGuid);
                        }
                    }
                    for (int i = 0; i < selectedGuids.Count; i++)
                    {
                        if (added.Add(selectedGuids[i]))
                        {
                            draggedBlockGuids.Add(selectedGuids[i]);
                        }
                    }
                }
                else if (grabbed.RepGuid != Guid.Empty)
                {
                    draggedBlockGuids.Add(grabbed.RepGuid);
                }

                if (draggedBlockGuids.Count == 0) return;
            }

            isDragging = true;
            lastDragEventData = eventData;
            hasValidDrop = false;
            dropIntoGroup = false;
            DragDropHelper.SetDragging(true);
            ApplyDraggedRowVisuals(true);
            UpdateDropPreview(eventData);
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
            if (isDragging)
            {
                ApplyDraggedRowVisuals(false);
            }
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
            draggedBlockGuids.Clear();
            DragDropHelper.SetDragging(false);
            DragDropHelper.HideInsertLine(insertLineRect);
            visualsDirty = true;
        }

        private static void ApplyDraggedRowVisuals(bool dimmed)
        {
            for (int i = 0; i < dragRows.Count; i++)
            {
                DragRowMeta m = dragRows[i];
                if (m == null || m.RowObject == null) continue;

                bool isTarget = false;
                if (dimmed)
                {
                    if (draggingGroupHeaders)
                    {
                        isTarget = m.IsGroupHeader && draggedGroupIds.Contains(m.GroupId);
                    }
                    else
                    {
                        isTarget = !m.IsGroupHeader &&
                                   m.GroupId == dragSourceGroupId &&
                                   draggedBlockGuids.Contains(m.RepGuid);
                    }
                }

                DragDropHelper.SetRowDraggedVisual(m.RowObject, isTarget);
            }
        }

        private static void UpdateDropPreview(PointerEventData eventData)
        {
            hasValidDrop = false;
            dropIntoGroup = false;
            dropTargetUserGroupIndex = -1;
            dropTargetGroupId = "";
            dropAnchorGuid = Guid.Empty;
            dropInsertAfter = false;

            if (!isDragging || dragRows.Count == 0)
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

            // ブロック行のグループ間移動・並び替え
            DragRowMeta hitRow = null;
            for (int i = 0; i < dragRows.Count; i++)
            {
                DragRowMeta m = dragRows[i];
                if (m == null) continue;

                if (yFromTop <= m.BottomY + halfSpacing)
                {
                    hitRow = m;
                    break;
                }
            }
            if (hitRow == null)
            {
                hitRow = dragRows[dragRows.Count - 1];
            }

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

            float height = Mathf.Max(1f, hitRow.BottomY - hitRow.TopY);
            float rel = Mathf.Clamp01((yFromTop - hitRow.TopY) / height);

            hasValidDrop = true;
            dropIntoGroup = false;
            dropTargetGroupId = hitRow.GroupId;
            dropAnchorGuid = hitRow.RepGuid;
            dropInsertAfter = (rel >= 0.5f);

            float memberLineY = dropInsertAfter ? (hitRow.BottomY + halfSpacing) : (hitRow.TopY - halfSpacing);
            DragDropHelper.ShowInsertLine(insertLineRect, ElementTemplates.BlockMetrics, memberLineY, MEMBER_INDENT_X);
        }

        // ------------------------------------------------------------------
        // 表示更新・破棄
        // ------------------------------------------------------------------

        private static void UpdateRowVisuals(bool force)
        {
            if (groupRowViews.Count == 0 && memberRowViews.Count == 0) return;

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

            for (int i = 0; i < memberRowViews.Count; i++)
            {
                MemberRowView view = memberRowViews[i];
                if (view == null) continue;

                if (!ElementTemplates.UpdateBlockRowVisual(
                    view.Group,
                    view.BackgroundImage,
                    view.NormalColor,
                    view.LabelText,
                    view.NormalTextColor,
                    view.HideButton,
                    selectedSet))
                {
                    forceRebuild = true;
                    return;
                }
            }

            for (int i = 0; i < groupRowViews.Count; i++)
            {
                GroupRowView view = groupRowViews[i];
                if (view == null) continue;

                bool isExplicitSelected = BlockSelectionHelper.IsGroupSelected(view.GroupId);
                bool isDropTarget = isDragging && hasValidDrop && dropIntoGroup && dropTargetGroupId == view.GroupId;

                if (!ElementTemplates.UpdateContainerHeaderVisual(
                    view.MemberEntries,
                    isExplicitSelected,
                    isDropTarget,
                    view.BackgroundImage,
                    view.NormalColor,
                    view.LabelText,
                    view.NormalTextColor,
                    view.HideButton,
                    selectedSet))
                {
                    forceRebuild = true;
                    return;
                }
            }
        }

        private static void DestroyActiveRows()
        {
            for (int i = 0; i < activeRows.Count; i++)
            {
                ElementTemplates.DestroyGameObjectSafe(activeRows[i]);
            }
            activeRows.Clear();
            activeGroups.Clear();
            groupRowViews.Clear();
            memberRowViews.Clear();
            selectableRows.Clear();
            dragRows.Clear();
            userGroupSpans.Clear();
        }
    }
}