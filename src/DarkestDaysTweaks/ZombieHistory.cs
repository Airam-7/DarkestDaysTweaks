using Il2CppDRS.Model;
using Il2CppDRS.Model.Location;
using Il2CppDRS.Model.Location.NpcSpawning;
using Il2CppDRS.Database.Levels.NpcSpawning;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace DarkestDaysTweaks;

internal static class ZombieHistory
{
    internal sealed record Spawn(string Id, string Type, string? Name, bool Global, bool Conversation,
        float[] Position, float[] Rotation, string Visual, string AiVisual, string Territory,
        string Animation, string StateMachine, string Barks, bool PatrolFacing, int FinishFacing, bool Alertness);
    internal sealed record Live(string Id, bool Human, float Health, float MaxHealth, string Discovery,
        string Inventory, int Capacity, string Corpse, string Sequence, float Trust);
    internal sealed record Group(string Id, bool AtStart, Spawn[] Spawns);
    internal sealed record Area(bool Visited, bool Cleared, int Tier, float Difficulty, string[] Layouts,
        string[] Population, string[] Dead, Live[] Alive, Spawn[] Spawns, Group[] Events, string[] Triggered)
    {
        internal bool Main(string id) => Population.Contains(id) &&
            !Events.Any(g => g.Spawns.Any(s => s.Id == id)) &&
            Spawns.Count(s => s.Id == id) == 1;
    }

    internal static Dictionary<string,string> Definitions()
    {
        // Verified in slot 12. At the main menu the native database may still be unloaded.
        var result = new Dictionary<string,string>
        {
            ["3569f8cef05060cb1f3188e9bf73d57c"] = "ZombieThreat_Dormant_1s",
            ["41be665e74961f99978e06e708a40466"] = "ZombieThreat_Dormant_3s",
            ["4f1bb7cd8e17ba28f984ce1bcfeabb92"] = "ZombieThreat_Patrol",
            ["6d1051ce0a27feede69903b4ea9a42c1"] = "ZombieThreat_Static",
            ["7722afb4866fc43b53c8150651b50686"] = "ZombieThreat_Screamer_Static_Random_Turn",
            ["79e7dfd8545b8b9a26428c8835b5eac4"] = "ZombieThreat_Screamer_Patrol_Random_Turn",
            ["8226715d3865a1ec503b1a0d67442770"] = "ZombieThreat_Fast_Patrol",
            ["960933b30d90682c67dd4e45c02f986d"] = "ZombieThreat_Static_Random_Turn",
            ["979787e0968f2c58e76185bdb1d67e41"] = "ZombieThreat_Grabber_Patrol",
            ["cdebffa30022a9a4b01db33a9a43bfe7"] = "ZombieThreat_Fast_Static_Random_Turn",
            ["f7ef0f5f4f01d3b7f32b337c226c0591"] = "ZombieThreat_Patrol_Random_Turn",
        };
        foreach (var asset in Resources.FindObjectsOfTypeAll(Il2CppType.Of<NpcTypeConfigData>()))
            if (asset.TryCast<NpcTypeConfigData>() is { IsHuman:false } config)
                result[config.Guid.ToString()] = config.name;
        return result;
    }

    internal static Dictionary<string,Area> Extract(GameModel model, Dictionary<string,string> names)
    {
        Spawn Read(NpcSpawnModel s)
        {
            var p = s.SpawnPosition;
            var q = s.SpawnRotation;
            var type = s.NpcTypeConfigGuid.ToString();
            return new(s.NpcGuid.ToString(), type, names.GetValueOrDefault(type), s.IsGlobalNpc,
                s.EnableConversation, new[]{p.x,p.y,p.z}, new[]{q.x,q.y,q.z,q.w}, s.VisualGuid.ToString(),
                s.AiVisualGuid.ToString(), s.TerritoryGuid.ToString(), s.AlertnessAnimGuid.ToString(),
                s.HfsmWrapperGuid.ToString(), s.BarksGuid.ToString(), s.UseFacingAsInitialPatrolDirection,
                s.FinishNavigationDefaultFacing, s.EvaluateAlertnessChangesForPlans);
        }
        var areas = new Dictionary<string,Area>();
        foreach (var pair in model.Locations.Locations)
        {
            var location = pair.Value.TryCast<LocationModel>();
            if (location?.NpcSpawnLayoutModel is not { } l) continue;
            var live = new List<Live>();
            foreach (var n in l.AliveNpcs)
                if (n != null) live.Add(new(n.Guid.ToString(),n.IsHuman,n.Health.Value,n.Health.MaxValue,
                    n.DiscoveryId.ToString(),n.Inventory?.Guid.ToString() ?? "",n.Inventory?.MaxSize ?? 0,
                    n.CorpseInteractable.ToString(),n.SequenceGuid.ToString(),n.DefaultTrust));
            var groups = new List<Group>();
            foreach (var g in l.TriggeredSpawnGroups)
                if (g != null) groups.Add(new(g.DataGuid.ToString(),g.SpawnAtStart,
                    g.NpcSpawns.ToArray().Where(s => s != null).Select(Read).ToArray()));
            areas.Add(pair.Key.ToString(),new(location.Visited,l.Cleared,l.DifficultyTier,l.DifficultyProportion,
                l.PopulatedLayouts.ToArray().Select(x=>x.ToString()).ToArray(),
                l.PopulationNpcs.ToArray().Select(x=>x.ToString()).ToArray(),
                l.DeadNpcs.ToArray().Select(x=>x.ToString()).ToArray(),live.ToArray(),
                l.NpcsToSpawn.ToArray().Where(s=>s != null).Select(Read).ToArray(),groups.ToArray(),
                l.AlreadyTriggeredSpawnGroups.ToArray().Select(x=>x.ToString()).ToArray()));
        }
        return areas;
    }
}
