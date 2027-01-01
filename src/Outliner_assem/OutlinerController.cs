using System.Collections.Generic;
using UnityEngine;

namespace OutlinerSpace
{
    public class OutlinerController : MonoBehaviour
    {
        private const float OPEN_BLOCKS_POLL_INTERVAL = 0.50f;
        private const float CLOSED_BLOCKS_POLL_INTERVAL = 1.00f;

        private static Machine lastPolledMachine = null;
        private static float nextBlocksPollTime = 0f;
        private static bool pendingEventRefresh = false;
        private static int eventRefreshDelayFrames = 0;

        public static void NotifyMachineBlocksChanged(bool deferOneFrame)
        {
            if (!pendingEventRefresh)
            {
                pendingEventRefresh = true;
                eventRefreshDelayFrames = deferOneFrame ? 1 : 0;
            }
            else if (deferOneFrame && eventRefreshDelayFrames < 1)
            {
                eventRefreshDelayFrames = 1;
            }
        }

        private void Update()
        {
            if (Mod.SceneNotPlayable()) return;

            bool isEditing = Mod.IsEditingAvailable();
            UIController.SetProjectVisible(isEditing);

            if (!isEditing)
            {
                lastPolledMachine = null;
                nextBlocksPollTime = 0f;
                pendingEventRefresh = false;
                eventRefreshDelayFrames = 0;
                CameraHelper.Unlock();
                RenameWindowController.Close();
                return;
            }

            UIController.UpdateInputBlocking();
            CameraHelper.Tick();

            // Undo / Redo 操作時はイベント非発火ケースでも即座に追従させる
            if ((Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) &&
                (Input.GetKeyDown(KeyCode.Z) || Input.GetKeyDown(KeyCode.Y)))
            {
                NotifyMachineBlocksChanged(true);
            }

            bool eventTriggered = false;
            if (pendingEventRefresh)
            {
                if (eventRefreshDelayFrames > 0)
                {
                    eventRefreshDelayFrames--;
                }
                else
                {
                    pendingEventRefresh = false;
                    eventTriggered = true;
                }
            }

            Machine activeMachine = null;
            List<BlockBehaviour> activeBlocks = null;
            if (Mod.CanUseMod())
            {
                BlockSelectionHelper.SyncExternalSelection();

                activeMachine = Mod.GetLocalMachine();
                if (activeMachine != null)
                {
                    bool panelOpen = UIController.IsMainPanelOpen;
                    bool needImmediate =
                        eventTriggered ||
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
                else
                {
                    lastPolledMachine = null;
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