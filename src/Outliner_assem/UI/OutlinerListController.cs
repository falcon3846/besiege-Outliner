using System.Collections.Generic;
using Modding;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace OutlinerSpace
{
    public static class OutlinerListController
    {
        private const string HIERARCHY_SCROLL_PATH = "MainPanel/HierarchyTab/ScrollView";
        private const string VIEWPORT_REL_PATH = "Viewport";
        private const string CONTENT_REL_PATH = "Viewport/Content";
        private const float BOTTOM_PADDING = 6f;

        private class RowView
        {
            public GameObject RowObject;
            public Image BackgroundImage;
            public Color NormalColor;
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
                ModConsole.Log("Outliner : '" + HIERARCHY_SCROLL_PATH + "' が見つかりません。");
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
                ModConsole.Log("Outliner : HierarchyTab 内に 'Viewport/Content' が見つかりません。");
                return;
            }

            contentRect = contentTransform.GetComponent<RectTransform>();
            if (contentRect == null) return;

            // 上端基準で下へ伸びるように Pivot.y を 1 に揃える
            contentRect.pivot = new Vector2(contentRect.pivot.x, 1f);

            // UIFactory 保存時に混入した行や孤立行を掃除する
            OutlinerElementTemplates.DestroyAllChildren(contentRect);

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
            if (contentRect == null || !OutlinerElementTemplates.HasBlockTemplate) return;
            if (!Mod.CanUseMod()) return;

            RefreshIfNeeded();
            UpdateSelectionVisuals();
        }

        private static void RefreshIfNeeded()
        {
            if (contentRect == null || !OutlinerElementTemplates.HasBlockTemplate) return;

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
            OutlinerRowMetrics metrics = OutlinerElementTemplates.BlockMetrics;
            float rowStep = metrics.Height + OutlinerElementTemplates.RowSpacing;
            float cursorY = OutlinerElementTemplates.TopPadding;

            for (int i = 0; i < entries.Count; i++)
            {
                List<BlockBehaviour> group = entries[i];
                if (group == null || group.Count == 0 || group[0] == null) continue;

                BlockBehaviour rep = group[0];
                int rowIndex = activeRowEntries.Count;
                string displayName = FormatBlockLabel(rowIndex + 1, rep, group.Count);

                GameObject rowObj = OutlinerElementTemplates.InstantiateBlockRow(
                    contentRect,
                    "HierarchyRow_" + (rowIndex + 1)
                );
                if (rowObj == null) continue;

                OutlinerElementTemplates.ApplyRowRect(
                    rowObj.GetComponent<RectTransform>(),
                    metrics,
                    cursorY,
                    0f
                );
                cursorY += rowStep;

                Text labelText = OutlinerElementTemplates.FindRowText(rowObj.transform);
                if (labelText != null)
                {
                    labelText.text = displayName;
                }

                Image bgImage = rowObj.GetComponent<Image>();
                Color normalColor = (bgImage != null) ? bgImage.color : Color.clear;

                // C# 3.0 クロージャ対策：ループ内で別ローカル変数へ束縛する
                int capturedIndex = rowIndex;
                AttachRowClick(rowObj, bgImage, delegate
                {
                    BlockSelectionHelper.HandleHierarchyClick(capturedIndex, activeRowEntries);
                });
                BindChildButtonClick(rowObj.transform, "BlockButton", delegate
                {
                    BlockSelectionHelper.HandleHierarchyClick(capturedIndex, activeRowEntries);
                });

                RowView view = new RowView();
                view.RowObject = rowObj;
                view.BackgroundImage = bgImage;
                view.NormalColor = normalColor;
                view.Group = group;
                activeRows.Add(view);
                activeRowEntries.Add(group);
            }

            float minHeight = OutlinerElementTemplates.GetMinContentHeight(viewportRect, scrollViewRect);
            float neededHeight = cursorY + BOTTOM_PADDING;
            float finalHeight = (neededHeight > minHeight) ? neededHeight : minHeight;
            contentRect.sizeDelta = new Vector2(contentRect.sizeDelta.x, finalHeight);

            UpdateSelectionVisuals();
        }

        private static void UpdateSelectionVisuals()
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

                if (view.BackgroundImage == null) continue;

                bool isSelected = selectedSet.Contains(rep);
                Color targetColor = isSelected ? BlockSelectionHelper.SelectedRowColor : view.NormalColor;
                if (view.BackgroundImage.color != targetColor)
                {
                    view.BackgroundImage.color = targetColor;
                }
            }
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

            // 背景色をコード側で直接制御し、Space キーでの誤発火を防ぐ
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