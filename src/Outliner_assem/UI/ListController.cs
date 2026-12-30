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
        private const float INDENT_STEP_X = 16f;
        private const float MAX_INDENT_X = 96f;
        private const float PARTIAL_SELECT_BLEND = 0.45f;
        public const float HIDDEN_TEXT_ALPHA = 0.45f;

        private class FolderRowView
        {
            public string FolderId;
            public Image BackgroundImage;
            public Color NormalColor;
            public Text LabelText;
            public Color NormalTextColor;
            public HideButtonRefs HideButton;
            public List<List<BlockBehaviour>> DescendantEntries;
        }

        private class BlockRowView
        {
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
        private static GameObject scrollBackdrop;

        private static readonly List<GameObject> activeRows = new List<GameObject>();
        private static readonly List<FolderRowView> folderRowViews = new List<FolderRowView>();
        private static readonly List<BlockRowView> blockRowViews = new List<BlockRowView>();
        private static readonly List<HierarchySelectableRow> selectableRows = new List<HierarchySelectableRow>();

        private static int lastStructureSignature = 0;
        private static int lastDataVersion = -1;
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
            scrollBackdrop = ElementTemplates.InstantiateScrollBackdrop(contentRect, "ScrollBackdrop");

            forceRebuild = true;
            RefreshIfNeeded();
        }

        public static void ClearUI()
        {
            DestroyActiveRows();
            if (scrollBackdrop != null)
            {
                scrollBackdrop.SetActive(false);
                UnityEngine.Object.Destroy(scrollBackdrop);
                scrollBackdrop = null;
            }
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
            int version = OutlinerState.DataVersion;

            if (!forceRebuild && signature == lastStructureSignature && version == lastDataVersion)
            {
                return;
            }

            lastStructureSignature = signature;
            lastDataVersion = version;
            forceRebuild = false;
            RebuildHierarchyList(blocks);
        }

        private static void RebuildHierarchyList(List<BlockBehaviour> allBlocks)
        {
            DestroyActiveRows();

            List<ResolvedHierarchyRow> rows = OutlinerState.BuildResolvedHierarchy(allBlocks);
            RowMetrics fileMetrics = ElementTemplates.FileMetrics;
            RowMetrics blockMetrics = ElementTemplates.BlockMetrics;
            float spacing = ElementTemplates.RowSpacing;
            float cursorY = ElementTemplates.TopPadding;

            for (int i = 0; i < rows.Count; i++)
            {
                ResolvedHierarchyRow row = rows[i];
                if (row == null) continue;

                float indentX = Mathf.Min(row.Depth * INDENT_STEP_X, MAX_INDENT_X);

                if (row.IsFolder)
                {
                    if (row.Folder == null || !ElementTemplates.HasFileTemplate) continue;

                    OutlinerFolderData folder = row.Folder;
                    GameObject folderObj = ElementTemplates.InstantiateFileRow(
                        contentRect,
                        "HierarchyFolder_" + (i + 1)
                    );
                    if (folderObj == null) continue;

                    ElementTemplates.ApplyRowRect(
                        folderObj.GetComponent<RectTransform>(),
                        fileMetrics,
                        cursorY,
                        indentX
                    );
                    cursorY += fileMetrics.Height + spacing;

                    Text folderText = ElementTemplates.FindRowText(folderObj.transform);
                    Color normalTextColor = Color.black;
                    if (folderText != null)
                    {
                        folderText.text = folder.Name + " (" + row.DescendantEntries.Count + ")";
                        normalTextColor = folderText.color;
                    }

                    Image folderBg = folderObj.GetComponent<Image>();
                    Color normalColor = (folderBg != null) ? folderBg.color : Color.clear;

                    int rowIndex = selectableRows.Count;
                    HierarchySelectableRow selRow = new HierarchySelectableRow();
                    selRow.IsFolder = true;
                    selRow.FolderId = folder.Id;
                    selRow.MemberEntries = row.DescendantEntries;
                    selectableRows.Add(selRow);

                    int capturedIndex = rowIndex;
                    AttachRowClick(folderObj, folderBg, delegate
                    {
                        BlockSelectionHelper.HandleHierarchyListClick(capturedIndex, selectableRows);
                    });

                    HideButtonRefs hideBtn = FindHideButton(folderObj.transform);
                    if (hideBtn.Button != null)
                    {
                        Navigation nav = new Navigation();
                        nav.mode = Navigation.Mode.None;
                        hideBtn.Button.navigation = nav;

                        List<List<BlockBehaviour>> capturedDescendants = row.DescendantEntries;
                        hideBtn.Button.onClick.AddListener(delegate
                        {
                            bool nextHide = !AreAllEntriesHidden(capturedDescendants);
                            BlockVisibilityHelper.SetGroupHidden(capturedDescendants, nextHide);
                        });
                    }
                    ApplyHideIcons(hideBtn, AreAllEntriesHidden(row.DescendantEntries));

                    Transform expandBtnT = ElementTemplates.FindExpandButton(folderObj.transform);
                    if (expandBtnT != null)
                    {
                        RectTransform iconRect = ElementTemplates.FindButtonIconRect(expandBtnT);
                        if (iconRect != null)
                        {
                            float angleZ = folder.IsExpanded ? 0f : UIController.COLLAPSED_ICON_ANGLE_Z;
                            iconRect.localEulerAngles = new Vector3(0f, 0f, angleZ);
                        }

                        Button expandBtn = expandBtnT.GetComponent<Button>();
                        if (expandBtn != null)
                        {
                            Navigation nav = new Navigation();
                            nav.mode = Navigation.Mode.None;
                            expandBtn.navigation = nav;

                            OutlinerFolderData capturedFolder = folder;
                            expandBtn.onClick.AddListener(delegate
                            {
                                capturedFolder.IsExpanded = !capturedFolder.IsExpanded;
                                RequestRebuild();
                            });
                        }
                    }

                    FolderRowView folderView = new FolderRowView();
                    folderView.FolderId = folder.Id;
                    folderView.BackgroundImage = folderBg;
                    folderView.NormalColor = normalColor;
                    folderView.LabelText = folderText;
                    folderView.NormalTextColor = normalTextColor;
                    folderView.HideButton = hideBtn;
                    folderView.DescendantEntries = row.DescendantEntries;
                    folderRowViews.Add(folderView);

                    activeRows.Add(folderObj);
                }
                else
                {
                    List<BlockBehaviour> entry = row.BlockEntry;
                    if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                    BlockBehaviour rep = entry[0];
                    GameObject blockObj = ElementTemplates.InstantiateBlockRow(
                        contentRect,
                        "HierarchyRow_" + (i + 1)
                    );
                    if (blockObj == null) continue;

                    ElementTemplates.ApplyRowRect(
                        blockObj.GetComponent<RectTransform>(),
                        blockMetrics,
                        cursorY,
                        indentX
                    );
                    cursorY += blockMetrics.Height + spacing;

                    Text labelText = ElementTemplates.FindRowText(blockObj.transform);
                    Color normalTextColor = Color.white;
                    if (labelText != null)
                    {
                        labelText.text = FormatBlockLabel(row.PlacementIndex, rep, entry.Count);
                        normalTextColor = labelText.color;
                    }

                    Image bgImage = blockObj.GetComponent<Image>();
                    Color normalColor = (bgImage != null) ? bgImage.color : Color.clear;

                    int rowIndex = selectableRows.Count;
                    HierarchySelectableRow selRow = new HierarchySelectableRow();
                    selRow.IsFolder = false;
                    selRow.RepGuid = rep.Guid;
                    selRow.Blocks = entry;
                    selectableRows.Add(selRow);

                    int capturedIndex = rowIndex;
                    BlockBehaviour capturedRep = rep;
                    AttachRowClick(blockObj, bgImage, delegate
                    {
                        BlockSelectionHelper.HandleHierarchyListClick(capturedIndex, selectableRows);
                    });
                    BindChildButtonClick(blockObj.transform, "BlockButton", delegate
                    {
                        CameraHelper.FocusBlock(capturedRep);
                    });

                    HideButtonRefs hideBtn = FindHideButton(blockObj.transform);
                    if (hideBtn.Button != null)
                    {
                        Navigation nav = new Navigation();
                        nav.mode = Navigation.Mode.None;
                        hideBtn.Button.navigation = nav;

                        List<BlockBehaviour> capturedEntry = entry;
                        hideBtn.Button.onClick.AddListener(delegate
                        {
                            bool nextHide = !BlockVisibilityHelper.IsEntryHidden(capturedEntry);
                            BlockVisibilityHelper.SetEntryHidden(capturedEntry, nextHide);
                        });
                    }
                    ApplyHideIcons(hideBtn, BlockVisibilityHelper.IsEntryHidden(entry));

                    BlockRowView blockView = new BlockRowView();
                    blockView.BackgroundImage = bgImage;
                    blockView.NormalColor = normalColor;
                    blockView.LabelText = labelText;
                    blockView.NormalTextColor = normalTextColor;
                    blockView.HideButton = hideBtn;
                    blockView.Group = entry;
                    blockRowViews.Add(blockView);

                    activeRows.Add(blockObj);
                }
            }

            float minHeight = ElementTemplates.GetMinContentHeight(viewportRect, scrollViewRect);
            float neededHeight = cursorY + BOTTOM_PADDING;
            float finalHeight = (neededHeight > minHeight) ? neededHeight : minHeight;
            contentRect.sizeDelta = new Vector2(contentRect.sizeDelta.x, finalHeight);

            if (scrollBackdrop != null)
            {
                scrollBackdrop.transform.SetAsFirstSibling();
            }

            UpdateRowVisuals();
        }

        private static void UpdateRowVisuals()
        {
            if (folderRowViews.Count == 0 && blockRowViews.Count == 0) return;

            HashSet<BlockBehaviour> selectedSet = BlockSelectionHelper.BuildSelectedSet();

            for (int i = 0; i < blockRowViews.Count; i++)
            {
                BlockRowView view = blockRowViews[i];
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

            for (int i = 0; i < folderRowViews.Count; i++)
            {
                FolderRowView view = folderRowViews[i];
                if (view == null || view.DescendantEntries == null) continue;

                int totalReps = 0;
                int visibleReps = 0;
                int hiddenReps = 0;
                int selectedReps = 0;

                for (int j = 0; j < view.DescendantEntries.Count; j++)
                {
                    List<BlockBehaviour> entry = view.DescendantEntries[j];
                    if (entry == null || entry.Count == 0 || entry[0] == null)
                    {
                        forceRebuild = true;
                        return;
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
                bool isExplicitSelected = BlockSelectionHelper.IsFolderSelected(view.FolderId);

                if (view.BackgroundImage != null)
                {
                    Color targetColor;
                    if (isExplicitSelected || (visibleReps > 0 && selectedReps == visibleReps))
                    {
                        targetColor = BlockSelectionHelper.SelectedRowColor;
                    }
                    else if (selectedReps > 0)
                    {
                        targetColor = Color.Lerp(view.NormalColor, BlockSelectionHelper.SelectedRowColor, PARTIAL_SELECT_BLEND);
                    }
                    else
                    {
                        targetColor = view.NormalColor;
                    }

                    if (view.BackgroundImage.color != targetColor)
                    {
                        view.BackgroundImage.color = targetColor;
                    }
                }

                if (view.LabelText != null)
                {
                    Color targetTextColor = allHidden
                        ? MakeDimmedColor(view.NormalTextColor)
                        : view.NormalTextColor;
                    if (view.LabelText.color != targetTextColor)
                    {
                        view.LabelText.color = targetTextColor;
                    }
                }

                ApplyHideIcons(view.HideButton, allHidden);
            }
        }

        private static bool AreAllEntriesHidden(List<List<BlockBehaviour>> entries)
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
                if (activeRows[i] != null)
                {
                    activeRows[i].SetActive(false);
                    UnityEngine.Object.Destroy(activeRows[i]);
                }
            }
            activeRows.Clear();
            folderRowViews.Clear();
            blockRowViews.Clear();
            selectableRows.Clear();
        }
    }
}