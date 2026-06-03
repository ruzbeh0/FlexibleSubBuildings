using Colossal;
using Colossal.IO.AssetDatabase;
using FlexibleSubBuildings.Systems;
using Game.Modding;
using Game.Settings;
using Game.UI;
using System.Collections.Generic;
using Unity.Entities;

namespace FlexibleSubBuildings
{
    [FileLocation(Mod.Id)]
    [SettingsUIGroupOrder(LoggingGroup)]
    [SettingsUIShowGroupName(LoggingGroup)]
    public class Setting : ModSetting
    {
        public const string GeneralSection = "GeneralSection";
        public const string LoggingGroup = "LoggingGroup";

        public Setting(IMod mod) : base(mod)
        {
            SetDefaults();
        }

        public override void SetDefaults()
        {
            DetailedLogging = false;
        }

        public override void Apply()
        {
            base.Apply();

            World world = World.DefaultGameObjectInjectionWorld;
            FlexibleSubBuildingsSystem system = world?.GetExistingSystemManaged<FlexibleSubBuildingsSystem>();
            if (system != null)
            {
                system.Enabled = true;
            }
        }

        [SettingsUISection(GeneralSection, LoggingGroup)]
        public bool DetailedLogging { get; set; }
    }

    public class LocaleEN : IDictionarySource
    {
        private readonly Setting m_Setting;

        public LocaleEN(Setting setting)
        {
            m_Setting = setting;
        }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> indexCounts)
        {
            return new Dictionary<string, string>
            {
                { m_Setting.GetSettingsLocaleID(), "Flexible Sub Buildings" },
                { m_Setting.GetOptionTabLocaleID(Setting.GeneralSection), "General" },
                { m_Setting.GetOptionGroupLocaleID(Setting.LoggingGroup), "Logging" },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.DetailedLogging)), "Detailed logging" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.DetailedLogging)), "Write one log line for every service upgrade decision. Leave this disabled unless debugging compatibility." }
            };
        }

        public void Unload()
        {
        }
    }
}
