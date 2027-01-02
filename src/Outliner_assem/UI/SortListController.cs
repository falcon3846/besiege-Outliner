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
        private const float POSITION_ROUND_STEP = 0.1f;
        private const float DYNAMIC_CHECK_INTERVAL = 0.25f;

        private class CategoryCacheEntry
        {
            public string Label;
            public int SortOrder;
        }

        private class KeyEntry
        {
            public string FilterKey;
            public string Label;
            public int SortOrder; // 0: 通常キー, 1: 仮想キー
        }

        private class LogicalItem
        {
            public int PlacementIndex;
            public List<BlockBehaviour> Blocks;
            public BlockBehaviour Rep;
            public Guid RepGuid;
            public string CleanName;
            public bool IsHidden;

            public string BucketKey;
            public string BucketLabel;
            public int SortGroupOrder;
            public int SortIntValue;
            public float SortFloatValue;
            public string SortTextValue;

            public List<CategoryCacheEntry> Categories;
            public string SkinKey;
            public string SkinLabel;
            public int SkinOrder;
            public List<KeyEntry> KeyEntries;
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

        private class RowData
        {
            public bool IsBucketHeader;
            public string BucketKey;
            public string DisplayName;
            public List<List<BlockBehaviour>> MemberEntries;
            public List<BlockBehaviour> BlockEntry;
            public BlockBehaviour Rep;
            public int PlacementIndex;
            public string CachedLabel;
        }

        private static GameObject boundProjectObject;
        private static Dropdown sortDropdown;
        private static Dropdown filterDropdown;
        private static Dropdown subFilterDropdown;
        private static RectTransform scrollViewRect;
        private static RectTransform viewportRect;
        private static RectTransform contentRect;
        private static GameObject scrollBackdrop;

        private static readonly VirtualRowPool rowPool = new VirtualRowPool();
        private static readonly List<RowData> rows = new List<RowData>();
        private static readonly List<VirtualRowLayout> rowLayouts = new List<VirtualRowLayout>();
        private static readonly List<string> activeHeaderBucketKeys = new List<string>();
        private static readonly List<SortSelectableRow> selectableRows = new List<SortSelectableRow>();

        private static readonly Dictionary<string, bool> expandedStates = new Dictionary<string, bool>();
        private static readonly List<SubFilterOption> currentSubFilterOptions = new List<SubFilterOption>();

        private static readonly Dictionary<int, List<CategoryCacheEntry>> categoryByBlockId =
            new Dictionary<int, List<CategoryCacheEntry>>();
        private static readonly Dictionary<string, int> categoryOrderByName = new Dictionary<string, int>();
        private static bool categoryCacheLoaded = false;
        private static bool loggedMissingBlockButtons = false;
        private static float nextCategoryRetryTime = 0f;

        private static SortMode currentMode = SortMode.Name;
        private static FilterMode currentFilterMode = FilterMode.None;
        private static string selectedSubFilterKey = "";

        private static bool suppressDropdownEvents = false;
        private static bool subFilterPlaceholderSet = false;
        private static int lastSubOptionsSignature = 0;

        private static int lastStructureSignature = 0;
        private static int lastVisibilityVersion = -1;
        private static int lastDataVersion = -1;
        private static int lastDynamicSignature = 0;
        private static SortMode lastBuiltMode = SortMode.Name;
        private static FilterMode lastBuiltFilterMode = FilterMode.None;
        private static float nextDynamicCheckTime = 0f;
        private static bool forceRebuild = true;
        private static int lastVisualSelectionVersion = -1;
        private static int lastVisualVisibilityVersion = -1;
        private static bool visualsDirty = true;



        public static bool NeedsImmediateRefresh
        {
            get { return forceRebuild; }
        }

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
                RefreshIfNeeded(null, null);
                return;
            }

            ClearUI();
            boundProjectObject = projectRoot.gameObject;

            Transform sortTabT = projectRoot.Find(SORT_TAB_PATH);
            if (sortTabT == null)
            {
                sortTabT = UIController.FindChildIgnoreCase(projectRoot, "SortTab");
            }

            sortDropdown = BindDropdown(projectRoot, sortTabT, SORT_DROPDOWN_PATH, "SortDropDown", OnSortDropdownChanged);
            filterDropdown = BindDropdown(projectRoot, sortTabT, FILTER_DROPDOWN_PATH, "FilterDropdown", OnFilterDropdownChanged);
            subFilterDropdown = BindDropdown(projectRoot, sortTabT, SUB_FILTER_DROPDOWN_PATH, "SubFilterDropDown", OnSubFilterDropdownChanged);

            ApplyDropdownSelection(currentMode, currentFilterMode);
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

            ElementTemplates.ConfigureScrollViewLayout(svTransform, viewportRect, contentRect);
            contentRect.pivot = new Vector2(contentRect.pivot.x, 1f);
            ElementTemplates.DestroyAllChildren(contentRect);
            scrollBackdrop = ElementTemplates.InstantiateScrollBackdrop(contentRect, "ScrollBackdrop");

            rowPool.Configure(
                contentRect,
                viewportRect,
                scrollViewRect,
                "SortRow",
                false,
                OnRowClicked,
                OnRowHideClicked,
                OnRowExpandClicked,
                OnRowFocusClicked,
                null,
                null,
                null,
                null,
                BindPooledRow,
                UpdatePooledRowVisual
            );

            forceRebuild = true;
            RefreshIfNeeded(null, null);
        }

        public static void ClearUI()
        {
            rowPool.Clear();
            ClearDataLists();
            ElementTemplates.DestroyGameObjectSafe(scrollBackdrop);
            scrollBackdrop = null;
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
            lastVisualSelectionVersion = -1;
            lastVisualVisibilityVersion = -1;
            visualsDirty = true;
            expandedStates.Clear();
            currentMode = SortMode.Name;
            currentFilterMode = FilterMode.None;
            selectedSubFilterKey = "";
        }

        public static void RequestRebuild()
        {
            forceRebuild = true;
        }

        public static bool IsPointerOverOpenDropdown(Vector2 screenPos, Camera uiCam)
        {
            return IsScreenPointInOpenDropdownList(sortDropdown, screenPos, uiCam) ||
                   IsScreenPointInOpenDropdownList(filterDropdown, screenPos, uiCam) ||
                   IsScreenPointInOpenDropdownList(subFilterDropdown, screenPos, uiCam);
        }

        private static bool IsScreenPointInOpenDropdownList(Dropdown dd, Vector2 screenPos, Camera uiCam)
        {
            if (dd == null) return false;
            Transform listT = dd.transform.Find("Dropdown List");
            if (listT == null) return false;
            return UIController.IsScreenPointInRect(listT as RectTransform, screenPos, uiCam);
        }

        public static void GetExpandAllState(out bool hasContainers, out bool anyExpanded)
        {
            hasContainers = false;
            anyExpanded = false;

            for (int i = 0; i < activeHeaderBucketKeys.Count; i++)
            {
                string key = activeHeaderBucketKeys[i];
                if (string.IsNullOrEmpty(key)) continue;

                hasContainers = true;
                if (GetBucketExpanded(key))
                {
                    anyExpanded = true;
                    break;
                }
            }
        }

        public static void ToggleExpandAll()
        {
            bool hasContainers;
            bool anyExpanded;
            GetExpandAllState(out hasContainers, out anyExpanded);
            if (!hasContainers) return;

            bool nextExpanded = !anyExpanded;
            bool changed = false;
            for (int i = 0; i < activeHeaderBucketKeys.Count; i++)
            {
                string key = activeHeaderBucketKeys[i];
                if (string.IsNullOrEmpty(key)) continue;

                if (GetBucketExpanded(key) != nextExpanded)
                {
                    expandedStates[key] = nextExpanded;
                    changed = true;
                }
            }

            if (changed)
            {
                RequestRebuild();
            }
        }

        public static void Tick(Machine machine, List<BlockBehaviour> blocks)
        {
            if (contentRect == null || !ElementTemplates.HasBlockTemplate || !ElementTemplates.HasFileTemplate)
            {
                return;
            }
            if (!Mod.CanUseMod()) return;

            FixOpenDropdownListDirection(sortDropdown);
            FixOpenDropdownListDirection(filterDropdown);
            FixOpenDropdownListDirection(subFilterDropdown);

            if (blocks != null)
            {
                RefreshIfNeeded(machine, blocks);
            }
            rowPool.UpdateViewport();
            UpdateRowVisuals(false);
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

            ElementTemplates.DisableNavigation(dd);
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

        private static void ApplyDropdownSelection(SortMode sortMode, FilterMode filterMode)
        {
            suppressDropdownEvents = true;
            try
            {
                if (sortDropdown != null)
                {
                    int sortIndex = FindSortOptionIndex(sortDropdown, sortMode);
                    if (sortIndex >= 0)
                    {
                        sortDropdown.value = sortIndex;
                        sortDropdown.RefreshShownValue();
                    }
                }

                if (filterDropdown != null)
                {
                    int filterIndex = FindFilterOptionIndex(filterDropdown, filterMode);
                    if (filterIndex >= 0)
                    {
                        filterDropdown.value = filterIndex;
                        filterDropdown.RefreshShownValue();
                    }
                }
            }
            finally
            {
                suppressDropdownEvents = false;
            }
        }

        private static int FindSortOptionIndex(Dropdown dd, SortMode targetMode)
        {
            if (dd == null || dd.options == null || dd.options.Count == 0) return -1;

            for (int i = 0; i < dd.options.Count; i++)
            {
                if (ParseSortModeFromOption(dd.options[i].text, i) == targetMode)
                {
                    return i;
                }
            }

            int fallback = (int)targetMode;
            return (fallback >= 0 && fallback < dd.options.Count) ? fallback : 0;
        }

        private static int FindFilterOptionIndex(Dropdown dd, FilterMode targetMode)
        {
            if (dd == null || dd.options == null || dd.options.Count == 0) return -1;

            for (int i = 0; i < dd.options.Count; i++)
            {
                if (ParseFilterModeFromOption(dd.options[i].text, i) == targetMode)
                {
                    return i;
                }
            }

            int fallback = (int)targetMode;
            return (fallback >= 0 && fallback < dd.options.Count) ? fallback : 0;
        }

        private static SortMode ReadSelectedSortMode()
        {
            if (sortDropdown == null) return SortMode.Name;

            int idx = sortDropdown.value;
            string text = (sortDropdown.options != null && idx >= 0 && idx < sortDropdown.options.Count)
                ? sortDropdown.options[idx].text
                : null;
            return ParseSortModeFromOption(text, idx);
        }

        private static FilterMode ReadSelectedFilterMode()
        {
            if (filterDropdown == null) return FilterMode.None;

            int idx = filterDropdown.value;
            string text = (filterDropdown.options != null && idx >= 0 && idx < filterDropdown.options.Count)
                ? filterDropdown.options[idx].text
                : null;
            return ParseFilterModeFromOption(text, idx);
        }

        private static SortMode ParseSortModeFromOption(string optionText, int index)
        {
            string raw = (optionText != null) ? optionText.Trim().ToLowerInvariant() : "";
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

            if (index >= 0 && index <= (int)SortMode.PositionZ)
            {
                return (SortMode)index;
            }
            return SortMode.Name;
        }

        private static FilterMode ParseFilterModeFromOption(string optionText, int index)
        {
            string raw = (optionText != null) ? optionText.Trim().ToLowerInvariant() : "";
            if (raw == "none" || raw == "all") return FilterMode.None;
            if (raw == "category") return FilterMode.Category;
            if (raw == "name" || raw == "block name") return FilterMode.Name;
            if (raw == "skin") return FilterMode.Skin;
            if (raw == "keybind" || raw == "key") return FilterMode.Keybind;
            if (raw == "visibility") return FilterMode.Visibility;
            if (raw == "group") return FilterMode.Group;
            if (raw == "folder" || raw == "directory") return FilterMode.Folder;

            if (index >= 0 && index <= (int)FilterMode.Folder)
            {
                return (FilterMode)index;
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

        private static void RefreshIfNeeded(Machine machine, List<BlockBehaviour> blocks)
        {
            Machine activeMachine = (machine != null) ? machine : Mod.GetLocalMachine();
            if (activeMachine == null) return;

            List<BlockBehaviour> sourceBlocks = (blocks != null) ? blocks : activeMachine.BuildingBlocks;
            if (sourceBlocks == null) return;

            currentMode = ReadSelectedSortMode();
            currentFilterMode = ReadSelectedFilterMode();

            bool needCategory = (currentMode == SortMode.Category || currentFilterMode == FilterMode.Category);
            bool categoryJustLoaded = needCategory && EnsureCategoryCache();

            int structureSig = ElementTemplates.ComputeStructureSignature(sourceBlocks);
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
            bool staticFiltersPopulated = false;
            int dynamicSig = lastDynamicSignature;

            if (!needRebuild && isDynamicMode && Time.unscaledTime >= nextDynamicCheckTime)
            {
                nextDynamicCheckTime = Time.unscaledTime + DYNAMIC_CHECK_INTERVAL;
                allItems = BuildClassifiedItems(
                    activeMachine,
                    sourceBlocks,
                    currentMode,
                    currentFilterMode,
                    false,
                    out folderEntries
                );
                dynamicSig = ComputeDynamicSignature(allItems, currentMode, currentFilterMode);
                if (dynamicSig != lastDynamicSignature)
                {
                    needRebuild = true;
                }
            }

            if (!needRebuild) return;

            if (allItems == null)
            {
                allItems = BuildClassifiedItems(
                    activeMachine,
                    sourceBlocks,
                    currentMode,
                    currentFilterMode,
                    true,
                    out folderEntries
                );
                staticFiltersPopulated = true;
                dynamicSig = ComputeDynamicSignature(allItems, currentMode, currentFilterMode);
            }
            else if (!staticFiltersPopulated &&
                     (currentFilterMode == FilterMode.Group || currentFilterMode == FilterMode.Folder))
            {
                PopulateGroupAndFolderData(allItems, currentFilterMode, out folderEntries);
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
                if (list[i].Label == label) return;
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
            ClearDataLists();

            RowMetrics fileMetrics = ElementTemplates.FileMetrics;
            RowMetrics blockMetrics = ElementTemplates.BlockMetrics;
            float spacing = ElementTemplates.RowSpacing;
            float cursorY = ElementTemplates.TopPadding;

            if (mode == SortMode.Placement)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    cursorY = AppendBlockRowData(items[i], 0f, "__placement__", blockMetrics, spacing, cursorY);
                }
            }
            else
            {
                bool alwaysShowHeader = (mode == SortMode.Skin ||
                                         mode == SortMode.Keybind ||
                                         mode == SortMode.Visibility);
                List<SortBucket> buckets = GroupIntoBuckets(items, mode, filterMode, filterKey);

                for (int i = 0; i < buckets.Count; i++)
                {
                    SortBucket bucket = buckets[i];
                    if (bucket == null || bucket.Items.Count == 0) continue;

                    // Skin / Keybind / Visibility 以外は、1 個だけの項目はフラット表示
                    if (!alwaysShowHeader && bucket.Items.Count == 1)
                    {
                        cursorY = AppendBlockRowData(bucket.Items[0], 0f, "", blockMetrics, spacing, cursorY);
                        continue;
                    }

                    string stateKey = ((int)mode).ToString() + ":" + bucket.BucketKey;
                    bool isExpanded = GetBucketExpanded(stateKey);
                    activeHeaderBucketKeys.Add(stateKey);

                    List<List<BlockBehaviour>> memberEntries = new List<List<BlockBehaviour>>(bucket.Items.Count);
                    for (int j = 0; j < bucket.Items.Count; j++)
                    {
                        memberEntries.Add(bucket.Items[j].Blocks);
                    }

                    float headerTopY = cursorY;
                    float headerBottomY = headerTopY + fileMetrics.Height;
                    cursorY = headerBottomY + spacing;

                    RowData headerData = new RowData();
                    headerData.IsBucketHeader = true;
                    headerData.BucketKey = stateKey;
                    headerData.DisplayName = bucket.DisplayName;
                    headerData.MemberEntries = memberEntries;
                    rows.Add(headerData);

                    VirtualRowLayout headerLayout = new VirtualRowLayout();
                    headerLayout.IsFileRow = true;
                    headerLayout.TopY = headerTopY;
                    headerLayout.BottomY = headerBottomY;
                    headerLayout.IndentX = 0f;
                    rowLayouts.Add(headerLayout);

                    SortSelectableRow headerSelRow = new SortSelectableRow();
                    headerSelRow.IsBucketHeader = true;
                    headerSelRow.BucketKey = stateKey;
                    headerSelRow.MemberEntries = memberEntries;
                    selectableRows.Add(headerSelRow);

                    if (!isExpanded) continue;

                    for (int j = 0; j < bucket.Items.Count; j++)
                    {
                        cursorY = AppendBlockRowData(
                            bucket.Items[j],
                            MEMBER_INDENT_X,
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
            ClampContentScrollPosition(finalHeight, minHeight);

            if (scrollBackdrop != null)
            {
                scrollBackdrop.transform.SetAsFirstSibling();
            }

            lastVisualSelectionVersion = BlockSelectionHelper.SelectionVersion;
            lastVisualVisibilityVersion = BlockVisibilityHelper.VisibilityVersion;
            visualsDirty = false;

            HashSet<BlockBehaviour> selectedSet = BlockSelectionHelper.BuildSelectedSet();
            rowPool.SetLayoutsAndRefresh(rowLayouts, selectedSet);
        }

        private static float AppendBlockRowData(
            LogicalItem item,
            float indentX,
            string parentBucketKey,
            RowMetrics metrics,
            float spacing,
            float cursorY)
        {
            if (item == null || item.Blocks == null || item.Blocks.Count == 0 || item.Rep == null)
            {
                return cursorY;
            }

            float topY = cursorY;
            float bottomY = topY + metrics.Height;
            cursorY = bottomY + spacing;

            RowData data = new RowData();
            data.IsBucketHeader = false;
            data.BucketKey = parentBucketKey;
            data.BlockEntry = item.Blocks;
            data.Rep = item.Rep;
            data.PlacementIndex = item.PlacementIndex;
            rows.Add(data);

            VirtualRowLayout layout = new VirtualRowLayout();
            layout.IsFileRow = false;
            layout.TopY = topY;
            layout.BottomY = bottomY;
            layout.IndentX = indentX;
            rowLayouts.Add(layout);

            SortSelectableRow selRow = new SortSelectableRow();
            selRow.IsBucketHeader = false;
            selRow.BucketKey = parentBucketKey;
            selRow.RepGuid = item.RepGuid;
            selRow.Blocks = item.Blocks;
            selectableRows.Add(selRow);

            return cursorY;
        }

        private static void ClampContentScrollPosition(float contentHeight, float viewportHeight)
        {
            if (contentRect == null) return;
            if (!Mathf.Approximately(contentRect.anchorMin.y, 1f) || !Mathf.Approximately(contentRect.anchorMax.y, 1f))
            {
                return;
            }

            float maxScroll = Mathf.Max(0f, contentHeight - viewportHeight);
            Vector2 pos = contentRect.anchoredPosition;
            float clampedY = Mathf.Clamp(pos.y, 0f, maxScroll);
            if (!Mathf.Approximately(pos.y, clampedY))
            {
                contentRect.anchoredPosition = new Vector2(pos.x, clampedY);
            }
        }

        // ------------------------------------------------------------------
        // 仮想プール行コールバック
        // ------------------------------------------------------------------

        private static void BindPooledRow(int dataIndex, PooledRowItem item)
        {
            if (dataIndex < 0 || dataIndex >= rows.Count || item == null) return;

            RowData data = rows[dataIndex];
            if (data == null) return;

            if (data.CachedLabel == null)
            {
                if (data.IsBucketHeader)
                {
                    int cnt = (data.MemberEntries != null) ? data.MemberEntries.Count : 0;
                    data.CachedLabel = data.DisplayName + " (" + cnt + ")";
                }
                else
                {
                    int partCount = (data.BlockEntry != null) ? data.BlockEntry.Count : 1;
                    data.CachedLabel = ElementTemplates.FormatBlockLabel(data.PlacementIndex, data.Rep, partCount);
                }
            }

            if (item.LabelText != null && item.LabelText.text != data.CachedLabel)
            {
                item.LabelText.text = data.CachedLabel;
            }

            if (data.IsBucketHeader && item.ExpandIconRect != null)
            {
                bool isExpanded = GetBucketExpanded(data.BucketKey);
                float angleZ = isExpanded ? 0f : UIController.COLLAPSED_ICON_ANGLE_Z;
                Vector3 euler = item.ExpandIconRect.localEulerAngles;
                if (!Mathf.Approximately(euler.z, angleZ))
                {
                    item.ExpandIconRect.localEulerAngles = new Vector3(0f, 0f, angleZ);
                }
            }
        }

        private static void UpdatePooledRowVisual(
            int dataIndex,
            PooledRowItem item,
            HashSet<BlockBehaviour> selectedSet)
        {
            if (dataIndex < 0 || dataIndex >= rows.Count || item == null) return;

            RowData data = rows[dataIndex];
            if (data == null) return;

            if (data.IsBucketHeader)
            {
                bool isExplicitSelected = BlockSelectionHelper.IsSortBucketSelected(data.BucketKey);

                if (!ElementTemplates.UpdateContainerHeaderVisual(
                    data.MemberEntries,
                    isExplicitSelected,
                    false,
                    item.BackgroundImage,
                    item.NormalColor,
                    item.LabelText,
                    item.NormalTextColor,
                    item.HideButton,
                    selectedSet))
                {
                    forceRebuild = true;
                }
            }
            else
            {
                if (!ElementTemplates.UpdateBlockRowVisual(
                    data.BlockEntry,
                    item.BackgroundImage,
                    item.NormalColor,
                    item.LabelText,
                    item.NormalTextColor,
                    item.HideButton,
                    selectedSet))
                {
                    forceRebuild = true;
                }
            }
        }

        private static void OnRowClicked(int dataIndex)
        {
            if (dataIndex < 0 || dataIndex >= selectableRows.Count) return;

            BlockSelectionHelper.HandleSortListClick(dataIndex, selectableRows);
            visualsDirty = true;
        }

        private static void OnRowHideClicked(int dataIndex)
        {
            if (dataIndex < 0 || dataIndex >= rows.Count) return;

            RowData data = rows[dataIndex];
            if (data == null) return;

            if (data.IsBucketHeader)
            {
                bool nextHide = !ElementTemplates.AreAllEntriesHidden(data.MemberEntries);
                BlockVisibilityHelper.SetGroupHidden(data.MemberEntries, nextHide);
            }
            else
            {
                bool nextHide = !BlockVisibilityHelper.IsEntryHidden(data.BlockEntry);
                BlockVisibilityHelper.SetEntryHidden(data.BlockEntry, nextHide);
            }
        }

        private static void OnRowExpandClicked(int dataIndex)
        {
            if (dataIndex < 0 || dataIndex >= rows.Count) return;

            RowData data = rows[dataIndex];
            if (data == null || !data.IsBucketHeader || string.IsNullOrEmpty(data.BucketKey)) return;

            bool nextExpanded = !GetBucketExpanded(data.BucketKey);
            expandedStates[data.BucketKey] = nextExpanded;
            RequestRebuild();
        }

        private static void OnRowFocusClicked(int dataIndex)
        {
            if (dataIndex < 0 || dataIndex >= rows.Count) return;

            RowData data = rows[dataIndex];
            if (data == null || data.IsBucketHeader || data.Rep == null) return;

            CameraHelper.FocusBlock(data.Rep);
        }

        private static void UpdateRowVisuals(bool force)
        {
            if (rows.Count == 0) return;

            int selVer = BlockSelectionHelper.SelectionVersion;
            int visVer = BlockVisibilityHelper.VisibilityVersion;
            if (!force &&
                !visualsDirty &&
                selVer == lastVisualSelectionVersion &&
                visVer == lastVisualVisibilityVersion)
            {
                return;
            }

            lastVisualSelectionVersion = selVer;
            lastVisualVisibilityVersion = visVer;
            visualsDirty = false;

            HashSet<BlockBehaviour> selectedSet = BlockSelectionHelper.BuildSelectedSet();
            rowPool.UpdateVisibleVisuals(selectedSet);
        }

        // ------------------------------------------------------------------
        // 分類・サブフィルター構築・絞り込み
        // ------------------------------------------------------------------

        private static List<LogicalItem> BuildClassifiedItems(
            Machine machine,
            List<BlockBehaviour> blocks,
            SortMode sortMode,
            FilterMode filterMode,
            bool includeStaticFilters,
            out List<FolderTreeEntry> folderEntries)
        {
            folderEntries = null;
            List<LogicalItem> items = new List<LogicalItem>();
            if (machine == null || blocks == null) return items;

            List<List<BlockBehaviour>> logicalEntries = BlockSelectionHelper.BuildLogicalEntries(blocks);
            Transform machineRoot = machine.BuildingMachine;

            bool needCleanName = (sortMode == SortMode.Name ||
                                  sortMode == SortMode.BlockId ||
                                  filterMode == FilterMode.Name);
            bool needCategory = (sortMode == SortMode.Category || filterMode == FilterMode.Category);
            bool needSkin = (sortMode == SortMode.Skin || filterMode == FilterMode.Skin);
            bool needKeybind = (sortMode == SortMode.Keybind || filterMode == FilterMode.Keybind);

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
                if (needCleanName)
                {
                    item.CleanName = GetCleanBlockName(rep);
                }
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
                    item.KeyEntries = CollectKeyEntries(rep);
                }

                AssignSortKey(item, machineRoot, sortMode);
                items.Add(item);
            }

            if (includeStaticFilters &&
                (filterMode == FilterMode.Group || filterMode == FilterMode.Folder))
            {
                PopulateGroupAndFolderData(items, filterMode, out folderEntries);
            }

            return items;
        }

        private static void PopulateGroupAndFolderData(
            List<LogicalItem> items,
            FilterMode filterMode,
            out List<FolderTreeEntry> folderEntries)
        {
            folderEntries = null;
            if (items == null) return;

            if (filterMode == FilterMode.Group)
            {
                Dictionary<Guid, List<string>> groupsByGuid = BuildGroupsByGuidMap();
                for (int i = 0; i < items.Count; i++)
                {
                    LogicalItem item = items[i];
                    List<string> gIds;
                    if (item.RepGuid != Guid.Empty && groupsByGuid.TryGetValue(item.RepGuid, out gIds))
                    {
                        item.GroupIds = gIds;
                    }
                }
            }
            else if (filterMode == FilterMode.Folder)
            {
                HashSet<Guid> activeRepGuids = new HashSet<Guid>();
                for (int i = 0; i < items.Count; i++)
                {
                    if (items[i].RepGuid != Guid.Empty)
                    {
                        activeRepGuids.Add(items[i].RepGuid);
                    }
                }

                Dictionary<Guid, HashSet<string>> ancestorFoldersByGuid;
                HashSet<Guid> nonRootGuids;
                folderEntries = BuildFolderTreeData(activeRepGuids, out ancestorFoldersByGuid, out nonRootGuids);

                for (int i = 0; i < items.Count; i++)
                {
                    LogicalItem item = items[i];
                    HashSet<string> anc;
                    if (item.RepGuid != Guid.Empty && ancestorFoldersByGuid.TryGetValue(item.RepGuid, out anc))
                    {
                        item.AncestorFolderIds = anc;
                    }
                    item.IsInRootFolder = (item.RepGuid == Guid.Empty || !nonRootGuids.Contains(item.RepGuid));
                }
            }
        }

        private static void AssignSortKey(LogicalItem item, Transform machineRoot, SortMode mode)
        {
            BlockBehaviour rep = item.Rep;

            switch (mode)
            {
                case SortMode.Placement:
                case SortMode.Keybind:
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
                    if (item.KeyEntries == null || item.KeyEntries.Count == 0)
                    {
                        AddOrIncrementOption(map, options, "kb_none", "no key", 2);
                    }
                    else
                    {
                        for (int k = 0; k < item.KeyEntries.Count; k++)
                        {
                            KeyEntry ke = item.KeyEntries[k];
                            AddOrIncrementOption(map, options, ke.FilterKey, ke.Label, ke.SortOrder);
                        }
                    }
                }
            }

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
                        if (("cat_" + item.Categories[c].Label) == filterKey) return true;
                    }
                    return false;

                case FilterMode.Name:
                    return ("name_" + item.CleanName.ToLowerInvariant()) == filterKey;

                case FilterMode.Skin:
                    return item.SkinKey == filterKey;

                case FilterMode.Keybind:
                    if (filterKey == "kb_none")
                    {
                        return (item.KeyEntries == null || item.KeyEntries.Count == 0);
                    }
                    if (item.KeyEntries == null) return false;
                    for (int k = 0; k < item.KeyEntries.Count; k++)
                    {
                        if (item.KeyEntries[k].FilterKey == filterKey) return true;
                    }
                    return false;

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
                if (f == null || string.IsNullOrEmpty(f.Id) || !visitedFolders.Add(f.Id)) continue;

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

                        AddItemToBucket(map, buckets, bucketKey, cat.Label, cat.SortOrder, 0, 0f, cat.Label, item);
                    }
                    continue;
                }

                if (mode == SortMode.Keybind)
                {
                    bool restrictToFiltered = (filterMode == FilterMode.Keybind && !string.IsNullOrEmpty(filterKey));
                    if (item.KeyEntries == null || item.KeyEntries.Count == 0)
                    {
                        if (!restrictToFiltered || filterKey == "kb_none")
                        {
                            AddItemToBucket(map, buckets, "kb_none", "no key", 2, 0, 0f, "no key", item);
                        }
                        continue;
                    }

                    for (int k = 0; k < item.KeyEntries.Count; k++)
                    {
                        KeyEntry ke = item.KeyEntries[k];
                        if (restrictToFiltered && ke.FilterKey != filterKey) continue;

                        AddItemToBucket(map, buckets, ke.FilterKey, ke.Label, ke.SortOrder, 0, 0f, ke.Label, item);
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

        private static List<KeyEntry> CollectKeyEntries(BlockBehaviour rep)
        {
            List<KeyEntry> entries = new List<KeyEntry>();
            if (rep == null || rep.MapperTypes == null) return entries;

            HashSet<string> seenFilterKeys = new HashSet<string>();

            for (int i = 0; i < rep.MapperTypes.Count; i++)
            {
                MKey mkey = rep.MapperTypes[i] as MKey;
                if (mkey == null) continue;

                if (mkey.useMessage)
                {
                    AddEmulationMessageEntries(mkey, seenFilterKeys, entries);
                }
                else
                {
                    for (int k = 0; k < mkey.KeysCount; k++)
                    {
                        KeyCode code = mkey.GetKey(k);
                        if (code == KeyCode.None) continue;

                        string label = FormatKeyCode(code);
                        if (string.IsNullOrEmpty(label)) continue;

                        string filterKey = "kb_" + label.ToLowerInvariant();
                        if (!seenFilterKeys.Add(filterKey)) continue;

                        KeyEntry ke = new KeyEntry();
                        ke.FilterKey = filterKey;
                        ke.Label = label;
                        ke.SortOrder = 0;
                        entries.Add(ke);
                    }
                }
            }

            entries.Sort(CompareKeyEntries);
            return entries;
        }

        private static void AddEmulationMessageEntries(
            MKey mkey,
            HashSet<string> seenFilterKeys,
            List<KeyEntry> destination)
        {
            if (mkey == null || mkey.message == null) return;

            for (int m = 0; m < mkey.message.Length; m++)
            {
                string raw = mkey.message[m];
                if (string.IsNullOrEmpty(raw)) continue;

                string[] parts = raw.Split(';');
                for (int p = 0; p < parts.Length; p++)
                {
                    string name = parts[p].Trim();
                    if (string.IsNullOrEmpty(name)) continue;

                    string filterKey = "vkb_" + name.ToLowerInvariant();
                    if (!seenFilterKeys.Add(filterKey)) continue;

                    KeyEntry ke = new KeyEntry();
                    ke.FilterKey = filterKey;
                    ke.Label = "[" + name + "]";
                    ke.SortOrder = 1;
                    destination.Add(ke);
                }
            }
        }

        private static int CompareKeyEntries(KeyEntry a, KeyEntry b)
        {
            int c = a.SortOrder.CompareTo(b.SortOrder);
            if (c != 0) return c;
            return string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase);
        }

        private static string FormatKeyCode(KeyCode code)
        {
            string raw = code.ToString();
            if (raw.StartsWith("Alpha") && raw.Length == 6) return raw.Substring(5);
            if (raw.StartsWith("Keypad")) return "Num" + raw.Substring(6);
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

        private static int ComputeDynamicSignature(
            List<LogicalItem> items,
            SortMode sortMode,
            FilterMode filterMode)
        {
            bool includeKeyEntries = (sortMode == SortMode.Keybind || filterMode == FilterMode.Keybind);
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

                    if (includeKeyEntries)
                    {
                        int kc = (item.KeyEntries != null) ? item.KeyEntries.Count : 0;
                        hash = hash * 31 + kc;
                        for (int k = 0; k < kc; k++)
                        {
                            hash = hash * 31 + item.KeyEntries[k].FilterKey.GetHashCode();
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
            return false;
        }

        private static void ClearDataLists()
        {
            rows.Clear();
            rowLayouts.Clear();
            activeHeaderBucketKeys.Clear();
            selectableRows.Clear();
        }
    }
}