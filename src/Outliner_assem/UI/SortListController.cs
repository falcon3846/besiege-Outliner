using System;
using System.Collections.Generic;
using System.Globalization;
using Modding;
using UnityEngine;
using UnityEngine.UI;

namespace OutlinerSpace
{
    public enum SortMode
    {
        Placement = 0,
        BlockId = 1,
        Name = 2,
        Category = 3,
        Skin = 4,
        Keybind = 5,
        Visibility = 6,
        PositionX = 7,
        PositionY = 8,
        PositionZ = 9
    }

    public static class SortListController
    {
        private const string SORT_TAB_PATH = "MainPanel/SortTab";
        private const string SORT_DROPDOWN_PATH = "MainPanel/SortTab/SortDropDown";
        private const string SORT_SCROLL_PATH = "MainPanel/SortTab/ScrollView";
        private const string VIEWPORT_REL_PATH = "Viewport";
        private const string CONTENT_REL_PATH = "Viewport/Content";
        private const float BOTTOM_PADDING = 6f;
        private const float MEMBER_INDENT_X = 16f;
        private const float PARTIAL_SELECT_BLEND = 0.45f;
        private const float POSITION_ROUND_STEP = 0.1f;
        private const float DYNAMIC_CHECK_INTERVAL = 0.25f;

        private class LogicalItem
        {
            public int PlacementIndex;
            public List<BlockBehaviour> Blocks;
            public BlockBehaviour Rep;
            public string BucketKey;
            public string BucketLabel;
            public int SortGroupOrder;
            public int SortIntValue;
            public float SortFloatValue;
            public string SortTextValue;
        }

        private class SortBucket
        {
            public string BucketKey;
            public string DisplayName;
            public int SortGroupOrder;
            public int SortIntValue;
            public float SortFloatValue;
            public string SortTextValue;
            public List<LogicalItem> Items = new List<LogicalItem>();
        }

        private class HeaderRowView
        {
            public string BucketKey;
            public Image BackgroundImage;
            public Color NormalColor;
            public Text LabelText;
            public Color NormalTextColor;
            public HideButtonRefs HideButton;
            public List<List<BlockBehaviour>> MemberEntries;
        }

        private class MemberRowView
        {
            public Image BackgroundImage;
            public Color NormalColor;
            public Text LabelText;
            public Color NormalTextColor;
            public HideButtonRefs HideButton;
            public List<BlockBehaviour> Group;
        }

        private static GameObject boundProjectObject;
        private static Dropdown sortDropdown;
        private static RectTransform scrollViewRect;
        private static RectTransform viewportRect;
        private static RectTransform contentRect;
        private static GameObject scrollBackdrop;

        private static readonly List<GameObject> activeRows = new List<GameObject>();
        private static readonly List<HeaderRowView> headerRowViews = new List<HeaderRowView>();
        private static readonly List<MemberRowView> memberRowViews = new List<MemberRowView>();
        private static readonly List<SortSelectableRow> selectableRows = new List<SortSelectableRow>();

        // モード＋バケットごとの開閉状態を保持
        private static readonly Dictionary<string, bool> expandedStates = new Dictionary<string, bool>();

        private static SortMode currentMode = SortMode.Placement;
        private static int lastStructureSignature = 0;
        private static int lastVisibilityVersion = -1;
        private static int lastDynamicSignature = 0;
        private static SortMode lastBuiltMode = SortMode.Placement;
        private static float nextDynamicCheckTime = 0f;
        private static bool forceRebuild = true;

