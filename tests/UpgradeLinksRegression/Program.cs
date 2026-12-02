using FlexibleSubBuildings.Systems;
using Game;
using Game.Common;
using Game.Prefabs;
using Unity.Entities;

int checks = 0;
void Check(bool condition, string scenario)
{
    if (!condition) throw new Exception(scenario);
    checks++;
}
var world = new World();
var em = world.EntityManager;
var system = new FlexibleSubBuildingsSystem();
system.Initialize(world);
Entity Building<T>(T category) where T : struct
{
    var entity = em.CreateEntity();
    em.SetComponentData(entity, new PrefabData());
    em.SetComponentData(entity, new BuildingData());
    em.SetComponentData(entity, category);
    return entity;
}
Entity Upgrade(Entity parent, float distance = 20, bool building = true)
{
    var entity = em.CreateEntity();
    em.SetComponentData(entity, new PrefabData());
    if (building) em.SetComponentData(entity, new BuildingData());
    em.SetComponentData(entity, new ServiceUpgradeData { m_MaxPlacementDistance = distance, m_UpgradeCost = 123 });
    em.AddBuffer<ServiceUpgradeBuilding>(entity).Add(new(parent));
    return entity;
}
int ParentCount(Entity upgrade, Entity building)
{
    var buffer = em.GetBuffer<ServiceUpgradeBuilding>(upgrade);
    int count = 0;
    for (int i = 0; i < buffer.Length; i++) if (buffer[i].m_Building == building) count++;
    return count;
}
int MenuCount(Entity building, Entity upgrade)
{
    if (!em.HasBuffer<BuildingUpgradeElement>(building)) return 0;
    var buffer = em.GetBuffer<BuildingUpgradeElement>(building);
    int count = 0;
    for (int i = 0; i < buffer.Length; i++) if (buffer[i].m_Upgrade == upgrade) count++;
    return count;
}

var a = Building(new HospitalData());
var b = Building(new HospitalData());
var police = Building(new PoliceStationData());
var growable = Building(new HospitalData()); em.SetComponentData(growable, new SpawnableBuildingData());
var signature = Building(new HospitalData()); em.SetComponentData(signature, new SignatureBuildingData());
var deleted = Building(new HospitalData()); em.SetComponentData(deleted, new Deleted());
var notAPrefab = em.CreateEntity(); em.SetComponentData(notAPrefab, new BuildingData()); em.SetComponentData(notAPrefab, new HospitalData());
var upgrade = Upgrade(a);
var fixedUpgrade = Upgrade(a, 0);
var internalExtension = Upgrade(a); em.SetComponentData(internalExtension, new PlaceableObjectData());
em.SetComponentData(internalExtension, new BuildingExtensionData { m_External = false });
var externalExtension = Upgrade(a, building: false);
em.SetComponentData(externalExtension, new BuildingExtensionData { m_External = true });
var elementary = Building(new SchoolData { m_EducationLevel = 1 });
var elementary2 = Building(new SchoolData { m_EducationLevel = 1 });
var highSchool = Building(new SchoolData { m_EducationLevel = 2 });
var schoolUpgrade = Upgrade(elementary);

system.RunUpdate();
Check(ParentCount(upgrade, b) == 0, "No expansion before city/editor loading completes");
system.CompleteLoad(); system.RunUpdate();
Check(ParentCount(upgrade, b) == 1 && MenuCount(b, upgrade) == 1, "Both directions linked without invalid buffer handles");
Check(ParentCount(upgrade, police) == 0, "Unrelated service category excluded");
Check(ParentCount(upgrade, growable) == 0, "Growables excluded");
Check(ParentCount(upgrade, signature) == 0, "Signature buildings excluded");
Check(ParentCount(upgrade, deleted) == 0, "Deleted prefabs excluded");
Check(ParentCount(upgrade, notAPrefab) == 0, "Instance data cannot become a prefab parent");
Check(ParentCount(fixedUpgrade, b) == 0, "Zero-distance upgrade stays fixed");
Check(ParentCount(internalExtension, b) == 0, "Internal extension stays fixed even with building/placeable tags");
Check(ParentCount(externalExtension, b) == 1, "External extension remains supported");
Check(ParentCount(schoolUpgrade, elementary2) == 1 && ParentCount(schoolUpgrade, highSchool) == 0, "School levels stay separate");
Check(em.GetComponentData<ServiceUpgradeData>(upgrade).m_UpgradeCost == 123, "Upgrade settings unchanged");
int logCount = FlexibleSubBuildings.Mod.Log.Count;
for (int i = 0; i < 100; i++) system.RunUpdate();
Check(FlexibleSubBuildings.Mod.Log.Count == logCount, "Unchanged frames skip expansion work and summary logs");
Check(ParentCount(upgrade, b) == 1 && MenuCount(b, upgrade) == 1, "Repeated frames do not duplicate links");
system.RequestRefresh(); system.RunUpdate();
Check(ParentCount(upgrade, b) == 1 && MenuCount(b, upgrade) == 1, "Requested refresh is idempotent");

