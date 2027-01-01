using System;
using Besiege.UI;
using Besiege.UI.Serialization;
using Modding;
using Modding.Blocks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutlinerSpace
{
    public class Mod : ModEntryPoint
    {
        public const string MOD_NAME = "Outliner";

        // Besiege UIFactory 3 の Mod GUID
        private static readonly Guid UI_FACTORY_MOD_ID = new Guid("61d89dcf-88a2-4a16-8eb2-08aeed441f1d");

        private static bool uiFactoryInitialized = false;
        private static bool loggedMissingUIFactory = false;

        public override void OnLoad()
        {
            if (Mods.IsModLoaded(UI_FACTORY_MOD_ID))
            {
                InitializeWithUIFactory();
            }
            else
            {
                Mods.OnModLoaded += OnOtherModLoaded;
                Events.OnSceneWithModsLoaded += WarnIfUIFactoryMissing;
            }
        }

        private static void OnOtherModLoaded(Guid modId)
        {
            if (uiFactoryInitialized) return;
            if (modId == UI_FACTORY_MOD_ID)
            {
                InitializeWithUIFactory();
            }
        }

        private static void WarnIfUIFactoryMissing()
        {
            if (uiFactoryInitialized || loggedMissingUIFactory) return;
            loggedMissingUIFactory = true;
            ModConsole.Log("Outliner : 前提 Mod 'Besiege UIFactory 3' が有効になっていません。");
        }

        private static void InitializeWithUIFactory()
        {
            if (uiFactoryInitialized) return;
            uiFactoryInitialized = true;

            GameObject controllerObj = new GameObject("OutlinerController");
            controllerObj.AddComponent<OutlinerController>();
            UnityEngine.Object.DontDestroyOnLoad(controllerObj);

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
                Events.OnMachineLoaded += OnMachineLoaded;
                Events.OnMachineSave += OnMachineSave;
                Events.OnMachineDestroyed += OnMachineDestroyed;
                Events.OnBlockPlaced += OnBlockPlaced;
                Events.OnBlockRemoved += OnBlockRemoved;
                Events.OnSimulationToggle += OnSimulationToggle;
                OnSceneChanged(default(Scene), SceneManager.GetActiveScene());
            });
        }

        public static bool SceneNotPlayable()
        {
            return AdvancedBlockEditor.Instance == null;
        }

        public static bool IsEditingAvailable()
        {
            return !Game.IsSimulating && !Game.IsSpectator;
        }

        public static Machine GetLocalMachine()
        {
            if (Game.IsSpectator) return null;

            PlayerMachine local = PlayerMachine.GetLocal();
            if (local != null && local.InternalObject != null)
            {
                return local.InternalObject;
            }
            return Machine.Active();
        }

        public static bool CanUseMod()
        {
            if (SceneNotPlayable()) return false;
            if (Game.IsSpectator) return false;

            Machine machine = GetLocalMachine();
            if (machine == null || machine.BuildingMachine == null) return false;

            return true;
        }

        private static void OnSceneChanged(Scene previousScene, Scene newScene)
        {
            UIController.HandleSceneChanged(newScene);
        }

        private static void OnMachineLoaded(PlayerMachineInfo info)
        {
            OutlinerSaveHelper.ScheduleAutoLoad(info != null ? info.Name : null);
        }

        private static void OnMachineSave(PlayerMachineInfo info)
        {
            OutlinerSaveHelper.OnMachineSave(info != null ? info.Name : null);
        }

        private static void OnMachineDestroyed()
        {
            if (SceneNotPlayable()) return;
            OutlinerController.NotifyMachineBlocksChanged(true);
        }

        private static void OnBlockPlaced(Block block)
        {
            if (SceneNotPlayable() || !IsEditingAvailable()) return;
            OutlinerController.NotifyMachineBlocksChanged(false);
        }

        private static void OnBlockRemoved(Block block)
        {
            if (block != null && block.InternalObject != null)
            {
                BlockVisibilityHelper.ForgetBlockRecord(block.InternalObject);
            }
            if (SceneNotPlayable() || !IsEditingAvailable()) return;

            // OnBlockRemoved は破棄直前に発火するため、1 フレーム後に一覧を再同期する
            OutlinerController.NotifyMachineBlocksChanged(true);
        }

        private static void OnSimulationToggle(bool isSimulating)
        {
            if (SceneNotPlayable()) return;

            bool isEditing = !isSimulating && !Game.IsSpectator;
            UIController.SetProjectVisible(isEditing);

            if (!isEditing)
            {
                CameraHelper.Unlock();
                RenameWindowController.Close();
            }
            else
            {
                OutlinerController.NotifyMachineBlocksChanged(false);
            }
        }
    }
}