        public static void BindUI(Transform projectRoot)
        {
            if (projectRoot == null)
            {
                ClearUI();
                return;
            }

            if (boundProjectObject == projectRoot.gameObject)
            {
                forceRebuild = true;
                RefreshIfNeeded();
                return;
            }

            ClearUI();
            boundProjectObject = projectRoot.gameObject;

            Transform sortTabT = projectRoot.Find(SORT_TAB_PATH);
            if (sortTabT == null)
            {
                sortTabT = UIController.FindChildIgnoreCase(projectRoot, "SortTab");
            }

            Transform ddTransform = projectRoot.Find(SORT_DROPDOWN_PATH);
            if (ddTransform == null && sortTabT != null)
            {
                ddTransform = UIController.FindChildIgnoreCase(sortTabT, "SortDropDown");
            }
            if (ddTransform != null)
            {
                sortDropdown = ddTransform.GetComponent<Dropdown>();
                if (sortDropdown != null)
                {
                    Navigation nav = new Navigation();
                    nav.mode = Navigation.Mode.None;
                    sortDropdown.navigation = nav;
                    sortDropdown.onValueChanged.AddListener(OnSortDropdownChanged);
                    currentMode = ReadSelectedSortMode();
                }
                else
                {
                    ModConsole.Log("Outliner : '" + SORT_DROPDOWN_PATH + "' に Dropdown コンポーネントがありません。");
                }
            }
            else
            {
                ModConsole.Log("Outliner : '" + SORT_DROPDOWN_PATH + "' が見つかりません。");
            }

            Transform svTransform = projectRoot.Find(SORT_SCROLL_PATH);
            if (svTransform == null && sortTabT != null)
            {
                svTransform = UIController.FindChildIgnoreCase(sortTabT, "ScrollView");
            }
            if (svTransform == null)
            {
                ModConsole.Log("Outliner : '" + SORT_SCROLL_PATH + "' が見つかりません。");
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
                ModConsole.Log("Outliner : SortTab 内に 'Viewport/Content' が見つかりません。");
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
            boundProjectObject = null;
            sortDropdown = null;
            scrollViewRect = null;
            viewportRect = null;
            contentRect = null;
            lastStructureSignature = 0;
            lastVisibilityVersion = -1;
            lastDynamicSignature = 0;
            nextDynamicCheckTime = 0f;
            forceRebuild = true;
        }

        public static void RequestRebuild()
        {
            forceRebuild = true;
        }

        public static void Tick()
        {
            if (contentRect == null || !ElementTemplates.HasBlockTemplate || !ElementTemplates.HasFileTemplate)
            {
                return;
            }
            if (!Mod.CanUseMod()) return;

            FixOpenDropdownListDirection(sortDropdown);
            RefreshIfNeeded();
            UpdateRowVisuals();
        }

        private static void FixOpenDropdownListDirection(Dropdown dd)
        {
            if (dd == null) return;

            Transform listT = dd.transform.Find("Dropdown List");
            if (listT == null) return;

            ForceRectTransformDown(listT as RectTransform);
        }

        private static void ForceRectTransformDown(RectTransform rt)
        {
            if (rt == null) return;

            bool needFlip = (rt.anchorMin.y > 0.5f || rt.anchorMax.y > 0.5f || rt.pivot.y < 0.5f);
            if (!needFlip) return;

            rt.anchorMin = new Vector2(rt.anchorMin.x, 0f);
            rt.anchorMax = new Vector2(rt.anchorMax.x, 0f);
            rt.pivot = new Vector2(rt.pivot.x, 1f);
            rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, -2f); // 0f にするとボタン下端に密着
        }

        private static void OnSortDropdownChanged(int newIndex)
        {
            currentMode = ReadSelectedSortMode();
            BlockSelectionHelper.ClearSortSelection();
            forceRebuild = true;
            nextDynamicCheckTime = 0f;
        }

        private static SortMode ReadSelectedSortMode()
        {
            if (sortDropdown == null) return SortMode.Placement;

            int idx = sortDropdown.value;
            if (sortDropdown.options != null && idx >= 0 && idx < sortDropdown.options.Count)
            {
                string raw = (sortDropdown.options[idx].text != null)
                    ? sortDropdown.options[idx].text.Trim().ToLowerInvariant()
                    : "";

                if (raw == "placement" || raw == "placement order") return SortMode.Placement;
                if (raw == "block id" || raw == "blockid" || raw == "id") return SortMode.BlockId;
                if (raw == "name" || raw == "block name") return SortMode.Name;
                if (raw == "category") return SortMode.Category;
                if (raw == "skin") return SortMode.Skin;
                if (raw == "keybind" || raw == "key") return SortMode.Keybind;
                if (raw == "visibility") return SortMode.Visibility;
                if (raw == "position x" || raw == "pos x") return SortMode.PositionX;
                if (raw == "position y" || raw == "pos y") return SortMode.PositionY;
                if (raw == "position z" || raw == "pos z") return SortMode.PositionZ;
            }

            if (idx >= 0 && idx <= (int)SortMode.PositionZ)
            {
                return (SortMode)idx;
            }
            return SortMode.Placement;
        }

