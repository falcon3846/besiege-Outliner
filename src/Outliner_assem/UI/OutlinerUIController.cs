using Besiege.UI;
using Besiege.UI.Serialization;
using Modding;
using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutlinerSpace
{
    public static class OutlinerUIController
    {
        // UIFactory 3 で保存するプロジェクト名と一致させる
        public const string PROJECT_NAME = "OutlinerUI";

        private const string HUD_TOP_LEFT_PATH = "HUD/TopBar/Align (Top Left)";

        // LossyScale = 0.01 のため 0.1 = 画面上 10px 相当（UI デザイン確定後に微調整）
        private static readonly Vector3 HUD_LOCAL_OFFSET = new Vector3(0.1f, -0.9f, 8f);

        private static GameObject currentProjectObject;

        public static GameObject CurrentProjectObject
        {
            get { return currentProjectObject; }
        }

        public static void ClearUI()
        {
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

        public static void RegisterSprites()
        {
            RegisterSpriteSafe("LinesIcon", "lines-icon");
            RegisterSpriteSafe("EyeIcon", "eye-icon");
            RegisterSpriteSafe("Eye2Icon", "eye2-icon");
            RegisterSpriteSafe("ArrowDIcon", "arrowD-icon");
            RegisterSpriteSafe("BlockIcon", "block-icon");
            RegisterSpriteSafe("FileIcon", "file-icon");
            // アイコンが増えたらここに行を足していく
            // RegisterSpriteSafe("FolderIcon", "folder-icon");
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
    }
}