using System;
using System.Collections.Generic;
using Modding;
using UnityEngine;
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

            BindAddGroupButton(projectRoot);
            BindRenameGroupButton(projectRoot);
            BindDeleteGroupButton(projectRoot);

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
            UpdateButtonLabel();
        }

        public static void Tick()
        {
            if (addGroupButtonText == null) return;
            if (!Mod.CanUseMod()) return;

            UpdateButtonLabel();
        }

        private static void BindAddGroupButton(Transform projectRoot)
        {
            Transform btnTransform = projectRoot.Find(ADD_GROUP_BUTTON_PATH);
            if (btnTransform == null)
            {
                btnTransform = UIController.FindChildIgnoreCase(projectRoot, "AddGroupButton");
            }
            if (btnTransform == null)
            {
                ModConsole.Log("Outliner : '" + ADD_GROUP_BUTTON_PATH + "' が見つかりません。");
                return;
            }

            Transform textT = btnTransform.Find("Text");
            if (textT != null)
            {
                addGroupButtonText = textT.GetComponent<Text>();
            }
            if (addGroupButtonText == null)
            {
                addGroupButtonText = btnTransform.GetComponentInChildren<Text>(true);
            }

            Button btn = btnTransform.GetComponent<Button>();
            if (btn != null)
            {
                Navigation nav = new Navigation();
                nav.mode = Navigation.Mode.None;
                btn.navigation = nav;
                btn.onClick.AddListener(OnAddGroupClicked);
            }
            else
            {
                ModConsole.Log("Outliner : '" + ADD_GROUP_BUTTON_PATH + "' に Button コンポーネントがありません。");
            }
        }

        private static void BindRenameGroupButton(Transform projectRoot)
        {
            Transform btnTransform = projectRoot.Find(RENAME_GROUP_BUTTON_PATH);
            if (btnTransform == null)
            {
                btnTransform = UIController.FindChildIgnoreCase(projectRoot, "RenameGroupButton");
            }
            if (btnTransform == null)
            {
                ModConsole.Log("Outliner : '" + RENAME_GROUP_BUTTON_PATH + "' が見つかりません。");
                return;
            }

            Button btn = btnTransform.GetComponent<Button>();
            if (btn != null)
            {
                Navigation nav = new Navigation();
                nav.mode = Navigation.Mode.None;
                btn.navigation = nav;
                btn.onClick.AddListener(OnRenameGroupClicked);
            }
            else
            {
                ModConsole.Log("Outliner : '" + RENAME_GROUP_BUTTON_PATH + "' に Button コンポーネントがありません。");
            }
        }

        private static void BindDeleteGroupButton(Transform projectRoot)
        {
            Transform btnTransform = projectRoot.Find(DELETE_GROUP_BUTTON_PATH);
            if (btnTransform == null)
            {
                btnTransform = UIController.FindChildIgnoreCase(projectRoot, "DeleteGroupButton");
            }
            if (btnTransform == null)
            {
                ModConsole.Log("Outliner : '" + DELETE_GROUP_BUTTON_PATH + "' が見つかりません。");
                return;
            }

            Button btn = btnTransform.GetComponent<Button>();
            if (btn != null)
            {
                Navigation nav = new Navigation();
                nav.mode = Navigation.Mode.None;
                btn.navigation = nav;
                btn.onClick.AddListener(OnDeleteGroupClicked);
            }
            else
            {
                ModConsole.Log("Outliner : '" + DELETE_GROUP_BUTTON_PATH + "' に Button コンポーネントがありません。");
            }
        }

        private static void OnAddGroupClicked()
        {
            if (StatMaster.levelSimulating) return;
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
            if (StatMaster.levelSimulating) return;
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
            if (StatMaster.levelSimulating) return;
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

        private static void UpdateButtonLabel()
        {
            if (addGroupButtonText == null) return;

            Machine machine = Machine.Active();
            int blockCount = (machine != null && machine.BuildingBlocks != null)
                ? machine.BuildingBlocks.Count
                : 0;
            int selVersion = BlockSelectionHelper.SelectionVersion;

            if (selVersion == lastSelectionVersion && blockCount == lastBlockCount)
            {
                return;
            }

            lastSelectionVersion = selVersion;
            lastBlockCount = blockCount;

            int selectedCount = BlockSelectionHelper.GetSelectedLogicalRepGuids().Count;
            if (selectedCount == lastDisplayedCount) return;

            lastDisplayedCount = selectedCount;
            addGroupButtonText.text = (selectedCount > 0)
                ? (BASE_BUTTON_LABEL + " (" + selectedCount + ")")
                : BASE_BUTTON_LABEL;
        }
    }
}