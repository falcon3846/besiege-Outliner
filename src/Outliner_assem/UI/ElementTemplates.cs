using System;
using System.Text;
using Modding;
using UnityEngine;
using UnityEngine.UI;

namespace OutlinerSpace
{
    public struct RowMetrics
    {
        public float Height;
        public float AnchorMinX;
        public float AnchorMaxX;
        public float PivotX;
        public float SizeDeltaX;
        public float AnchoredX;
        public float TopOffset;
        public bool HasTopAnchor;
    }

    public static class ElementTemplates
    {
        private const string CONTAINER_MAIN_PATH = "MainPanel/ContainerTab";
        private const string CONTAINER_ROOT_PATH = "ContainerTab";
        private const string BLOCK_TEMPLATE_NAME = "ElementBlock";
        private const string FILE_TEMPLATE_NAME = "ElementFile";
        private const string PANEL_TEMPLATE_NAME = "Panel";

        private const float FALLBACK_ROW_HEIGHT = 30f;
        private const float FALLBACK_ROW_SPACING = 2f;
        private const float FALLBACK_TOP_PADDING = 5f;
        private const float FALLBACK_MIN_CONTENT_HEIGHT = 300f;

        private static readonly string[] EXPAND_BUTTON_NAMES = new string[]
        {
            "FileButton",
            "IconButton",
            "ArrowButton",
            "ExpandButton",
            "FoldButton",
            "FileToggle"
        };

        private static GameObject containerTabObject;
        private static GameObject blockTemplate;
        private static GameObject fileTemplate;
        private static GameObject panelTemplate;

        private static RowMetrics blockMetrics;
        private static RowMetrics fileMetrics;
        private static float rowSpacing = FALLBACK_ROW_SPACING;
        private static float topPadding = FALLBACK_TOP_PADDING;

        public static bool HasBlockTemplate
        {
            get { return blockTemplate != null; }
        }

        public static bool HasFileTemplate
        {
            get { return fileTemplate != null; }
        }

        public static RowMetrics BlockMetrics
        {
            get { return blockMetrics; }
        }

        public static RowMetrics FileMetrics
        {
            get { return fileMetrics; }
        }

        public static float RowSpacing
        {
            get { return rowSpacing; }
        }

        public static float TopPadding
        {
            get { return topPadding; }
        }

        public static void Bind(Transform projectRoot)
        {
            Clear();
            if (projectRoot == null) return;

            Transform containerT = FindContainerTab(projectRoot);
            if (containerT == null)
            {
                ModConsole.Log("Outliner : 'ContainerTab' が見つかりません。");
                return;
            }
            containerTabObject = containerT.gameObject;

            Transform blockT = FindTemplate(containerT, BLOCK_TEMPLATE_NAME);
            Transform fileT = FindTemplate(containerT, FILE_TEMPLATE_NAME);
            Transform panelT = FindTemplate(containerT, PANEL_TEMPLATE_NAME);

            blockTemplate = (blockT != null) ? blockT.gameObject : null;
            fileTemplate = (fileT != null) ? fileT.gameObject : null;
            panelTemplate = (panelT != null) ? panelT.gameObject : null;

            if (blockTemplate == null)
            {
                ModConsole.Log("Outliner : ContainerTab 内に '" + BLOCK_TEMPLATE_NAME + "' が見つかりません。");
            }
            if (fileTemplate == null)
            {
                ModConsole.Log("Outliner : ContainerTab 内に '" + FILE_TEMPLATE_NAME + "' が見つかりません。");
            }

            CaptureMetrics();
            ValidateFileExpandButton();

            // テンプレート本体と ContainerTab を非表示にして複製元として保持する
            if (blockTemplate != null) blockTemplate.SetActive(false);
            if (fileTemplate != null) fileTemplate.SetActive(false);
            if (panelTemplate != null) panelTemplate.SetActive(false);
            containerTabObject.SetActive(false);
        }

        public static void Clear()
        {
            containerTabObject = null;
            blockTemplate = null;
            fileTemplate = null;
            panelTemplate = null;
            blockMetrics = CreateDefaultMetrics();
            fileMetrics = CreateDefaultMetrics();
            rowSpacing = FALLBACK_ROW_SPACING;
            topPadding = FALLBACK_TOP_PADDING;
        }

        /// <summary>
        /// Content 配下に残っている既存行（UIFactory 保存時の混入や孤立行）を掃除する
        /// </summary>
        public static void DestroyAllChildren(Transform parent)
        {
            if (parent == null) return;

            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                Transform child = parent.GetChild(i);
                if (child == null) continue;

                GameObject childObj = child.gameObject;
                if (childObj == blockTemplate || childObj == fileTemplate)
                {
                    childObj.SetActive(false);
                    continue;
                }

                // Destroy はフレーム末尾まで遅延するため、先に非アクティブ化して二重描画を防ぐ
                childObj.SetActive(false);
                UnityEngine.Object.Destroy(childObj);
            }
        }

