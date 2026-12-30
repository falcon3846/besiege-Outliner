using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OutlinerSpace
{
    public delegate void RowDragEventCallback(int rowIndex, PointerEventData eventData);
    public delegate void RowDragCancelCallback(int rowIndex);

    public class RowDragHandle : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public int RowIndex;
        public RowDragEventCallback OnBegin;
        public RowDragEventCallback OnDragMove;
        public RowDragEventCallback OnEnd;
        public RowDragCancelCallback OnCancel;

        private bool draggingSelf = false;

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (eventData == null || eventData.button != PointerEventData.InputButton.Left) return;

            draggingSelf = true;
            if (OnBegin != null)
            {
                OnBegin(RowIndex, eventData);
            }
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!draggingSelf) return;

            if (OnDragMove != null)
            {
                OnDragMove(RowIndex, eventData);
            }
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (!draggingSelf) return;

            draggingSelf = false;
            if (OnEnd != null)
            {
                OnEnd(RowIndex, eventData);
            }
        }

        private void OnDisable()
        {
            if (!draggingSelf) return;

            draggingSelf = false;
            if (OnCancel != null)
            {
                OnCancel(RowIndex);
            }
        }
    }

    public static class DragDropHelper
    {
        public static readonly Color InsertLineColor = new Color(0.25f, 0.78f, 1.0f, 1.0f);
        public static readonly Color DropIntoHighlightColor = new Color(0.20f, 0.62f, 0.90f, 0.75f);

        private const float INSERT_LINE_HEIGHT = 2.5f;
        private const float DRAGGED_ROW_ALPHA = 0.42f;
        private const float AUTO_SCROLL_EDGE_PX = 36f;
        private const float AUTO_SCROLL_OUTSIDE_MARGIN_PX = 40f;
        private const float AUTO_SCROLL_BASE_SPEED = 240f;
        private const float AUTO_SCROLL_MAX_MULTIPLIER = 15f;

        private static bool isDragging = false;

        public static bool IsDragging
        {
            get { return isDragging; }
        }

        public static void SetDragging(bool dragging)
        {
            isDragging = dragging;
        }

        public static RowDragHandle AttachDragHandle(
            Transform rowTransform,
            int rowIndex,
            RowDragEventCallback onBegin,
            RowDragEventCallback onDrag,
            RowDragEventCallback onEnd,
            RowDragCancelCallback onCancel)
        {
            if (rowTransform == null) return null;

            Transform dragT = rowTransform.Find("DragButton");
            if (dragT == null)
            {
                dragT = UIController.FindChildIgnoreCase(rowTransform, "DragButton");
            }
            if (dragT == null) return null;

            Button dragBtn = dragT.GetComponent<Button>();
            if (dragBtn != null)
            {
                Navigation nav = new Navigation();
                nav.mode = Navigation.Mode.None;
                dragBtn.navigation = nav;
            }

            RowDragHandle handle = dragT.GetComponent<RowDragHandle>();
            if (handle == null)
            {
                handle = dragT.gameObject.AddComponent<RowDragHandle>();
            }

            handle.RowIndex = rowIndex;
            handle.OnBegin = onBegin;
            handle.OnDragMove = onDrag;
            handle.OnEnd = onEnd;
            handle.OnCancel = onCancel;
            return handle;
        }

        public static RectTransform CreateInsertLine(Transform parent, string name)
        {
            if (parent == null) return null;

            GameObject obj = new GameObject(name);
            obj.transform.SetParent(parent, false);

            RectTransform rt = obj.AddComponent<RectTransform>();
            Image img = obj.AddComponent<Image>();
            img.color = InsertLineColor;
            img.raycastTarget = false;

            obj.SetActive(false);
            return rt;
        }

        public static void ShowInsertLine(RectTransform lineRect, RowMetrics m, float yFromTop, float indentX)
        {
            if (lineRect == null) return;

            lineRect.anchorMin = new Vector2(m.AnchorMinX, 1f);
            lineRect.anchorMax = new Vector2(m.AnchorMaxX, 1f);
            lineRect.pivot = new Vector2(m.PivotX, 0.5f);

            if (indentX <= 0f)
            {
                lineRect.sizeDelta = new Vector2(m.SizeDeltaX, INSERT_LINE_HEIGHT);
                lineRect.anchoredPosition = new Vector2(m.AnchoredX, -yFromTop);
            }
            else if (Mathf.Approximately(m.AnchorMinX, m.AnchorMaxX))
            {
                float oldLeft = m.AnchoredX - m.SizeDeltaX * m.PivotX;
                float newWidth = Mathf.Max(40f, m.SizeDeltaX - indentX);
                lineRect.sizeDelta = new Vector2(newWidth, INSERT_LINE_HEIGHT);
                lineRect.anchoredPosition = new Vector2(oldLeft + indentX + newWidth * m.PivotX, -yFromTop);
            }
            else
            {
                lineRect.sizeDelta = new Vector2(m.SizeDeltaX - indentX, INSERT_LINE_HEIGHT);
                lineRect.anchoredPosition = new Vector2(m.AnchoredX + indentX * (1f - m.PivotX), -yFromTop);
            }

            lineRect.SetAsLastSibling();
            if (!lineRect.gameObject.activeSelf)
            {
                lineRect.gameObject.SetActive(true);
            }
        }

        public static void HideInsertLine(RectTransform lineRect)
        {
            if (lineRect != null && lineRect.gameObject.activeSelf)
            {
                lineRect.gameObject.SetActive(false);
            }
        }

        public static void SetRowDraggedVisual(GameObject rowObj, bool isDragged)
        {
            if (rowObj == null) return;

            CanvasGroup cg = rowObj.GetComponent<CanvasGroup>();
            if (cg == null)
            {
                if (!isDragged) return;
                cg = rowObj.AddComponent<CanvasGroup>();
            }
            cg.alpha = isDragged ? DRAGGED_ROW_ALPHA : 1f;
        }

        public static bool TryGetContentYFromTop(
            RectTransform contentRect,
            PointerEventData eventData,
            out float yFromTop)
        {
            yFromTop = 0f;
            if (contentRect == null || eventData == null) return false;

            Vector2 localPoint;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                contentRect,
                eventData.position,
                eventData.pressEventCamera,
                out localPoint))
            {
                return false;
            }

            // Content の Pivot.y = 1 なので、上端が 0・下方向がマイナス
            yFromTop = -localPoint.y;
            return true;
        }

        public static bool UpdateEdgeAutoScroll(
            ScrollRect scrollRect,
            RectTransform viewportRect,
            RectTransform contentRect,
            PointerEventData eventData)
        {
            if (scrollRect == null || viewportRect == null || contentRect == null || eventData == null)
            {
                return false;
            }

            float scrollableHeight = contentRect.rect.height - viewportRect.rect.height;
            if (scrollableHeight <= 1f) return false;

            Vector2 localPos;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                viewportRect,
                eventData.position,
                eventData.pressEventCamera,
                out localPos))
            {
                return false;
            }

            Rect rect = viewportRect.rect;
            if (localPos.x < rect.xMin - AUTO_SCROLL_OUTSIDE_MARGIN_PX ||
                localPos.x > rect.xMax + AUTO_SCROLL_OUTSIDE_MARGIN_PX)
            {
                return false;
            }

            float dir = 0f;
            float edgeRatio = 0f;
            float topZoneStart = rect.yMax - AUTO_SCROLL_EDGE_PX;
            float bottomZoneStart = rect.yMin + AUTO_SCROLL_EDGE_PX;

            if (localPos.y > topZoneStart && localPos.y <= rect.yMax + AUTO_SCROLL_OUTSIDE_MARGIN_PX)
            {
                dir = 1f;
                edgeRatio = Mathf.Clamp01((localPos.y - topZoneStart) / AUTO_SCROLL_EDGE_PX);
            }
            else if (localPos.y < bottomZoneStart && localPos.y >= rect.yMin - AUTO_SCROLL_OUTSIDE_MARGIN_PX)
            {
                dir = -1f;
                edgeRatio = Mathf.Clamp01((bottomZoneStart - localPos.y) / AUTO_SCROLL_EDGE_PX);
            }

            if (dir == 0f) return false;

            float speed = AUTO_SCROLL_BASE_SPEED * Mathf.Lerp(1f, AUTO_SCROLL_MAX_MULTIPLIER, edgeRatio);
            float deltaNorm = (speed * Time.unscaledDeltaTime) / scrollableHeight;
            float next = Mathf.Clamp01(scrollRect.verticalNormalizedPosition + dir * deltaNorm);
            if (Mathf.Approximately(next, scrollRect.verticalNormalizedPosition)) return false;

            scrollRect.verticalNormalizedPosition = next;
            return true;
        }
    }
}