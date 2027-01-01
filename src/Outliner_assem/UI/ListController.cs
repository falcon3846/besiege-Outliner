using System;
using System.Collections.Generic;
using Modding;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OutlinerSpace
{
    public struct HideButtonRefs
    {
        public Button Button;
        public GameObject HideIcon;
        public GameObject ShowIcon;
    }

    public static class ListController
    {
        private const string HIERARCHY_SCROLL_PATH = "MainPanel/HierarchyTab/ScrollView";
        private const string VIEWPORT_REL_PATH = "Viewport";
        private const string CONTENT_REL_PATH = "Viewport/Content";
        private const float BOTTOM_PADDING = 6f;
        private const float INDENT_STEP_X = 16f;
        private const float MAX_INDENT_X = 96f;

        private class RowData
        {
            public bool IsFolder;
            public OutlinerFolderData Folder;
            public string FolderId;
            public List<List<BlockBehaviour>> DescendantEntries;
            public List<BlockBehaviour> BlockEntry;
            public BlockBehaviour Rep;
            public Guid RepGuid;
            public int PlacementIndex;
            public bool IsCoreBlock;
            public bool ContainsCoreBlock;
            public bool IsExpanded;
            public string ParentFolderId;
            public int IndexInParent;
            public int Depth;
            public string CachedLabel;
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
        private static readonly List<HierarchySelectableRow> selectableRows = new List<HierarchySelectableRow>();

        // ドラッグ状態
        private static bool isDragging = false;
        private static bool draggedContainsCore = false;
        private static readonly List<OutlinerChildRef> draggedItems = new List<OutlinerChildRef>();
        private static readonly HashSet<string> draggedFolderIds = new HashSet<string>();
        private static readonly HashSet<Guid> draggedBlockGuids = new HashSet<Guid>();
        private static PointerEventData lastDragEventData = null;

        private static bool hasValidDrop = false;
        private static bool dropIntoFolder = false;
        private static string dropTargetParentId = "";
        private static int dropTargetIndex = -1;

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

            Transform svTransform = projectRoot.Find(HIERARCHY_SCROLL_PATH);
            if (svTransform == null)
            {
                ModConsole.Log("Outliner : '" + HIERARCHY_SCROLL_PATH + "' が見つかりません。");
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
                ModConsole.Log("Outliner : HierarchyTab 内に 'Viewport/Content' が見つかりません。");
                return;
            }

            contentRect = contentTransform.GetComponent<RectTransform>();
            if (contentRect == null) return;

            ElementTemplates.ConfigureScrollViewLayout(svTransform, viewportRect, contentRect);
            contentRect.pivot = new Vector2(contentRect.pivot.x, 1f);
            ElementTemplates.DestroyAllChildren(contentRect);
            scrollBackdrop = ElementTemplates.InstantiateScrollBackdrop(contentRect, "ScrollBackdrop");
            insertLineRect = DragDropHelper.CreateInsertLine(contentRect, "HierarchyInsertLine");

            rowPool.Configure(
                contentRect,
                viewportRect,
                scrollViewRect,
                "HierarchyRow",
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

        public static void Tick(List<BlockBehaviour> blocks)
        {
            if (contentRect == null || !ElementTemplates.HasBlockTemplate) return;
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
            if (contentRect == null || !ElementTemplates.HasBlockTemplate) return;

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
            RebuildHierarchyList(sourceBlocks);
        }

        private static void RebuildHierarchyList(List<BlockBehaviour> allBlocks)
        {
            ClearDataLists();

            List<ResolvedHierarchyRow> resolvedRows = OutlinerState.BuildResolvedHierarchy(allBlocks);
            RowMetrics fileMetrics = ElementTemplates.FileMetrics;
            RowMetrics blockMetrics = ElementTemplates.BlockMetrics;
            float spacing = ElementTemplates.RowSpacing;
            float cursorY = ElementTemplates.TopPadding;

            for (int i = 0; i < resolvedRows.Count; i++)
            {
                ResolvedHierarchyRow row = resolvedRows[i];
                if (row == null) continue;

                float indentX = Mathf.Min(row.Depth * INDENT_STEP_X, MAX_INDENT_X);

                if (row.IsFolder)
                {
                    if (row.Folder == null || !ElementTemplates.HasFileTemplate) continue;

                    OutlinerFolderData folder = row.Folder;
                    float topY = cursorY;
                    float bottomY = topY + fileMetrics.Height;
                    cursorY = bottomY + spacing;

                    RowData folderData = new RowData();
                    folderData.IsFolder = true;
                    folderData.Folder = folder;
                    folderData.FolderId = folder.Id;
                    folderData.DescendantEntries = row.DescendantEntries;
                    folderData.ContainsCoreBlock = row.ContainsCoreBlock;
                    folderData.IsExpanded = folder.IsExpanded;
                    folderData.ParentFolderId = (row.ParentFolderId != null) ? row.ParentFolderId : "";
                    folderData.IndexInParent = row.IndexInParent;
                    folderData.Depth = row.Depth;
                    rows.Add(folderData);

                    VirtualRowLayout folderLayout = new VirtualRowLayout();
                    folderLayout.IsFileRow = true;
                    folderLayout.TopY = topY;
                    folderLayout.BottomY = bottomY;
                    folderLayout.IndentX = indentX;
                    rowLayouts.Add(folderLayout);

                    HierarchySelectableRow selRow = new HierarchySelectableRow();
                    selRow.IsFolder = true;
                    selRow.FolderId = folder.Id;
                    selRow.MemberEntries = row.DescendantEntries;
                    selectableRows.Add(selRow);
                }
                else
                {
                    List<BlockBehaviour> entry = row.BlockEntry;
                    if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                    BlockBehaviour rep = entry[0];
                    float topY = cursorY;
                    float bottomY = topY + blockMetrics.Height;
                    cursorY = bottomY + spacing;

                    RowData blockData = new RowData();
                    blockData.IsFolder = false;
                    blockData.BlockEntry = entry;
                    blockData.Rep = rep;
                    blockData.RepGuid = rep.Guid;
                    blockData.PlacementIndex = row.PlacementIndex;
                    blockData.IsCoreBlock = row.ContainsCoreBlock;
                    blockData.ContainsCoreBlock = row.ContainsCoreBlock;
                    blockData.ParentFolderId = (row.ParentFolderId != null) ? row.ParentFolderId : "";
                    blockData.IndexInParent = row.IndexInParent;
                    blockData.Depth = row.Depth;
                    rows.Add(blockData);

                    VirtualRowLayout blockLayout = new VirtualRowLayout();
                    blockLayout.IsFileRow = false;
                    blockLayout.TopY = topY;
                    blockLayout.BottomY = bottomY;
                    blockLayout.IndentX = indentX;
                    rowLayouts.Add(blockLayout);

                    HierarchySelectableRow selRow = new HierarchySelectableRow();
                    selRow.IsFolder = false;
                    selRow.RepGuid = rep.Guid;
                    selRow.Blocks = entry;
                    selectableRows.Add(selRow);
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
                if (data.IsFolder)
                {
                    int cnt = (data.DescendantEntries != null) ? data.DescendantEntries.Count : 0;
                    data.CachedLabel = data.Folder.Name + " (" + cnt + ")";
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

            if (data.IsFolder && item.ExpandIconRect != null && data.Folder != null)
            {
                float angleZ = data.Folder.IsExpanded ? 0f : UIController.COLLAPSED_ICON_ANGLE_Z;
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

            if (data.IsFolder)
            {
                bool isExplicitSelected = BlockSelectionHelper.IsFolderSelected(data.FolderId);
                bool isDropTarget = isDragging && hasValidDrop && dropIntoFolder && dropTargetParentId == data.FolderId;

                if (!ElementTemplates.UpdateContainerHeaderVisual(
                    data.DescendantEntries,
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

                bool isDraggedRow = isDragging && draggedFolderIds.Contains(data.FolderId);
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

                bool isDraggedRow = isDragging && draggedBlockGuids.Contains(data.RepGuid);
                DragDropHelper.SetRowDraggedVisual(item.RowObject, isDraggedRow);
            }
        }

        private static void OnRowClicked(int dataIndex)
        {
            if (dataIndex < 0 || dataIndex >= selectableRows.Count) return;

            BlockSelectionHelper.HandleHierarchyListClick(dataIndex, selectableRows);
            visualsDirty = true;
        }

        private static void OnRowHideClicked(int dataIndex)
        {
            if (dataIndex < 0 || dataIndex >= rows.Count) return;

            RowData data = rows[dataIndex];
            if (data == null) return;

            if (data.IsFolder)
            {
                bool nextHide = !ElementTemplates.AreAllEntriesHidden(data.DescendantEntries);
                BlockVisibilityHelper.SetGroupHidden(data.DescendantEntries, nextHide);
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
            if (data == null || !data.IsFolder || data.Folder == null) return;

            data.Folder.IsExpanded = !data.Folder.IsExpanded;
            RequestRebuild();
        }

        private static void OnRowFocusClicked(int dataIndex)
        {
            if (dataIndex < 0 || dataIndex >= rows.Count) return;

            RowData data = rows[dataIndex];
            if (data == null || data.IsFolder || data.Rep == null) return;

            CameraHelper.FocusBlock(data.Rep);
        }

        // ------------------------------------------------------------------
        // ドラッグ＆ドロップ
        // ------------------------------------------------------------------

        private static void OnRowBeginDrag(int rowIndex, PointerEventData eventData)
        {
            if (!Mod.IsEditingAvailable() || !Mod.CanUseMod()) return;
            if (rowIndex < 0 || rowIndex >= rows.Count) return;

            Machine machine = Mod.GetLocalMachine();
            if (machine == null || machine.BuildingBlocks == null) return;

            RowData grabbed = rows[rowIndex];
            if (grabbed == null) return;

            List<Guid> selectedGuids = BlockSelectionHelper.GetSelectedLogicalRepGuids(machine.BuildingBlocks);
            HashSet<Guid> selectedGuidSet = new HashSet<Guid>(selectedGuids);
            List<string> selectedFolders = BlockSelectionHelper.GetSelectedFolderIds();

            bool grabbedIsSelected = grabbed.IsFolder
                ? BlockSelectionHelper.IsFolderSelected(grabbed.FolderId)
                : selectedGuidSet.Contains(grabbed.RepGuid);

            List<OutlinerChildRef> rawItems = new List<OutlinerChildRef>();
            if (grabbedIsSelected)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    RowData m = rows[i];
                    if (m == null) continue;

                    if (m.IsFolder && BlockSelectionHelper.IsFolderSelected(m.FolderId))
                    {
                        OutlinerChildRef fRef = new OutlinerChildRef();
                        fRef.IsFolder = true;
                        fRef.FolderId = m.FolderId;
                        rawItems.Add(fRef);
                    }
                    else if (!m.IsFolder && selectedGuidSet.Contains(m.RepGuid))
                    {
                        OutlinerChildRef bRef = new OutlinerChildRef();
                        bRef.IsFolder = false;
                        bRef.BlockGuid = m.RepGuid;
                        rawItems.Add(bRef);
                    }
                }

                for (int i = 0; i < selectedFolders.Count; i++)
                {
                    OutlinerChildRef fRef = new OutlinerChildRef();
                    fRef.IsFolder = true;
                    fRef.FolderId = selectedFolders[i];
                    rawItems.Add(fRef);
                }

                for (int i = 0; i < selectedGuids.Count; i++)
                {
                    OutlinerChildRef bRef = new OutlinerChildRef();
                    bRef.IsFolder = false;
                    bRef.BlockGuid = selectedGuids[i];
                    rawItems.Add(bRef);
                }
            }
            else
            {
                OutlinerChildRef single = new OutlinerChildRef();
                single.IsFolder = grabbed.IsFolder;
                single.FolderId = grabbed.FolderId;
                single.BlockGuid = grabbed.RepGuid;
                rawItems.Add(single);
            }

            List<OutlinerChildRef> effective = OutlinerState.FilterEffectiveHierarchyMoves(rawItems);
            if (effective.Count == 0) return;

            draggedItems.Clear();
            draggedFolderIds.Clear();
            draggedBlockGuids.Clear();

            for (int i = 0; i < effective.Count; i++)
            {
                draggedItems.Add(effective[i]);
                if (effective[i].IsFolder)
                {
                    draggedFolderIds.Add(effective[i].FolderId);
                }
                else
                {
                    draggedBlockGuids.Add(effective[i].BlockGuid);
                }
            }

            draggedContainsCore = false;
            for (int i = 0; i < rows.Count; i++)
            {
                RowData m = rows[i];
                if (m == null || !m.ContainsCoreBlock) continue;

                if (m.IsFolder ? draggedFolderIds.Contains(m.FolderId) : draggedBlockGuids.Contains(m.RepGuid))
                {
                    draggedContainsCore = true;
                    break;
                }
            }

            rowPool.PinRow(rowIndex);
            isDragging = true;
            lastDragEventData = eventData;
            hasValidDrop = false;
            dropIntoFolder = false;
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

            bool shouldMove = hasValidDrop;
            string parentId = dropTargetParentId;
            int targetIdx = dropTargetIndex;
            bool expandFolder = dropIntoFolder;
            List<OutlinerChildRef> itemsCopy = new List<OutlinerChildRef>(draggedItems);

            CancelDrag();

            if (!shouldMove || itemsCopy.Count == 0) return;

            Machine machine = Mod.GetLocalMachine();
            if (machine == null || machine.BuildingBlocks == null) return;

            if (OutlinerState.MoveHierarchyItems(itemsCopy, parentId, targetIdx, expandFolder, machine.BuildingBlocks))
            {
                BlockOrderHelper.SyncMachineOrderToHierarchy();
                RequestRebuild();
                GroupListController.RequestRebuild();
            }
        }

        private static void OnRowCancelDrag(int rowIndex)
        {
            CancelDrag();
        }

        private static void CancelDrag()
        {
            isDragging = false;
            draggedContainsCore = false;
            hasValidDrop = false;
            dropIntoFolder = false;
            dropTargetParentId = "";
            dropTargetIndex = -1;
            lastDragEventData = null;
            draggedItems.Clear();
            draggedFolderIds.Clear();
            draggedBlockGuids.Clear();
            rowPool.UnpinAll();
            DragDropHelper.SetDragging(false);
            DragDropHelper.HideInsertLine(insertLineRect);
            visualsDirty = true;
        }

        private static void UpdateDropPreview(PointerEventData eventData)
        {
            hasValidDrop = false;
            dropIntoFolder = false;
            dropTargetParentId = "";
            dropTargetIndex = -1;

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
            int hitIdx = rowPool.FindRowIndexAtY(yFromTop, halfSpacing);

            string candidateParentId;
            int candidateIndex;
            bool candidateIntoFolder = false;
            float lineY = 0f;
            float lineIndent = 0f;

            if (hitIdx < 0 || hitIdx >= rows.Count)
            {
                VirtualRowLayout lastLayout = rowLayouts[rowLayouts.Count - 1];
                candidateParentId = "";
                candidateIndex = OutlinerState.CurrentData.GetOrCreateChildren("").Count;
                lineY = lastLayout.BottomY + halfSpacing;
                lineIndent = 0f;
            }
            else
            {
                RowData hitRow = rows[hitIdx];
                VirtualRowLayout hitLayout = rowLayouts[hitIdx];
                float height = Mathf.Max(1f, hitLayout.BottomY - hitLayout.TopY);
                float rel = Mathf.Clamp01((yFromTop - hitLayout.TopY) / height);

                if (hitRow.IsFolder)
                {
                    if (rel < 0.25f)
                    {
                        // コア内包フォルダの直上へは非コア項目を挿入不可
                        if (!draggedContainsCore && hitRow.ContainsCoreBlock)
                        {
                            DragDropHelper.HideInsertLine(insertLineRect);
                            return;
                        }
                        candidateParentId = hitRow.ParentFolderId;
                        candidateIndex = hitRow.IndexInParent;
                        lineY = hitLayout.TopY - halfSpacing;
                        lineIndent = hitLayout.IndentX;
                    }
                    else if (rel <= 0.75f)
                    {
                        candidateParentId = hitRow.FolderId;
                        candidateIndex = OutlinerState.CurrentData.GetOrCreateChildren(hitRow.FolderId).Count;
                        candidateIntoFolder = true;
                    }
                    else if (hitRow.IsExpanded)
                    {
                        candidateParentId = hitRow.FolderId;
                        candidateIndex = 0;
                        lineY = hitLayout.BottomY + halfSpacing;
                        lineIndent = Mathf.Min((hitRow.Depth + 1) * INDENT_STEP_X, MAX_INDENT_X);
                    }
                    else
                    {
                        candidateParentId = hitRow.ParentFolderId;
                        candidateIndex = hitRow.IndexInParent + 1;
                        lineY = hitLayout.BottomY + halfSpacing;
                        lineIndent = hitLayout.IndentX;
                    }
                }
                else
                {
                    if (!draggedContainsCore && hitRow.IsCoreBlock && rel < 0.5f)
                    {
                        // コアブロックの上には入れず直下へ補正
                        candidateParentId = hitRow.ParentFolderId;
                        candidateIndex = hitRow.IndexInParent + 1;
                        lineY = hitLayout.BottomY + halfSpacing;
                        lineIndent = hitLayout.IndentX;
                    }
                    else if (rel < 0.5f)
                    {
                        candidateParentId = hitRow.ParentFolderId;
                        candidateIndex = hitRow.IndexInParent;
                        lineY = hitLayout.TopY - halfSpacing;
                        lineIndent = hitLayout.IndentX;
                    }
                    else
                    {
                        candidateParentId = hitRow.ParentFolderId;
                        candidateIndex = hitRow.IndexInParent + 1;
                        lineY = hitLayout.BottomY + halfSpacing;
                        lineIndent = hitLayout.IndentX;
                    }
                }
            }

            if (!OutlinerState.CanDropIntoHierarchyParent(draggedFolderIds, candidateParentId))
            {
                DragDropHelper.HideInsertLine(insertLineRect);
                return;
            }

            hasValidDrop = true;
            dropIntoFolder = candidateIntoFolder;
            dropTargetParentId = candidateParentId;
            dropTargetIndex = candidateIndex;

            if (candidateIntoFolder)
            {
                DragDropHelper.HideInsertLine(insertLineRect);
            }
            else
            {
                DragDropHelper.ShowInsertLine(insertLineRect, ElementTemplates.BlockMetrics, lineY, lineIndent);
            }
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
            selectableRows.Clear();
        }
    }
}