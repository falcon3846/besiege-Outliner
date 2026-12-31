using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace OutlinerSpace
{
    public struct VirtualRowLayout
    {
        public bool IsFileRow;
        public float TopY;
        public float BottomY;
        public float IndentX;
    }

    public class PooledRowItem
    {
        public GameObject RowObject;
        public RectTransform Rect;
        public bool IsFileRow;
        public Image BackgroundImage;
        public Color NormalColor;
        public Text LabelText;
        public Color NormalTextColor;
        public HideButtonRefs HideButton;
        public RectTransform ExpandIconRect;
        public RowDragHandle DragHandle;
        public int BoundDataIndex = -1;
        public float LastAppliedTopY = float.NaN;
        public float LastAppliedIndentX = float.NaN;
    }

    public delegate void VirtualRowIndexCallback(int dataIndex);
    public delegate void VirtualRowBindCallback(int dataIndex, PooledRowItem item);
    public delegate void VirtualRowVisualCallback(int dataIndex, PooledRowItem item, HashSet<BlockBehaviour> selectedSet);

    public class VirtualRowPool
    {
        private const float OVERSCAN_PX = 90f;
        private const float SCROLL_EPSILON = 0.5f;

        private RectTransform contentRect;
        private RectTransform viewportRect;
        private RectTransform scrollViewRect;
        private string rowNamePrefix;
        private bool enableDrag;

        private VirtualRowIndexCallback onRowClick;
        private VirtualRowIndexCallback onHideClick;
        private VirtualRowIndexCallback onExpandClick;
        private VirtualRowIndexCallback onFocusClick;
        private RowDragEventCallback onBeginDrag;
        private RowDragEventCallback onDragMove;
        private RowDragEventCallback onEndDrag;
        private RowDragCancelCallback onCancelDrag;
        private VirtualRowBindCallback onBindRow;
        private VirtualRowVisualCallback onUpdateVisual;

        private readonly List<PooledRowItem> allCreatedItems = new List<PooledRowItem>();
        private readonly Stack<PooledRowItem> freeFileRows = new Stack<PooledRowItem>();
        private readonly Stack<PooledRowItem> freeBlockRows = new Stack<PooledRowItem>();
        private readonly Stack<PooledRowItem> surplusFileRows = new Stack<PooledRowItem>();
        private readonly Stack<PooledRowItem> surplusBlockRows = new Stack<PooledRowItem>();

        private Dictionary<int, PooledRowItem> activeByIndex = new Dictionary<int, PooledRowItem>();
        private Dictionary<int, PooledRowItem> scratchByIndex = new Dictionary<int, PooledRowItem>();

        private List<VirtualRowLayout> layouts = null;
        private PooledRowItem pinnedDragItem = null;

        private readonly Vector3[] viewportWorldCorners = new Vector3[4];
        private float lastViewTop = float.NaN;
        private float lastViewBottom = float.NaN;
        private int createdCounter = 0;

        public void Configure(
            RectTransform content,
            RectTransform viewport,
            RectTransform scrollView,
            string namePrefix,
            bool allowDrag,
            VirtualRowIndexCallback rowClick,
            VirtualRowIndexCallback hideClick,
            VirtualRowIndexCallback expandClick,
            VirtualRowIndexCallback focusClick,
            RowDragEventCallback beginDrag,
            RowDragEventCallback dragMove,
            RowDragEventCallback endDrag,
            RowDragCancelCallback cancelDrag,
            VirtualRowBindCallback bindRow,
            VirtualRowVisualCallback updateVisual)
        {
            Clear();

            contentRect = content;
            viewportRect = viewport;
            scrollViewRect = scrollView;
            rowNamePrefix = string.IsNullOrEmpty(namePrefix) ? "VRow" : namePrefix;
            enableDrag = allowDrag;

            onRowClick = rowClick;
            onHideClick = hideClick;
            onExpandClick = expandClick;
            onFocusClick = focusClick;
            onBeginDrag = beginDrag;
            onDragMove = dragMove;
            onEndDrag = endDrag;
            onCancelDrag = cancelDrag;
            onBindRow = bindRow;
            onUpdateVisual = updateVisual;
        }

        public void Clear()
        {
            pinnedDragItem = null;
            for (int i = 0; i < allCreatedItems.Count; i++)
            {
                if (allCreatedItems[i] != null)
                {
                    ElementTemplates.DestroyGameObjectSafe(allCreatedItems[i].RowObject);
                }
            }
            allCreatedItems.Clear();
            freeFileRows.Clear();
            freeBlockRows.Clear();
            surplusFileRows.Clear();
            surplusBlockRows.Clear();
            activeByIndex.Clear();
            scratchByIndex.Clear();
            layouts = null;
            contentRect = null;
            viewportRect = null;
            scrollViewRect = null;
            lastViewTop = float.NaN;
            lastViewBottom = float.NaN;
            createdCounter = 0;
        }

        public void SetLayoutsAndRefresh(List<VirtualRowLayout> newLayouts, HashSet<BlockBehaviour> selectedSet)
        {
            layouts = newLayouts;
            lastViewTop = float.NaN;
            lastViewBottom = float.NaN;
            SyncVisibleRange(true, selectedSet);
        }

        public void UpdateViewport()
        {
            if (contentRect == null || layouts == null) return;
            SyncVisibleRange(false, null);
        }

        public void UpdateVisibleVisuals(HashSet<BlockBehaviour> selectedSet)
        {
            if (onUpdateVisual == null) return;
            if (activeByIndex.Count == 0 && pinnedDragItem == null) return;

            foreach (KeyValuePair<int, PooledRowItem> pair in activeByIndex)
            {
                if (pair.Value != null)
                {
                    onUpdateVisual(pair.Key, pair.Value, selectedSet);
                }
            }

            if (pinnedDragItem != null && pinnedDragItem.BoundDataIndex >= 0)
            {
                PooledRowItem existing;
                if (!activeByIndex.TryGetValue(pinnedDragItem.BoundDataIndex, out existing) || existing != pinnedDragItem)
                {
                    onUpdateVisual(pinnedDragItem.BoundDataIndex, pinnedDragItem, selectedSet);
                }
            }
        }

        public void PinRow(int dataIndex)
        {
            UnpinAll();
            PooledRowItem item;
            if (activeByIndex.TryGetValue(dataIndex, out item))
            {
                pinnedDragItem = item;
            }
        }

        public void UnpinAll()
        {
            if (pinnedDragItem == null) return;

            PooledRowItem item = pinnedDragItem;
            pinnedDragItem = null;

            PooledRowItem currentInActive;
            bool isStillActive = (item.BoundDataIndex >= 0 &&
                                  activeByIndex.TryGetValue(item.BoundDataIndex, out currentInActive) &&
                                  currentInActive == item);

            if (!isStillActive)
            {
                DragDropHelper.SetRowDraggedVisual(item.RowObject, false);
                ReleaseToFreeStack(item);
            }
        }

        public int FindRowIndexAtY(float yFromTop, float halfSpacing)
        {
            if (layouts == null || layouts.Count == 0) return -1;

            int lo = 0;
            int hi = layouts.Count - 1;
            int hit = -1;

            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (yFromTop <= layouts[mid].BottomY + halfSpacing)
                {
                    hit = mid;
                    hi = mid - 1;
                }
                else
                {
                    lo = mid + 1;
                }
            }

            return hit;
        }

        private void SyncVisibleRange(bool forceRebind, HashSet<BlockBehaviour> prebuiltSelectedSet)
        {
            if (contentRect == null) return;

            int totalCount = (layouts != null) ? layouts.Count : 0;
            float viewTop;
            float viewBottom;
            ComputeVisibleYRange(out viewTop, out viewBottom);

            if (!forceRebind &&
                !float.IsNaN(lastViewTop) &&
                Mathf.Abs(viewTop - lastViewTop) < SCROLL_EPSILON &&
                Mathf.Abs(viewBottom - lastViewBottom) < SCROLL_EPSILON)
            {
                return;
            }

            lastViewTop = viewTop;
            lastViewBottom = viewBottom;

            int firstIdx = 0;
            int lastIdx = -1;
            if (totalCount > 0)
            {
                FindVisibleIndices(viewTop - OVERSCAN_PX, viewBottom + OVERSCAN_PX, out firstIdx, out lastIdx);
            }

            scratchByIndex.Clear();
            surplusFileRows.Clear();
            surplusBlockRows.Clear();

            // 1. 既存のアクティブ行を仕分け（維持できるものはそのまま残す）
            foreach (KeyValuePair<int, PooledRowItem> pair in activeByIndex)
            {
                int idx = pair.Key;
                PooledRowItem item = pair.Value;
                if (item == null) continue;
                if (item == pinnedDragItem) continue;

                if (!forceRebind &&
                    idx >= firstIdx &&
                    idx <= lastIdx &&
                    idx < totalCount &&
                    item.IsFileRow == layouts[idx].IsFileRow)
                {
                    scratchByIndex.Add(idx, item);
                }
                else
                {
                    if (item.IsFileRow) surplusFileRows.Push(item);
                    else surplusBlockRows.Push(item);
                }
            }

            // 2. ピン留め中のドラッグ行を保護
            if (pinnedDragItem != null)
            {
                int pIdx = pinnedDragItem.BoundDataIndex;
                if (pIdx >= firstIdx && pIdx <= lastIdx && pIdx < totalCount && !scratchByIndex.ContainsKey(pIdx))
                {
                    scratchByIndex.Add(pIdx, pinnedDragItem);
                }
            }

            // 3. 新たに可視範囲へ入った行（または再構築対象行）をバインド
            HashSet<BlockBehaviour> selectedSet = prebuiltSelectedSet;
            RowMetrics fileMetrics = ElementTemplates.FileMetrics;
            RowMetrics blockMetrics = ElementTemplates.BlockMetrics;

            for (int idx = firstIdx; idx <= lastIdx; idx++)
            {
                if (scratchByIndex.ContainsKey(idx)) continue;

                VirtualRowLayout layout = layouts[idx];
                PooledRowItem item = AcquireItem(layout.IsFileRow);
                if (item == null) continue;

                item.BoundDataIndex = idx;
                if (item.DragHandle != null)
                {
                    item.DragHandle.RowIndex = idx;
                }

                if (forceRebind ||
                    float.IsNaN(item.LastAppliedTopY) ||
                    !Mathf.Approximately(item.LastAppliedTopY, layout.TopY) ||
                    !Mathf.Approximately(item.LastAppliedIndentX, layout.IndentX))
                {
                    ElementTemplates.ApplyRowRect(
                        item.Rect,
                        layout.IsFileRow ? fileMetrics : blockMetrics,
                        layout.TopY,
                        layout.IndentX
                    );
                    item.LastAppliedTopY = layout.TopY;
                    item.LastAppliedIndentX = layout.IndentX;
                }

                if (onBindRow != null)
                {
                    onBindRow(idx, item);
                }

                if (onUpdateVisual != null)
                {
                    if (selectedSet == null)
                    {
                        selectedSet = BlockSelectionHelper.BuildSelectedSet();
                    }
                    onUpdateVisual(idx, item, selectedSet);
                }

                scratchByIndex.Add(idx, item);
            }

            // 4. 余った行だけ非アクティブ化してフリースタックへ戻す
            while (surplusFileRows.Count > 0)
            {
                ReleaseToFreeStack(surplusFileRows.Pop());
            }
            while (surplusBlockRows.Count > 0)
            {
                ReleaseToFreeStack(surplusBlockRows.Pop());
            }

            // 辞書スワップ（GC ゼロ）
            Dictionary<int, PooledRowItem> temp = activeByIndex;
            activeByIndex = scratchByIndex;
            scratchByIndex = temp;
            scratchByIndex.Clear();
        }

        private void ComputeVisibleYRange(out float viewTop, out float viewBottom)
        {
            RectTransform vp = (viewportRect != null) ? viewportRect : scrollViewRect;
            if (vp != null && contentRect != null)
            {
                vp.GetWorldCorners(viewportWorldCorners);
                Vector3 localTop = contentRect.InverseTransformPoint(viewportWorldCorners[1]);
                Vector3 localBottom = contentRect.InverseTransformPoint(viewportWorldCorners[0]);

                float topY = -localTop.y;
                float bottomY = -localBottom.y;
                if (bottomY > topY + 1f)
                {
                    viewTop = topY;
                    viewBottom = bottomY;
                    return;
                }
            }

            viewTop = 0f;
            viewBottom = ElementTemplates.GetMinContentHeight(viewportRect, scrollViewRect);
        }

        private void FindVisibleIndices(float minY, float maxY, out int firstIdx, out int lastIdx)
        {
            int count = layouts.Count;
            int lo = 0;
            int hi = count - 1;
            int first = count;

            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (layouts[mid].BottomY >= minY)
                {
                    first = mid;
                    hi = mid - 1;
                }
                else
                {
                    lo = mid + 1;
                }
            }

            if (first >= count || layouts[first].TopY > maxY)
            {
                firstIdx = 0;
                lastIdx = -1;
                return;
            }

            int last = first;
            while (last + 1 < count && layouts[last + 1].TopY <= maxY)
            {
                last++;
            }

            firstIdx = first;
            lastIdx = last;
        }

        private PooledRowItem AcquireItem(bool isFileRow)
        {
            Stack<PooledRowItem> surplus = isFileRow ? surplusFileRows : surplusBlockRows;
            if (surplus.Count > 0)
            {
                return surplus.Pop();
            }

            Stack<PooledRowItem> free = isFileRow ? freeFileRows : freeBlockRows;
            if (free.Count > 0)
            {
                PooledRowItem recycled = free.Pop();
                if (recycled.RowObject != null && !recycled.RowObject.activeSelf)
                {
                    recycled.RowObject.SetActive(true);
                }
                return recycled;
            }

            return CreatePooledItem(isFileRow);
        }

        private PooledRowItem CreatePooledItem(bool isFileRow)
        {
            createdCounter++;
            string name = rowNamePrefix + (isFileRow ? "_F_" : "_B_") + createdCounter;
            GameObject rowObj = isFileRow
                ? ElementTemplates.InstantiateFileRow(contentRect, name)
                : ElementTemplates.InstantiateBlockRow(contentRect, name);
            if (rowObj == null) return null;

            PooledRowItem item = new PooledRowItem();
            item.RowObject = rowObj;
            item.Rect = rowObj.GetComponent<RectTransform>();
            item.IsFileRow = isFileRow;

            item.BackgroundImage = rowObj.GetComponent<Image>();
            item.NormalColor = (item.BackgroundImage != null) ? item.BackgroundImage.color : Color.clear;

            item.LabelText = ElementTemplates.FindRowText(rowObj.transform);
            item.NormalTextColor = (item.LabelText != null)
                ? item.LabelText.color
                : (isFileRow ? Color.black : Color.white);

            PooledRowItem capturedItem = item;

            ElementTemplates.AttachRowClick(rowObj, item.BackgroundImage, delegate
            {
                if (capturedItem.BoundDataIndex >= 0 && onRowClick != null)
                {
                    onRowClick(capturedItem.BoundDataIndex);
                }
            });

            item.HideButton = ElementTemplates.FindHideButton(rowObj.transform);
            if (item.HideButton.Button != null)
            {
                ElementTemplates.DisableNavigation(item.HideButton.Button);
                item.HideButton.Button.onClick.AddListener(delegate
                {
                    if (capturedItem.BoundDataIndex >= 0 && onHideClick != null)
                    {
                        onHideClick(capturedItem.BoundDataIndex);
                    }
                });
            }

            if (isFileRow)
            {
                Transform expandBtnT = ElementTemplates.FindExpandButton(rowObj.transform);
                if (expandBtnT != null)
                {
                    item.ExpandIconRect = ElementTemplates.FindButtonIconRect(expandBtnT);
                    Button expandBtn = expandBtnT.GetComponent<Button>();
                    if (expandBtn != null)
                    {
                        ElementTemplates.DisableNavigation(expandBtn);
                        expandBtn.onClick.AddListener(delegate
                        {
                            if (capturedItem.BoundDataIndex >= 0 && onExpandClick != null)
                            {
                                onExpandClick(capturedItem.BoundDataIndex);
                            }
                        });
                    }
                }
            }
            else
            {
                ElementTemplates.BindChildButtonClick(rowObj.transform, "BlockButton", delegate
                {
                    if (capturedItem.BoundDataIndex >= 0 && onFocusClick != null)
                    {
                        onFocusClick(capturedItem.BoundDataIndex);
                    }
                });
            }

            if (enableDrag)
            {
                item.DragHandle = DragDropHelper.AttachDragHandle(
                    rowObj.transform,
                    -1,
                    onBeginDrag,
                    onDragMove,
                    onEndDrag,
                    onCancelDrag
                );
            }
            else
            {
                DisableDragButton(rowObj.transform);
            }

            allCreatedItems.Add(item);
            return item;
        }

        private void ReleaseToFreeStack(PooledRowItem item)
        {
            if (item == null) return;

            item.BoundDataIndex = -1;
            item.LastAppliedTopY = float.NaN;
            item.LastAppliedIndentX = float.NaN;
            if (item.DragHandle != null)
            {
                item.DragHandle.RowIndex = -1;
            }
            if (item.RowObject != null && item.RowObject.activeSelf)
            {
                item.RowObject.SetActive(false);
            }

            if (item.IsFileRow) freeFileRows.Push(item);
            else freeBlockRows.Push(item);
        }

        private static void DisableDragButton(Transform rowTransform)
        {
            if (rowTransform == null) return;

            Transform dragT = rowTransform.Find("DragButton");
            if (dragT == null)
            {
                dragT = UIController.FindChildIgnoreCase(rowTransform, "DragButton");
            }
            if (dragT == null) return;

            Button dragBtn = dragT.GetComponent<Button>();
            if (dragBtn != null)
            {
                dragBtn.interactable = false;
            }

            CanvasGroup cg = dragT.GetComponent<CanvasGroup>();
            if (cg == null)
            {
                cg = dragT.gameObject.AddComponent<CanvasGroup>();
            }
            cg.alpha = 0.25f;
            cg.blocksRaycasts = false;
        }
    }
}