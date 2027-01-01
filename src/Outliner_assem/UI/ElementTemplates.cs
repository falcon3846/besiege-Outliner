using System;
using System.Collections.Generic;
using System.Text;
using Modding;
using UnityEngine;
using UnityEngine.Events;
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

        public const float HIDDEN_TEXT_ALPHA = 0.45f;
        public const float PARTIAL_SELECT_BLEND = 0.45f;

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
                if (childObj == blockTemplate || childObj == fileTemplate || childObj == panelTemplate)
                {
                    childObj.SetActive(false);
                    continue;
                }

                // Destroy はフレーム末尾まで遅延するため、先に非アクティブ化して二重描画を防ぐ
                childObj.SetActive(false);
                UnityEngine.Object.Destroy(childObj);
            }
        }

        public static void DestroyGameObjectSafe(GameObject obj)
        {
            if (obj == null) return;
            obj.SetActive(false);
            UnityEngine.Object.Destroy(obj);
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

        /// <summary>
        /// ScrollRect の自動リサイズによる Viewport ズレを止め、左スクロールバー＋Viewport＋Content を整列する
        /// </summary>
        public static void ConfigureScrollViewLayout(
            Transform scrollViewTransform,
            RectTransform viewportRect,
            RectTransform contentRect)
        {
            if (scrollViewTransform == null) return;

            ScrollRect sr = scrollViewTransform.GetComponent<ScrollRect>();
            float barWidth = 0f;

            if (sr != null)
            {
                sr.horizontal = false;
                sr.horizontalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

                // 横スクロールバーがあれば切り離して非表示にする
                if (sr.horizontalScrollbar != null)
                {
                    sr.horizontalScrollbar.gameObject.SetActive(false);
                    sr.horizontalScrollbar = null;
                }

                // AutoHideAndExpandViewport を解除して Viewport の勝手な伸縮を防ぐ
                // （スクロール不要時もバーを常時出したい場合は Permanent に変更）
                sr.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
                sr.verticalScrollbarSpacing = 0f;

                if (sr.verticalScrollbar != null)
                {
                    RectTransform barRt = sr.verticalScrollbar.GetComponent<RectTransform>();
                    if (barRt != null)
                    {
                        float currentW = (barRt.sizeDelta.x > 1f) ? barRt.sizeDelta.x : barRt.rect.width;
                        barWidth = (currentW > 1f && currentW <= 30f) ? currentW : 8f;

                        barRt.anchorMin = new Vector2(0f, 0f);
                        barRt.anchorMax = new Vector2(0f, 1f);
                        barRt.pivot = new Vector2(0f, 0.5f);
                        barRt.anchoredPosition = Vector2.zero;
                        barRt.sizeDelta = new Vector2(barWidth, 0f);
                    }
                }
            }

            // Viewport を「左スクロールバーの右隣〜ScrollView 右端ピッタリ」に揃える
            if (viewportRect != null)
            {
                float leftMargin = (barWidth > 0f) ? (barWidth + 2f) : 0f;
                viewportRect.anchorMin = Vector2.zero;
                viewportRect.anchorMax = Vector2.one;
                viewportRect.pivot = new Vector2(0f, 1f);
                viewportRect.offsetMin = new Vector2(leftMargin, 0f);
                viewportRect.offsetMax = Vector2.zero;
            }

            // Content の横幅を Viewport にピッタリ合わせる
            if (contentRect != null)
            {
                contentRect.anchorMin = new Vector2(0f, 1f);
                contentRect.anchorMax = new Vector2(1f, 1f);
                contentRect.pivot = new Vector2(0.5f, 1f);
                contentRect.anchoredPosition = new Vector2(0f, contentRect.anchoredPosition.y);
                contentRect.sizeDelta = new Vector2(0f, contentRect.sizeDelta.y);
            }
        }

        // ------------------------------------------------------------------
        // 共通 UI ヘルパー（各タブ・コントローラー共用）
        // ------------------------------------------------------------------

        public static void DisableNavigation(Selectable selectable)
        {
            if (selectable == null) return;

            Navigation nav = new Navigation();
            nav.mode = Navigation.Mode.None;
            selectable.navigation = nav;
        }

        public static HideButtonRefs FindHideButton(Transform rowTransform)
        {
            HideButtonRefs refs = new HideButtonRefs();
            if (rowTransform == null) return refs;

            Transform hideT = rowTransform.Find("HideButton");
            if (hideT == null)
            {
                hideT = UIController.FindChildIgnoreCase(rowTransform, "HideButton");
            }
            if (hideT == null) return refs;

            refs.Button = hideT.GetComponent<Button>();

            Transform hideIconT = hideT.Find("Empty/HideIcon");
            if (hideIconT == null)
            {
                hideIconT = UIController.FindChildIgnoreCase(hideT, "HideIcon");
            }
            refs.HideIcon = (hideIconT != null) ? hideIconT.gameObject : null;

            Transform showIconT = hideT.Find("Empty/ShowIcon");
            if (showIconT == null)
            {
                showIconT = UIController.FindChildIgnoreCase(hideT, "ShowIcon");
            }
            refs.ShowIcon = (showIconT != null) ? showIconT.gameObject : null;

            return refs;
        }

        public static void ApplyHideIcons(HideButtonRefs refs, bool isHidden)
        {
            if (refs.HideIcon != null && refs.HideIcon.activeSelf != isHidden)
            {
                refs.HideIcon.SetActive(isHidden);
            }
            if (refs.ShowIcon != null && refs.ShowIcon.activeSelf != !isHidden)
            {
                refs.ShowIcon.SetActive(!isHidden);
            }
        }

        public static Color MakeDimmedColor(Color baseColor)
        {
            return new Color(baseColor.r, baseColor.g, baseColor.b, baseColor.a * HIDDEN_TEXT_ALPHA);
        }

        public static void AttachRowClick(GameObject rowObj, Image bgImage, UnityAction onClick)
        {
            if (rowObj == null || onClick == null) return;

            Button rowBtn = rowObj.GetComponent<Button>();
            if (rowBtn == null)
            {
                rowBtn = rowObj.AddComponent<Button>();
            }
            if (bgImage != null)
            {
                rowBtn.targetGraphic = bgImage;
            }

            rowBtn.transition = Selectable.Transition.None;
            DisableNavigation(rowBtn);
            rowBtn.onClick.AddListener(onClick);
        }

        public static void BindChildButtonClick(Transform rowTransform, string childButtonName, UnityAction onClick)
        {
            if (rowTransform == null || string.IsNullOrEmpty(childButtonName) || onClick == null) return;

            Transform childBtnT = rowTransform.Find(childButtonName);
            if (childBtnT == null) return;

            Button childBtn = childBtnT.GetComponent<Button>();
            if (childBtn == null) return;

            DisableNavigation(childBtn);
            childBtn.onClick.AddListener(onClick);
        }

        public static void BindExpandButton(Transform rowTransform, bool isExpanded, UnityAction onClick)
        {
            Transform expandBtnT = FindExpandButton(rowTransform);
            if (expandBtnT == null) return;

            RectTransform iconRect = FindButtonIconRect(expandBtnT);
            if (iconRect != null)
            {
                float angleZ = isExpanded ? 0f : UIController.COLLAPSED_ICON_ANGLE_Z;
                iconRect.localEulerAngles = new Vector3(0f, 0f, angleZ);
            }

            Button expandBtn = expandBtnT.GetComponent<Button>();
            if (expandBtn != null)
            {
                DisableNavigation(expandBtn);
                if (onClick != null)
                {
                    expandBtn.onClick.AddListener(onClick);
                }
            }
        }

        public static string FormatBlockLabel(int oneBasedIndex, BlockBehaviour rep, int partCount)
        {
            string rawName = (rep != null && !string.IsNullOrEmpty(rep.name))
                ? rep.name
                : ("Block " + (rep != null ? rep.BlockID : -1));

            rawName = rawName.Replace("(Clone)", "").Trim();

            string label = oneBasedIndex + ": " + rawName;
            if (partCount > 1)
            {
                label += " (" + partCount + ")";
            }
            return label;
        }

        public static int ComputeStructureSignature(List<BlockBehaviour> blocks)
        {
            if (blocks == null) return 0;

            unchecked
            {
                int hash = 17;
                hash = hash * 31 + blocks.Count;
                for (int i = 0; i < blocks.Count; i++)
                {
                    BlockBehaviour b = blocks[i];
                    hash = hash * 31 + (b != null ? b.Guid.GetHashCode() : 0);
                }
                return hash;
            }
        }

        public static bool AreAllEntriesHidden(List<List<BlockBehaviour>> entries)
        {
            if (entries == null || entries.Count == 0) return false;

            int validCount = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                List<BlockBehaviour> entry = entries[i];
                if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                validCount++;
                if (!BlockVisibilityHelper.IsHidden(entry[0]))
                {
                    return false;
                }
            }
            return validCount > 0;
        }

        /// <summary>
        /// ブロック行の選択・非表示ビジュアルを更新する。代表ブロックが破棄されていたら false を返す。
        /// </summary>
        public static bool UpdateBlockRowVisual(
            List<BlockBehaviour> group,
            Image bgImage,
            Color normalColor,
            Text labelText,
            Color normalTextColor,
            HideButtonRefs hideBtn,
            HashSet<BlockBehaviour> selectedSet)
        {
            if (group == null || group.Count == 0) return true;

            BlockBehaviour rep = group[0];
            if (rep == null) return false;

            bool isHidden = BlockVisibilityHelper.IsHidden(rep);
            bool isSelected = !isHidden && selectedSet.Contains(rep);

            if (bgImage != null)
            {
                Color targetColor = isSelected ? BlockSelectionHelper.SelectedRowColor : normalColor;
                if (bgImage.color != targetColor)
                {
                    bgImage.color = targetColor;
                }
            }

            if (labelText != null)
            {
                Color targetTextColor = isHidden ? MakeDimmedColor(normalTextColor) : normalTextColor;
                if (labelText.color != targetTextColor)
                {
                    labelText.color = targetTextColor;
                }
            }

            ApplyHideIcons(hideBtn, isHidden);
            return true;
        }

        /// <summary>
        /// フォルダ／グループ／ソート見出し行の選択・非表示・ドロップ先ビジュアルを更新する。
        /// 配下ブロックに破棄済み参照が混ざっていたら false を返す。
        /// </summary>
        public static bool UpdateContainerHeaderVisual(
            List<List<BlockBehaviour>> memberEntries,
            bool isExplicitSelected,
            bool isDropTarget,
            Image bgImage,
            Color normalColor,
            Text labelText,
            Color normalTextColor,
            HideButtonRefs hideBtn,
            HashSet<BlockBehaviour> selectedSet)
        {
            if (memberEntries == null) return true;

            int totalReps = 0;
            int visibleReps = 0;
            int hiddenReps = 0;
            int selectedReps = 0;

            for (int j = 0; j < memberEntries.Count; j++)
            {
                List<BlockBehaviour> entry = memberEntries[j];
                if (entry == null || entry.Count == 0 || entry[0] == null)
                {
                    return false;
                }

                totalReps++;
                if (BlockVisibilityHelper.IsHidden(entry[0]))
                {
                    hiddenReps++;
                }
                else
                {
                    visibleReps++;
                    if (selectedSet.Contains(entry[0]))
                    {
                        selectedReps++;
                    }
                }
            }

            bool allHidden = (totalReps > 0 && hiddenReps == totalReps);

            if (bgImage != null)
            {
                Color targetColor;
                if (isDropTarget)
                {
                    targetColor = DragDropHelper.DropIntoHighlightColor;
                }
                else if (isExplicitSelected || (visibleReps > 0 && selectedReps == visibleReps))
                {
                    targetColor = BlockSelectionHelper.SelectedRowColor;
                }
                else if (selectedReps > 0)
                {
                    targetColor = Color.Lerp(normalColor, BlockSelectionHelper.SelectedRowColor, PARTIAL_SELECT_BLEND);
                }
                else
                {
                    targetColor = normalColor;
                }

                if (bgImage.color != targetColor)
                {
                    bgImage.color = targetColor;
                }
            }

            if (labelText != null)
            {
                Color targetTextColor = allHidden ? MakeDimmedColor(normalTextColor) : normalTextColor;
                if (labelText.color != targetTextColor)
                {
                    labelText.color = targetTextColor;
                }
            }

            ApplyHideIcons(hideBtn, allHidden);
            return true;
        }

        // ------------------------------------------------------------------
        // 内部処理
        // ------------------------------------------------------------------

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
            m.AnchorMinX = 0f;
            m.AnchorMaxX = 1f;
            m.PivotX = 0.5f;
            m.SizeDeltaX = -4f;
            m.AnchoredX = 0f;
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