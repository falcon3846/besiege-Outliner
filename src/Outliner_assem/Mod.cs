using Besiege.UI;
using Besiege.UI.Serialization;
using Modding;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutlinerSpace
{
    public class Mod : ModEntryPoint
    {
        public const string MOD_NAME = "Outliner";

        public override void OnLoad()
        {
            ModConsole.Log("Outliner : loaded");

            GameObject controllerObj = new GameObject("OutlinerController");
            controllerObj.AddComponent<OutlinerController>();
            UnityEngine.Object.DontDestroyOnLoad(controllerObj);

            // 既存の登録コードが別記法で通っている場合はそのまま維持して構いません
            Make.RegisterSerialisationProvider(MOD_NAME, new SerializationProvider
            {
                CreateText = c => Modding.ModIO.CreateText(c),
                GetFiles = c => Modding.ModIO.GetFiles(c),
                ReadAllText = c => Modding.ModIO.ReadAllText(c),
                AllResourcesLoaded = () => ModResource.AllResourcesLoaded,
                OnAllResourcesLoaded = e => ModResource.OnAllResourcesLoaded += e
            });

            Make.OnReady(MOD_NAME, delegate
            {
                UIController.RegisterSprites();
                Events.OnActiveSceneChanged += OnSceneChanged;
                Events.OnMachineLoaded += x =>
                {
                    OutlinerSaveHelper.ScheduleAutoLoad(x != null ? x.Name : null);
                };
                Events.OnMachineSave += x =>
                {
                    OutlinerSaveHelper.OnMachineSave(x != null ? x.Name : null);
                };
                OnSceneChanged(default(Scene), SceneManager.GetActiveScene());
            });
        }

        public static bool SceneNotPlayable()
        {
            return AdvancedBlockEditor.Instance == null;
        }

        public static bool CanUseMod()
        {
            if (SceneNotPlayable()) return false;

            Machine machine = Machine.Active();
            if (machine == null || machine.BuildingMachine == null) return false;

            return true;
        }

        private void OnSceneChanged(Scene previousScene, Scene newScene)
        {
            UIController.HandleSceneChanged(newScene);
        }
    }
}