        private static void RefreshIfNeeded()
        {
            Machine machine = Machine.Active();
            if (machine == null || machine.BuildingBlocks == null) return;

            List<BlockBehaviour> blocks = machine.BuildingBlocks;
            currentMode = ReadSelectedSortMode();

            int structureSig = ListController.ComputeStructureSignature(blocks);
            int visVer = BlockVisibilityHelper.VisibilityVersion;

            bool needRebuild = forceRebuild ||
                               structureSig != lastStructureSignature ||
                               visVer != lastVisibilityVersion ||
                               currentMode != lastBuiltMode;

            bool isDynamicMode = (currentMode == SortMode.Skin ||
                                  currentMode == SortMode.Keybind ||
                                  currentMode == SortMode.PositionX ||
                                  currentMode == SortMode.PositionY ||
                                  currentMode == SortMode.PositionZ);

            List<LogicalItem> items = null;
            int dynamicSig = lastDynamicSignature;

            if (!needRebuild && isDynamicMode && Time.unscaledTime >= nextDynamicCheckTime)
            {
                nextDynamicCheckTime = Time.unscaledTime + DYNAMIC_CHECK_INTERVAL;
                items = BuildClassifiedItems(machine, currentMode);
                dynamicSig = ComputeDynamicSignature(items);
                if (dynamicSig != lastDynamicSignature)
                {
                    needRebuild = true;
                }
            }

            if (!needRebuild) return;

            if (items == null)
            {
                items = BuildClassifiedItems(machine, currentMode);
                dynamicSig = ComputeDynamicSignature(items);
            }

            lastStructureSignature = structureSig;
            lastVisibilityVersion = visVer;
            lastDynamicSignature = dynamicSig;
            lastBuiltMode = currentMode;
            nextDynamicCheckTime = Time.unscaledTime + DYNAMIC_CHECK_INTERVAL;
            forceRebuild = false;

            RebuildSortList(items, currentMode);
        }

