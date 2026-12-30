using System.Collections.Generic;
using Modding;
using UnityEngine;
using UnityEngine.UI;

namespace OutlinerSpace
{
    public static class OutlinerListController
    {
        private const string HIERARCHY_SCROLL_PATH = "MainPanel/HierarchyTab/ScrollView";
        private const string VIEWPORT_REL_PATH = "Viewport";
        private const string CONTENT_REL_PATH = "Viewport/Content";
        private const float BOTTOM_PADDING = 6f;

        private static RectTransform scrollViewRect;
        private static RectTransform viewportRect;
        private static RectTransform contentRect;

        private static readonly List<GameObject> activeRows = new List<GameObject>();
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

            // è„í[äÓèÄÇ≈â∫Ç÷êLÇ—ÇÈÇÊÇ§Ç… Pivot.y Ç 1 Ç…ëµÇ¶ÇÈ
            contentRect.pivot = new Vector2(contentRect.pivot.x, 1f);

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
                string displayName = FormatBlockLabel(i + 1, rep, group.Count);

                GameObject rowObj = OutlinerElementTemplates.InstantiateBlockRow(
                    contentRect,
                    "HierarchyRow_" + (i + 1)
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

                activeRows.Add(rowObj);
            }

            float minHeight = OutlinerElementTemplates.GetMinContentHeight(viewportRect, scrollViewRect);
            float neededHeight = cursorY + BOTTOM_PADDING;
            float finalHeight = (neededHeight > minHeight) ? neededHeight : minHeight;
            contentRect.sizeDelta = new Vector2(contentRect.sizeDelta.x, finalHeight);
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
                if (activeRows[i] != null)
                {
                    UnityEngine.Object.Destroy(activeRows[i]);
                }
            }
            activeRows.Clear();
        }
    }
}