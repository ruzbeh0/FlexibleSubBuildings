using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Prefabs;
using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;

namespace FlexibleSubBuildings.Systems
{
    public partial class FlexibleSubBuildingsSystem : GameSystemBase
    {
        private EntityQuery _buildingPrefabQuery;
        private EntityQuery _serviceUpgradeQuery;
        private EntityQuery _buildingMenuQuery;
        private PrefabSystem _prefabSystem;
        private ComponentType[] _buildingChanges;
        private ComponentType[] _upgradeChanges;
        private ComponentType[] _menuChanges;
        private bool _loaded;
        private bool _refreshRequested = true;
        private int _lastBuildingCount = -1;
        private int _lastUpgradeCount = -1;
        private int _lastMenuCount = -1;

        protected override void OnCreate()
        {
            base.OnCreate();

            _prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();

            _buildingPrefabQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<BuildingData>(),
                    ComponentType.ReadOnly<PrefabData>()
                },
                None = new[] { ComponentType.ReadOnly<Deleted>() }
            });

            _serviceUpgradeQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<ServiceUpgradeData>(),
                    ComponentType.ReadWrite<ServiceUpgradeBuilding>(),
                    ComponentType.ReadOnly<PrefabData>()
                },
                None = new[] { ComponentType.ReadOnly<Deleted>() }
            });

            _buildingMenuQuery = GetEntityQuery(ComponentType.ReadOnly<BuildingData>(),
                ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<BuildingUpgradeElement>(),
                ComponentType.Exclude<Deleted>());
            _buildingChanges = new[] { ComponentType.ReadOnly<BuildingData>() };
            _upgradeChanges = new[] { ComponentType.ReadOnly<ServiceUpgradeData>(), ComponentType.ReadWrite<ServiceUpgradeBuilding>() };
            _menuChanges = new[] { ComponentType.ReadOnly<BuildingUpgradeElement>() };

            RequireForUpdate(_buildingPrefabQuery);
            RequireForUpdate(_serviceUpgradeQuery);
        }

        protected override void OnUpdate()
        {
            if (!_loaded)
                return;

            int buildingCount = _buildingPrefabQuery.CalculateEntityCount();
            int upgradeCount = _serviceUpgradeQuery.CalculateEntityCount();
            int menuCount = _buildingMenuQuery.CalculateEntityCount();
            if (!_refreshRequested && buildingCount == _lastBuildingCount &&
                upgradeCount == _lastUpgradeCount && menuCount == _lastMenuCount &&
                !HasChanged(_buildingPrefabQuery, _buildingChanges) &&
                !HasChanged(_serviceUpgradeQuery, _upgradeChanges) &&
                !HasChanged(_buildingMenuQuery, _menuChanges))
                return;

            Dictionary<Entity, string> buildingCategories = BuildBuildingCategoryMap();
            Dictionary<string, List<Entity>> buildingsByCategory = GroupBuildings(buildingCategories);

            // Adding a buffer is structural and invalidates ALL borrowed buffer
            // handles. Prepare parents before borrowing any upgrade's parent buffer.
            foreach (Entity building in buildingCategories.Keys)
            {
                if (!EntityManager.HasBuffer<BuildingUpgradeElement>(building))
                    EntityManager.AddBuffer<BuildingUpgradeElement>(building);
            }

            int touchedUpgrades = 0;
            int skippedFixedFootprintUpgrades = 0;
            int skippedUncategorizedUpgrades = 0;
            int addedUpgradeParents = 0;
            int addedBuildingEntries = 0;

            using (NativeArray<Entity> upgrades = _serviceUpgradeQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity upgrade in upgrades)
                {
                    ServiceUpgradeData serviceUpgradeData = EntityManager.GetComponentData<ServiceUpgradeData>(upgrade);

                    if (!IsFlexibleSubBuilding(upgrade, serviceUpgradeData, out string skipReason))
                    {
                        skippedFixedFootprintUpgrades++;
                        LogUpgradeDecision(upgrade, serviceUpgradeData, "skip", skipReason, null, 0, 0);
                        continue;
                    }

                    DynamicBuffer<ServiceUpgradeBuilding> allowedBuildings = EntityManager.GetBuffer<ServiceUpgradeBuilding>(upgrade);
                    HashSet<string> targetCategories = GetTargetCategories(allowedBuildings, buildingCategories);

                    if (targetCategories.Count == 0)
                    {
                        skippedUncategorizedUpgrades++;
                        LogUpgradeDecision(upgrade, serviceUpgradeData, "skip", "no categorized parent buildings", targetCategories, allowedBuildings.Length, 0);
                        continue;
                    }

                    bool touchedUpgrade = false;
                    int addedForUpgrade = 0;

                    foreach (string category in targetCategories)
                    {
                        if (!buildingsByCategory.TryGetValue(category, out List<Entity> categoryBuildings))
                        {
                            continue;
                        }

                        foreach (Entity building in categoryBuildings)
                        {
                            if (!ContainsAllowedBuilding(allowedBuildings, building))
                            {
                                allowedBuildings.Add(new ServiceUpgradeBuilding(building));
                                addedUpgradeParents++;
                                addedForUpgrade++;
                                touchedUpgrade = true;
                            }

                            if (EnsureBuildingUpgrade(building, upgrade))
                            {
                                addedBuildingEntries++;
                                touchedUpgrade = true;
                            }
                        }
                    }

                    if (touchedUpgrade)
                    {
                        touchedUpgrades++;
                        LogUpgradeDecision(upgrade, serviceUpgradeData, "expand", "eligible external sub-building", targetCategories, allowedBuildings.Length, addedForUpgrade);
                    }
                    else
                    {
                        LogUpgradeDecision(upgrade, serviceUpgradeData, "keep", "already available for all categorized parent buildings", targetCategories, allowedBuildings.Length, 0);
                    }
                }
            }

            Mod.Log.Info($"Flexible Sub Buildings expanded {touchedUpgrades} external sub-building upgrades; skipped {skippedFixedFootprintUpgrades} fixed-footprint upgrades and {skippedUncategorizedUpgrades} uncategorized upgrades; added {addedUpgradeParents} upgrade parent links and {addedBuildingEntries} building menu links.");
            _lastBuildingCount = buildingCount;
            _lastUpgradeCount = upgradeCount;
            _lastMenuCount = _buildingMenuQuery.CalculateEntityCount();
            _refreshRequested = false;
        }

        public void RequestRefresh()
        {
            _refreshRequested = true;
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            _loaded = false;
            _lastBuildingCount = _lastUpgradeCount = _lastMenuCount = -1;
            RequestRefresh();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            _loaded = mode.IsGameOrEditor();
            RequestRefresh();
        }

        private static bool HasChanged(EntityQuery query, ComponentType[] types)
        {
            query.SetChangedVersionFilter(types);
            try
            {
                return !query.IsEmpty;
            }
            finally
            {
                // The expansion pass needs all parents/upgrades, not only changed chunks.
                query.ResetFilter();
            }
        }

        private bool IsFlexibleSubBuilding(Entity upgrade, ServiceUpgradeData serviceUpgradeData, out string reason)
        {
            if (serviceUpgradeData.m_MaxPlacementDistance <= 0f)
            {
                reason = "no placement distance";
                return false;
            }

            // Internal extensions remain fixed even if they also carry building
            // or placeable data. Check this restriction before those broad tags.
            if (EntityManager.HasComponent<BuildingExtensionData>(upgrade))
            {
                BuildingExtensionData extensionData = EntityManager.GetComponentData<BuildingExtensionData>(upgrade);
                reason = extensionData.m_External ? "external building extension with placement distance" : "internal building extension";
                return extensionData.m_External;
            }

            if (EntityManager.HasComponent<BuildingData>(upgrade))
            {
                reason = "building upgrade with placement distance";
                return true;
            }

            if (EntityManager.HasComponent<PlaceableObjectData>(upgrade))
            {
                reason = "placeable object upgrade with placement distance";
                return true;
            }

            reason = "not a building/placeable/external extension upgrade";
            return false;
        }

        private void LogUpgradeDecision(Entity upgrade, ServiceUpgradeData serviceUpgradeData, string action, string reason, HashSet<string> targetCategories, int allowedBuildingCount, int addedParents)
        {
            if (Mod.Settings?.DetailedLogging != true)
            {
                return;
            }

            string categories = targetCategories == null || targetCategories.Count == 0
                ? "-"
                : string.Join(",", targetCategories);

            Mod.Log.Info(
                $"Flexible Sub Buildings {action}: {GetPrefabNameSafe(upgrade)} ({upgrade.Index}) reason={reason}; categories={categories}; allowed={allowedBuildingCount}; addedParents={addedParents}; maxDistance={serviceUpgradeData.m_MaxPlacementDistance}; maxOffset={serviceUpgradeData.m_MaxPlacementOffset}; components={GetUpgradeComponentFlags(upgrade)}");
        }

        private string GetUpgradeComponentFlags(Entity upgrade)
        {
            bool hasBuildingData = EntityManager.HasComponent<BuildingData>(upgrade);
            bool hasPlaceableData = EntityManager.HasComponent<PlaceableObjectData>(upgrade);
            bool hasExtensionData = EntityManager.HasComponent<BuildingExtensionData>(upgrade);

            if (!hasExtensionData)
            {
                return $"BuildingData={hasBuildingData},PlaceableObjectData={hasPlaceableData},BuildingExtensionData=False";
            }

            BuildingExtensionData extensionData = EntityManager.GetComponentData<BuildingExtensionData>(upgrade);
            return $"BuildingData={hasBuildingData},PlaceableObjectData={hasPlaceableData},BuildingExtensionData=True,External={extensionData.m_External},LotSize={extensionData.m_LotSize.x}x{extensionData.m_LotSize.y}";
        }

        private string GetPrefabNameSafe(Entity prefab)
        {
            try
            {
                string name = _prefabSystem?.GetPrefabName(prefab);
                if (!string.IsNullOrEmpty(name))
                {
                    return name;
                }
            }
            catch
            {
            }

            return $"Prefab {prefab.Index}";
        }

        private Dictionary<Entity, string> BuildBuildingCategoryMap()
        {
            Dictionary<Entity, string> result = new Dictionary<Entity, string>();

            using (NativeArray<Entity> buildings = _buildingPrefabQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity building in buildings)
                {
                    if (EntityManager.HasComponent<ServiceUpgradeData>(building))
                    {
                        continue;
                    }

                    if (IsIgnoredBuilding(building))
                    {
                        continue;
                    }

                    if (TryGetBuildingCategory(building, out string category))
                    {
                        result[building] = category;
                    }
                }
            }

            return result;
        }

        private static Dictionary<string, List<Entity>> GroupBuildings(Dictionary<Entity, string> buildingCategories)
        {
            Dictionary<string, List<Entity>> result = new Dictionary<string, List<Entity>>();

            foreach (KeyValuePair<Entity, string> pair in buildingCategories)
            {
                if (!result.TryGetValue(pair.Value, out List<Entity> buildings))
                {
                    buildings = new List<Entity>();
                    result[pair.Value] = buildings;
                }

                buildings.Add(pair.Key);
            }

            return result;
        }

        private static HashSet<string> GetTargetCategories(DynamicBuffer<ServiceUpgradeBuilding> allowedBuildings, Dictionary<Entity, string> buildingCategories)
        {
            HashSet<string> result = new HashSet<string>();

            for (int i = 0; i < allowedBuildings.Length; i++)
            {
                Entity building = allowedBuildings[i].m_Building;
                if (buildingCategories.TryGetValue(building, out string category))
                {
                    result.Add(category);
                }
            }

            return result;
        }

        private bool EnsureBuildingUpgrade(Entity building, Entity upgrade)
        {
            DynamicBuffer<BuildingUpgradeElement> upgrades = EntityManager.GetBuffer<BuildingUpgradeElement>(building);

            for (int i = 0; i < upgrades.Length; i++)
            {
                if (upgrades[i].m_Upgrade == upgrade)
                {
                    return false;
                }
            }

            upgrades.Add(new BuildingUpgradeElement(upgrade));
            return true;
        }

        private static bool ContainsAllowedBuilding(DynamicBuffer<ServiceUpgradeBuilding> allowedBuildings, Entity building)
        {
            for (int i = 0; i < allowedBuildings.Length; i++)
            {
                if (allowedBuildings[i].m_Building == building)
                {
                    return true;
                }
            }

            return false;
        }

        private bool TryGetBuildingCategory(Entity building, out string category)
        {
            if (EntityManager.HasComponent<SchoolData>(building))
            {
                SchoolData data = EntityManager.GetComponentData<SchoolData>(building);
                category = $"School:{data.m_EducationLevel}";
                return true;
            }

            if (EntityManager.HasComponent<FireStationData>(building))
            {
                category = "FireStation";
                return true;
            }

            if (EntityManager.HasComponent<PoliceStationData>(building))
            {
                category = "PoliceStation";
                return true;
            }

            if (EntityManager.HasComponent<HospitalData>(building))
            {
                category = "Hospital";
                return true;
            }

            if (EntityManager.HasComponent<PrisonData>(building))
            {
                category = "Prison";
                return true;
            }

            if (EntityManager.HasComponent<DeathcareFacilityData>(building))
            {
                category = "DeathcareFacility";
                return true;
            }

            if (EntityManager.HasComponent<GarbageFacilityData>(building))
            {
                category = "GarbageFacility";
                return true;
            }

            if (EntityManager.HasComponent<PowerPlantData>(building))
            {
                category = GetPowerPlantCategory(building);
                return true;
            }

            if (EntityManager.HasComponent<WaterPumpingStationData>(building))
            {
                category = "WaterPumpingStation";
                return true;
            }

            if (EntityManager.HasComponent<WaterTowerData>(building))
            {
                category = "WaterTower";
                return true;
            }

            if (EntityManager.HasComponent<WastewaterTreatmentPlantData>(building))
            {
                category = "WastewaterTreatmentPlant";
                return true;
            }

            if (EntityManager.HasComponent<TransportDepotData>(building))
            {
                TransportDepotData data = EntityManager.GetComponentData<TransportDepotData>(building);
                category = $"TransportDepot:{data.m_TransportType}";
                return true;
            }

            if (EntityManager.HasComponent<CargoTransportStationData>(building))
            {
                category = "CargoTransportStation";
                return true;
            }

            if (EntityManager.HasComponent<TransportStationData>(building))
            {
                category = GetTransportStationCategory(building);
                return true;
            }

            if (EntityManager.HasComponent<PostFacilityData>(building))
            {
                category = "PostFacility";
                return true;
            }

            if (EntityManager.HasComponent<TelecomFacilityData>(building))
            {
                category = "TelecomFacility";
                return true;
            }

            if (EntityManager.HasComponent<MaintenanceDepotData>(building))
            {
                category = "MaintenanceDepot";
                return true;
            }

            if (EntityManager.HasComponent<EmergencyShelterData>(building))
            {
                category = "EmergencyShelter";
                return true;
            }

            if (EntityManager.HasComponent<ParkingFacilityData>(building))
            {
                category = "ParkingFacility";
                return true;
            }

            if (EntityManager.HasComponent<ParkData>(building))
            {
                category = "Park";
                return true;
            }

            if (EntityManager.HasComponent<AdminBuildingData>(building))
            {
                category = "AdministrationBuilding";
                return true;
            }

            if (EntityManager.HasComponent<WelfareOfficeData>(building))
            {
                category = "WelfareOffice";
                return true;
            }

            if (EntityManager.HasComponent<ServiceObjectData>(building))
            {
                ServiceObjectData data = EntityManager.GetComponentData<ServiceObjectData>(building);
                category = $"ServiceObject:{data.m_Service.Index}";
                return true;
            }

            category = null;
            return false;
        }

        private bool IsIgnoredBuilding(Entity building)
        {
            return EntityManager.HasComponent<SpawnableBuildingData>(building) ||
                EntityManager.HasComponent<SignatureBuildingData>(building);
        }

        private string GetPowerPlantCategory(Entity building)
        {
            List<string> tags = new List<string> { "PowerPlant" };

            AddTagIfPresent<WindPoweredData>(building, tags, "Wind");
            AddTagIfPresent<SolarPoweredData>(building, tags, "Solar");
            AddTagIfPresent<GroundWaterPoweredData>(building, tags, "GroundWater");
            AddTagIfPresent<WaterPoweredData>(building, tags, "Water");
            AddTagIfPresent<GarbagePoweredData>(building, tags, "Garbage");
            AddTagIfPresent<EmergencyGeneratorData>(building, tags, "EmergencyGenerator");

            return string.Join(":", tags);
        }

        private string GetTransportStationCategory(Entity building)
        {
            if (EntityManager.HasComponent<TransportStopData>(building))
            {
                TransportStopData data = EntityManager.GetComponentData<TransportStopData>(building);
                return $"TransportStation:{data.m_TransportType}:{data.m_PassengerTransport}:{data.m_CargoTransport}";
            }

            return "TransportStation";
        }

        private void AddTagIfPresent<T>(Entity building, List<string> tags, string tag) where T : unmanaged, IComponentData
        {
            if (EntityManager.HasComponent<T>(building))
            {
                tags.Add(tag);
            }
        }
    }
}
