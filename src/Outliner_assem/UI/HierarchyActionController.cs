using System;
using System.Collections.Generic;
using Modding;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace OutlinerSpace
{
    public static class HierarchyActionController
    {
        private const string HIERARCHY_TAB_PATH = "MainPanel/HierarchyTab";
        private const string ADD_DIR_BUTTON_PATH = "MainPanel/HierarchyTab/AddDirectoryButton";
        private const string DELETE_DIR_BUTTON_PATH = "MainPanel/HierarchyTab/DeleteDirectoryButton";
        private const string RENAME_DIR_BUTTON_PATH = "MainPanel/HierarchyTab/RenameDirectoryButton";

        private static GameObject boundProjectObject;

        public static void BindUI(Transform projectRoot)
        {
            if (projectRoot == null)
            {
                ClearUI();
                return;
            }

            if (boundProjectObject == projectRoot.gameObject)
            {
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
        }

        public static void ClearUI()
        {
            boundProjectObject = null;
        }

        private static void BindButton(
            Transform projectRoot,
            Transform hierarchyTabT,
            string path,
            string fallbackName,
            UnityAction onClick,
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
                ElementTemplates.DisableNavigation(btn);
                btn.onClick.AddListener(onClick);
            }
            else if (warnIfMissing)
            {
                ModConsole.Log("Outliner : '" + path + "' に Button コンポーネントがありません。");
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
            if (!Mod.IsEditingAvailable()) return;
            if (!Mod.CanUseMod()) return;

            Machine machine = Mod.GetLocalMachine();
            if (machine == null || machine.BuildingBlocks == null) return;

            string parentFolderId = "";
            List<string> selectedFolders = BlockSelectionHelper.GetSelectedFolderIds();
            if (selectedFolders.Count > 0)
            {
                parentFolderId = selectedFolders[selectedFolders.Count - 1];
            }

            List<Guid> memberGuids = string.IsNullOrEmpty(parentFolderId)
                ? BlockSelectionHelper.GetSelectedLogicalRepGuids(machine.BuildingBlocks)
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
                UIController.ForceRefreshExpandAllButton();
            }
        }

        private static void OnDeleteDirectoryClicked()
        {
            if (!Mod.IsEditingAvailable()) return;
            if (!Mod.CanUseMod()) return;

            List<string> targetFolderIds = BlockSelectionHelper.GetSelectedFolderIds();
            if (targetFolderIds.Count == 0) return;

            int deleted = OutlinerState.DeleteFolders(targetFolderIds);
            if (deleted > 0)
            {
                BlockSelectionHelper.OnFoldersDeleted(targetFolderIds);
                RenameWindowController.Close();
                ListController.RequestRebuild();
                UIController.ForceRefreshExpandAllButton();
            }
        }

        private static void OnRenameDirectoryClicked()
        {
            if (!Mod.IsEditingAvailable()) return;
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
    }
}