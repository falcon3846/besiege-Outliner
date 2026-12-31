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

            if (Mod.CanUseMod())
            {
                OutlinerSaveHelper.Tick();
                BlockSelectionHelper.SyncExternalSelection();
            }

            if (!UIController.IsMainPanelOpen) return;

            RenameWindowController.Tick();
            GroupActionController.Tick();

            if (TabController.CurrentTab == TabType.Hierarchy)
            {
                HierarchyActionController.Tick();
                ListController.Tick();
            }
            else if (TabController.CurrentTab == TabType.Group)
            {
                GroupListController.Tick();
            }
            else if (TabController.CurrentTab == TabType.Sort)
            {
                SortListController.Tick();
            }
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