using Game;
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
        private PrefabSystem _prefabSystem;

        protected override void OnCreate()
        {
            base.OnCreate();

            _prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();

            _buildingPrefabQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<BuildingData>()
                }
            });

            _serviceUpgradeQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadWrite<ServiceUpgradeData>(),
                    ComponentType.ReadWrite<ServiceUpgradeBuilding>()
                }
            });

            RequireForUpdate(_buildingPrefabQuery);
            RequireForUpdate(_serviceUpgradeQuery);
        }

        protected override void OnUpdate()
        {
            Dictionary<Entity, string> buildingCategories = BuildBuildingCategoryMap();
            Dictionary<string, List<Entity>> buildingsByCategory = GroupBuildings(buildingCategories);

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
            Enabled = false;
        }

        private bool IsFlexibleSubBuilding(Entity upgrade, ServiceUpgradeData serviceUpgradeData, out string reason)
        {
            if (serviceUpgradeData.m_MaxPlacementDistance <= 0f)
            {
                reason = "no placement distance";
                return false;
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

            if (EntityManager.HasComponent<BuildingExtensionData>(upgrade))
            {
                BuildingExtensionData extensionData = EntityManager.GetComponentData<BuildingExtensionData>(upgrade);
                if (extensionData.m_External)
                {
                    reason = "external building extension with placement distance";
                    return true;
                }

                reason = "internal building extension";
                return false;
            }

            reason = "not a building/placeable/external extension upgrade";
            return false;
        }

        private void LogUpgradeDecision(Entity upgrade, ServiceUpgradeData serviceUpgradeData, string action, string reason, HashSet<string> targetCategories, int allowedBuildingCount, int addedParents)
        {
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
            DynamicBuffer<BuildingUpgradeElement> upgrades;

            if (EntityManager.HasBuffer<BuildingUpgradeElement>(building))
            {
                upgrades = EntityManager.GetBuffer<BuildingUpgradeElement>(building);
            }
            else
            {
                upgrades = EntityManager.AddBuffer<BuildingUpgradeElement>(building);
            }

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
                PoliceStationData data = EntityManager.GetComponentData<PoliceStationData>(building);
                category = $"PoliceStation:{data.m_PurposeMask}";
                return true;
            }

            if (EntityManager.HasComponent<HospitalData>(building))
            {
                HospitalData data = EntityManager.GetComponentData<HospitalData>(building);
                category = $"Hospital:{data.m_TreatDiseases}:{data.m_TreatInjuries}";
                return true;
            }

            if (EntityManager.HasComponent<PrisonData>(building))
            {
                category = "Prison";
                return true;
            }

            if (EntityManager.HasComponent<DeathcareFacilityData>(building))
            {
                DeathcareFacilityData data = EntityManager.GetComponentData<DeathcareFacilityData>(building);
                category = $"DeathcareFacility:{data.m_LongTermStorage}";
                return true;
            }

            if (EntityManager.HasComponent<GarbageFacilityData>(building))
            {
                GarbageFacilityData data = EntityManager.GetComponentData<GarbageFacilityData>(building);
                category = $"GarbageFacility:{data.m_IndustrialWasteOnly}:{data.m_LongTermStorage}";
                return true;
            }

            if (EntityManager.HasComponent<PowerPlantData>(building))
            {
                category = GetPowerPlantCategory(building);
                return true;
            }

            if (EntityManager.HasComponent<WaterPumpingStationData>(building))
            {
                WaterPumpingStationData data = EntityManager.GetComponentData<WaterPumpingStationData>(building);
                category = $"WaterPumpingStation:{data.m_Types}";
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
                category = $"TransportDepot:{data.m_TransportType}:{data.m_SizeClass}:{data.m_DispatchCenter}";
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
                MaintenanceDepotData data = EntityManager.GetComponentData<MaintenanceDepotData>(building);
                category = $"MaintenanceDepot:{data.m_MaintenanceType}";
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

            if (EntityManager.HasComponent<SpawnableBuildingData>(building))
            {
                SpawnableBuildingData data = EntityManager.GetComponentData<SpawnableBuildingData>(building);
                category = $"SpawnableBuilding:{data.m_ZonePrefab.Index}:{data.m_Level}";
                return true;
            }

            if (EntityManager.HasComponent<SignatureBuildingData>(building))
            {
                category = GetSignatureBuildingCategory(building);
                return true;
            }

            category = null;
            return false;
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

        private string GetSignatureBuildingCategory(Entity building)
        {
            if (EntityManager.HasComponent<CommercialCompanyData>(building))
            {
                return "SignatureBuilding:Commercial";
            }

            if (EntityManager.HasComponent<IndustrialCompanyData>(building))
            {
                return "SignatureBuilding:Industrial";
            }

            if (EntityManager.HasComponent<OfficeBuilding>(building))
            {
                return "SignatureBuilding:Office";
            }

            if (EntityManager.HasComponent<BuildingPropertyData>(building))
            {
                BuildingPropertyData data = EntityManager.GetComponentData<BuildingPropertyData>(building);
                if (data.m_ResidentialProperties > 0)
                {
                    return "SignatureBuilding:Residential";
                }
            }

            return "SignatureBuilding";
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
