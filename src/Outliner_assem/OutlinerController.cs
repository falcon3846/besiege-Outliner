using System.Collections.Generic;
using UnityEngine;

namespace OutlinerSpace
{
    public class OutlinerController : MonoBehaviour
    {
        private const float OPEN_BLOCKS_POLL_INTERVAL = 0.15f;
        private const float CLOSED_BLOCKS_POLL_INTERVAL = 0.40f;

        private static Machine lastPolledMachine = null;
        private static float nextBlocksPollTime = 0f;

        private void Update()
        {
            if (Mod.SceneNotPlayable()) return;

            bool isEditing = !StatMaster.levelSimulating;
            UIController.SetProjectVisible(isEditing);

            if (!isEditing)
            {
                lastPolledMachine = null;
                nextBlocksPollTime = 0f;
                CameraHelper.Unlock();
                RenameWindowController.Close();
                return;
            }

            UIController.UpdateInputBlocking();
            CameraHelper.Tick();

            Machine activeMachine = null;
            List<BlockBehaviour> activeBlocks = null;
            if (Mod.CanUseMod())
            {
                BlockSelectionHelper.SyncExternalSelection();

                activeMachine = Machine.Active();
                if (activeMachine != null)
                {
                    bool panelOpen = UIController.IsMainPanelOpen;
                    bool needImmediate =
                        activeMachine != lastPolledMachine ||
                        OutlinerSaveHelper.HasPendingAutoLoad ||
                        (panelOpen && (GroupActionController.NeedsBlockRefresh || ActiveTabNeedsImmediateRefresh()));

                    if (needImmediate || Time.unscaledTime >= nextBlocksPollTime)
                    {
                        activeBlocks = activeMachine.BuildingBlocks;
                        lastPolledMachine = activeMachine;
                        nextBlocksPollTime = Time.unscaledTime + (panelOpen ? OPEN_BLOCKS_POLL_INTERVAL : CLOSED_BLOCKS_POLL_INTERVAL);
                    }
                }

                if (activeMachine != null && activeBlocks != null)
                {
                    OutlinerSaveHelper.Tick(activeMachine, activeBlocks);
                }
            }

            if (!UIController.IsMainPanelOpen) return;

            RenameWindowController.Tick();
            if (activeBlocks != null)
            {
                GroupActionController.Tick(activeBlocks);
            }

            if (TabController.CurrentTab == TabType.Hierarchy)
            {
                ListController.Tick(activeBlocks);
            }
            else if (TabController.CurrentTab == TabType.Group)
            {
                GroupListController.Tick(activeBlocks);
            }
            else if (TabController.CurrentTab == TabType.Sort)
            {
                SortListController.Tick(activeMachine, activeBlocks);
            }

            UIController.UpdateExpandAllButton();
        }

        private void LateUpdate()
        {
            if (Mod.SceneNotPlayable()) return;

            if (Mod.CanUseMod())
            {
                BlockVisibilityHelper.StripHiddenFromSelection();
            }

            WarningOffsetController.Tick();
        }

        private static bool ActiveTabNeedsImmediateRefresh()
        {
            TabType tab = TabController.CurrentTab;
            if (tab == TabType.Hierarchy) return ListController.NeedsImmediateRefresh;
            if (tab == TabType.Group) return GroupListController.NeedsImmediateRefresh;
            if (tab == TabType.Sort) return SortListController.NeedsImmediateRefresh;
            return false;
        }
    }
}