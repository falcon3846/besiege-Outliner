using System;
using System.Collections.Generic;
using Modding;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace OutlinerSpace
{
    public static class GroupActionController
    {
        private const string ADD_GROUP_BUTTON_PATH = "MainPanel/AddGroupButton";
        private const string RENAME_GROUP_BUTTON_PATH = "MainPanel/GroupTab/RenameGroupButton";
        private const string DELETE_GROUP_BUTTON_PATH = "MainPanel/GroupTab/DeleteGroupButton";
        private const string BASE_BUTTON_LABEL = "+ new group";

        private static GameObject boundProjectObject;
        private static Text addGroupButtonText;

        private static int lastSelectionVersion = -1;
        private static int lastBlockCount = -1;
        private static int lastDisplayedCount = -1;

        public static bool NeedsBlockRefresh
        {
            get
            {
                return addGroupButtonText != null &&
                       BlockSelectionHelper.SelectionVersion != lastSelectionVersion;
            }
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
                ForceRefreshButtonLabel();
                return;
            }

            ClearUI();
            boundProjectObject = projectRoot.gameObject;

            Transform addBtnT = BindActionButton(projectRoot, ADD_GROUP_BUTTON_PATH, "AddGroupButton", OnAddGroupClicked);
            if (addBtnT != null)
            {
                Transform textT = addBtnT.Find("Text");
                if (textT != null)
                {
                    addGroupButtonText = textT.GetComponent<Text>();
                }
                if (addGroupButtonText == null)
                {
                    addGroupButtonText = addBtnT.GetComponentInChildren<Text>(true);
                }
            }

            BindActionButton(projectRoot, RENAME_GROUP_BUTTON_PATH, "RenameGroupButton", OnRenameGroupClicked);
            BindActionButton(projectRoot, DELETE_GROUP_BUTTON_PATH, "DeleteGroupButton", OnDeleteGroupClicked);

            ForceRefreshButtonLabel();
        }

        public static void ClearUI()
        {
            boundProjectObject = null;
            addGroupButtonText = null;
            lastSelectionVersion = -1;
            lastBlockCount = -1;
            lastDisplayedCount = -1;
        }

        public static void ForceRefreshButtonLabel()
        {
            lastSelectionVersion = -1;
            lastBlockCount = -1;
            UpdateButtonLabel(null);
        }

        public static void Tick()
        {
            if (addGroupButtonText == null) return;
            if (!Mod.CanUseMod()) return;

            UpdateButtonLabel(null);
        }

        public static void Tick(List<BlockBehaviour> blocks)
        {
            if (addGroupButtonText == null) return;
            if (!Mod.CanUseMod()) return;

            UpdateButtonLabel(blocks);
        }

        private static Transform BindActionButton(
            Transform projectRoot,
            string path,
            string fallbackName,
            UnityAction onClick)
        {
            Transform btnTransform = projectRoot.Find(path);
            if (btnTransform == null)
            {
                btnTransform = UIController.FindChildIgnoreCase(projectRoot, fallbackName);
            }
            if (btnTransform == null)
            {
                ModConsole.Log("Outliner : '" + path + "' が見つかりません。");
                return null;
            }

            Button btn = btnTransform.GetComponent<Button>();
            if (btn != null)
            {
                ElementTemplates.DisableNavigation(btn);
                btn.onClick.AddListener(onClick);
            }
            else
            {
                ModConsole.Log("Outliner : '" + path + "' に Button コンポーネントがありません。");
            }

            return btnTransform;
        }

        private static void OnAddGroupClicked()
        {
            if (!Mod.IsEditingAvailable()) return;
            if (!Mod.CanUseMod()) return;

            List<Guid> selectedRepGuids = BlockSelectionHelper.GetSelectedLogicalRepGuids();
            OutlinerGroupData created = OutlinerState.CreateGroup(selectedRepGuids);
            if (created != null)
            {
                BlockSelectionHelper.SelectCreatedGroup(created.Id);
            }
            GroupListController.RequestRebuild();
        }

        private static void OnRenameGroupClicked()
        {
            if (!Mod.IsEditingAvailable()) return;
            if (!Mod.CanUseMod()) return;

            string targetGroupId = BlockSelectionHelper.LastSelectedUserGroupId;
            if (string.IsNullOrEmpty(targetGroupId))
            {
                List<string> selectedIds = BlockSelectionHelper.GetSelectedUserGroupIds();
                if (selectedIds.Count > 0)
                {
                    targetGroupId = selectedIds[selectedIds.Count - 1];
                }
            }

            OutlinerGroupData targetGroup = OutlinerState.FindUserGroupById(targetGroupId);
            if (targetGroup == null) return;

            string capturedGroupId = targetGroup.Id;
            RenameWindowController.Open(targetGroup.Name, delegate (string newName)
            {
                if (OutlinerState.RenameGroup(capturedGroupId, newName))
                {
                    GroupListController.RequestRebuild();
                }
            });
        }

        private static void OnDeleteGroupClicked()
        {
            if (!Mod.IsEditingAvailable()) return;
            if (!Mod.CanUseMod()) return;

            List<string> targetGroupIds = BlockSelectionHelper.GetSelectedUserGroupIds();
            if (targetGroupIds.Count == 0) return;

            int deleted = OutlinerState.DeleteGroups(targetGroupIds);
            if (deleted > 0)
            {
                BlockSelectionHelper.OnGroupsDeleted(targetGroupIds);
                RenameWindowController.Close();
                GroupListController.RequestRebuild();
            }
        }

        private static void UpdateButtonLabel(List<BlockBehaviour> blocks)
        {
            if (addGroupButtonText == null) return;

            List<BlockBehaviour> sourceBlocks = blocks;
            if (sourceBlocks == null)
            {
                Machine machine = Mod.GetLocalMachine();
                sourceBlocks = (machine != null) ? machine.BuildingBlocks : null;
            }

            int blockCount = (sourceBlocks != null) ? sourceBlocks.Count : 0;
            int selVersion = BlockSelectionHelper.SelectionVersion;

            if (selVersion == lastSelectionVersion && blockCount == lastBlockCount)
            {
                return;
            }

            lastSelectionVersion = selVersion;
            lastBlockCount = blockCount;

            int selectedCount = (sourceBlocks != null)
                ? BlockSelectionHelper.GetSelectedLogicalRepGuids(sourceBlocks).Count
                : 0;
            if (selectedCount == lastDisplayedCount) return;

            lastDisplayedCount = selectedCount;
            addGroupButtonText.text = (selectedCount > 0)
                ? (BASE_BUTTON_LABEL + " (" + selectedCount + ")")
                : BASE_BUTTON_LABEL;
        }
    }
}