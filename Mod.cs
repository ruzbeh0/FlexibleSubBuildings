using Colossal.Logging;
using Colossal.IO.AssetDatabase;
using FlexibleSubBuildings.Systems;
using Game;
using Game.Modding;
using Game.SceneFlow;

namespace FlexibleSubBuildings
{
    public sealed class Mod : IMod
    {
        public const string Id = "FlexibleSubBuildings";

        public static readonly ILog Log = LogManager.GetLogger(Id).SetShowsErrorsInUI(false);
        public static Setting Settings { get; private set; }

        public void OnLoad(UpdateSystem updateSystem)
        {
            Log.Info("Loading Flexible Sub Buildings");

            Settings = new Setting(this);
            Settings.RegisterInOptionsUI();
            GameManager.instance.localizationManager.AddSource("en-US", new LocaleEN(Settings));
            AssetDatabase.global.LoadSettings(Id, Settings, new Setting(this));

            updateSystem.UpdateAfter<FlexibleSubBuildingsSystem>(SystemUpdatePhase.PrefabReferences);
        }

        public void OnDispose()
        {
            Log.Info("Disposing Flexible Sub Buildings");

            if (Settings != null)
            {
                Settings.UnregisterInOptionsUI();
                Settings = null;
            }
        }
    }
}
