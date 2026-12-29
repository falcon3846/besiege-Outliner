using UnityEngine;

namespace OutlinerSpace
{
    public class OutlinerController : MonoBehaviour
    {
        private void Update()
        {
            if (Mod.SceneNotPlayable()) return;

            OutlinerUIController.SetProjectVisible(!StatMaster.levelSimulating);
        }
    }
}