        private static void RebuildSortList(List<LogicalItem> items, SortMode mode)
        {
            DestroyActiveRows();

            RowMetrics fileMetrics = ElementTemplates.FileMetrics;
            RowMetrics blockMetrics = ElementTemplates.BlockMetrics;
            float spacing = ElementTemplates.RowSpacing;
            float cursorY = ElementTemplates.TopPadding;

            if (mode == SortMode.Placement)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    cursorY = AppendBlockRow(items[i], 0f, "SortRow_" + (i + 1), "__placement__", blockMetrics, spacing, cursorY);
                }
            }
            else
            {
                List<SortBucket> buckets = GroupIntoBuckets(items, mode);

                for (int i = 0; i < buckets.Count; i++)
                {
                    SortBucket bucket = buckets[i];
                    if (bucket == null || bucket.Items.Count == 0) continue;

                    // 1 個だけの項目はグループ見出しを作らずフラット表示
                    if (bucket.Items.Count == 1)
                    {
                        cursorY = AppendBlockRow(
                            bucket.Items[0],
                            0f,
                            "SortSingleRow_" + (i + 1),
                            "",
                            blockMetrics,
                            spacing,
                            cursorY
                        );
                        continue;
                    }

                    string stateKey = ((int)mode).ToString() + ":" + bucket.BucketKey;
                    bool isExpanded = GetBucketExpanded(stateKey);

                    List<List<BlockBehaviour>> memberEntries = new List<List<BlockBehaviour>>(bucket.Items.Count);
                    for (int j = 0; j < bucket.Items.Count; j++)
                    {
                        memberEntries.Add(bucket.Items[j].Blocks);
                    }

                    GameObject headerRow = ElementTemplates.InstantiateFileRow(
                        contentRect,
                        "SortHeaderRow_" + (i + 1)
                    );
                    if (headerRow == null) continue;

                    DisableDragButton(headerRow.transform);

                    ElementTemplates.ApplyRowRect(
                        headerRow.GetComponent<RectTransform>(),
                        fileMetrics,
                        cursorY,
                        0f
                    );
                    cursorY += fileMetrics.Height + spacing;

                    Text headerText = ElementTemplates.FindRowText(headerRow.transform);
                    Color headerNormalTextColor = Color.black;
                    if (headerText != null)
                    {
                        headerText.text = bucket.DisplayName + " (" + memberEntries.Count + ")";
                        headerNormalTextColor = headerText.color;
                    }

                    Image headerBg = headerRow.GetComponent<Image>();
                    Color headerNormalColor = (headerBg != null) ? headerBg.color : Color.clear;

                    int headerRowIndex = selectableRows.Count;
                    SortSelectableRow headerSelRow = new SortSelectableRow();
                    headerSelRow.IsBucketHeader = true;
                    headerSelRow.BucketKey = stateKey;
                    headerSelRow.MemberEntries = memberEntries;
                    selectableRows.Add(headerSelRow);

                    int capturedHeaderIndex = headerRowIndex;
                    ListController.AttachRowClick(headerRow, headerBg, delegate
                    {
                        BlockSelectionHelper.HandleSortListClick(capturedHeaderIndex, selectableRows);
                    });

                    HideButtonRefs headerHideBtn = ListController.FindHideButton(headerRow.transform);
                    if (headerHideBtn.Button != null)
                    {
                        Navigation nav = new Navigation();
                        nav.mode = Navigation.Mode.None;
                        headerHideBtn.Button.navigation = nav;

                        List<List<BlockBehaviour>> capturedMembers = memberEntries;
                        headerHideBtn.Button.onClick.AddListener(delegate
                        {
                            bool nextHide = !AreAllEntriesHidden(capturedMembers);
                            BlockVisibilityHelper.SetGroupHidden(capturedMembers, nextHide);
                        });
                    }
                    ListController.ApplyHideIcons(headerHideBtn, AreAllEntriesHidden(memberEntries));

                    Transform expandBtnT = ElementTemplates.FindExpandButton(headerRow.transform);
                    if (expandBtnT != null)
                    {
                        RectTransform iconRect = ElementTemplates.FindButtonIconRect(expandBtnT);
                        if (iconRect != null)
                        {
                            float angleZ = isExpanded ? 0f : UIController.COLLAPSED_ICON_ANGLE_Z;
                            iconRect.localEulerAngles = new Vector3(0f, 0f, angleZ);
                        }

                        Button expandBtn = expandBtnT.GetComponent<Button>();
                        if (expandBtn != null)
                        {
                            Navigation nav = new Navigation();
                            nav.mode = Navigation.Mode.None;
                            expandBtn.navigation = nav;

                            string capturedStateKey = stateKey;
                            expandBtn.onClick.AddListener(delegate
                            {
                                bool nextExpanded = !GetBucketExpanded(capturedStateKey);
                                expandedStates[capturedStateKey] = nextExpanded;
                                RequestRebuild();
                            });
                        }
                    }

                    HeaderRowView headerView = new HeaderRowView();
                    headerView.BucketKey = stateKey;
                    headerView.BackgroundImage = headerBg;
                    headerView.NormalColor = headerNormalColor;
                    headerView.LabelText = headerText;
                    headerView.NormalTextColor = headerNormalTextColor;
                    headerView.HideButton = headerHideBtn;
                    headerView.MemberEntries = memberEntries;
                    headerRowViews.Add(headerView);

                    activeRows.Add(headerRow);

                    if (!isExpanded) continue;

                    for (int j = 0; j < bucket.Items.Count; j++)
                    {
                        cursorY = AppendBlockRow(
                            bucket.Items[j],
                            MEMBER_INDENT_X,
                            "SortMemberRow_" + (i + 1) + "_" + (j + 1),
                            stateKey,
                            blockMetrics,
                            spacing,
                            cursorY
                        );
                    }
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

        private static float AppendBlockRow(
            LogicalItem item,
            float indentX,
            string rowName,
            string parentBucketKey,
            RowMetrics metrics,
            float spacing,
            float cursorY)
        {
            if (item == null || item.Blocks == null || item.Blocks.Count == 0 || item.Rep == null)
            {
                return cursorY;
            }

            GameObject blockRow = ElementTemplates.InstantiateBlockRow(contentRect, rowName);
            if (blockRow == null) return cursorY;

            DisableDragButton(blockRow.transform);

            ElementTemplates.ApplyRowRect(
                blockRow.GetComponent<RectTransform>(),
                metrics,
                cursorY,
                indentX
            );
            cursorY += metrics.Height + spacing;

            Text blockText = ElementTemplates.FindRowText(blockRow.transform);
            Color normalTextColor = Color.white;
            if (blockText != null)
            {
                blockText.text = ListController.FormatBlockLabel(item.PlacementIndex, item.Rep, item.Blocks.Count);
                normalTextColor = blockText.color;
            }

            Image blockBg = blockRow.GetComponent<Image>();
            Color normalColor = (blockBg != null) ? blockBg.color : Color.clear;

            int rowIndex = selectableRows.Count;
            SortSelectableRow selRow = new SortSelectableRow();
            selRow.IsBucketHeader = false;
            selRow.BucketKey = parentBucketKey;
            selRow.RepGuid = item.Rep.Guid;
            selRow.Blocks = item.Blocks;
            selectableRows.Add(selRow);

            int capturedRowIndex = rowIndex;
            BlockBehaviour capturedRep = item.Rep;
            ListController.AttachRowClick(blockRow, blockBg, delegate
            {
                BlockSelectionHelper.HandleSortListClick(capturedRowIndex, selectableRows);
            });
            ListController.BindChildButtonClick(blockRow.transform, "BlockButton", delegate
            {
                CameraHelper.FocusBlock(capturedRep);
            });

            HideButtonRefs hideBtn = ListController.FindHideButton(blockRow.transform);
            if (hideBtn.Button != null)
            {
                Navigation nav = new Navigation();
                nav.mode = Navigation.Mode.None;
                hideBtn.Button.navigation = nav;

                List<BlockBehaviour> capturedEntry = item.Blocks;
                hideBtn.Button.onClick.AddListener(delegate
                {
                    bool nextHide = !BlockVisibilityHelper.IsEntryHidden(capturedEntry);
                    BlockVisibilityHelper.SetEntryHidden(capturedEntry, nextHide);
                });
            }
            ListController.ApplyHideIcons(hideBtn, BlockVisibilityHelper.IsEntryHidden(item.Blocks));

            MemberRowView memberView = new MemberRowView();
            memberView.BackgroundImage = blockBg;
            memberView.NormalColor = normalColor;
            memberView.LabelText = blockText;
            memberView.NormalTextColor = normalTextColor;
            memberView.HideButton = hideBtn;
            memberView.Group = item.Blocks;
            memberRowViews.Add(memberView);

            activeRows.Add(blockRow);
            return cursorY;
        }

        private static void UpdateRowVisuals()
        {
            if (headerRowViews.Count == 0 && memberRowViews.Count == 0) return;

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
                        ? ListController.MakeDimmedColor(view.NormalTextColor)
                        : view.NormalTextColor;
                    if (view.LabelText.color != targetTextColor)
                    {
                        view.LabelText.color = targetTextColor;
                    }
                }

                ListController.ApplyHideIcons(view.HideButton, isHidden);
            }

            for (int i = 0; i < headerRowViews.Count; i++)
            {
                HeaderRowView view = headerRowViews[i];
                if (view == null || view.MemberEntries == null) continue;

                int totalReps = 0;
                int visibleReps = 0;
                int hiddenReps = 0;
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
                bool isExplicitSelected = BlockSelectionHelper.IsSortBucketSelected(view.BucketKey);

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
                        ? ListController.MakeDimmedColor(view.NormalTextColor)
                        : view.NormalTextColor;
                    if (view.LabelText.color != targetTextColor)
                    {
                        view.LabelText.color = targetTextColor;
                    }
                }

                ListController.ApplyHideIcons(view.HideButton, allHidden);
            }
        }

        // ------------------------------------------------------------------
        // 分類・バケット構築・比較
        // ------------------------------------------------------------------

        private static List<LogicalItem> BuildClassifiedItems(Machine machine, SortMode mode)
        {
            List<LogicalItem> items = new List<LogicalItem>();
            if (machine == null || machine.BuildingBlocks == null) return items;

            List<List<BlockBehaviour>> logicalEntries = BlockSelectionHelper.BuildLogicalEntries(machine.BuildingBlocks);
            Transform machineRoot = machine.BuildingMachine;

            for (int i = 0; i < logicalEntries.Count; i++)
            {
                List<BlockBehaviour> entry = logicalEntries[i];
                if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                BlockBehaviour rep = entry[0];
                LogicalItem item = new LogicalItem();
                item.PlacementIndex = i + 1;
                item.Blocks = entry;
                item.Rep = rep;

                ClassifyItem(item, machineRoot, mode);
                items.Add(item);
            }

            return items;
        }

        private static void ClassifyItem(LogicalItem item, Transform machineRoot, SortMode mode)
        {
            BlockBehaviour rep = item.Rep;
            string cleanName = GetCleanBlockName(rep);

            switch (mode)
            {
                case SortMode.Placement:
                    item.BucketKey = item.PlacementIndex.ToString();
                    item.BucketLabel = cleanName;
                    item.SortGroupOrder = 0;
                    item.SortIntValue = item.PlacementIndex;
                    item.SortTextValue = "";
                    break;

                case SortMode.BlockId:
                    item.BucketKey = "id_" + rep.BlockID;
                    item.BucketLabel = "id " + rep.BlockID + ": " + cleanName;
                    item.SortGroupOrder = 0;
                    item.SortIntValue = rep.BlockID;
                    item.SortTextValue = cleanName;
                    break;

                case SortMode.Name:
                    item.BucketKey = "name_" + cleanName.ToLowerInvariant();
                    item.BucketLabel = cleanName;
                    item.SortGroupOrder = 0;
                    item.SortTextValue = cleanName;
                    break;

                case SortMode.Category:
                    string catLabel;
                    int catOrder;
                    GetCategoryBucketInfo(rep, cleanName, out catLabel, out catOrder);
                    item.BucketKey = "cat_" + catLabel;
                    item.BucketLabel = catLabel;
                    item.SortGroupOrder = catOrder;
                    item.SortTextValue = catLabel;
                    break;

                case SortMode.Skin:
                    string skinKey;
                    string skinLabel;
                    int skinOrder;
                    GetSkinBucketInfo(rep, out skinKey, out skinLabel, out skinOrder);
                    item.BucketKey = skinKey;
                    item.BucketLabel = skinLabel;
                    item.SortGroupOrder = skinOrder;
                    item.SortTextValue = skinLabel;
                    break;

                case SortMode.Keybind:
                    string kbKey;
                    string kbLabel;
                    int kbOrder;
                    GetKeybindBucketInfo(rep, out kbKey, out kbLabel, out kbOrder);
                    item.BucketKey = kbKey;
                    item.BucketLabel = kbLabel;
                    item.SortGroupOrder = kbOrder;
                    item.SortTextValue = kbLabel;
                    break;

                case SortMode.Visibility:
                    bool hidden = BlockVisibilityHelper.IsHidden(rep);
                    item.BucketKey = hidden ? "hidden" : "visible";
                    item.BucketLabel = hidden ? "hidden" : "visible";
                    item.SortGroupOrder = hidden ? 1 : 0;
                    item.SortTextValue = item.BucketLabel;
                    break;

                case SortMode.PositionX:
                    AssignPositionBucket(item, machineRoot, 0);
                    break;

                case SortMode.PositionY:
                    AssignPositionBucket(item, machineRoot, 1);
                    break;

                case SortMode.PositionZ:
                    AssignPositionBucket(item, machineRoot, 2);
                    break;
            }
        }

        private static void AssignPositionBucket(LogicalItem item, Transform machineRoot, int axis)
        {
            Vector3 worldPos = item.Rep.transform.position;
            Vector3 localPos = (machineRoot != null) ? machineRoot.InverseTransformPoint(worldPos) : worldPos;

            float raw = (axis == 0) ? localPos.x : ((axis == 1) ? localPos.y : localPos.z);
            float rounded = Mathf.Round(raw / POSITION_ROUND_STEP) * POSITION_ROUND_STEP;
            if (Mathf.Abs(rounded) < 0.0001f) rounded = 0f;

            string axisPrefix = (axis == 0) ? "x" : ((axis == 1) ? "y" : "z");
            string valueText = rounded.ToString("0.0", CultureInfo.InvariantCulture);

            item.BucketKey = axisPrefix + "_" + valueText;
            item.BucketLabel = axisPrefix + ": " + valueText;
            item.SortGroupOrder = 0;
            item.SortFloatValue = rounded;
            item.SortTextValue = valueText;
        }

        private static List<SortBucket> GroupIntoBuckets(List<LogicalItem> items, SortMode mode)
        {
            List<SortBucket> buckets = new List<SortBucket>();
            Dictionary<string, SortBucket> map = new Dictionary<string, SortBucket>();

            for (int i = 0; i < items.Count; i++)
            {
                LogicalItem item = items[i];
                SortBucket bucket;
                if (!map.TryGetValue(item.BucketKey, out bucket))
                {
                    bucket = new SortBucket();
                    bucket.BucketKey = item.BucketKey;
                    bucket.DisplayName = item.BucketLabel;
                    bucket.SortGroupOrder = item.SortGroupOrder;
                    bucket.SortIntValue = item.SortIntValue;
                    bucket.SortFloatValue = item.SortFloatValue;
                    bucket.SortTextValue = item.SortTextValue;
                    map.Add(item.BucketKey, bucket);
                    buckets.Add(bucket);
                }
                bucket.Items.Add(item);
            }

            // 安定挿入ソート
            for (int i = 1; i < buckets.Count; i++)
            {
                SortBucket key = buckets[i];
                int j = i - 1;
                while (j >= 0 && CompareBuckets(buckets[j], key, mode) > 0)
                {
                    buckets[j + 1] = buckets[j];
                    j--;
                }
                buckets[j + 1] = key;
            }

            return buckets;
        }

        private static int CompareBuckets(SortBucket a, SortBucket b, SortMode mode)
        {
            int c = a.SortGroupOrder.CompareTo(b.SortGroupOrder);
            if (c != 0) return c;

            if (mode == SortMode.BlockId || mode == SortMode.Placement)
            {
                c = a.SortIntValue.CompareTo(b.SortIntValue);
                if (c != 0) return c;
            }
            else if (mode == SortMode.PositionX || mode == SortMode.PositionY || mode == SortMode.PositionZ)
            {
                c = a.SortFloatValue.CompareTo(b.SortFloatValue);
                if (c != 0) return c;
            }

            return string.Compare(a.SortTextValue, b.SortTextValue, StringComparison.OrdinalIgnoreCase);
        }

        private static void GetCategoryBucketInfo(
            BlockBehaviour rep,
            string cleanName,
            out string label,
            out int sortOrder)
        {
            if (rep != null && rep.Prefab != null)
            {
                BlockType type = rep.Prefab.Type;
                if (type == BlockType.Pin ||
                    type == BlockType.Brace ||
                    type == BlockType.BuildNode ||
                    type == BlockType.BuildEdge ||
                    type == BlockType.BuildSurface)
                {
                    label = "basic";
                    sortOrder = 0;
                    return;
                }
                if (type == BlockType.Sensor)
                {
                    label = "automation";
                    sortOrder = 5;
                    return;
                }
                if (type == BlockType.Booster)
                {
                    label = "flight";
                    sortOrder = 4;
                    return;
                }
            }

            string lower = (cleanName != null) ? cleanName.ToLowerInvariant() : "";

            // 文字列一致の誤判定を避けるため watercannon や woodenpanel などを先に評価
            if (lower.Contains("watercannon") || lower.Contains("rudder") ||
                lower.Contains("harpoon") || lower.Contains("float") ||
                lower.Contains("buoy") || lower.Contains("anchor") ||
                lower.Contains("sail") || lower.Contains("oar"))
            {
                label = "water";
                sortOrder = 7;
                return;
            }

            if (lower.Contains("woodenpanel") || lower.Contains("metalplate") ||
                lower.Contains("armor") || lower.Contains("armour") ||
                lower.Contains("plow") || lower.Contains("halfpipe") ||
                lower.Contains("shield"))
            {
                label = "armour";
                sortOrder = 6;
                return;
            }

            if (lower.Contains("sensor") || lower.Contains("timer") ||
                lower.Contains("logic") || lower.Contains("altimeter") ||
                lower.Contains("speedometer") || lower.Contains("anglometer") ||
                lower.Contains("gate"))
            {
                label = "automation";
                sortOrder = 5;
                return;
            }

            if (lower.Contains("flying") || lower.Contains("propeller") ||
                lower.Contains("wing") || lower.Contains("balloon") ||
                lower.Contains("flap") || lower.Contains("booster"))
            {
                label = "flight";
                sortOrder = 4;
                return;
            }

            if (lower.Contains("cannon") || lower.Contains("shrapnel") ||
                lower.Contains("crossbow") || lower.Contains("flamethrower") ||
                lower.Contains("bomb") || lower.Contains("grenade") ||
                lower.Contains("spike") || lower.Contains("saw") ||
                lower.Contains("blade") || lower.Contains("boulder") ||
                lower.Contains("torch") || lower.Contains("rocket") ||
                lower.Contains("firework") || lower.Contains("drill"))
            {
                label = "weaponry";
                sortOrder = 3;
                return;
            }

            if (lower.Contains("wheel") || lower.Contains("cog") ||
                lower.Contains("steering") || lower.Contains("track"))
            {
                label = "locomotion";
                sortOrder = 1;
                return;
            }

            if (lower.Contains("swivel") || lower.Contains("hinge") ||
                lower.Contains("spinning") || lower.Contains("piston") ||
                lower.Contains("suspension") || lower.Contains("spring") ||
                lower.Contains("winch") || lower.Contains("rope") ||
                lower.Contains("decoupler") || lower.Contains("grabber") ||
                lower.Contains("slider"))
            {
                label = "mechanical";
                sortOrder = 2;
                return;
            }

            if (lower.Contains("starting") || lower.Contains("wooden") ||
                lower.Contains("log") || lower.Contains("ballast") ||
                lower.Contains("brace") || lower.Contains("pin") ||
                lower.Contains("buildsurface") || lower.Contains("buildnode") ||
                lower.Contains("buildedge"))
            {
                label = "basic";
                sortOrder = 0;
                return;
            }

            label = "other";
            sortOrder = 8;
        }

        private static void GetSkinBucketInfo(
            BlockBehaviour rep,
            out string bucketKey,
            out string displayName,
            out int sortOrder)
        {
            if (rep == null || rep.VisualController == null || rep.VisualController.selectedSkin == null)
            {
                bucketKey = "skin_default";
                displayName = "default";
                sortOrder = 0;
                return;
            }

            BlockSkinLoader.SkinPack.Skin skin = rep.VisualController.selectedSkin;
            if (skin.pack == null || skin.pack.isDefault)
            {
                bucketKey = "skin_default";
                displayName = "default";
                sortOrder = 0;
                return;
            }

            string packName = !string.IsNullOrEmpty(skin.pack.name) ? skin.pack.name.Trim() : "";
            string packId = !string.IsNullOrEmpty(skin.pack.id) ? skin.pack.id.Trim() : "";

            if (!string.IsNullOrEmpty(packName))
            {
                displayName = packName;
            }
            else if (!string.IsNullOrEmpty(packId))
            {
                displayName = packId;
            }
            else
            {
                bucketKey = "skin_default";
                displayName = "default";
                sortOrder = 0;
                return;
            }

            string keySource = !string.IsNullOrEmpty(packId) ? packId : displayName;
            bucketKey = "skin_" + keySource.ToLowerInvariant();
            sortOrder = 1;
        }

        private static void GetKeybindBucketInfo(
            BlockBehaviour rep,
            out string bucketKey,
            out string displayName,
            out int sortOrder)
        {
            List<string> keys = new List<string>();
            if (rep != null && rep.MapperTypes != null)
            {
                for (int i = 0; i < rep.MapperTypes.Count; i++)
                {
                    MKey mkey = rep.MapperTypes[i] as MKey;
                    if (mkey == null) continue;

                    for (int k = 0; k < mkey.KeysCount; k++)
                    {
                        KeyCode code = mkey.GetKey(k);
                        if (code == KeyCode.None) continue;

                        string label = FormatKeyCode(code);
                        if (!string.IsNullOrEmpty(label) && !keys.Contains(label))
                        {
                            keys.Add(label);
                        }
                    }
                }
            }

            if (keys.Count == 0)
            {
                bucketKey = "kb_none";
                displayName = "no key";
                sortOrder = 1;
                return;
            }

            keys.Sort(StringComparer.OrdinalIgnoreCase);
            displayName = string.Join(" / ", keys.ToArray());
            bucketKey = "kb_" + displayName.ToLowerInvariant();
            sortOrder = 0;
        }

        private static string FormatKeyCode(KeyCode code)
        {
            string raw = code.ToString();
            if (raw.StartsWith("Alpha") && raw.Length == 6)
            {
                return raw.Substring(5);
            }
            if (raw.StartsWith("Keypad"))
            {
                return "Num" + raw.Substring(6);
            }
            if (raw == "LeftArrow") return "Left";
            if (raw == "RightArrow") return "Right";
            if (raw == "UpArrow") return "Up";
            if (raw == "DownArrow") return "Down";
            if (raw == "LeftControl") return "LCtrl";
            if (raw == "RightControl") return "RCtrl";
            if (raw == "LeftShift") return "LShift";
            if (raw == "RightShift") return "RShift";
            if (raw == "LeftAlt") return "LAlt";
            if (raw == "RightAlt") return "RAlt";
            return raw;
        }

        private static string GetCleanBlockName(BlockBehaviour rep)
        {
            string rawName = (rep != null && !string.IsNullOrEmpty(rep.name))
                ? rep.name
                : ("Block " + (rep != null ? rep.BlockID : -1));
            return rawName.Replace("(Clone)", "").Trim();
        }

        private static int ComputeDynamicSignature(List<LogicalItem> items)
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + items.Count;
                for (int i = 0; i < items.Count; i++)
                {
                    LogicalItem item = items[i];
                    hash = hash * 31 + (item.BucketKey != null ? item.BucketKey.GetHashCode() : 0);
                }
                return hash;
            }
        }

        private static bool GetBucketExpanded(string stateKey)
        {
            bool expanded;
            if (expandedStates.TryGetValue(stateKey, out expanded))
            {
                return expanded;
            }
            return true;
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
            headerRowViews.Clear();
            memberRowViews.Clear();
            selectableRows.Clear();
        }
    }
}