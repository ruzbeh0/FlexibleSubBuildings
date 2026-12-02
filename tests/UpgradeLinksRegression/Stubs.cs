// Engine contract doubles, including buffer invalidation after structural changes.
// Production code is also built separately against the installed game assemblies.
using System.Collections;

namespace Unity.Entities
{
    public interface IComponentData { }
    public readonly record struct Entity(int Index);
    public readonly record struct ComponentType(Type Type, bool Excluded = false)
    {
        public static ComponentType ReadOnly<T>() => new(typeof(T));
        public static ComponentType ReadWrite<T>() => new(typeof(T));
        public static ComponentType Exclude<T>() => new(typeof(T), true);
    }
    public class EntityQueryDesc { public ComponentType[] All; public ComponentType[] None = []; }
    public class EntityManager
    {
        private readonly Dictionary<Entity, Dictionary<Type, object>> data = new();
        private readonly Dictionary<(Entity, Type), uint> changes = new();
        private int next = 1;
        public uint Version { get; private set; } = 1;
        public int Epoch { get; private set; }
        public Entity CreateEntity() { var e = new Entity(next++); data.Add(e, new()); Epoch++; return e; }
        public void SetComponentData<T>(Entity e, T value)
        {
            if (!data[e].ContainsKey(typeof(T))) Epoch++;
            data[e][typeof(T)] = value; Mark(e, typeof(T));
        }
        public void Mark(Entity e, Type t) => changes[(e, t)] = ++Version;
        public T GetComponentData<T>(Entity e) => (T)data[e][typeof(T)];
        public bool HasComponent<T>(Entity e) => data.TryGetValue(e, out var values) && values.ContainsKey(typeof(T));
        public bool HasBuffer<T>(Entity e) => HasComponent<T>(e) && data[e][typeof(T)] is List<T>;
        public DynamicBuffer<T> AddBuffer<T>(Entity e)
        {
            data[e].Add(typeof(T), new List<T>()); Epoch++; Mark(e, typeof(T)); return GetBuffer<T>(e);
        }
        public DynamicBuffer<T> GetBuffer<T>(Entity e) => new((List<T>)data[e][typeof(T)], this, e);
        public void RemoveBuffer<T>(Entity e) { data[e].Remove(typeof(T)); Epoch++; Mark(e, typeof(T)); }
        public List<Entity> Matching(ComponentType[] all, ComponentType[] none) => data.Where(row =>
            all.All(t => row.Value.ContainsKey(t.Type) != t.Excluded) && none.All(t => !row.Value.ContainsKey(t.Type))).Select(row => row.Key).ToList();
        public bool Changed(Entity e, Type t, uint since) => changes.TryGetValue((e, t), out var version) && version > since;
        public void Clear() { data.Clear(); changes.Clear(); next = 1; Epoch++; Version++; }
    }
    public readonly struct DynamicBuffer<T>(List<T> values, EntityManager manager, Entity entity)
    {
        private readonly int epoch = manager.Epoch;
        private void Validate() { if (epoch != manager.Epoch) throw new Exception("Borrowed buffer invalidated by structural change"); }
        public int Length { get { Validate(); return values.Count; } }
        public T this[int i] { get { Validate(); return values[i]; } }
        public void Add(T value) { Validate(); values.Add(value); manager.Mark(entity, typeof(T)); }
        public void Clear() { Validate(); values.Clear(); manager.Mark(entity, typeof(T)); }
    }
    public class EntityQuery(EntityManager manager, ComponentType[] all, ComponentType[] none)
    {
        private ComponentType[] changed = [];
        public uint RequiredVersion;
        public bool IsEmpty => Rows().Count == 0;
        public bool IsEmptyIgnoreFilter => manager.Matching(all, none).Count == 0;
        public int CalculateEntityCount() => Rows().Count;
        public Unity.Collections.NativeArray<Entity> ToEntityArray(Unity.Collections.Allocator allocator) => new(Rows());
        private List<Entity> Rows() => manager.Matching(all, none).Where(e => changed.Length == 0 || changed.Any(t => manager.Changed(e, t.Type, RequiredVersion))).ToList();
        public void SetChangedVersionFilter(ComponentType[] types) => changed = types;
        public void ResetFilter() => changed = [];
    }
    public class World
    {
        public EntityManager EntityManager { get; } = new();
        public T GetOrCreateSystemManaged<T>() where T : new() => new();
    }
}
namespace Unity.Collections
{
    public enum Allocator { Temp }
    public struct NativeArray<T>(List<T> values) : IDisposable, IEnumerable<T>
    {
        public IEnumerator<T> GetEnumerator() => values.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public void Dispose() { }
    }
}
namespace Colossal.Serialization.Entities { public enum Purpose { NewGame, LoadGame } }
namespace Game
{
    public enum GameMode { Game, Editor, MainMenu }
    public static class GameModeExtensions { public static bool IsGameOrEditor(this GameMode mode) => mode != GameMode.MainMenu; }
    public class GameSystemBase
    {
        public Unity.Entities.World World;
        public Unity.Entities.EntityManager EntityManager => World.EntityManager;
        public bool Enabled = true;
        private readonly List<Unity.Entities.EntityQuery> queries = new(), required = new();
        private uint lastVersion;
        public void Initialize(Unity.Entities.World world) { World = world; OnCreate(); }
        public void RunUpdate()
        {
            foreach (var query in queries) query.RequiredVersion = lastVersion;
            if (Enabled && !required.Any(q => q.IsEmptyIgnoreFilter)) { OnUpdate(); lastVersion = EntityManager.Version; }
        }
        public void Preload() => OnGamePreload(Colossal.Serialization.Entities.Purpose.LoadGame, GameMode.Game);
        public void CompleteLoad(GameMode mode = GameMode.Game) => OnGameLoadingComplete(Colossal.Serialization.Entities.Purpose.LoadGame, mode);
        protected virtual void OnCreate() { }
        protected virtual void OnUpdate() { }
        protected virtual void OnGamePreload(Colossal.Serialization.Entities.Purpose purpose, GameMode mode) { }
        protected virtual void OnGameLoadingComplete(Colossal.Serialization.Entities.Purpose purpose, GameMode mode) { }
        protected Unity.Entities.EntityQuery GetEntityQuery(Unity.Entities.EntityQueryDesc desc)
        { var query = new Unity.Entities.EntityQuery(EntityManager, desc.All, desc.None); queries.Add(query); return query; }
        protected Unity.Entities.EntityQuery GetEntityQuery(params Unity.Entities.ComponentType[] all) => GetEntityQuery(new Unity.Entities.EntityQueryDesc { All = all });
        protected void RequireForUpdate(Unity.Entities.EntityQuery query) => required.Add(query);
    }
}
namespace Game.Common { public struct Deleted : Unity.Entities.IComponentData { } }
namespace FlexibleSubBuildings
{
    public class Setting { public bool DetailedLogging; }
    public class TestLog { public int Count; public void Info(string text) => Count++; }
    public static class Mod { public static Setting Settings = new(); public static TestLog Log = new(); }
}
namespace Game.Prefabs
{
    public class PrefabSystem { public string GetPrefabName(Unity.Entities.Entity e) => "Prefab " + e.Index; }
    public struct PrefabData : Unity.Entities.IComponentData { }
    public struct BuildingData : Unity.Entities.IComponentData { }
    public struct ServiceUpgradeData : Unity.Entities.IComponentData
    { public float m_MaxPlacementDistance; public int m_MaxPlacementOffset; public int m_UpgradeCost; }
    public struct ServiceUpgradeBuilding(Unity.Entities.Entity building) { public Unity.Entities.Entity m_Building = building; }
    public struct BuildingUpgradeElement(Unity.Entities.Entity upgrade) { public Unity.Entities.Entity m_Upgrade = upgrade; }
    public struct SchoolData : Unity.Entities.IComponentData { public int m_EducationLevel; }
    public struct Int2 { public int x, y; }
    public struct BuildingExtensionData : Unity.Entities.IComponentData { public bool m_External; public Int2 m_LotSize; }
    public struct TransportDepotData : Unity.Entities.IComponentData { public int m_TransportType; }
    public struct TransportStopData : Unity.Entities.IComponentData { public int m_TransportType; public bool m_PassengerTransport, m_CargoTransport; }
    public struct ServiceObjectData : Unity.Entities.IComponentData { public Unity.Entities.Entity m_Service; }
    public struct PlaceableObjectData : Unity.Entities.IComponentData { }
    public struct SpawnableBuildingData : Unity.Entities.IComponentData { }
    public struct SignatureBuildingData : Unity.Entities.IComponentData { }
    public struct FireStationData : Unity.Entities.IComponentData { }
    public struct PoliceStationData : Unity.Entities.IComponentData { }
    public struct HospitalData : Unity.Entities.IComponentData { }
    public struct PrisonData : Unity.Entities.IComponentData { }
    public struct DeathcareFacilityData : Unity.Entities.IComponentData { }
    public struct GarbageFacilityData : Unity.Entities.IComponentData { }
    public struct PowerPlantData : Unity.Entities.IComponentData { }
    public struct WaterPumpingStationData : Unity.Entities.IComponentData { }
    public struct WaterTowerData : Unity.Entities.IComponentData { }
    public struct WastewaterTreatmentPlantData : Unity.Entities.IComponentData { }
    public struct CargoTransportStationData : Unity.Entities.IComponentData { }
    public struct TransportStationData : Unity.Entities.IComponentData { }
    public struct PostFacilityData : Unity.Entities.IComponentData { }
    public struct TelecomFacilityData : Unity.Entities.IComponentData { }
    public struct MaintenanceDepotData : Unity.Entities.IComponentData { }
    public struct EmergencyShelterData : Unity.Entities.IComponentData { }
    public struct ParkingFacilityData : Unity.Entities.IComponentData { }
    public struct ParkData : Unity.Entities.IComponentData { }
    public struct AdminBuildingData : Unity.Entities.IComponentData { }
    public struct WelfareOfficeData : Unity.Entities.IComponentData { }
    public struct WindPoweredData : Unity.Entities.IComponentData { }
    public struct SolarPoweredData : Unity.Entities.IComponentData { }
    public struct GroundWaterPoweredData : Unity.Entities.IComponentData { }
    public struct WaterPoweredData : Unity.Entities.IComponentData { }
    public struct GarbagePoweredData : Unity.Entities.IComponentData { }
    public struct EmergencyGeneratorData : Unity.Entities.IComponentData { }
}