        public static GameObject InstantiateBlockRow(Transform parent, string rowName)
        {
            return InstantiateTemplate(blockTemplate, parent, rowName);
        }

        public static GameObject InstantiateFileRow(Transform parent, string rowName)
        {
            return InstantiateTemplate(fileTemplate, parent, rowName);
        }

        public static GameObject InstantiateScrollBackdrop(Transform parent, string objName)
        {
            if (panelTemplate == null || parent == null) return null;

            GameObject obj = (GameObject)UnityEngine.Object.Instantiate(panelTemplate);
            obj.name = objName;
            obj.transform.SetParent(parent, false);
            obj.transform.SetAsFirstSibling();
            obj.SetActive(true);

            // Content のサイズ変化に自動で追従させる
            RectTransform rt = obj.GetComponent<RectTransform>();
            if (rt != null)
            {
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;
                rt.localPosition = new Vector3(rt.localPosition.x, rt.localPosition.y, 0f);
                rt.localScale = Vector3.one;
            }

            Image img = obj.GetComponent<Image>();
            if (img != null)
            {
                img.raycastTarget = true;
            }

            return obj;
        }

        public static void ApplyRowRect(RectTransform rt, RowMetrics m, float topY, float indentX)
        {
            if (rt == null) return;

            rt.anchorMin = new Vector2(m.AnchorMinX, 1f);
            rt.anchorMax = new Vector2(m.AnchorMaxX, 1f);
            rt.pivot = new Vector2(m.PivotX, 1f);

            if (indentX <= 0f)
            {
                rt.sizeDelta = new Vector2(m.SizeDeltaX, m.Height);
                rt.anchoredPosition = new Vector2(m.AnchoredX, -topY);
                return;
            }

            if (Mathf.Approximately(m.AnchorMinX, m.AnchorMaxX))
            {
                float oldLeft = m.AnchoredX - m.SizeDeltaX * m.PivotX;
                float newWidth = Mathf.Max(40f, m.SizeDeltaX - indentX);
                rt.sizeDelta = new Vector2(newWidth, m.Height);
                rt.anchoredPosition = new Vector2(oldLeft + indentX + newWidth * m.PivotX, -topY);
            }
            else
            {
                rt.sizeDelta = new Vector2(m.SizeDeltaX - indentX, m.Height);
                rt.anchoredPosition = new Vector2(m.AnchoredX + indentX * (1f - m.PivotX), -topY);
            }
        }

        public static Transform FindExpandButton(Transform fileRowTransform)
        {
            if (fileRowTransform == null) return null;

            for (int n = 0; n < EXPAND_BUTTON_NAMES.Length; n++)
            {
                Transform direct = FindDirectChildIgnoreCase(fileRowTransform, EXPAND_BUTTON_NAMES[n]);
                if (direct != null)
                {
                    return direct;
                }
            }
            return null;
        }

        public static RectTransform FindButtonIconRect(Transform buttonTransform)
        {
            if (buttonTransform == null) return null;

            Transform iconT = buttonTransform.Find("Icon");
            if (iconT == null)
            {
                iconT = UIController.FindChildIgnoreCase(buttonTransform, "Icon");
            }
            if (iconT != null)
            {
                return iconT.GetComponent<RectTransform>();
            }
            return buttonTransform.GetComponent<RectTransform>();
        }

        public static Text FindRowText(Transform rowTransform)
        {
            if (rowTransform == null) return null;

            Transform directText = rowTransform.Find("Text");
            if (directText != null)
            {
                Text t = directText.GetComponent<Text>();
                if (t != null) return t;
            }
            return rowTransform.GetComponentInChildren<Text>(true);
        }

        public static float GetMinContentHeight(RectTransform viewportRect, RectTransform scrollViewRect)
        {
            if (viewportRect != null && viewportRect.rect.height > 1f)
            {
                return viewportRect.rect.height;
            }
            if (scrollViewRect != null)
            {
                if (scrollViewRect.rect.height > 1f)
                {
                    return scrollViewRect.rect.height;
                }
                if (scrollViewRect.sizeDelta.y > 1f)
                {
                    return scrollViewRect.sizeDelta.y;
                }
            }
            return FALLBACK_MIN_CONTENT_HEIGHT;
        }

        private static GameObject InstantiateTemplate(GameObject template, Transform parent, string rowName)
        {
            if (template == null || parent == null) return null;

            GameObject rowObj = (GameObject)UnityEngine.Object.Instantiate(template);
            rowObj.name = rowName;
            rowObj.transform.SetParent(parent, false);
            rowObj.SetActive(true);
            return rowObj;
        }

        private static Transform FindContainerTab(Transform projectRoot)
        {
            Transform t = projectRoot.Find(CONTAINER_MAIN_PATH);
            if (t != null) return t;

            t = projectRoot.Find(CONTAINER_ROOT_PATH);
            if (t != null) return t;

            return UIController.FindChildIgnoreCase(projectRoot, CONTAINER_ROOT_PATH);
        }

