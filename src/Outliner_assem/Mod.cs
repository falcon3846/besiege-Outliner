using Besiege.UI;
using Besiege.UI.Serialization;
using Modding;

namespace OutlinerSpace
{
    public class Mod : ModEntryPoint
    {
        public const string MOD_NAME = "Outliner";

        public override void OnLoad()
        {
            ModConsole.Log("Outliner : Loaded.");

            // UIFactory 3 にローカル Mod を登録（エディタのプルダウンに出すため）
            Make.RegisterSerialisationProvider(MOD_NAME, new SerializationProvider
            {
                CreateText = c => Modding.ModIO.CreateText(c),
                GetFiles = c => Modding.ModIO.GetFiles(c),
                ReadAllText = c => Modding.ModIO.ReadAllText(c),
                AllResourcesLoaded = () => ModResource.AllResourcesLoaded,
                OnAllResourcesLoaded = e => ModResource.OnAllResourcesLoaded += e
            });
        }
    }
}