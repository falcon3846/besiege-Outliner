using System;
using System.Collections.Generic;
using Modding;
using UnityEngine;
using UnityEngine.UI;

namespace OutlinerSpace
{
    public static class HierarchyActionController
    {
        private const string HIERARCHY_TAB_PATH = "MainPanel/HierarchyTab";
        private const string ADD_DIR_BUTTON_PATH = "MainPanel/HierarchyTab/AddDirectoryButton";
        private const string DELETE_DIR_BUTTON_PATH = "MainPanel/HierarchyTab/DeleteDirectoryButton";
        private const string RENAME_DIR_BUTTON_PATH = "MainPanel/HierarchyTab/RenameDirectoryButton";
        private const string EXPAND_BUTTON_PATH = "MainPanel/HierarchyTab/ExpandButton";

        private const string COLLAPSE_ALL_LABEL = "collapse all";
        private const string EXPAND_ALL_LABEL = "expand all";

        private static GameObject boundProjectObject;
        private static Button expandButton;
        private static Text expandButtonText;

        private static bool hasCachedExpandState = false;
        private static bool lastHasFolders = false;
        private static bool lastAnyExpanded = false;

        public static void BindUI(Transform projectRoot)
        {
            if (projectRoot == null)
            {
                ClearUI();
                return;
            }

            if (boundProjectObject == projectRoot.gameObject)
            {
                ForceRefreshExpandButton();
                return;
            }

            ClearUI();
            boundProjectObject = projectRoot.gameObject;

            Transform hierarchyTabT = projectRoot.Find(HIERARCHY_TAB_PATH);
            if (hierarchyTabT == null)
            {
                hierarchyTabT = UIController.FindChildIgnoreCase(projectRoot, "HierarchyTab");
            }

            BindButton(projectRoot, hierarchyTabT, ADD_DIR_BUTTON_PATH, "AddDirectoryButton", OnAddDirectoryClicked, true);
            BindButton(projectRoot, hierarchyTabT, DELETE_DIR_BUTTON_PATH, "DeleteDirectoryButton", OnDeleteDirectoryClicked, true);
            BindButton(projectRoot, hierarchyTabT, RENAME_DIR_BUTTON_PATH, "RenameDirectoryButton", OnRenameDirectoryClicked, false);
            BindExpandButton(projectRoot, hierarchyTabT);

            ForceRefreshExpandButton();
        }

        public static void ClearUI()
        {
            boundProjectObject = null;
            expandButton = null;
            expandButtonText = null;
            hasCachedExpandState = false;
            lastHasFolders = false;
            lastAnyExpanded = false;
        }

        public static void ForceRefreshExpandButton()
        {
            hasCachedExpandState = false;
            UpdateExpandButtonState();
        }

        public static void Tick()
        {
            if (expandButton == null && expandButtonText == null) return;
            if (!Mod.CanUseMod()) return;

            UpdateExpandButtonState();
        }

        private static void BindButton(
            Transform projectRoot,
            Transform hierarchyTabT,
            string path,
            string fallbackName,
            UnityEngine.Events.UnityAction onClick,
            bool warnIfMissing)
        {
            Transform btnTransform = FindHierarchyDirectChild(projectRoot, hierarchyTabT, path, fallbackName);
            if (btnTransform == null)
            {
                if (warnIfMissing)
                {
                    ModConsole.Log("Outliner : '" + path + "' が見つかりません。");
                }
                return;
            }

            Button btn = btnTransform.GetComponent<Button>();
            if (btn != null)
            {
                Navigation nav = new Navigation();
                nav.mode = Navigation.Mode.None;
                btn.navigation = nav;
                btn.onClick.AddListener(onClick);
            }
            else if (warnIfMissing)
            {
                ModConsole.Log("Outliner : '" + path + "' に Button コンポーネントがありません。");
            }
        }

        private static void BindExpandButton(Transform projectRoot, Transform hierarchyTabT)
        {
            // ElementFile 側の ExpandButton と混ざらないよう HierarchyTab 直下のみを検索
            Transform btnTransform = FindHierarchyDirectChild(
                projectRoot,
                hierarchyTabT,
                EXPAND_BUTTON_PATH,
                "ExpandButton"
            );
            if (btnTransform == null)
            {
                ModConsole.Log("Outliner : '" + EXPAND_BUTTON_PATH + "' が見つかりません。");
                return;
            }

            Button btn = btnTransform.GetComponent<Button>();
            if (btn == null)
            {
                ModConsole.Log("Outliner : '" + EXPAND_BUTTON_PATH + "' に Button コンポーネントがありません。");
                return;
            }

            Navigation nav = new Navigation();
            nav.mode = Navigation.Mode.None;
            btn.navigation = nav;
            btn.onClick.AddListener(OnExpandAllClicked);
            expandButton = btn;

            Transform textT = btnTransform.Find("Text");
            if (textT != null)
            {
                expandButtonText = textT.GetComponent<Text>();
            }
            if (expandButtonText == null)
            {
                expandButtonText = btnTransform.GetComponentInChildren<Text>(true);
            }
        }

