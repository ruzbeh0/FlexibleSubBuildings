using Colossal.Logging;
using FlexibleSubBuildings.Systems;
using Game;
using Game.Modding;

namespace FlexibleSubBuildings
{
    public sealed class Mod : IMod
    {
        public const string Id = "FlexibleSubBuildings";

        public static readonly ILog Log = LogManager.GetLogger(Id).SetShowsErrorsInUI(false);

        public void OnLoad(UpdateSystem updateSystem)
        {
            Log.Info("Loading Flexible Sub Buildings");
            updateSystem.UpdateAfter<FlexibleSubBuildingsSystem>(SystemUpdatePhase.PrefabReferences);
        }

        public void OnDispose()
        {
            Log.Info("Disposing Flexible Sub Buildings");
        }
    }
}
