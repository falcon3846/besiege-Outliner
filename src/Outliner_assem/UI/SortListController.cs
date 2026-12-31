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

    public enum FilterMode
    {
        None = 0,
        Category = 1,
        Name = 2,
        Skin = 3,
        Keybind = 4,
        Visibility = 5,
        Group = 6,
        Folder = 7
    }

    public static class SortListController
    {
        private const string SORT_TAB_PATH = "MainPanel/SortTab";
        private const string SORT_DROPDOWN_PATH = "MainPanel/SortTab/SortDropDown";
        private const string FILTER_DROPDOWN_PATH = "MainPanel/SortTab/FilterDropdown";
        private const string SUB_FILTER_DROPDOWN_PATH = "MainPanel/SortTab/SubFilterDropDown";
        private const string SORT_SCROLL_PATH = "MainPanel/SortTab/ScrollView";
        private const string VIEWPORT_REL_PATH = "Viewport";
        private const string CONTENT_REL_PATH = "Viewport/Content";

        private const string BLOCK_BUTTONS_PATH = "HUD/BottomBar/Align (Bottom Left)/BLOCK BUTTONS";
        private const string BLOCK_BUTTONS_FALLBACK_PATH = "BottomBar/Align (Bottom Left)/BLOCK BUTTONS";
        private const float CATEGORY_RETRY_INTERVAL = 0.5f;
        private const int OTHER_CATEGORY_ORDER = 999;

        private const string ROOT_FILTER_KEY = "__root__";
        private const string PLACEHOLDER_OPTION_TEXT = "-";
        private const float BOTTOM_PADDING = 6f;
        private const float MEMBER_INDENT_X = 16f;
        private const float PARTIAL_SELECT_BLEND = 0.45f;
        private const float POSITION_ROUND_STEP = 0.1f;
        private const float DYNAMIC_CHECK_INTERVAL = 0.25f;

        private class CategoryCacheEntry
        {
            public string Label;
            public int SortOrder;
        }

        private class LogicalItem
        {
            public int PlacementIndex;
            public List<BlockBehaviour> Blocks;
            public BlockBehaviour Rep;
            public Guid RepGuid;
            public string CleanName;
            public bool IsHidden;

            // ソート用
            public string BucketKey;
            public string BucketLabel;
            public int SortGroupOrder;
            public int SortIntValue;
            public float SortFloatValue;
            public string SortTextValue;

            // 分類・フィルター用
            public List<CategoryCacheEntry> Categories;
            public string SkinKey;
            public string SkinLabel;
            public int SkinOrder;
            public List<string> SingleKeyLabels;
            public List<string> SingleKeyFilterKeys;
            public List<string> GroupIds;
            public bool IsInRootFolder;
            public HashSet<string> AncestorFolderIds;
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

        private class SubFilterOption
        {
            public string Key;
            public string Label;
            public int SortOrder;
            public int Count;
        }

        private class FolderTreeEntry
        {
            public string Id;
            public string DisplayPath;
            public HashSet<Guid> DescendantGuids = new HashSet<Guid>();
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
        private static Dropdown filterDropdown;
        private static Dropdown subFilterDropdown;
        private static RectTransform scrollViewRect;
        private static RectTransform viewportRect;
        private static RectTransform contentRect;
        private static GameObject scrollBackdrop;

        private static readonly List<GameObject> activeRows = new List<GameObject>();
        private static readonly List<HeaderRowView> headerRowViews = new List<HeaderRowView>();
        private static readonly List<MemberRowView> memberRowViews = new List<MemberRowView>();
        private static readonly List<SortSelectableRow> selectableRows = new List<SortSelectableRow>();

        private static readonly Dictionary<string, bool> expandedStates = new Dictionary<string, bool>();
        private static readonly List<SubFilterOption> currentSubFilterOptions = new List<SubFilterOption>();

        // ゲーム本体のパレットから構築したカテゴリキャッシュ（複数カテゴリ所属対応）
        private static readonly Dictionary<int, List<CategoryCacheEntry>> categoryByBlockId =
            new Dictionary<int, List<CategoryCacheEntry>>();
        private static readonly Dictionary<string, int> categoryOrderByName = new Dictionary<string, int>();
        private static bool categoryCacheLoaded = false;
        private static bool loggedMissingBlockButtons = false;
        private static float nextCategoryRetryTime = 0f;

        private static SortMode currentMode = SortMode.Placement;
        private static FilterMode currentFilterMode = FilterMode.None;
        private static string selectedSubFilterKey = "";

        private static bool suppressDropdownEvents = false;
        private static bool subFilterPlaceholderSet = false;
        private static int lastSubOptionsSignature = 0;

        private static int lastStructureSignature = 0;
        private static int lastVisibilityVersion = -1;
        private static int lastDataVersion = -1;
        private static int lastDynamicSignature = 0;
        private static SortMode lastBuiltMode = SortMode.Placement;
        private static FilterMode lastBuiltFilterMode = FilterMode.None;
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

            sortDropdown = BindDropdown(
                projectRoot,
                sortTabT,
                SORT_DROPDOWN_PATH,
                "SortDropDown",
                OnSortDropdownChanged
            );
            filterDropdown = BindDropdown(
                projectRoot,
                sortTabT,
                FILTER_DROPDOWN_PATH,
                "FilterDropdown",
                OnFilterDropdownChanged
            );
            subFilterDropdown = BindDropdown(
                projectRoot,
                sortTabT,
                SUB_FILTER_DROPDOWN_PATH,
                "SubFilterDropDown",
                OnSubFilterDropdownChanged
            );

            currentMode = ReadSelectedSortMode();
            currentFilterMode = ReadSelectedFilterMode();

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
            filterDropdown = null;
            subFilterDropdown = null;
            scrollViewRect = null;
            viewportRect = null;
            contentRect = null;
            currentSubFilterOptions.Clear();
            categoryByBlockId.Clear();
            categoryOrderByName.Clear();
            categoryCacheLoaded = false;
            loggedMissingBlockButtons = false;
            nextCategoryRetryTime = 0f;
            subFilterPlaceholderSet = false;
            lastSubOptionsSignature = 0;
            lastStructureSignature = 0;
            lastVisibilityVersion = -1;
            lastDataVersion = -1;
            lastDynamicSignature = 0;
            lastBuiltFilterMode = FilterMode.None;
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
            FixOpenDropdownListDirection(filterDropdown);
            FixOpenDropdownListDirection(subFilterDropdown);

            RefreshIfNeeded();
            UpdateRowVisuals();
        }

        private static Dropdown BindDropdown(
            Transform projectRoot,
            Transform sortTabT,
            string fullPath,
            string fallbackName,
            UnityEngine.Events.UnityAction<int> onChanged)
        {
            Transform ddTransform = projectRoot.Find(fullPath);
            if (ddTransform == null && sortTabT != null)
            {
                ddTransform = UIController.FindChildIgnoreCase(sortTabT, fallbackName);
            }
            if (ddTransform == null)
            {
                ModConsole.Log("Outliner : '" + fullPath + "' が見つかりません。");
                return null;
            }

            Dropdown dd = ddTransform.GetComponent<Dropdown>();
            if (dd == null)
            {
                ModConsole.Log("Outliner : '" + fullPath + "' に Dropdown コンポーネントがありません。");
                return null;
            }

            Navigation nav = new Navigation();
            nav.mode = Navigation.Mode.None;
            dd.navigation = nav;
            ForceRectTransformDown(dd.template);
            dd.onValueChanged.AddListener(onChanged);
            return dd;
        }

        private static void OnSortDropdownChanged(int newIndex)
        {
            if (suppressDropdownEvents) return;

            currentMode = ReadSelectedSortMode();
            BlockSelectionHelper.ClearSortSelection();
            forceRebuild = true;
            nextDynamicCheckTime = 0f;
        }

        private static void OnFilterDropdownChanged(int newIndex)
        {
            if (suppressDropdownEvents) return;

            currentFilterMode = ReadSelectedFilterMode();
            selectedSubFilterKey = "";
            BlockSelectionHelper.ClearSortSelection();
            forceRebuild = true;
            nextDynamicCheckTime = 0f;
        }

        private static void OnSubFilterDropdownChanged(int newIndex)
        {
            if (suppressDropdownEvents) return;

            if (newIndex >= 0 && newIndex < currentSubFilterOptions.Count)
            {
                selectedSubFilterKey = currentSubFilterOptions[newIndex].Key;
            }
            else
            {
                selectedSubFilterKey = "";
            }
            BlockSelectionHelper.ClearSortSelection();
            forceRebuild = true;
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

        private static FilterMode ReadSelectedFilterMode()
        {
            if (filterDropdown == null) return FilterMode.None;

            int idx = filterDropdown.value;
            if (filterDropdown.options != null && idx >= 0 && idx < filterDropdown.options.Count)
            {
                string raw = (filterDropdown.options[idx].text != null)
                    ? filterDropdown.options[idx].text.Trim().ToLowerInvariant()
                    : "";

                if (raw == "none" || raw == "all") return FilterMode.None;
                if (raw == "category") return FilterMode.Category;
                if (raw == "name" || raw == "block name") return FilterMode.Name;
                if (raw == "skin") return FilterMode.Skin;
                if (raw == "keybind" || raw == "key") return FilterMode.Keybind;
                if (raw == "visibility") return FilterMode.Visibility;
                if (raw == "group") return FilterMode.Group;
                if (raw == "folder" || raw == "directory") return FilterMode.Folder;
            }

            if (idx >= 0 && idx <= (int)FilterMode.Folder)
            {
                return (FilterMode)idx;
            }
            return FilterMode.None;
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
            rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, -2f);
        }

        // ------------------------------------------------------------------
        // 更新・再構築
        // ------------------------------------------------------------------

        private static void RefreshIfNeeded()
        {
            Machine machine = Machine.Active();
            if (machine == null || machine.BuildingBlocks == null) return;

            List<BlockBehaviour> blocks = machine.BuildingBlocks;
            currentMode = ReadSelectedSortMode();
            currentFilterMode = ReadSelectedFilterMode();

            bool needCategory = (currentMode == SortMode.Category || currentFilterMode == FilterMode.Category);
            bool categoryJustLoaded = needCategory && EnsureCategoryCache();

            int structureSig = ListController.ComputeStructureSignature(blocks);
            int visVer = BlockVisibilityHelper.VisibilityVersion;
            int dataVer = OutlinerState.DataVersion;

            bool needRebuild = forceRebuild ||
                               categoryJustLoaded ||
                               structureSig != lastStructureSignature ||
                               visVer != lastVisibilityVersion ||
                               currentMode != lastBuiltMode ||
                               currentFilterMode != lastBuiltFilterMode;

            if (!needRebuild &&
                (currentFilterMode == FilterMode.Group || currentFilterMode == FilterMode.Folder) &&
                dataVer != lastDataVersion)
            {
                needRebuild = true;
            }

            bool isDynamicMode = (currentMode == SortMode.Skin ||
                                  currentMode == SortMode.Keybind ||
                                  currentMode == SortMode.PositionX ||
                                  currentMode == SortMode.PositionY ||
                                  currentMode == SortMode.PositionZ ||
                                  currentFilterMode == FilterMode.Skin ||
                                  currentFilterMode == FilterMode.Keybind);

            List<LogicalItem> allItems = null;
            List<FolderTreeEntry> folderEntries = null;
            int dynamicSig = lastDynamicSignature;

            if (!needRebuild && isDynamicMode && Time.unscaledTime >= nextDynamicCheckTime)
            {
                nextDynamicCheckTime = Time.unscaledTime + DYNAMIC_CHECK_INTERVAL;
                allItems = BuildClassifiedItems(machine, currentMode, currentFilterMode, out folderEntries);
                dynamicSig = ComputeDynamicSignature(allItems, currentMode, currentFilterMode);
                if (dynamicSig != lastDynamicSignature)
                {
                    needRebuild = true;
                }
            }

            if (!needRebuild) return;

            if (allItems == null)
            {
                allItems = BuildClassifiedItems(machine, currentMode, currentFilterMode, out folderEntries);
                dynamicSig = ComputeDynamicSignature(allItems, currentMode, currentFilterMode);
            }

            List<LogicalItem> filteredItems;
            if (currentFilterMode == FilterMode.None)
            {
                SyncSubFilterPlaceholder();
                filteredItems = allItems;
            }
            else
            {
                List<SubFilterOption> subOptions = BuildSubFilterOptions(allItems, currentFilterMode, folderEntries);
                SyncSubFilterDropdown(subOptions);
                filteredItems = FilterItems(allItems, currentFilterMode, selectedSubFilterKey, subOptions.Count > 0);
            }

            lastStructureSignature = structureSig;
            lastVisibilityVersion = visVer;
            lastDataVersion = dataVer;
            lastDynamicSignature = dynamicSig;
            lastBuiltMode = currentMode;
            lastBuiltFilterMode = currentFilterMode;
            nextDynamicCheckTime = Time.unscaledTime + DYNAMIC_CHECK_INTERVAL;
            forceRebuild = false;

            RebuildSortList(filteredItems, currentMode, currentFilterMode, selectedSubFilterKey);
        }

        private static bool EnsureCategoryCache()
        {
            if (categoryCacheLoaded) return false;
            if (Time.unscaledTime < nextCategoryRetryTime) return false;

            nextCategoryRetryTime = Time.unscaledTime + CATEGORY_RETRY_INTERVAL;

            Transform blockButtonsT = UIController.FindHudObject(BLOCK_BUTTONS_PATH);
            if (blockButtonsT == null)
            {
                blockButtonsT = UIController.FindHudObject(BLOCK_BUTTONS_FALLBACK_PATH);
            }

            if (blockButtonsT == null)
            {
                if (!loggedMissingBlockButtons)
                {
                    loggedMissingBlockButtons = true;
                    ModConsole.Log("Outliner : '" + BLOCK_BUTTONS_PATH + "' が見つかりません。");
                }
                return false;
            }

            categoryByBlockId.Clear();
            categoryOrderByName.Clear();

            int tabOrder = 0;
            for (int i = 0; i < blockButtonsT.childCount; i++)
            {
                Transform tabT = blockButtonsT.GetChild(i);
                if (tabT == null || string.IsNullOrEmpty(tabT.name)) continue;

                if (!tabT.name.StartsWith("t_", StringComparison.OrdinalIgnoreCase)) continue;

                string label = tabT.name.Substring(2).Replace("_", " ").Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(label) || label == "blocks") continue;

                int currentOrder;
                if (!categoryOrderByName.TryGetValue(label, out currentOrder))
                {
                    currentOrder = tabOrder;
                    categoryOrderByName.Add(label, currentOrder);
                    tabOrder++;
                }

                BlockButtonControl[] buttons = tabT.GetComponentsInChildren<BlockButtonControl>(true);
                if (buttons == null || buttons.Length == 0) continue;

                for (int b = 0; b < buttons.Length; b++)
                {
                    BlockButtonControl btn = buttons[b];
                    if (btn == null) continue;

                    int blockId = btn.myIndex;
                    if (blockId < 0) continue;

                    RegisterCategoryForBlockId(blockId, label, currentOrder);
                }
            }

            if (categoryByBlockId.Count == 0)
            {
                return false;
            }

            categoryCacheLoaded = true;
            loggedMissingBlockButtons = false;
            return true;
        }

        private static void RegisterCategoryForBlockId(int blockId, string label, int sortOrder)
        {
            List<CategoryCacheEntry> list;
            if (!categoryByBlockId.TryGetValue(blockId, out list))
            {
                list = new List<CategoryCacheEntry>();
                categoryByBlockId.Add(blockId, list);
            }

            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Label == label)
                {
                    return;
                }
            }

            CategoryCacheEntry entry = new CategoryCacheEntry();
            entry.Label = label;
            entry.SortOrder = sortOrder;
            list.Add(entry);
        }

        private static void SyncSubFilterPlaceholder()
        {
            currentSubFilterOptions.Clear();
            if (subFilterDropdown == null) return;

            if (subFilterPlaceholderSet && !subFilterDropdown.interactable)
            {
                return;
            }

            suppressDropdownEvents = true;
            try
            {
                subFilterDropdown.ClearOptions();
                List<Dropdown.OptionData> opts = new List<Dropdown.OptionData>();
                opts.Add(new Dropdown.OptionData(PLACEHOLDER_OPTION_TEXT));
                subFilterDropdown.AddOptions(opts);
                subFilterDropdown.value = 0;
                subFilterDropdown.interactable = false;
                subFilterDropdown.RefreshShownValue();
                subFilterPlaceholderSet = true;
                lastSubOptionsSignature = 0;
            }
            finally
            {
                suppressDropdownEvents = false;
            }
        }

        private static void SyncSubFilterDropdown(List<SubFilterOption> subOptions)
        {
            currentSubFilterOptions.Clear();
            for (int i = 0; i < subOptions.Count; i++)
            {
                currentSubFilterOptions.Add(subOptions[i]);
            }

            if (subFilterDropdown == null)
            {
                if (subOptions.Count > 0 && !HasOptionKey(subOptions, selectedSubFilterKey))
                {
                    selectedSubFilterKey = subOptions[0].Key;
                }
                else if (subOptions.Count == 0)
                {
                    selectedSubFilterKey = "";
                }
                return;
            }

            if (subOptions.Count == 0)
            {
                selectedSubFilterKey = "";
                SyncSubFilterPlaceholder();
                return;
            }

            int targetIndex = -1;
            if (!string.IsNullOrEmpty(selectedSubFilterKey))
            {
                for (int i = 0; i < subOptions.Count; i++)
                {
                    if (subOptions[i].Key == selectedSubFilterKey)
                    {
                        targetIndex = i;
                        break;
                    }
                }
            }
            if (targetIndex < 0)
            {
                targetIndex = 0;
                selectedSubFilterKey = subOptions[0].Key;
            }

            int sig = ComputeSubOptionsSignature(subOptions);
            bool needOptionUpdate = subFilterPlaceholderSet ||
                                    !subFilterDropdown.interactable ||
                                    sig != lastSubOptionsSignature ||
                                    subFilterDropdown.value != targetIndex;

            if (!needOptionUpdate) return;

            suppressDropdownEvents = true;
            try
            {
                if (subFilterPlaceholderSet || sig != lastSubOptionsSignature)
                {
                    subFilterDropdown.ClearOptions();
                    List<Dropdown.OptionData> ddOptions = new List<Dropdown.OptionData>(subOptions.Count);
                    for (int i = 0; i < subOptions.Count; i++)
                    {
                        ddOptions.Add(new Dropdown.OptionData(subOptions[i].Label));
                    }
                    subFilterDropdown.AddOptions(ddOptions);
                    lastSubOptionsSignature = sig;
                }

                subFilterDropdown.interactable = true;
                subFilterDropdown.value = targetIndex;
                subFilterDropdown.RefreshShownValue();
                subFilterPlaceholderSet = false;
            }
            finally
            {
                suppressDropdownEvents = false;
            }
        }

        private static bool HasOptionKey(List<SubFilterOption> options, string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Key == key) return true;
            }
            return false;
        }

        private static int ComputeSubOptionsSignature(List<SubFilterOption> options)
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + options.Count;
                for (int i = 0; i < options.Count; i++)
                {
                    hash = hash * 31 + (options[i].Key != null ? options[i].Key.GetHashCode() : 0);
                    hash = hash * 31 + (options[i].Label != null ? options[i].Label.GetHashCode() : 0);
                }
                return hash;
            }
        }

        private static void RebuildSortList(
            List<LogicalItem> items,
            SortMode mode,
            FilterMode filterMode,
            string filterKey)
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
                List<SortBucket> buckets = GroupIntoBuckets(items, mode, filterMode, filterKey);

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
            selRow.RepGuid = item.RepGuid;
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
        // 分類・サブフィルター構築・絞り込み
        // ------------------------------------------------------------------

        private static List<LogicalItem> BuildClassifiedItems(
            Machine machine,
            SortMode sortMode,
            FilterMode filterMode,
            out List<FolderTreeEntry> folderEntries)
        {
            folderEntries = null;
            List<LogicalItem> items = new List<LogicalItem>();
            if (machine == null || machine.BuildingBlocks == null) return items;

            List<List<BlockBehaviour>> logicalEntries = BlockSelectionHelper.BuildLogicalEntries(machine.BuildingBlocks);
            Transform machineRoot = machine.BuildingMachine;

            bool needCategory = (sortMode == SortMode.Category || filterMode == FilterMode.Category);
            bool needSkin = (sortMode == SortMode.Skin || filterMode == FilterMode.Skin);
            bool needKeybind = (sortMode == SortMode.Keybind || filterMode == FilterMode.Keybind);
            bool needGroup = (filterMode == FilterMode.Group);
            bool needFolder = (filterMode == FilterMode.Folder);

            HashSet<Guid> activeRepGuids = null;
            Dictionary<Guid, List<string>> groupsByGuid = null;
            if (needGroup)
            {
                groupsByGuid = BuildGroupsByGuidMap();
            }

            Dictionary<Guid, HashSet<string>> ancestorFoldersByGuid = null;
            HashSet<Guid> nonRootGuids = null;
            if (needFolder)
            {
                activeRepGuids = new HashSet<Guid>();
                for (int i = 0; i < logicalEntries.Count; i++)
                {
                    List<BlockBehaviour> entry = logicalEntries[i];
                    if (entry != null && entry.Count > 0 && entry[0] != null && entry[0].Guid != Guid.Empty)
                    {
                        activeRepGuids.Add(entry[0].Guid);
                    }
                }
                folderEntries = BuildFolderTreeData(activeRepGuids, out ancestorFoldersByGuid, out nonRootGuids);
            }

            for (int i = 0; i < logicalEntries.Count; i++)
            {
                List<BlockBehaviour> entry = logicalEntries[i];
                if (entry == null || entry.Count == 0 || entry[0] == null) continue;

                BlockBehaviour rep = entry[0];
                LogicalItem item = new LogicalItem();
                item.PlacementIndex = i + 1;
                item.Blocks = entry;
                item.Rep = rep;
                item.RepGuid = rep.Guid;
                item.CleanName = GetCleanBlockName(rep);
                item.IsHidden = BlockVisibilityHelper.IsHidden(rep);

                if (needCategory)
                {
                    item.Categories = GetCategoriesForBlock(rep);
                }

                if (needSkin)
                {
                    string skinKey;
                    string skinLabel;
                    int skinOrder;
                    GetSkinBucketInfo(rep, out skinKey, out skinLabel, out skinOrder);
                    item.SkinKey = skinKey;
                    item.SkinLabel = skinLabel;
                    item.SkinOrder = skinOrder;
                }

                if (needKeybind)
                {
                    List<string> singleLabels = CollectSingleKeyLabels(rep);
                    item.SingleKeyLabels = singleLabels;
                    item.SingleKeyFilterKeys = new List<string>(singleLabels.Count);
                    for (int k = 0; k < singleLabels.Count; k++)
                    {
                        item.SingleKeyFilterKeys.Add("kb_" + singleLabels[k].ToLowerInvariant());
                    }
                }

                if (needGroup)
                {
                    List<string> gIds;
                    if (item.RepGuid != Guid.Empty && groupsByGuid.TryGetValue(item.RepGuid, out gIds))
                    {
                        item.GroupIds = gIds;
                    }
                }

                if (needFolder)
                {
                    HashSet<string> anc;
                    if (item.RepGuid != Guid.Empty && ancestorFoldersByGuid.TryGetValue(item.RepGuid, out anc))
                    {
                        item.AncestorFolderIds = anc;
                    }
                    item.IsInRootFolder = (item.RepGuid == Guid.Empty || !nonRootGuids.Contains(item.RepGuid));
                }

                AssignSortKey(item, machineRoot, sortMode);
                items.Add(item);
            }

            return items;
        }

        private static void AssignSortKey(LogicalItem item, Transform machineRoot, SortMode mode)
        {
            BlockBehaviour rep = item.Rep;

            switch (mode)
            {
                case SortMode.Placement:
                    item.BucketKey = item.PlacementIndex.ToString();
                    item.BucketLabel = item.CleanName;
                    item.SortGroupOrder = 0;
                    item.SortIntValue = item.PlacementIndex;
                    item.SortTextValue = "";
                    break;

                case SortMode.BlockId:
                    item.BucketKey = "id_" + rep.BlockID;
                    item.BucketLabel = "id " + rep.BlockID + ": " + item.CleanName;
                    item.SortGroupOrder = 0;
                    item.SortIntValue = rep.BlockID;
                    item.SortTextValue = item.CleanName;
                    break;

                case SortMode.Name:
                    item.BucketKey = "name_" + item.CleanName.ToLowerInvariant();
                    item.BucketLabel = item.CleanName;
                    item.SortGroupOrder = 0;
                    item.SortTextValue = item.CleanName;
                    break;

                case SortMode.Category:
                    if (item.Categories != null && item.Categories.Count > 0)
                    {
                        CategoryCacheEntry firstCat = item.Categories[0];
                        item.BucketKey = "cat_" + firstCat.Label;
                        item.BucketLabel = firstCat.Label;
                        item.SortGroupOrder = firstCat.SortOrder;
                        item.SortTextValue = firstCat.Label;
                    }
                    else
                    {
                        item.BucketKey = "cat_other";
                        item.BucketLabel = "other";
                        item.SortGroupOrder = OTHER_CATEGORY_ORDER;
                        item.SortTextValue = "other";
                    }
                    break;

                case SortMode.Skin:
                    item.BucketKey = item.SkinKey;
                    item.BucketLabel = item.SkinLabel;
                    item.SortGroupOrder = item.SkinOrder;
                    item.SortTextValue = item.SkinLabel;
                    break;

                case SortMode.Keybind:
                    if (item.SingleKeyLabels == null || item.SingleKeyLabels.Count == 0)
                    {
                        item.BucketKey = "kb_none";
                        item.BucketLabel = "no key";
                        item.SortGroupOrder = 1;
                        item.SortTextValue = "no key";
                    }
                    else
                    {
                        string joined = string.Join(" / ", item.SingleKeyLabels.ToArray());
                        item.BucketKey = "kb_" + joined.ToLowerInvariant();
                        item.BucketLabel = joined;
                        item.SortGroupOrder = 0;
                        item.SortTextValue = joined;
                    }
                    break;

                case SortMode.Visibility:
                    item.BucketKey = item.IsHidden ? "hidden" : "visible";
                    item.BucketLabel = item.IsHidden ? "hidden" : "visible";
                    item.SortGroupOrder = item.IsHidden ? 1 : 0;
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

        private static List<SubFilterOption> BuildSubFilterOptions(
            List<LogicalItem> items,
            FilterMode filterMode,
            List<FolderTreeEntry> folderEntries)
        {
            List<SubFilterOption> options = new List<SubFilterOption>();

            if (filterMode == FilterMode.Visibility)
            {
                int hiddenCount = 0;
                int visibleCount = 0;
                for (int i = 0; i < items.Count; i++)
                {
                    if (items[i].IsHidden) hiddenCount++;
                    else visibleCount++;
                }

                SubFilterOption hiddenOpt = new SubFilterOption();
                hiddenOpt.Key = "vis_hidden";
                hiddenOpt.Label = "hidden (" + hiddenCount + ")";
                hiddenOpt.SortOrder = 0;
                hiddenOpt.Count = hiddenCount;
                options.Add(hiddenOpt);

                SubFilterOption visibleOpt = new SubFilterOption();
                visibleOpt.Key = "vis_visible";
                visibleOpt.Label = "visible (" + visibleCount + ")";
                visibleOpt.SortOrder = 1;
                visibleOpt.Count = visibleCount;
                options.Add(visibleOpt);

                return options;
            }

            if (filterMode == FilterMode.Group)
            {
                List<OutlinerGroupData> groups = OutlinerState.CurrentData.Groups;
                int ungroupedCount = 0;
                Dictionary<string, int> countByGroup = new Dictionary<string, int>();

                for (int i = 0; i < items.Count; i++)
                {
                    LogicalItem item = items[i];
                    if (item.GroupIds == null || item.GroupIds.Count == 0)
                    {
                        ungroupedCount++;
                        continue;
                    }
                    for (int g = 0; g < item.GroupIds.Count; g++)
                    {
                        string gid = item.GroupIds[g];
                        int prev;
                        countByGroup.TryGetValue(gid, out prev);
                        countByGroup[gid] = prev + 1;
                    }
                }

                for (int i = 0; i < groups.Count; i++)
                {
                    OutlinerGroupData grp = groups[i];
                    if (grp == null || grp.IsVirtual || string.IsNullOrEmpty(grp.Id)) continue;

                    int cnt;
                    countByGroup.TryGetValue(grp.Id, out cnt);

                    SubFilterOption opt = new SubFilterOption();
                    opt.Key = grp.Id;
                    opt.Label = grp.Name + " (" + cnt + ")";
                    opt.SortOrder = i;
                    opt.Count = cnt;
                    options.Add(opt);
                }

                if (ungroupedCount > 0)
                {
                    SubFilterOption ungroupedOpt = new SubFilterOption();
                    ungroupedOpt.Key = OutlinerState.UNGROUPED_GROUP_ID;
                    ungroupedOpt.Label = OutlinerState.UNGROUPED_GROUP_NAME + " (" + ungroupedCount + ")";
                    ungroupedOpt.SortOrder = groups.Count;
                    ungroupedOpt.Count = ungroupedCount;
                    options.Add(ungroupedOpt);
                }

                return options;
            }

            if (filterMode == FilterMode.Folder)
            {
                int rootCount = 0;
                for (int i = 0; i < items.Count; i++)
                {
                    if (items[i].IsInRootFolder) rootCount++;
                }

                SubFilterOption rootOpt = new SubFilterOption();
                rootOpt.Key = ROOT_FILTER_KEY;
                rootOpt.Label = "root (" + rootCount + ")";
                rootOpt.SortOrder = 0;
                rootOpt.Count = rootCount;
                options.Add(rootOpt);

                if (folderEntries != null)
                {
                    for (int i = 0; i < folderEntries.Count; i++)
                    {
                        FolderTreeEntry f = folderEntries[i];
                        SubFilterOption opt = new SubFilterOption();
                        opt.Key = "fld_" + f.Id;
                        opt.Label = f.DisplayPath + " (" + f.DescendantGuids.Count + ")";
                        opt.SortOrder = i + 1;
                        opt.Count = f.DescendantGuids.Count;
                        options.Add(opt);
                    }
                }

                return options;
            }

            // Category / Name / Skin / Keybind：実機に存在する値のみ集計
            Dictionary<string, SubFilterOption> map = new Dictionary<string, SubFilterOption>();

            for (int i = 0; i < items.Count; i++)
            {
                LogicalItem item = items[i];
                if (filterMode == FilterMode.Category)
                {
                    if (item.Categories != null)
                    {
                        for (int c = 0; c < item.Categories.Count; c++)
                        {
                            CategoryCacheEntry cat = item.Categories[c];
                            AddOrIncrementOption(map, options, "cat_" + cat.Label, cat.Label, cat.SortOrder);
                        }
                    }
                }
                else if (filterMode == FilterMode.Name)
                {
                    AddOrIncrementOption(map, options, "name_" + item.CleanName.ToLowerInvariant(), item.CleanName, 0);
                }
                else if (filterMode == FilterMode.Skin)
                {
                    AddOrIncrementOption(map, options, item.SkinKey, item.SkinLabel, item.SkinOrder);
                }
                else if (filterMode == FilterMode.Keybind)
                {
                    if (item.SingleKeyLabels == null || item.SingleKeyLabels.Count == 0)
                    {
                        AddOrIncrementOption(map, options, "kb_none", "no key", 1);
                    }
                    else
                    {
                        for (int k = 0; k < item.SingleKeyLabels.Count; k++)
                        {
                            AddOrIncrementOption(map, options, item.SingleKeyFilterKeys[k], item.SingleKeyLabels[k], 0);
                        }
                    }
                }
            }

            // 安定挿入ソート
            for (int i = 1; i < options.Count; i++)
            {
                SubFilterOption key = options[i];
                int j = i - 1;
                while (j >= 0 && CompareSubOptions(options[j], key) > 0)
                {
                    options[j + 1] = options[j];
                    j--;
                }
                options[j + 1] = key;
            }

            for (int i = 0; i < options.Count; i++)
            {
                options[i].Label = options[i].Label + " (" + options[i].Count + ")";
            }

            return options;
        }

        private static void AddOrIncrementOption(
            Dictionary<string, SubFilterOption> map,
            List<SubFilterOption> list,
            string key,
            string rawLabel,
            int sortOrder)
        {
            SubFilterOption existing;
            if (!map.TryGetValue(key, out existing))
            {
                existing = new SubFilterOption();
                existing.Key = key;
                existing.Label = rawLabel;
                existing.SortOrder = sortOrder;
                existing.Count = 1;
                map.Add(key, existing);
                list.Add(existing);
            }
            else
            {
                existing.Count++;
            }
        }

        private static int CompareSubOptions(SubFilterOption a, SubFilterOption b)
        {
            int c = a.SortOrder.CompareTo(b.SortOrder);
            if (c != 0) return c;
            return string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase);
        }

        private static List<LogicalItem> FilterItems(
            List<LogicalItem> allItems,
            FilterMode filterMode,
            string filterKey,
            bool hasOptions)
        {
            if (filterMode == FilterMode.None) return allItems;
            if (!hasOptions || string.IsNullOrEmpty(filterKey)) return new List<LogicalItem>();

            List<LogicalItem> result = new List<LogicalItem>();
            for (int i = 0; i < allItems.Count; i++)
            {
                LogicalItem item = allItems[i];
                if (MatchesFilter(item, filterMode, filterKey))
                {
                    result.Add(item);
                }
            }
            return result;
        }

        private static bool MatchesFilter(LogicalItem item, FilterMode filterMode, string filterKey)
        {
            switch (filterMode)
            {
                case FilterMode.Category:
                    if (item.Categories == null) return false;
                    for (int c = 0; c < item.Categories.Count; c++)
                    {
                        if (("cat_" + item.Categories[c].Label) == filterKey)
                        {
                            return true;
                        }
                    }
                    return false;

                case FilterMode.Name:
                    return ("name_" + item.CleanName.ToLowerInvariant()) == filterKey;

                case FilterMode.Skin:
                    return item.SkinKey == filterKey;

                case FilterMode.Keybind:
                    if (filterKey == "kb_none")
                    {
                        return (item.SingleKeyFilterKeys == null || item.SingleKeyFilterKeys.Count == 0);
                    }
                    return (item.SingleKeyFilterKeys != null && item.SingleKeyFilterKeys.Contains(filterKey));

                case FilterMode.Visibility:
                    if (filterKey == "vis_hidden") return item.IsHidden;
                    if (filterKey == "vis_visible") return !item.IsHidden;
                    return true;

                case FilterMode.Group:
                    if (filterKey == OutlinerState.UNGROUPED_GROUP_ID)
                    {
                        return (item.GroupIds == null || item.GroupIds.Count == 0);
                    }
                    return (item.GroupIds != null && item.GroupIds.Contains(filterKey));

                case FilterMode.Folder:
                    if (filterKey == ROOT_FILTER_KEY)
                    {
                        return item.IsInRootFolder;
                    }
                    string targetFolderId = filterKey.StartsWith("fld_") ? filterKey.Substring(4) : filterKey;
                    return (item.AncestorFolderIds != null && item.AncestorFolderIds.Contains(targetFolderId));

                default:
                    return true;
            }
        }

        private static Dictionary<Guid, List<string>> BuildGroupsByGuidMap()
        {
            Dictionary<Guid, List<string>> map = new Dictionary<Guid, List<string>>();
            List<OutlinerGroupData> groups = OutlinerState.CurrentData.Groups;

            for (int i = 0; i < groups.Count; i++)
            {
                OutlinerGroupData g = groups[i];
                if (g == null || g.IsVirtual || string.IsNullOrEmpty(g.Id)) continue;

                for (int j = 0; j < g.BlockGuids.Count; j++)
                {
                    Guid bg = g.BlockGuids[j];
                    if (bg == Guid.Empty) continue;

                    List<string> list;
                    if (!map.TryGetValue(bg, out list))
                    {
                        list = new List<string>();
                        map.Add(bg, list);
                    }
                    if (!list.Contains(g.Id))
                    {
                        list.Add(g.Id);
                    }
                }
            }

            return map;
        }

        private static List<FolderTreeEntry> BuildFolderTreeData(
            HashSet<Guid> activeRepGuids,
            out Dictionary<Guid, HashSet<string>> ancestorFoldersByGuid,
            out HashSet<Guid> nonRootGuids)
        {
            List<FolderTreeEntry> orderedFolders = new List<FolderTreeEntry>();
            ancestorFoldersByGuid = new Dictionary<Guid, HashSet<string>>();
            nonRootGuids = new HashSet<Guid>();

            Dictionary<string, OutlinerFolderData> folderMap = new Dictionary<string, OutlinerFolderData>();
            List<OutlinerFolderData> folders = OutlinerState.CurrentData.Folders;
            for (int i = 0; i < folders.Count; i++)
            {
                OutlinerFolderData f = folders[i];
                if (f != null && !string.IsNullOrEmpty(f.Id) && !folderMap.ContainsKey(f.Id))
                {
                    folderMap.Add(f.Id, f);
                }
            }

            HashSet<string> visitedFolders = new HashSet<string>();
            List<string> ancestorStack = new List<string>();

            TraverseFolderTree(
                "",
                "",
                folderMap,
                activeRepGuids,
                visitedFolders,
                ancestorStack,
                orderedFolders,
                ancestorFoldersByGuid,
                nonRootGuids,
                0
            );

            for (int i = 0; i < folders.Count; i++)
            {
                OutlinerFolderData f = folders[i];
                if (f == null || string.IsNullOrEmpty(f.Id) || visitedFolders.Contains(f.Id)) continue;

                visitedFolders.Add(f.Id);
                FolderTreeEntry entry = new FolderTreeEntry();
                entry.Id = f.Id;
                entry.DisplayPath = string.IsNullOrEmpty(f.Name) ? "Folder" : f.Name;
                orderedFolders.Add(entry);

                ancestorStack.Add(f.Id);
                TraverseFolderTree(
                    f.Id,
                    entry.DisplayPath,
                    folderMap,
                    activeRepGuids,
                    visitedFolders,
                    ancestorStack,
                    orderedFolders,
                    ancestorFoldersByGuid,
                    nonRootGuids,
                    1
                );
                ancestorStack.RemoveAt(ancestorStack.Count - 1);
            }

            Dictionary<string, FolderTreeEntry> entryMap = new Dictionary<string, FolderTreeEntry>();
            for (int i = 0; i < orderedFolders.Count; i++)
            {
                if (!entryMap.ContainsKey(orderedFolders[i].Id))
                {
                    entryMap.Add(orderedFolders[i].Id, orderedFolders[i]);
                }
            }

            foreach (KeyValuePair<Guid, HashSet<string>> pair in ancestorFoldersByGuid)
            {
                foreach (string fid in pair.Value)
                {
                    FolderTreeEntry fe;
                    if (entryMap.TryGetValue(fid, out fe))
                    {
                        fe.DescendantGuids.Add(pair.Key);
                    }
                }
            }

            return orderedFolders;
        }

        private static void TraverseFolderTree(
            string parentId,
            string parentPath,
            Dictionary<string, OutlinerFolderData> folderMap,
            HashSet<Guid> activeRepGuids,
            HashSet<string> visitedFolders,
            List<string> ancestorStack,
            List<FolderTreeEntry> orderedFolders,
            Dictionary<Guid, HashSet<string>> ancestorFoldersByGuid,
            HashSet<Guid> nonRootGuids,
            int depthGuard)
        {
            if (depthGuard > 128) return;

            List<OutlinerChildRef> children;
            if (!OutlinerState.CurrentData.ChildrenByParent.TryGetValue(parentId, out children) || children == null)
            {
                return;
            }

            for (int i = 0; i < children.Count; i++)
            {
                OutlinerChildRef item = children[i];
                if (item == null) continue;

                if (item.IsFolder)
                {
                    if (string.IsNullOrEmpty(item.FolderId) || visitedFolders.Contains(item.FolderId)) continue;

                    OutlinerFolderData f;
                    if (!folderMap.TryGetValue(item.FolderId, out f)) continue;

                    visitedFolders.Add(f.Id);
                    string fName = string.IsNullOrEmpty(f.Name) ? "Folder" : f.Name;
                    string path = string.IsNullOrEmpty(parentPath) ? fName : (parentPath + " / " + fName);

                    FolderTreeEntry entry = new FolderTreeEntry();
                    entry.Id = f.Id;
                    entry.DisplayPath = path;
                    orderedFolders.Add(entry);

                    ancestorStack.Add(f.Id);
                    TraverseFolderTree(
                        f.Id,
                        path,
                        folderMap,
                        activeRepGuids,
                        visitedFolders,
                        ancestorStack,
                        orderedFolders,
                        ancestorFoldersByGuid,
                        nonRootGuids,
                        depthGuard + 1
                    );
                    ancestorStack.RemoveAt(ancestorStack.Count - 1);
                }
                else
                {
                    Guid bg = item.BlockGuid;
                    if (bg == Guid.Empty || !activeRepGuids.Contains(bg)) continue;

                    if (ancestorStack.Count > 0)
                    {
                        nonRootGuids.Add(bg);

                        HashSet<string> anc;
                        if (!ancestorFoldersByGuid.TryGetValue(bg, out anc))
                        {
                            anc = new HashSet<string>();
                            ancestorFoldersByGuid.Add(bg, anc);
                        }
                        for (int a = 0; a < ancestorStack.Count; a++)
                        {
                            anc.Add(ancestorStack[a]);
                        }
                    }
                }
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

        private static List<SortBucket> GroupIntoBuckets(
            List<LogicalItem> items,
            SortMode mode,
            FilterMode filterMode,
            string filterKey)
        {
            List<SortBucket> buckets = new List<SortBucket>();
            Dictionary<string, SortBucket> map = new Dictionary<string, SortBucket>();

            for (int i = 0; i < items.Count; i++)
            {
                LogicalItem item = items[i];

                if (mode == SortMode.Category)
                {
                    if (item.Categories == null || item.Categories.Count == 0) continue;

                    bool restrictToFiltered = (filterMode == FilterMode.Category && !string.IsNullOrEmpty(filterKey));
                    for (int c = 0; c < item.Categories.Count; c++)
                    {
                        CategoryCacheEntry cat = item.Categories[c];
                        string bucketKey = "cat_" + cat.Label;
                        if (restrictToFiltered && bucketKey != filterKey) continue;

                        AddItemToBucket(
                            map,
                            buckets,
                            bucketKey,
                            cat.Label,
                            cat.SortOrder,
                            0,
                            0f,
                            cat.Label,
                            item
                        );
                    }
                    continue;
                }

                AddItemToBucket(
                    map,
                    buckets,
                    item.BucketKey,
                    item.BucketLabel,
                    item.SortGroupOrder,
                    item.SortIntValue,
                    item.SortFloatValue,
                    item.SortTextValue,
                    item
                );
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

        private static void AddItemToBucket(
            Dictionary<string, SortBucket> map,
            List<SortBucket> buckets,
            string bucketKey,
            string displayName,
            int sortGroupOrder,
            int sortIntValue,
            float sortFloatValue,
            string sortTextValue,
            LogicalItem item)
        {
            SortBucket bucket;
            if (!map.TryGetValue(bucketKey, out bucket))
            {
                bucket = new SortBucket();
                bucket.BucketKey = bucketKey;
                bucket.DisplayName = displayName;
                bucket.SortGroupOrder = sortGroupOrder;
                bucket.SortIntValue = sortIntValue;
                bucket.SortFloatValue = sortFloatValue;
                bucket.SortTextValue = sortTextValue;
                map.Add(bucketKey, bucket);
                buckets.Add(bucket);
            }
            bucket.Items.Add(item);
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

        private static List<CategoryCacheEntry> GetCategoriesForBlock(BlockBehaviour rep)
        {
            List<CategoryCacheEntry> result = new List<CategoryCacheEntry>();
            if (rep != null)
            {
                List<CategoryCacheEntry> cached;
                if (categoryByBlockId.TryGetValue(rep.BlockID, out cached) && cached != null && cached.Count > 0)
                {
                    for (int i = 0; i < cached.Count; i++)
                    {
                        result.Add(cached[i]);
                    }
                    return result;
                }

                // パレットのボタン ID に含まれない特殊ブロックの最小フォールバック
                if (rep.BlockID == 0)
                {
                    result.Add(CreateBasicFallbackCategory());
                    return result;
                }

                if (rep.Prefab != null)
                {
                    BlockType type = rep.Prefab.Type;
                    if (type == BlockType.BuildNode ||
                        type == BlockType.BuildEdge ||
                        type == BlockType.BuildSurface)
                    {
                        result.Add(CreateBasicFallbackCategory());
                        return result;
                    }
                }
            }

            CategoryCacheEntry other = new CategoryCacheEntry();
            other.Label = "other";
            other.SortOrder = OTHER_CATEGORY_ORDER;
            result.Add(other);
            return result;
        }

        private static CategoryCacheEntry CreateBasicFallbackCategory()
        {
            int basicOrder;
            CategoryCacheEntry entry = new CategoryCacheEntry();
            entry.Label = "basic";
            entry.SortOrder = categoryOrderByName.TryGetValue("basic", out basicOrder) ? basicOrder : 0;
            return entry;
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

        private static List<string> CollectSingleKeyLabels(BlockBehaviour rep)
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

            keys.Sort(StringComparer.OrdinalIgnoreCase);
            return keys;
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

        private static int ComputeDynamicSignature(List<LogicalItem> items, SortMode sortMode, FilterMode filterMode)
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + items.Count;
                for (int i = 0; i < items.Count; i++)
                {
                    LogicalItem item = items[i];
                    hash = hash * 31 + (item.BucketKey != null ? item.BucketKey.GetHashCode() : 0);

                    if (filterMode == FilterMode.Skin)
                    {
                        hash = hash * 31 + (item.SkinKey != null ? item.SkinKey.GetHashCode() : 0);
                    }
                    else if (filterMode == FilterMode.Keybind && item.SingleKeyFilterKeys != null)
                    {
                        hash = hash * 31 + item.SingleKeyFilterKeys.Count;
                        for (int k = 0; k < item.SingleKeyFilterKeys.Count; k++)
                        {
                            hash = hash * 31 + item.SingleKeyFilterKeys[k].GetHashCode();
                        }
                    }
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