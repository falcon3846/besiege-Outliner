using System;
using System.Collections.Generic;
using Modding;
using UnityEngine;
using UnityEngine.UI;

namespace OutlinerSpace
{
    public static class HierarchyActionController
    {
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

            BindButton(projectRoot, ADD_DIR_BUTTON_PATH, "AddDirectoryButton", OnAddDirectoryClicked, true);
            BindButton(projectRoot, DELETE_DIR_BUTTON_PATH, "DeleteDirectoryButton", OnDeleteDirectoryClicked, true);
            BindButton(projectRoot, RENAME_DIR_BUTTON_PATH, "RenameDirectoryButton", OnRenameDirectoryClicked, false);
        }

        public static void ClearUI()
        {
            boundProjectObject = null;
        }

        private static void BindButton(
            Transform projectRoot,
            string path,
            string fallbackName,
            UnityEngine.Events.UnityAction onClick,
            bool warnIfMissing)
        {
            Transform btnTransform = projectRoot.Find(path);
            if (btnTransform == null)
            {
                btnTransform = UIController.FindChildIgnoreCase(projectRoot, fallbackName);
            }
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

        private static void OnAddDirectoryClicked()
        {
            if (StatMaster.levelSimulating) return;
            if (!Mod.CanUseMod()) return;

            Machine machine = Machine.Active();
            if (machine == null || machine.BuildingBlocks == null) return;

            // フォルダ選択中ならその中に空のサブフォルダを作成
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
                BlockOrderHelper.SyncMachineOrderToHierarchy();
                BlockSelectionHelper.SelectCreatedFolder(created.Id);
                ListController.RequestRebuild();
                GroupListController.RequestRebuild();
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
    }
}