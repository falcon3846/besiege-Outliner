using UnityEngine;

namespace OutlinerSpace
{
    public class OutlinerController : MonoBehaviour
    {
        private void Update()
        {
            if (Mod.SceneNotPlayable()) return;

            bool isEditing = !StatMaster.levelSimulating;
            OutlinerUIController.SetProjectVisible(isEditing);

            if (!isEditing) return;

            if (Mod.CanUseMod())
            {
                BlockSelectionHelper.SyncExternalSelection();
            }

            if (!OutlinerUIController.IsMainPanelOpen) return;

            if (OutlinerTabController.CurrentTab == OutlinerTab.Hierarchy)
            {
                OutlinerListController.Tick();
            }
            else if (OutlinerTabController.CurrentTab == OutlinerTab.Group)
            {
                OutlinerGroupListController.Tick();
            }
        }

        private void LateUpdate()
        {
            if (Mod.SceneNotPlayable()) return;

            OutlinerWarningOffsetController.Tick();
        }
    }
}