        private static Transform FindTemplate(Transform containerT, string name)
        {
            Transform direct = containerT.Find(name);
            if (direct != null) return direct;

            return UIController.FindChildIgnoreCase(containerT, name);
        }

        private static Transform FindDirectChildIgnoreCase(Transform parent, string targetName)
        {
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform child = parent.GetChild(i);
                if (child == null) continue;
                if (string.Equals(child.name, targetName, StringComparison.OrdinalIgnoreCase))
                {
                    return child;
                }
            }
            return null;
        }

        private static void CaptureMetrics()
        {
            blockMetrics = (blockTemplate != null) ? ReadMetrics(blockTemplate) : CreateDefaultMetrics();
            fileMetrics = (fileTemplate != null) ? ReadMetrics(fileTemplate) : CreateDefaultMetrics();

            bool hasBlock = (blockTemplate != null && blockMetrics.HasTopAnchor);
            bool hasFile = (fileTemplate != null && fileMetrics.HasTopAnchor);

            if (hasBlock && hasFile)
            {
                float minTop = (blockMetrics.TopOffset < fileMetrics.TopOffset)
                    ? blockMetrics.TopOffset
                    : fileMetrics.TopOffset;
                topPadding = (minTop >= 0f && minTop <= 40f) ? minTop : FALLBACK_TOP_PADDING;

                float gap;
                if (fileMetrics.TopOffset >= blockMetrics.TopOffset)
                {
                    gap = fileMetrics.TopOffset - (blockMetrics.TopOffset + blockMetrics.Height);
                }
                else
                {
                    gap = blockMetrics.TopOffset - (fileMetrics.TopOffset + fileMetrics.Height);
                }
                rowSpacing = (gap >= 0f && gap <= 40f) ? gap : FALLBACK_ROW_SPACING;
            }
            else if (hasBlock)
            {
                topPadding = (blockMetrics.TopOffset >= 0f && blockMetrics.TopOffset <= 40f)
                    ? blockMetrics.TopOffset
                    : FALLBACK_TOP_PADDING;
                rowSpacing = FALLBACK_ROW_SPACING;
            }
            else if (hasFile)
            {
                topPadding = (fileMetrics.TopOffset >= 0f && fileMetrics.TopOffset <= 40f)
                    ? fileMetrics.TopOffset
                    : FALLBACK_TOP_PADDING;
                rowSpacing = FALLBACK_ROW_SPACING;
            }
            else
            {
                topPadding = FALLBACK_TOP_PADDING;
                rowSpacing = FALLBACK_ROW_SPACING;
            }
        }

        private static RowMetrics ReadMetrics(GameObject tmpl)
        {
            RowMetrics m = CreateDefaultMetrics();
            RectTransform rt = tmpl.GetComponent<RectTransform>();
            if (rt == null) return m;

            float h = (rt.sizeDelta.y > 1f) ? rt.sizeDelta.y : rt.rect.height;
            m.Height = (h > 1f) ? h : FALLBACK_ROW_HEIGHT;
            m.AnchorMinX = rt.anchorMin.x;
            m.AnchorMaxX = rt.anchorMax.x;
            m.PivotX = rt.pivot.x;
            m.SizeDeltaX = rt.sizeDelta.x;
            m.AnchoredX = rt.anchoredPosition.x;
            m.HasTopAnchor = Mathf.Approximately(rt.anchorMin.y, 1f) && Mathf.Approximately(rt.anchorMax.y, 1f);
            m.TopOffset = m.HasTopAnchor
                ? (-rt.anchoredPosition.y - (1f - rt.pivot.y) * m.Height)
                : FALLBACK_TOP_PADDING;
            return m;
        }

        private static RowMetrics CreateDefaultMetrics()
        {
            RowMetrics m = new RowMetrics();
            m.Height = FALLBACK_ROW_HEIGHT;
            m.AnchorMinX = 0.5f;
            m.AnchorMaxX = 0.5f;
            m.PivotX = 0.5f;
            m.SizeDeltaX = 270f;
            m.AnchoredX = 5f;
            m.TopOffset = FALLBACK_TOP_PADDING;
            m.HasTopAnchor = false;
            return m;
        }

        private static void ValidateFileExpandButton()
        {
            if (fileTemplate == null) return;

            Transform expandBtnT = FindExpandButton(fileTemplate.transform);
            if (expandBtnT == null)
            {
                ModConsole.Log(
                    "Outliner : ElementFile 内に開閉用ボタンが見つかりません。" +
                    "直下の子: " + ListDirectChildNames(fileTemplate.transform)
                );
                return;
            }

            if (expandBtnT.GetComponent<Button>() == null)
            {
                ModConsole.Log("Outliner : ElementFile/" + expandBtnT.name + " に Button コンポーネントがありません。");
            }
        }

        private static string ListDirectChildNames(Transform parent)
        {
            if (parent == null || parent.childCount == 0) return "(なし)";

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform child = parent.GetChild(i);
                if (child == null) continue;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(child.name);
            }
            return sb.ToString();
        }
    }
}