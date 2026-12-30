using Besiege.UI;
using Besiege.UI.Serialization;
using Modding;
using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace OutlinerSpace
{
    public static class UIController
    {
        public const string PROJECT_NAME = "OutlinerUI";
        public const float COLLAPSED_ICON_ANGLE_Z = 90f;

        private const string HUD_TOP_LEFT_PATH = "HUD/TopBar/Align (Top Left)";
        private const string HEADER_TOGGLE_PATH = "Header/IconButton";
        private const string HEADER_ICON_REL_PATH = "Icon";
        private const string MAIN_PANEL_NAME = "MainPanel";
        private const string SHOW_ALL_BUTTON_PATH = "MainPanel/ShowAllButton";

        private static readonly Vector3 HUD_LOCAL_OFFSET = new Vector3(0.1f, -0.9f, 8f);

        private static GameObject currentProjectObject;
        private static GameObject boundToggleProjectObject;
        private static GameObject mainPanelObject;
        private static RectTransform headerIconRect;
        private static bool isMainPanelOpen = true;

        private static CanvasGroup rootCanvasGroup;
        private static Camera cachedHudCamera;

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
            ElementTemplates.Clear();
            SortListController.ClearUI();
            boundToggleProjectObject = null;
            mainPanelObject = null;
            headerIconRect = null;
            currentProjectObject = null;
            if (rootCanvasGroup != null)
            {
                rootCanvasGroup.blocksRaycasts = true;
            }
            rootCanvasGroup = null;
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
                ListController.RequestRebuild();
                GroupListController.RequestRebuild();
                GroupActionController.ForceRefreshButtonLabel();
                SortListController.RequestRebuild();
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

                rootCanvasGroup = currentProjectObject.GetComponent<CanvasGroup>();
                if (rootCanvasGroup == null)
                {
                    rootCanvasGroup = currentProjectObject.AddComponent<CanvasGroup>();
                }
                rootCanvasGroup.blocksRaycasts = true;
                cachedHudCamera = null;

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
                ListController.RequestRebuild();
                GroupListController.RequestRebuild();
                GroupActionController.ForceRefreshButtonLabel();
            }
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

            Transform panelT = projectRoot.Find(MAIN_PANEL_NAME);
            if (panelT == null)
            {
                panelT = FindChildIgnoreCase(projectRoot, MAIN_PANEL_NAME);
            }
            mainPanelObject = (panelT != null) ? panelT.gameObject : null;
            if (mainPanelObject == null)
            {
                ModConsole.Log("Outliner : '" + MAIN_PANEL_NAME + "' が見つかりません。");
            }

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
                    Navigation nav = new Navigation();
                    nav.mode = Navigation.Mode.None;
                    toggleBtn.navigation = nav;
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

            // ShowAllButton（all show）接続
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
                    Navigation nav = new Navigation();
                    nav.mode = Navigation.Mode.None;
                    showAllBtn.navigation = nav;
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

            SetMainPanelOpen(isMainPanelOpen);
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

            // Besiege 本体のセーブ／ロード画面などネイティブ HUD が手前にある間のクリック貫通を遮断
            if (rootCanvasGroup != null)
            {
                bool blocked = !DragDropHelper.IsDragging && IsPointerOverNativeHudInFront();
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