        private static Transform FindHierarchyDirectChild(
            Transform projectRoot,
            Transform hierarchyTabT,
            string fullPath,
            string name)
        {
            Transform t = projectRoot.Find(fullPath);
            if (t == null && hierarchyTabT != null)
            {
                t = hierarchyTabT.Find(name);
            }
            if (t == null && hierarchyTabT != null)
            {
                for (int i = 0; i < hierarchyTabT.childCount; i++)
                {
                    Transform child = hierarchyTabT.GetChild(i);
                    if (child != null && string.Equals(child.name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        t = child;
                        break;
                    }
                }
            }
            return t;
        }

        private static void OnAddDirectoryClicked()
        {
            if (StatMaster.levelSimulating) return;
            if (!Mod.CanUseMod()) return;

            Machine machine = Machine.Active();
            if (machine == null || machine.BuildingBlocks == null) return;

            string parentFolderId = "";
            List<string> selectedFolders = BlockSelectionHelper.GetSelectedFolderIds();
            if (selectedFolders.Count > 0)
            {
                parentFolderId = selectedFolders[selectedFolders.Count - 1];
            }

            List<Guid> memberGuids = string.IsNullOrEmpty(parentFolderId)
                ? BlockSelectionHelper.GetSelectedLogicalRepGuids()
                : null;

            OutlinerFolderData created = OutlinerState.CreateFolder(
                parentFolderId,
                memberGuids,
                machine.BuildingBlocks
            );

            if (created != null)
            {
                BlockSelectionHelper.SelectCreatedFolder(created.Id);
                ListController.RequestRebuild();
                UpdateExpandButtonState();
            }
        }

        private static void OnDeleteDirectoryClicked()
        {
            if (StatMaster.levelSimulating) return;
            if (!Mod.CanUseMod()) return;

            List<string> targetFolderIds = BlockSelectionHelper.GetSelectedFolderIds();
            if (targetFolderIds.Count == 0) return;

            int deleted = OutlinerState.DeleteFolders(targetFolderIds);
            if (deleted > 0)
            {
                BlockSelectionHelper.OnFoldersDeleted(targetFolderIds);
                RenameWindowController.Close();
                ListController.RequestRebuild();
                UpdateExpandButtonState();
            }
        }

        private static void OnRenameDirectoryClicked()
        {
            if (StatMaster.levelSimulating) return;
            if (!Mod.CanUseMod()) return;

            string targetFolderId = BlockSelectionHelper.LastSelectedFolderId;
            if (string.IsNullOrEmpty(targetFolderId))
            {
                List<string> selectedIds = BlockSelectionHelper.GetSelectedFolderIds();
                if (selectedIds.Count > 0)
                {
                    targetFolderId = selectedIds[selectedIds.Count - 1];
                }
            }

            OutlinerFolderData targetFolder = OutlinerState.FindFolderById(targetFolderId);
            if (targetFolder == null) return;

            string capturedFolderId = targetFolder.Id;
            RenameWindowController.Open(targetFolder.Name, delegate (string newName)
            {
                if (OutlinerState.RenameFolder(capturedFolderId, newName))
                {
                    ListController.RequestRebuild();
                }
            });
        }

        private static void OnExpandAllClicked()
        {
            if (StatMaster.levelSimulating) return;
            if (!Mod.CanUseMod()) return;

            List<OutlinerFolderData> folders = OutlinerState.CurrentData.Folders;
            if (folders == null || folders.Count == 0) return;

            bool anyExpanded = false;
            for (int i = 0; i < folders.Count; i++)
            {
                OutlinerFolderData f = folders[i];
                if (f != null && f.IsExpanded)
                {
                    anyExpanded = true;
                    break;
                }
            }

            bool nextExpanded = !anyExpanded;
            bool changed = false;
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

            UpdateExpandButtonState();
        }

        private static void UpdateExpandButtonState()
        {
            if (expandButton == null && expandButtonText == null) return;

            List<OutlinerFolderData> folders = OutlinerState.CurrentData.Folders;
            bool hasFolders = false;
            bool anyExpanded = false;

            if (folders != null)
            {
                for (int i = 0; i < folders.Count; i++)
                {
                    OutlinerFolderData f = folders[i];
                    if (f == null) continue;

                    hasFolders = true;
                    if (f.IsExpanded)
                    {
                        anyExpanded = true;
                        break;
                    }
                }
            }

            if (hasCachedExpandState && hasFolders == lastHasFolders && anyExpanded == lastAnyExpanded)
            {
                return;
            }

            hasCachedExpandState = true;
            lastHasFolders = hasFolders;
            lastAnyExpanded = anyExpanded;

            if (expandButton != null)
            {
                expandButton.interactable = hasFolders;
            }

            if (expandButtonText != null)
            {
                expandButtonText.text = (!hasFolders || anyExpanded)
                    ? COLLAPSE_ALL_LABEL
                    : EXPAND_ALL_LABEL;
            }
        }
    }
}