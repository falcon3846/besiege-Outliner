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
        private const float PARTIAL_SELECT_BLEND = 0.45f;

        private class GroupRowView
        {
            public Image BackgroundImage;
            public Color NormalColor;
            public List<List<BlockBehaviour>> MemberEntries;
        }

        private class MemberRowView
        {
            public Image BackgroundImage;
            public Color NormalColor;
            public List<BlockBehaviour> Group;
        }

        private static RectTransform scrollViewRect;
        private static RectTransform viewportRect;
        private static RectTransform contentRect;

        private static readonly List<GameObject> activeRows = new List<GameObject>();
        private static readonly List<GroupRowView> groupRowViews = new List<GroupRowView>();
        private static readonly List<MemberRowView> memberRowViews = new List<MemberRowView>();
        private static readonly List<OutlinerSelectableRow> selectableRows = new List<OutlinerSelectableRow>();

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
            UpdateSelectionVisuals();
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

                Image groupBg = groupRow.GetComponent<Image>();
                Color groupNormalColor = (groupBg != null) ? groupBg.color : Color.clear;

                int groupRowIndex = selectableRows.Count;
                OutlinerSelectableRow groupSelRow = new OutlinerSelectableRow();
                groupSelRow.IsGroupHeader = true;
                groupSelRow.GroupId = group.Id;
                groupSelRow.MemberEntries = resolved.MemberEntries;
                selectableRows.Add(groupSelRow);

                int capturedGroupRowIndex = groupRowIndex;
                OutlinerListController.AttachRowClick(groupRow, groupBg, delegate
                {
                    BlockSelectionHelper.HandleGroupListClick(capturedGroupRowIndex, selectableRows);
                });

                GroupRowView groupView = new GroupRowView();
                groupView.BackgroundImage = groupBg;
                groupView.NormalColor = groupNormalColor;
                groupView.MemberEntries = resolved.MemberEntries;
                groupRowViews.Add(groupView);

                // 矢印ボタンで折りたたみ／展開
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
                        Navigation nav = new Navigation();
                        nav.mode = Navigation.Mode.None;
                        expandBtn.navigation = nav;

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

                    Image blockBg = blockRow.GetComponent<Image>();
                    Color blockNormalColor = (blockBg != null) ? blockBg.color : Color.clear;

                    int memberRowIndex = selectableRows.Count;
                    OutlinerSelectableRow memberSelRow = new OutlinerSelectableRow();
                    memberSelRow.IsGroupHeader = false;
                    memberSelRow.GroupId = group.Id;
                    memberSelRow.RepGuid = rep.Guid;
                    memberSelRow.Blocks = entry;
                    selectableRows.Add(memberSelRow);

                    int capturedMemberRowIndex = memberRowIndex;
                    OutlinerListController.AttachRowClick(blockRow, blockBg, delegate
                    {
                        BlockSelectionHelper.HandleGroupListClick(capturedMemberRowIndex, selectableRows);
                    });
                    OutlinerListController.BindChildButtonClick(blockRow.transform, "BlockButton", delegate
                    {
                        BlockSelectionHelper.HandleGroupListClick(capturedMemberRowIndex, selectableRows);
                    });

                    MemberRowView memberView = new MemberRowView();
                    memberView.BackgroundImage = blockBg;
                    memberView.NormalColor = blockNormalColor;
                    memberView.Group = entry;
                    memberRowViews.Add(memberView);

                    activeRows.Add(blockRow);
                }
            }

            float minHeight = OutlinerElementTemplates.GetMinContentHeight(viewportRect, scrollViewRect);
            float neededHeight = cursorY + BOTTOM_PADDING;
            float finalHeight = (neededHeight > minHeight) ? neededHeight : minHeight;
            contentRect.sizeDelta = new Vector2(contentRect.sizeDelta.x, finalHeight);

            UpdateSelectionVisuals();
        }

        private static void UpdateSelectionVisuals()
        {
            if (groupRowViews.Count == 0 && memberRowViews.Count == 0) return;

            HashSet<BlockBehaviour> selectedSet = BlockSelectionHelper.BuildSelectedSet();

            for (int i = 0; i < memberRowViews.Count; i++)
            {
                MemberRowView view = memberRowViews[i];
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

            for (int i = 0; i < groupRowViews.Count; i++)
            {
                GroupRowView view = groupRowViews[i];
                if (view == null || view.BackgroundImage == null || view.MemberEntries == null) continue;

                int totalReps = 0;
                int selectedReps = 0;
                for (int j = 0; j < view.MemberEntries.Count; j++)
                {
                    List<BlockBehaviour> entry = view.MemberEntries[j];
                    if (entry == null || entry.Count == 0 || entry[0] == null)
                    {
                        forceRebuild = true;
                        return;
                    }

                    totalReps++;
                    if (selectedSet.Contains(entry[0]))
                    {
                        selectedReps++;
                    }
                }

                Color targetColor;
                if (totalReps == 0 || selectedReps == 0)
                {
                    targetColor = view.NormalColor;
                }
                else if (selectedReps == totalReps)
                {
                    targetColor = BlockSelectionHelper.SelectedRowColor;
                }
                else
                {
                    targetColor = Color.Lerp(view.NormalColor, BlockSelectionHelper.SelectedRowColor, PARTIAL_SELECT_BLEND);
                }

                if (view.BackgroundImage.color != targetColor)
                {
                    view.BackgroundImage.color = targetColor;
                }
            }
        }

        private static void DestroyActiveRows()
        {
            for (int i = 0; i < activeRows.Count; i++)
            {
                if (activeRows[i] != null)
                {
                    activeRows[i].SetActive(false);
                    UnityEngine.Object.Destroy(activeRows[i]);
                }
            }
            activeRows.Clear();
            groupRowViews.Clear();
            memberRowViews.Clear();
            selectableRows.Clear();
        }
    }
}