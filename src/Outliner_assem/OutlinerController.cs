using System.Collections.Generic;
using UnityEngine;

namespace OutlinerSpace
{
    public class OutlinerController : MonoBehaviour
    {
        private void Update()
        {
            if (Mod.SceneNotPlayable()) return;

            bool isEditing = !StatMaster.levelSimulating;
            UIController.SetProjectVisible(isEditing);

            if (!isEditing)
            {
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
                activeMachine = Machine.Active();
                if (activeMachine != null)
                {
                    activeBlocks = activeMachine.BuildingBlocks;
                }

                if (activeMachine != null && activeBlocks != null)
                {
                    OutlinerSaveHelper.Tick(activeMachine, activeBlocks);
                }
                BlockSelectionHelper.SyncExternalSelection();
            }

            if (!UIController.IsMainPanelOpen) return;

            RenameWindowController.Tick();
            GroupActionController.Tick(activeBlocks);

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
    }
}