using Besiege.UI;
using Besiege.UI.Serialization;
using Modding;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace OutlinerSpace
{
    public static class UIController
    {
        public const string PROJECT_NAME = "OutlinerUI";
        public const float COLLAPSED_ICON_ANGLE_Z = 90f;

        private const string HUD_TOP_LEFT_PATH = "HUD/TopBar/Align (Top Left)";
        private const string HEADER_NAME = "Header";
        private const string HEADER_TOGGLE_PATH = "Header/IconButton";
        private const string HEADER_ICON_REL_PATH = "Icon";
        private const string MAIN_PANEL_NAME = "MainPanel";
        private const string RENAME_WINDOW_PATH = "MainPanel/RenameWindow";
        private const string SHOW_ALL_BUTTON_PATH = "MainPanel/ShowAllButton";
        private const string EXPAND_ALL_BUTTON_PATH = "MainPanel/ExpandButton";

        private const string COLLAPSE_ALL_LABEL = "collapse all";
        private const string EXPAND_ALL_LABEL = "expand all";

        private static readonly Vector3 HUD_LOCAL_OFFSET = new Vector3(0.1f, -0.9f, 8f);

        private static GameObject currentProjectObject;
        private static GameObject boundToggleProjectObject;
        private static GameObject mainPanelObject;
        private static RectTransform headerRect;
        private static RectTransform mainPanelRect;
        private static RectTransform renameWindowRect;
        private static RectTransform headerIconRect;
        private static bool isMainPanelOpen = true;
        private static CanvasGroup rootCanvasGroup;
        private static Canvas cachedRootCanvas;
        private static Camera cachedHudCamera;

        private static Button expandAllButton;
        private static Text expandAllButtonText;
        private static bool hasCachedExpandState = false;
        private static TabType lastExpandTab = TabType.Group;
        private static bool lastHasExpandable = false;
        private static bool lastAnyExpanded = false;

        public static GameObject CurrentProjectObject
        {
            get { return currentProjectObject; }
        }

        public static bool IsMainPanelOpen
        {
            get { return isMainPanelOpen; }
        }

        public static void RegisterSprites()
        {
            RegisterSpriteSafe("LinesIcon", "lines-icon");
            RegisterSpriteSafe("EyeIcon", "eye-icon");
            RegisterSpriteSafe("Eye2Icon", "eye2-icon");
            RegisterSpriteSafe("ArrowDIcon", "arrowD-icon");
            RegisterSpriteSafe("BlockIcon", "block-icon");
            RegisterSpriteSafe("FileIcon", "file-icon");
        }

        private static void RegisterSpriteSafe(string spriteName, string textureResourceName)
        {
            Texture2D tex = ModResource.GetTexture(textureResourceName);
            if (tex == null)
            {
                ModConsole.Log("Outliner : テクスチャ '" + textureResourceName + "' が見つかりません（Mod.xml を確認）。");
                return;
            }
            Make.RegisterSprite(Mod.MOD_NAME, spriteName, tex);
        }

        public static void ClearUI()
        {
            CameraHelper.Clear();
            BlockVisibilityHelper.ClearHiddenRecords();
            WarningOffsetController.Clear();
            RenameWindowController.ClearUI();
            HierarchyActionController.ClearUI();
            GroupActionController.ClearUI();
            TabController.ClearUI();
            ListController.ClearUI();
            GroupListController.ClearUI();
            SortListController.ClearUI();
            ElementTemplates.Clear();

            boundToggleProjectObject = null;
            mainPanelObject = null;
            headerRect = null;
            mainPanelRect = null;
            renameWindowRect = null;
            headerIconRect = null;
            currentProjectObject = null;
            expandAllButton = null;
            expandAllButtonText = null;
            hasCachedExpandState = false;
            lastExpandTab = TabType.Group;
            lastHasExpandable = false;
            lastAnyExpanded = false;

            if (rootCanvasGroup != null)
            {
                rootCanvasGroup.blocksRaycasts = true;
            }
            rootCanvasGroup = null;
            cachedRootCanvas = null;
            cachedHudCamera = null;
        }

        public static void HandleSceneChanged(Scene newScene)
        {
            if (Mod.SceneNotPlayable())
            {
                OutlinerSaveHelper.ResetForUnplayableScene();
                ClearUI();
                return;
            }

            if (currentProjectObject != null && currentProjectObject.scene == newScene)
            {
                SetProjectVisible(!StatMaster.levelSimulating);
                OutlinerSaveHelper.ScheduleSceneAutoRestore();
                RequestAllPanelsRefresh();
                return;
            }

            ClearUI();
            LoadUI();
            OutlinerSaveHelper.ScheduleSceneAutoRestore();
        }

        public static void LoadUI()
        {
            if (Mod.SceneNotPlayable()) return;

            try
            {
                Transform hudParent = FindHudObject(HUD_TOP_LEFT_PATH);
                if (hudParent == null)
                {
                    ModConsole.Log("Outliner : '" + HUD_TOP_LEFT_PATH + "' が見つかりません。");
                }

                if (hudParent != null)
                {
                    GameObject existing = FindExistingProject(hudParent);
                    if (existing != null)
                    {
                        currentProjectObject = existing;
                        EnsureRootCanvasGroup(currentProjectObject);
                        SetProjectVisible(!StatMaster.levelSimulating);
                        BindSubControllers(currentProjectObject.transform);
                        return;
                    }
                }
                else if (currentProjectObject != null)
                {
                    return;
                }

                var loaded = (hudParent != null)
                    ? Make.LoadProject(Mod.MOD_NAME, PROJECT_NAME, hudParent)
                    : Make.LoadProject(Mod.MOD_NAME, PROJECT_NAME);

                if (loaded == null)
                {
                    ModConsole.Log("Outliner : UIプロジェクト '" + PROJECT_NAME + "' が読み込めませんでした。");
                    return;
                }

                Project project = loaded.GetComponent<Project>();
                if (project == null)
                {
                    ModConsole.Log("Outliner : Project コンポーネントが見つかりません。");
                    return;
                }

                currentProjectObject = project.gameObject;
                EnsureRootCanvasGroup(currentProjectObject);

                if (hudParent != null)
                {
                    currentProjectObject.transform.localPosition = HUD_LOCAL_OFFSET;
                }

                SetProjectVisible(!StatMaster.levelSimulating);
                BindSubControllers(currentProjectObject.transform);
            }
            catch (Exception e)
            {
                ModConsole.Log("Outliner : UI読み込みをスキップ / " + e.Message);
            }
        }

        public static void SetProjectVisible(bool visible)
        {
            if (currentProjectObject == null) return;

            if (currentProjectObject.activeSelf != visible)
            {
                currentProjectObject.SetActive(visible);
            }
        }

        public static void ToggleMainPanel()
        {
            SetMainPanelOpen(!isMainPanelOpen);
        }

        public static void SetMainPanelOpen(bool open)
        {
            isMainPanelOpen = open;

            if (!open)
            {
                RenameWindowController.Close();
            }

            if (mainPanelObject != null && mainPanelObject.activeSelf != open)
            {
                mainPanelObject.SetActive(open);
            }

            if (headerIconRect != null)
            {
                float angleZ = open ? 0f : COLLAPSED_ICON_ANGLE_Z;
                headerIconRect.localEulerAngles = new Vector3(0f, 0f, angleZ);
            }

            if (open)
            {
                RequestAllPanelsRefresh();
            }
        }

        public static bool IsPointerOverOutlinerRect(Vector2 screenPos)
        {
            if (currentProjectObject == null || !currentProjectObject.activeInHierarchy)
            {
                return false;
            }

            Camera uiCam = GetUiEventCamera();

            if (IsScreenPointInRect(headerRect, screenPos, uiCam))
            {
                return true;
            }

            if (isMainPanelOpen)
            {
                if (IsScreenPointInRect(mainPanelRect, screenPos, uiCam))
                {
                    return true;
                }
                if (IsScreenPointInRect(renameWindowRect, screenPos, uiCam))
                {
                    return true;
                }
                if (TabController.CurrentTab == TabType.Sort &&
                    SortListController.IsPointerOverOpenDropdown(screenPos, uiCam))
                {
                    return true;
                }
            }

            return false;
        }

        public static bool IsScreenPointInRect(RectTransform rt, Vector2 screenPos, Camera uiCam)
        {
            if (rt == null || !rt.gameObject.activeInHierarchy) return false;
            return RectTransformUtility.RectangleContainsScreenPoint(rt, screenPos, uiCam);
        }

        public static void ForceRefreshExpandAllButton()
        {
            hasCachedExpandState = false;
            UpdateExpandAllButton();
        }

        public static void UpdateExpandAllButton()
        {
            if (expandAllButton == null && expandAllButtonText == null) return;

            TabType tab = TabController.CurrentTab;
            bool hasContainers = false;
            bool anyExpanded = false;

            if (tab == TabType.Hierarchy)
            {
                GetHierarchyExpandAllState(out hasContainers, out anyExpanded);
            }
            else if (tab == TabType.Group)
            {
                GroupListController.GetExpandAllState(out hasContainers, out anyExpanded);
            }
            else if (tab == TabType.Sort)
            {
                SortListController.GetExpandAllState(out hasContainers, out anyExpanded);
            }

            if (hasCachedExpandState &&
                tab == lastExpandTab &&
                hasContainers == lastHasExpandable &&
                anyExpanded == lastAnyExpanded)
            {
                return;
            }

            hasCachedExpandState = true;
            lastExpandTab = tab;
            lastHasExpandable = hasContainers;
            lastAnyExpanded = anyExpanded;

            if (expandAllButton != null)
            {
                expandAllButton.interactable = hasContainers;
            }

            if (expandAllButtonText != null)
            {
                expandAllButtonText.text = (!hasContainers || anyExpanded)
                    ? COLLAPSE_ALL_LABEL
                    : EXPAND_ALL_LABEL;
            }
        }

        private static void EnsureRootCanvasGroup(GameObject projectObj)
        {
            if (projectObj == null) return;

            rootCanvasGroup = projectObj.GetComponent<CanvasGroup>();
            if (rootCanvasGroup == null)
            {
                rootCanvasGroup = projectObj.AddComponent<CanvasGroup>();
            }
            rootCanvasGroup.blocksRaycasts = true;
            cachedRootCanvas = projectObj.GetComponentInParent<Canvas>();
            cachedHudCamera = null;
        }

        private static Camera GetUiEventCamera()
        {
            if (cachedRootCanvas == null && currentProjectObject != null)
            {
                cachedRootCanvas = currentProjectObject.GetComponentInParent<Canvas>();
            }

            if (cachedRootCanvas != null)
            {
                if (cachedRootCanvas.renderMode == RenderMode.ScreenSpaceOverlay)
                {
                    return null;
                }
                if (cachedRootCanvas.worldCamera != null)
                {
                    return cachedRootCanvas.worldCamera;
                }
            }

            if (currentProjectObject != null)
            {
                return GetHudCamera(1 << currentProjectObject.layer);
            }
            return null;
        }

        private static void RequestAllPanelsRefresh()
        {
            ListController.RequestRebuild();
            GroupListController.RequestRebuild();
            SortListController.RequestRebuild();
            GroupActionController.ForceRefreshButtonLabel();
            ForceRefreshExpandAllButton();
        }

        private static void BindSubControllers(Transform projectRoot)
        {
            ElementTemplates.Bind(projectRoot);
            BindMainPanelControls(projectRoot);
            WarningOffsetController.BindUI(projectRoot);
            RenameWindowController.BindUI(projectRoot);
            HierarchyActionController.BindUI(projectRoot);
            GroupActionController.BindUI(projectRoot);
            TabController.BindUI(projectRoot);
            ListController.BindUI(projectRoot);
            GroupListController.BindUI(projectRoot);
            SortListController.BindUI(projectRoot);
            ForceRefreshExpandAllButton();
        }

        private static void BindMainPanelControls(Transform projectRoot)
        {
            if (projectRoot == null) return;

            if (boundToggleProjectObject == projectRoot.gameObject)
            {
                SetMainPanelOpen(isMainPanelOpen);
                return;
            }
            boundToggleProjectObject = projectRoot.gameObject;

            Transform headerT = projectRoot.Find(HEADER_NAME);
            if (headerT == null)
            {
                headerT = FindChildIgnoreCase(projectRoot, HEADER_NAME);
            }
            headerRect = (headerT != null) ? headerT.GetComponent<RectTransform>() : null;

            Transform panelT = projectRoot.Find(MAIN_PANEL_NAME);
            if (panelT == null)
            {
                panelT = FindChildIgnoreCase(projectRoot, MAIN_PANEL_NAME);
            }
            mainPanelObject = (panelT != null) ? panelT.gameObject : null;
            mainPanelRect = (panelT != null) ? panelT.GetComponent<RectTransform>() : null;
            if (mainPanelObject == null)
            {
                ModConsole.Log("Outliner : '" + MAIN_PANEL_NAME + "' が見つかりません。");
            }

            Transform renameT = projectRoot.Find(RENAME_WINDOW_PATH);
            if (renameT == null)
            {
                renameT = FindChildIgnoreCase(projectRoot, "RenameWindow");
            }
            renameWindowRect = (renameT != null) ? renameT.GetComponent<RectTransform>() : null;

            Transform toggleBtnT = projectRoot.Find(HEADER_TOGGLE_PATH);
            if (toggleBtnT == null)
            {
                toggleBtnT = FindChildIgnoreCase(projectRoot, "IconButton");
            }
            if (toggleBtnT != null)
            {
                Transform iconT = toggleBtnT.Find(HEADER_ICON_REL_PATH);
                if (iconT == null)
                {
                    iconT = FindChildIgnoreCase(toggleBtnT, HEADER_ICON_REL_PATH);
                }
                headerIconRect = (iconT != null) ? iconT.GetComponent<RectTransform>() : null;

                Button toggleBtn = toggleBtnT.GetComponent<Button>();
                if (toggleBtn != null)
                {
                    ElementTemplates.DisableNavigation(toggleBtn);
                    toggleBtn.onClick.AddListener(ToggleMainPanel);
                }
                else
                {
                    ModConsole.Log("Outliner : '" + HEADER_TOGGLE_PATH + "' に Button コンポーネントがありません。");
                }
            }
            else
            {
                ModConsole.Log("Outliner : '" + HEADER_TOGGLE_PATH + "' が見つかりません。");
            }

            Transform showAllT = projectRoot.Find(SHOW_ALL_BUTTON_PATH);
            if (showAllT == null)
            {
                showAllT = FindChildIgnoreCase(projectRoot, "ShowAllButton");
            }
            if (showAllT != null)
            {
                Button showAllBtn = showAllT.GetComponent<Button>();
                if (showAllBtn != null)
                {
                    ElementTemplates.DisableNavigation(showAllBtn);
                    showAllBtn.onClick.AddListener(OnShowAllClicked);
                }
                else
                {
                    ModConsole.Log("Outliner : '" + SHOW_ALL_BUTTON_PATH + "' に Button コンポーネントがありません。");
                }
            }
            else
            {
                ModConsole.Log("Outliner : '" + SHOW_ALL_BUTTON_PATH + "' が見つかりません。");
            }

            BindExpandAllButton(projectRoot, panelT);
            SetMainPanelOpen(isMainPanelOpen);
        }

        private static void BindExpandAllButton(Transform projectRoot, Transform mainPanelT)
        {
            // ElementFile 側の ExpandButton と混ざらないよう MainPanel 直下のみを検索
            Transform btnTransform = projectRoot.Find(EXPAND_ALL_BUTTON_PATH);
            if (btnTransform == null && mainPanelT != null)
            {
                btnTransform = FindDirectChildIgnoreCase(mainPanelT, "ExpandButton");
            }
            if (btnTransform == null)
            {
                ModConsole.Log("Outliner : '" + EXPAND_ALL_BUTTON_PATH + "' が見つかりません。");
                return;
            }

            Button btn = btnTransform.GetComponent<Button>();
            if (btn == null)
            {
                ModConsole.Log("Outliner : '" + EXPAND_ALL_BUTTON_PATH + "' に Button コンポーネントがありません。");
                return;
            }

            ElementTemplates.DisableNavigation(btn);
            btn.onClick.AddListener(OnExpandAllClicked);
            expandAllButton = btn;

            Transform textT = btnTransform.Find("Text");
            if (textT != null)
            {
                expandAllButtonText = textT.GetComponent<Text>();
            }
            if (expandAllButtonText == null)
            {
                expandAllButtonText = btnTransform.GetComponentInChildren<Text>(true);
            }
        }

        private static void OnExpandAllClicked()
        {
            if (StatMaster.levelSimulating) return;
            if (!Mod.CanUseMod()) return;

            TabType tab = TabController.CurrentTab;
            if (tab == TabType.Hierarchy)
            {
                ToggleHierarchyExpandAll();
            }
            else if (tab == TabType.Group)
            {
                GroupListController.ToggleExpandAll();
            }
            else if (tab == TabType.Sort)
            {
                SortListController.ToggleExpandAll();
            }

            ForceRefreshExpandAllButton();
        }

        private static void GetHierarchyExpandAllState(out bool hasContainers, out bool anyExpanded)
        {
            hasContainers = false;
            anyExpanded = false;

            List<OutlinerFolderData> folders = OutlinerState.CurrentData.Folders;
            if (folders == null) return;

            for (int i = 0; i < folders.Count; i++)
            {
                OutlinerFolderData f = folders[i];
                if (f == null) continue;

                hasContainers = true;
                if (f.IsExpanded)
                {
                    anyExpanded = true;
                    break;
                }
            }
        }

        private static void ToggleHierarchyExpandAll()
        {
            bool hasContainers;
            bool anyExpanded;
            GetHierarchyExpandAllState(out hasContainers, out anyExpanded);
            if (!hasContainers) return;

            bool nextExpanded = !anyExpanded;
            bool changed = false;
            List<OutlinerFolderData> folders = OutlinerState.CurrentData.Folders;
            for (int i = 0; i < folders.Count; i++)
            {
                OutlinerFolderData f = folders[i];
                if (f != null && f.IsExpanded != nextExpanded)
                {
                    f.IsExpanded = nextExpanded;
                    changed = true;
                }
            }

            if (changed)
            {
                OutlinerState.MarkDirty();
                ListController.RequestRebuild();
            }
        }

        private static void OnShowAllClicked()
        {
            if (StatMaster.levelSimulating) return;
            if (!Mod.CanUseMod()) return;

            BlockVisibilityHelper.RestoreAllHiddenBlocks();
        }

        private static GameObject FindExistingProject(Transform parent)
        {
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform child = parent.GetChild(i);
                if (child == null) continue;
                if (string.Equals(child.name, PROJECT_NAME, StringComparison.OrdinalIgnoreCase))
                {
                    return child.gameObject;
                }
            }
            return null;
        }

        private static Transform FindDirectChildIgnoreCase(Transform parent, string targetName)
        {
            if (parent == null || string.IsNullOrEmpty(targetName)) return null;

            Transform direct = parent.Find(targetName);
            if (direct != null) return direct;

            for (int i = 0; i < parent.childCount; i++)
            {
                Transform child = parent.GetChild(i);
                if (child != null && string.Equals(child.name, targetName, StringComparison.OrdinalIgnoreCase))
                {
                    return child;
                }
            }
            return null;
        }

        public static Transform FindHudObject(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;

            string[] parts = path.Split(new char[] { '/' }, 2);
            string rootName = parts[0];

            Scene activeScene = SceneManager.GetActiveScene();
            Transform[] allTransforms = Resources.FindObjectsOfTypeAll<Transform>();
            Transform root = null;

            for (int i = 0; i < allTransforms.Length; i++)
            {
                Transform t = allTransforms[i];
                if (t == null || t.parent != null) continue;
                if (t.name != rootName) continue;

                if (t.gameObject.scene == activeScene)
                {
                    root = t;
                    break;
                }
                if (root == null)
                {
                    root = t;
                }
            }

            if (root == null || parts.Length < 2)
            {
                return root;
            }

            return root.Find(parts[1]);
        }

        public static Transform FindChildIgnoreCase(Transform parent, string targetName)
        {
            if (parent == null || string.IsNullOrEmpty(targetName)) return null;

            Transform[] children = parent.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < children.Length; i++)
            {
                if (children[i] == parent) continue;
                if (string.Equals(children[i].name, targetName, StringComparison.OrdinalIgnoreCase))
                {
                    return children[i];
                }
            }
            return null;
        }

        public static void UpdateInputBlocking()
        {
            if (currentProjectObject == null || !currentProjectObject.activeInHierarchy) return;

            // InputField 以外の Outliner ボタンに残った uGUI フォーカスを解除（Enter / Space 誤爆防止）
            if (EventSystem.current != null && !Input.GetMouseButton(0))
            {
                GameObject selectedObj = EventSystem.current.currentSelectedGameObject;
                if (selectedObj != null &&
                    selectedObj.transform.IsChildOf(currentProjectObject.transform) &&
                    selectedObj.GetComponent<InputField>() == null)
                {
                    EventSystem.current.SetSelectedGameObject(null);
                }
            }

            // マウスが Outliner 上にある間だけネイティブ HUD の重なりをチェック
            if (rootCanvasGroup != null)
            {
                bool blocked = !DragDropHelper.IsDragging &&
                               IsPointerOverOutlinerRect(Input.mousePosition) &&
                               IsPointerOverNativeHudInFront();
                if (rootCanvasGroup.blocksRaycasts == blocked)
                {
                    rootCanvasGroup.blocksRaycasts = !blocked;
                }
            }
        }

        private static bool IsPointerOverNativeHudInFront()
        {
            if (currentProjectObject == null) return false;

            int hudLayer = currentProjectObject.layer;
            int hudLayerBit = 1 << hudLayer;
            Camera myHudCam = GetHudCamera(hudLayerBit);
            float myCamDepth = (myHudCam != null) ? myHudCam.depth : 0f;

            Camera[] cams = Camera.allCameras;
            for (int i = 0; i < cams.Length; i++)
            {
                Camera cam = cams[i];
                if (cam == null || !cam.enabled) continue;
                if ((cam.cullingMask & hudLayerBit) == 0) continue;

                Ray ray = cam.ScreenPointToRay(Input.mousePosition);
                RaycastHit[] hits = Physics.RaycastAll(ray, 1000f, cam.cullingMask);
                if (hits == null || hits.Length == 0) continue;

                float outlinerDist = Vector3.Dot(
                    currentProjectObject.transform.position - cam.transform.position,
                    cam.transform.forward
                );

                for (int j = 0; j < hits.Length; j++)
                {
                    Collider col = hits[j].collider;
                    if (col == null) continue;
                    if (col.transform.IsChildOf(currentProjectObject.transform)) continue;

                    if (cam.depth > myCamDepth || hits[j].distance <= outlinerDist + 0.1f)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static Camera GetHudCamera(int hudLayerBit)
        {
            if (cachedHudCamera != null && cachedHudCamera.enabled)
            {
                return cachedHudCamera;
            }

            Camera[] cams = Camera.allCameras;
            for (int i = 0; i < cams.Length; i++)
            {
                Camera cam = cams[i];
                if (cam != null && cam.enabled && (cam.cullingMask & hudLayerBit) != 0)
                {
                    cachedHudCamera = cam;
                    return cam;
                }
            }
            return null;
        }
    }
}