var c = Building(new HospitalData()); system.RunUpdate();
Check(ParentCount(upgrade, c) == 1 && MenuCount(c, upgrade) == 1, "Late parent receives existing upgrade");
var lateUpgrade = Upgrade(a); system.RunUpdate();
Check(ParentCount(lateUpgrade, b) == 1 && ParentCount(lateUpgrade, c) == 1, "Late upgrade expands to all existing parents");
Check(MenuCount(b, lateUpgrade) == 1 && MenuCount(c, lateUpgrade) == 1, "Late upgrade appears once in parent menus");

em.GetBuffer<ServiceUpgradeBuilding>(upgrade).Clear();
em.GetBuffer<ServiceUpgradeBuilding>(upgrade).Add(new(a));
system.RunUpdate();
Check(ParentCount(upgrade, b) == 1 && ParentCount(upgrade, c) == 1, "Reset parent list is repaired without count change");
em.GetBuffer<BuildingUpgradeElement>(b).Clear(); system.RunUpdate();
Check(MenuCount(b, upgrade) == 1 && MenuCount(b, lateUpgrade) == 1, "Reset menu buffer is repaired");
em.RemoveBuffer<BuildingUpgradeElement>(c); system.RunUpdate();
Check(MenuCount(c, upgrade) == 1 && MenuCount(c, lateUpgrade) == 1, "Removed menu buffer is recreated before borrowing handles");

em.SetComponentData(fixedUpgrade, new ServiceUpgradeData { m_MaxPlacementDistance = 30, m_UpgradeCost = 123 });
system.RunUpdate();
Check(ParentCount(fixedUpgrade, b) == 1, "Changed upgrade eligibility triggers refresh");
Check(ParentCount(internalExtension, b) == 0, "Internal restriction survives later passes");

system.Preload();
em.GetBuffer<BuildingUpgradeElement>(a).Clear();
system.RunUpdate();
Check(MenuCount(a, upgrade) == 0, "Preload suspends writes");
system.CompleteLoad(); system.RunUpdate();
Check(MenuCount(a, upgrade) == 1, "Next city load refreshes persistent prefabs");
system.CompleteLoad(GameMode.MainMenu);
em.GetBuffer<BuildingUpgradeElement>(a).Clear(); system.RequestRefresh(); system.RunUpdate();
Check(MenuCount(a, upgrade) == 0, "Main menu does not modify prefab links");
system.CompleteLoad(GameMode.Editor); system.RunUpdate();
Check(MenuCount(a, upgrade) == 1, "Editor load refreshes links");

system.Preload(); em.Clear();
var newA = Building(new HospitalData());
var newB = Building(new HospitalData());
var newUpgrade = Upgrade(newA);
system.CompleteLoad(); system.RunUpdate();
Check(ParentCount(newUpgrade, newB) == 1 && MenuCount(newB, newUpgrade) == 1, "Second city with reused entity IDs uses fresh data");
system.RequestRefresh(); system.RunUpdate();
Check(ParentCount(newUpgrade, newB) == 1 && MenuCount(newB, newUpgrade) == 1, "Second-city follow-up remains idempotent");

Console.WriteLine($"PASS: {checks} upgrade-link regression checks (production system with engine contract doubles).");
