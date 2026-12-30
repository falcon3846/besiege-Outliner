using Besiege.UI;
using Besiege.UI.Serialization;
using Modding;
using SRDebugger.UI.Other;
using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace OutlinerSpace
{
    public static class UIController
    {
        // UIFactory 3 で保存するプロジェクト名と一致させる
        public const string PROJECT_NAME = "OutlinerUI";

        // 折りたたみ時の矢印アイコン回転角（90f = 右向き、180f = 上向き）
        public const float COLLAPSED_ICON_ANGLE_Z = 90f;

        private const string HUD_TOP_LEFT_PATH = "HUD/TopBar/Align (Top Left)";
        private const string HEADER_TOGGLE_PATH = "Header/IconButton";
        private const string HEADER_ICON_REL_PATH = "Icon";
        private const string MAIN_PANEL_NAME = "MainPanel";

        // LossyScale = 0.01 のため 0.1 = 画面上 10px 相当（UI デザイン確定後に微調整）
        private static readonly Vector3 HUD_LOCAL_OFFSET = new Vector3(0.1f, -0.9f, 8f);

        private static GameObject currentProjectObject;
        private static GameObject boundToggleProjectObject;
        private static GameObject mainPanelObject;
        private static RectTransform headerIconRect;
        private static bool isMainPanelOpen = true;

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
            WarningOffsetController.Clear();
            RenameWindowController.ClearUI();
            GroupActionController.ClearUI();
            TabController.ClearUI();
            ListController.ClearUI();
            GroupListController.ClearUI();
            ElementTemplates.Clear();
            boundToggleProjectObject = null;
            mainPanelObject = null;
            headerIconRect = null;
            currentProjectObject = null;
        }

        public static void HandleSceneChanged(Scene newScene)
        {
            if (Mod.SceneNotPlayable())
            {
                ClearUI();
                return;
            }

            if (currentProjectObject != null && currentProjectObject.scene == newScene)
            {
                SetProjectVisible(!StatMaster.levelSimulating);
                ListController.RequestRebuild();
                GroupListController.RequestRebuild();
                GroupActionController.ForceRefreshButtonLabel();
                return;
            }

            ClearUI();
            LoadUI();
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

                // 重複生成ガード（生成前チェックのみ）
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
            BindMainPanelToggle(projectRoot);
            WarningOffsetController.BindUI(projectRoot);
            RenameWindowController.BindUI(projectRoot);
            GroupActionController.BindUI(projectRoot);
            TabController.BindUI(projectRoot);
            ListController.BindUI(projectRoot);
            GroupListController.BindUI(projectRoot);
        }

        private static void BindMainPanelToggle(Transform projectRoot)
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
            if (toggleBtnT == null)
            {
                ModConsole.Log("Outliner : '" + HEADER_TOGGLE_PATH + "' が見つかりません。");
                SetMainPanelOpen(isMainPanelOpen);
                return;
            }

            Transform iconT = toggleBtnT.Find(HEADER_ICON_REL_PATH);
            if (iconT == null)
            {
                iconT = FindChildIgnoreCase(toggleBtnT, HEADER_ICON_REL_PATH);
            }
            headerIconRect = (iconT != null) ? iconT.GetComponent<RectTransform>() : null;

            Button toggleBtn = toggleBtnT.GetComponent<Button>();
            if (toggleBtn != null)
            {
                toggleBtn.onClick.AddListener(ToggleMainPanel);
            }
            else
            {
                ModConsole.Log("Outliner : '" + HEADER_TOGGLE_PATH + "' に Button コンポーネントがありません。");
            }

            SetMainPanelOpen(isMainPanelOpen);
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
    }
}