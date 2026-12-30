using System.Collections.Generic;
using Modding;
using UnityEngine;
using UnityEngine.UI;

namespace OutlinerSpace
{
    public static class OutlinerGroupListController
    {
        private const string GROUP_SCROLL_PATH = "MainPanel/GroupTab/ScrollView";
        private const string VIEWPORT_REL_PATH = "Viewport";
        private const string CONTENT_REL_PATH = "Viewport/Content";
        private const float BOTTOM_PADDING = 6f;
        private const float MEMBER_INDENT_X = 16f;

        private static RectTransform scrollViewRect;
        private static RectTransform viewportRect;
        private static RectTransform contentRect;

        private static readonly List<GameObject> activeRows = new List<GameObject>();
        private static int lastStructureSignature = 0;
        private static int lastDataVersion = -1;
        private static bool forceRebuild = true;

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
            lastDataVersion = -1;
            forceRebuild = true;
        }

        public static void RequestRebuild()
        {
            forceRebuild = true;
        }

        public static void Tick()
        {
            if (contentRect == null || !OutlinerElementTemplates.HasBlockTemplate || !OutlinerElementTemplates.HasFileTemplate)
            {
                return;
            }
            if (!Mod.CanUseMod()) return;

            RefreshIfNeeded();
        }

        private static void RefreshIfNeeded()
        {
            if (contentRect == null || !OutlinerElementTemplates.HasBlockTemplate || !OutlinerElementTemplates.HasFileTemplate)
            {
                return;
            }

            Machine machine = Machine.Active();
            if (machine == null || machine.BuildingBlocks == null) return;

            List<BlockBehaviour> blocks = machine.BuildingBlocks;
            int signature = OutlinerListController.ComputeStructureSignature(blocks);
            int version = OutlinerState.DataVersion;

            if (!forceRebuild && signature == lastStructureSignature && version == lastDataVersion)
            {
                return;
            }

            lastStructureSignature = signature;
            lastDataVersion = version;
            forceRebuild = false;
            RebuildGroupList(blocks);
        }

        private static void RebuildGroupList(List<BlockBehaviour> allBlocks)
        {
            DestroyActiveRows();

            List<ResolvedGroupEntry> groups = OutlinerState.BuildResolvedGroups(allBlocks);
            OutlinerRowMetrics fileMetrics = OutlinerElementTemplates.FileMetrics;
            OutlinerRowMetrics blockMetrics = OutlinerElementTemplates.BlockMetrics;
            float spacing = OutlinerElementTemplates.RowSpacing;
            float cursorY = OutlinerElementTemplates.TopPadding;

            for (int i = 0; i < groups.Count; i++)
            {
                ResolvedGroupEntry resolved = groups[i];
                if (resolved == null || resolved.Group == null) continue;

                OutlinerGroupData group = resolved.Group;
                int memberCount = resolved.MemberEntries.Count;

                // グループ見出し行（ContainerTab の ElementFile を複製）
                GameObject groupRow = OutlinerElementTemplates.InstantiateFileRow(
                    contentRect,
                    "GroupRow_" + (i + 1)
                );
                if (groupRow == null) continue;

                OutlinerElementTemplates.ApplyRowRect(
                    groupRow.GetComponent<RectTransform>(),
                    fileMetrics,
                    cursorY,
                    0f
                );
                cursorY += fileMetrics.Height + spacing;

                Text groupText = OutlinerElementTemplates.FindRowText(groupRow.transform);
                if (groupText != null)
                {
                    groupText.text = group.Name + " (" + memberCount + ")";
                }

                // 矢印ボタン（Header/IconButton と同方式）で折りたたみ／展開
                Transform expandBtnT = OutlinerElementTemplates.FindExpandButton(groupRow.transform);
                if (expandBtnT != null)
                {
                    RectTransform iconRect = OutlinerElementTemplates.FindButtonIconRect(expandBtnT);
                    if (iconRect != null)
                    {
                        float angleZ = group.IsExpanded ? 0f : OutlinerUIController.COLLAPSED_ICON_ANGLE_Z;
                        iconRect.localEulerAngles = new Vector3(0f, 0f, angleZ);
                    }

                    Button expandBtn = expandBtnT.GetComponent<Button>();
                    if (expandBtn != null)
                    {
                        OutlinerGroupData capturedGroup = group;
                        expandBtn.onClick.AddListener(delegate
                        {
                            capturedGroup.IsExpanded = !capturedGroup.IsExpanded;
                            RequestRebuild();
                        });
                    }
                }

                activeRows.Add(groupRow);

                if (!group.IsExpanded) continue;

                // メンバーブロック行（ContainerTab の ElementBlock を複製、右インデント付き）
                for (int j = 0; j < memberCount; j++)
                {
                    List<BlockBehaviour> entry = resolved.MemberEntries[j];
                    if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                    int placementIndex = resolved.PlacementIndices[j];
                    BlockBehaviour rep = entry[0];

                    GameObject blockRow = OutlinerElementTemplates.InstantiateBlockRow(
                        contentRect,
                        "GroupMemberRow_" + (i + 1) + "_" + (j + 1)
                    );
                    if (blockRow == null) continue;

                    OutlinerElementTemplates.ApplyRowRect(
                        blockRow.GetComponent<RectTransform>(),
                        blockMetrics,
                        cursorY,
                        MEMBER_INDENT_X
                    );
                    cursorY += blockMetrics.Height + spacing;

                    Text blockText = OutlinerElementTemplates.FindRowText(blockRow.transform);
                    if (blockText != null)
                    {
                        blockText.text = OutlinerListController.FormatBlockLabel(placementIndex, rep, entry.Count);
                    }

                    activeRows.Add(blockRow);
                }
            }

            float minHeight = OutlinerElementTemplates.GetMinContentHeight(viewportRect, scrollViewRect);
            float neededHeight = cursorY + BOTTOM_PADDING;
            float finalHeight = (neededHeight > minHeight) ? neededHeight : minHeight;
            contentRect.sizeDelta = new Vector2(contentRect.sizeDelta.x, finalHeight);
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