using System.Collections.Generic;
using Modding;
using UnityEngine;
using UnityEngine.Events;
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
        public const float HIDDEN_TEXT_ALPHA = 0.45f;

        private class RowView
        {
            public GameObject RowObject;
            public Image BackgroundImage;
            public Color NormalColor;
            public Text LabelText;
            public Color NormalTextColor;
            public HideButtonRefs HideButton;
            public List<BlockBehaviour> Group;
        }

        private static RectTransform scrollViewRect;
        private static RectTransform viewportRect;
        private static RectTransform contentRect;

        private static readonly List<RowView> activeRows = new List<RowView>();
        private static readonly List<List<BlockBehaviour>> activeRowEntries = new List<List<BlockBehaviour>>();
        private static int lastStructureSignature = 0;
        private static bool forceRebuild = true;

        public static void BindUI(Transform projectRoot)
        {
            ClearUI();
            if (projectRoot == null) return;

            Transform svTransform = projectRoot.Find(HIERARCHY_SCROLL_PATH);
            if (svTransform == null)
            {
                ModConsole.Log("Outliner : '" + HIERARCHY_SCROLL_PATH + "' Ç™å©Ç¬Ç©ÇËÇ‹ÇπÇÒÅB");
                return;
            }
            scrollViewRect = svTransform.GetComponent<RectTransform>();

            Transform vpTransform = svTransform.Find(VIEWPORT_REL_PATH);
            if (vpTransform != null)
            {
                viewportRect = vpTransform.GetComponent<RectTransform>();
            }

            Transform contentTransform = svTransform.Find(CONTENT_REL_PATH);
            if (contentTransform == null)
            {
                ModConsole.Log("Outliner : HierarchyTab ì‡Ç… 'Viewport/Content' Ç™å©Ç¬Ç©ÇËÇ‹ÇπÇÒÅB");
                return;
            }

            contentRect = contentTransform.GetComponent<RectTransform>();
            if (contentRect == null) return;

            contentRect.pivot = new Vector2(contentRect.pivot.x, 1f);
            ElementTemplates.DestroyAllChildren(contentRect);

            forceRebuild = true;
            RefreshIfNeeded();
        }

        public static void ClearUI()
        {
            DestroyActiveRows();
            scrollViewRect = null;
            viewportRect = null;
            contentRect = null;
            lastStructureSignature = 0;
            forceRebuild = true;
        }

        public static void RequestRebuild()
        {
            forceRebuild = true;
        }

        public static void Tick()
        {
            if (contentRect == null || !ElementTemplates.HasBlockTemplate) return;
            if (!Mod.CanUseMod()) return;

            RefreshIfNeeded();
            UpdateRowVisuals();
        }

        private static void RefreshIfNeeded()
        {
            if (contentRect == null || !ElementTemplates.HasBlockTemplate) return;

            Machine machine = Machine.Active();
            if (machine == null || machine.BuildingBlocks == null) return;

            List<BlockBehaviour> blocks = machine.BuildingBlocks;
            int signature = ComputeStructureSignature(blocks);

            if (!forceRebuild && signature == lastStructureSignature)
            {
                return;
            }

            lastStructureSignature = signature;
            forceRebuild = false;
            RebuildHierarchyList(blocks);
        }

        private static void RebuildHierarchyList(List<BlockBehaviour> allBlocks)
        {
            DestroyActiveRows();

            List<List<BlockBehaviour>> entries = BlockSelectionHelper.BuildLogicalEntries(allBlocks);
            RowMetrics metrics = ElementTemplates.BlockMetrics;
            float rowStep = metrics.Height + ElementTemplates.RowSpacing;
            float cursorY = ElementTemplates.TopPadding;

            for (int i = 0; i < entries.Count; i++)
            {
                List<BlockBehaviour> group = entries[i];
                if (group == null || group.Count == 0 || group[0] == null) continue;

                BlockBehaviour rep = group[0];
                int rowIndex = activeRowEntries.Count;
                string displayName = FormatBlockLabel(rowIndex + 1, rep, group.Count);

                GameObject rowObj = ElementTemplates.InstantiateBlockRow(
                    contentRect,
                    "HierarchyRow_" + (rowIndex + 1)
                );
                if (rowObj == null) continue;

                ElementTemplates.ApplyRowRect(
                    rowObj.GetComponent<RectTransform>(),
                    metrics,
                    cursorY,
                    0f
                );
                cursorY += rowStep;

                Text labelText = ElementTemplates.FindRowText(rowObj.transform);
                Color normalTextColor = Color.white;
                if (labelText != null)
                {
                    labelText.text = displayName;
                    normalTextColor = labelText.color;
                }

                Image bgImage = rowObj.GetComponent<Image>();
                Color normalColor = (bgImage != null) ? bgImage.color : Color.clear;

                int capturedIndex = rowIndex;
                AttachRowClick(rowObj, bgImage, delegate
                {
                    BlockSelectionHelper.HandleHierarchyClick(capturedIndex, activeRowEntries);
                });
                BindChildButtonClick(rowObj.transform, "BlockButton", delegate
                {
                    BlockSelectionHelper.HandleHierarchyClick(capturedIndex, activeRowEntries);
                });

                HideButtonRefs hideBtn = FindHideButton(rowObj.transform);
                if (hideBtn.Button != null)
                {
                    Navigation nav = new Navigation();
                    nav.mode = Navigation.Mode.None;
                    hideBtn.Button.navigation = nav;

                    List<BlockBehaviour> capturedGroup = group;
                    hideBtn.Button.onClick.AddListener(delegate
                    {
                        bool nextHide = !BlockVisibilityHelper.IsEntryHidden(capturedGroup);
                        BlockVisibilityHelper.SetEntryHidden(capturedGroup, nextHide);
                    });
                }
                ApplyHideIcons(hideBtn, BlockVisibilityHelper.IsEntryHidden(group));

                RowView view = new RowView();
                view.RowObject = rowObj;
                view.BackgroundImage = bgImage;
                view.NormalColor = normalColor;
                view.LabelText = labelText;
                view.NormalTextColor = normalTextColor;
                view.HideButton = hideBtn;
                view.Group = group;
                activeRows.Add(view);
                activeRowEntries.Add(group);
            }

            float minHeight = ElementTemplates.GetMinContentHeight(viewportRect, scrollViewRect);
            float neededHeight = cursorY + BOTTOM_PADDING;
            float finalHeight = (neededHeight > minHeight) ? neededHeight : minHeight;
            contentRect.sizeDelta = new Vector2(contentRect.sizeDelta.x, finalHeight);

            UpdateRowVisuals();
        }

        private static void UpdateRowVisuals()
        {
            if (activeRows.Count == 0) return;

            HashSet<BlockBehaviour> selectedSet = BlockSelectionHelper.BuildSelectedSet();

            for (int i = 0; i < activeRows.Count; i++)
            {
                RowView view = activeRows[i];
                if (view == null || view.Group == null || view.Group.Count == 0) continue;

                BlockBehaviour rep = view.Group[0];
                if (rep == null)
                {
                    forceRebuild = true;
                    return;
                }

                bool isHidden = BlockVisibilityHelper.IsHidden(rep);
                bool isSelected = !isHidden && selectedSet.Contains(rep);

                if (view.BackgroundImage != null)
                {
                    Color targetColor = isSelected ? BlockSelectionHelper.SelectedRowColor : view.NormalColor;
                    if (view.BackgroundImage.color != targetColor)
                    {
                        view.BackgroundImage.color = targetColor;
                    }
                }

                if (view.LabelText != null)
                {
                    Color targetTextColor = isHidden
                        ? MakeDimmedColor(view.NormalTextColor)
                        : view.NormalTextColor;
                    if (view.LabelText.color != targetTextColor)
                    {
                        view.LabelText.color = targetTextColor;
                    }
                }

                ApplyHideIcons(view.HideButton, isHidden);
            }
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
            Navigation nav = new Navigation();
            nav.mode = Navigation.Mode.None;
            rowBtn.navigation = nav;
            rowBtn.onClick.AddListener(onClick);
        }

        public static void BindChildButtonClick(Transform rowTransform, string childButtonName, UnityAction onClick)
        {
            if (rowTransform == null || string.IsNullOrEmpty(childButtonName) || onClick == null) return;

            Transform childBtnT = rowTransform.Find(childButtonName);
            if (childBtnT == null) return;

            Button childBtn = childBtnT.GetComponent<Button>();
            if (childBtn == null) return;

            Navigation nav = new Navigation();
            nav.mode = Navigation.Mode.None;
            childBtn.navigation = nav;
            childBtn.onClick.AddListener(onClick);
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

        private static void DestroyActiveRows()
        {
            for (int i = 0; i < activeRows.Count; i++)
            {
                if (activeRows[i] != null && activeRows[i].RowObject != null)
                {
                    GameObject rowObj = activeRows[i].RowObject;
                    rowObj.SetActive(false);
                    UnityEngine.Object.Destroy(rowObj);
                }
            }
            activeRows.Clear();
            activeRowEntries.Clear();
        }
    }
}