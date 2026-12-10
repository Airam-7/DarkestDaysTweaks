using Il2CppDRS.Database.Character.CharacterData;
using Il2CppDRS.Database.Character.CharacterData.NPC;
using Il2CppDRS.Database.Levels.NpcSpawning;
using Il2CppDRS.Model.NPC;
using Il2CppDRS.Model;
using Il2CppDRS.Model.Location.NpcSpawning;
using Il2CppDRS.Game;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.SceneInitialization;
using HarmonyLib;
using MelonLoader;
using Native = Il2CppSystem.Collections.Generic;
using Il2CppInterop.Runtime;
using UnityEngine;
using NpcId = Il2CppDRS.SerializableGuid.SerializableGuid;

namespace DarkestDaysTweaks;

internal static class LocationZombieRespawn
{
    private sealed record Original(int Health, NpcId Type, Vector3 Position, ZombieHistory.Live? Prior=null);
    private sealed record Request(int Seed, NpcId Location, NpcId Layout, Dictionary<NpcId,Original> Kills,
        Il2CppDRS.Database.Levels.LocationData? Data = null, float? Preview = null);
    private static readonly Dictionary<NpcId,Request> Pending = new();
    private sealed record Watch(NpcSpawnLayoutModel Layout, NpcModel Npc, NonPlayableCharacterManager Manager,
        float Deadline, Action Rollback, bool WasCleared);
    private static readonly List<Watch> Watching = new();
    private static MelonLogger.Instance? log;
    private static SaveHistory? history;

    internal static void Install(HarmonyLib.Harmony harmony, MelonLogger.Instance logger, SaveHistory? saves)
    {
        log = logger;
        history = saves;
        harmony.Patch(AccessTools.Method(typeof(NonPlayableCharacterManager), nameof(NonPlayableCharacterManager.PreloadVisualPrefabs)),
            prefix: new HarmonyMethod(typeof(LocationZombieRespawn), nameof(BeforeExpeditionSpawn)));
        harmony.Patch(AccessTools.Method(typeof(NonPlayableCharacterManager), nameof(NonPlayableCharacterManager.SpawnNonPlayableCharacters)),
            prefix: new HarmonyMethod(typeof(LocationZombieRespawn), nameof(BeforeExpeditionSpawn)));
        harmony.Patch(AccessTools.Method(typeof(NonPlayableCharacterManager), nameof(NonPlayableCharacterManager.RegisterSpawnProps)),
            prefix: new HarmonyMethod(typeof(LocationZombieRespawn), nameof(BeforeProps)));
        harmony.Patch(AccessTools.Method(typeof(SceneInitializer), nameof(SceneInitializer.InitializeScene)),
            prefix: new HarmonyMethod(typeof(LocationZombieRespawn), nameof(BeforeScene)));
        harmony.Patch(AccessTools.Method(typeof(GameMain), "OnDestroy"),
            prefix: new HarmonyMethod(typeof(LocationZombieRespawn), nameof(ClearPending)));
        log.Msg("[Respawn zombies] Scene, props and expedition hooks ready.");
    }

    internal static void ClearPending()
    {
        if (Pending.Count>0) log?.Msg($"[Respawn zombies] Campaign ended with {Pending.Count} pending requests.");
        Pending.Clear();
        foreach (var watch in Watching.ToArray()) Verify(watch, true);
    }

    private static void BeforeScene(SceneInitializer __instance, bool __0, NpcId __5)
    {
        try
        {
            if (!__0 || Pending.Count==0) return;
            var game=__instance.m_gameMain;
            var model=game.GameModel.Locations.GetLocationModel<Il2CppDRS.Model.Location.LocationModel>(__5);
            if (model!=null) Prepare(__5,model.NpcSpawnLayoutModel,game,game.NonPlayableCharacterManager);
        }
        catch (Exception ex) { log?.Warning($"[Respawn zombies] Scene init: {ex}"); }
    }

    private static void BeforeProps(NonPlayableCharacterManager __instance)
    {
        try
        {
            var current=__instance.m_locationsManager.GetCurrentLocation();
            if (Pending.Count==0 || current?.Model==null || ActiveGame() is not { } game) return;
            Prepare(current.Guid,current.Model.NpcSpawnLayoutModel,game,__instance);
        }
        catch (Exception ex) { log?.Warning($"[Respawn zombies] Spawn props: {ex}"); }
    }

    private static GameMain? ActiveGame()
    {
        foreach (var asset in Resources.FindObjectsOfTypeAll(Il2CppType.Of<GameMain>()))
            if (asset.TryCast<GameMain>() is { isActiveAndEnabled:true, GameModel:not null } game) return game;
        return null;
    }

    private static void BeforeExpeditionSpawn(NonPlayableCharacterManager __instance,NpcSpawnLayoutModel __0)
    {
        try
        {
            if (Pending.Count==0 || __0==null || ActiveGame() is not { } game) return;
            foreach (var key in Pending.Keys.ToArray())
            {
                var location=game.GameModel.Locations.GetLocationModel<Il2CppDRS.Model.Location.LocationModel>(key);
                if (location?.NpcSpawnLayoutModel?.Pointer==__0.Pointer)
                    Prepare(key,__0,game,__instance);
            }
        }
        catch (Exception ex) { log?.Warning($"[Respawn zombies] Spawn: {ex}"); }
    }

    internal static void OnLocationLoad(Il2CppDRS.Model.Location.LocationModel model)
    {
        try
        {
            if (model == null || !Pending.ContainsKey(model.Guid) || ActiveGame() is not { } game) return;
            Prepare(model.Guid,model.NpcSpawnLayoutModel,game,game.NonPlayableCharacterManager);
        }
        catch (Exception ex) { log?.Warning($"[Respawn zombies] Location load: {ex}"); }
    }

    private static void Prepare(NpcId location,NpcSpawnLayoutModel layout,GameMain game,NonPlayableCharacterManager manager)
    {
        if (!Pending.TryGetValue(location,out var request)) return;
        if (layout==null || manager==null || request.Seed!=game.GameModel.RandomSeed || request.Layout!=layout.BaseLayoutId)
        {
            log?.Warning($"[Respawn zombies] Deferred {location}: manager={manager!=null} layout={layout?.BaseLayoutId} expected={request.Layout} campaignMatch={request.Seed==game.GameModel.RandomSeed}");
            return;
        }
        Pending.Remove(location);
        if (!IsClear(layout) || game.LocationsManager.CurrentShelterLocationGuid==location)
        {
            log?.Warning($"[Respawn zombies] Cancelled {location}: occupied or no longer clear.");
            return;
        }
        if (request.Data != null)
        {
            var model = game.GameModel.Locations.GetLocationModel<Il2CppDRS.Model.Location.LocationModel>(location);
            if (model?.NpcSpawnLayoutModel?.Pointer != layout.Pointer) return;
            var result = Generate(new(null!,model,request.Data,null!),manager,game);
            log?.Msg($"[Respawn zombies] Expedition {location}: {result}");
            return;
        }
        RestoreOriginal(layout,request,manager);
        RefreshPresence(game,layout);
    }

    private static void RestoreOriginal(NpcSpawnLayoutModel layout,Request request,NonPlayableCharacterManager? manager)
    {
        bool wasCleared = layout.ClearedReadOnly.Value;
        var events=ReservedEventSpawns(layout);
        // Recheck against the same serialized lists used on the map. Runtime lookup
        // caches and loaded config assets can change during the scene transition.
        var points=layout.NpcsToSpawn.ToArray().Where(s=>s!=null).ToLookup(s=>s.NpcGuid);
        var live=layout.AliveNpcs.ToArray().Where(n=>n!=null).Select(n=>n.Guid).ToHashSet();
        foreach (var (id,original) in request.Kills)
        {
            NpcModel? npc=null;
            try
            {
                var spawn=points[id].FirstOrDefault();
                var reason = !layout.DeadNpcs.Contains(id) ? "missing death" :
                    events.Contains(id) ? "event" : !layout.PopulationNpcs.Contains(id) ? "outside population" :
                    live.Contains(id) ? "already alive" : points[id].Count()!=1 ? $"points={points[id].Count()}" :
                    spawn==null || spawn.IsGlobalNpc || spawn.EnableConversation || spawn.EvaluateAlertnessChangesForPlans ? "protected" :
                    spawn.NpcTypeConfigGuid!=original.Type || spawn.SpawnPosition!=original.Position ? "type or position changed" : null;
                if (reason!=null || spawn==null)
                {
                    log?.Warning($"[Respawn zombies] Skipped {id}: {reason}.");
                    continue;
                }
                var prior=original.Prior;
                var discovery=default(NpcId);
                if (prior!=null)
                {
                    discovery=System.Runtime.InteropServices.MemoryMarshal.Read<NpcId>(Convert.FromHexString(prior.Discovery));
                    if (discovery.ToString()!=prior.Discovery)
                    {
                        discovery=System.Runtime.InteropServices.MemoryMarshal.Read<NpcId>(Guid.ParseExact(prior.Discovery,"N").ToByteArray());
                        if (discovery.ToString()!=prior.Discovery) throw new InvalidDataException("Discovery ID mismatch");
                    }
                }
                npc=new NpcModel(id,prior is {MaxHealth:>0} ? (int)prior.MaxHealth : original.Health,discovery,
                    prior?.Capacity is >0 and <=256 ? prior.Capacity : 32,false,prior?.Trust ?? 0f,default,default);
                if (!NpcModelExtensions.CanSpawn(npc)) throw new InvalidOperationException("CanSpawn rejected model");
                layout.DeadNpcs.Remove(id);
                layout.AddNpc(npc);
                if (!layout.AliveNpcs.Contains(npc) || !layout.TryGetNpcForGuid(id,out var registered) || registered?.Pointer!=npc.Pointer)
                    throw new InvalidOperationException("Native lookup failed");
                if (manager!=null) Watching.Add(new(layout,npc,manager,Time.realtimeSinceStartup+60f,()=>Undo(layout,npc),wasCleared));
                layout.Cleared = false;
            }
            catch (Exception ex)
            {
                log?.Warning($"[Respawn zombies] {id}: {ex}");
                if (npc!=null) Undo(layout,npc);
            }
        }

    }

    private static void RefreshPresence(GameMain game,NpcSpawnLayoutModel layout)
    {
        try
        {
            layout.UpdateMapPresence(game.m_npcSpawnPopulator.m_worldDifficultyData.MaxFinalDifficultyTier,
                game.GameModel.IdGlobalNpcDictReadOnly);
        }
        catch (Exception ex) { log?.Warning($"[Respawn zombies] Map presence: {ex.Message}"); }
    }

    internal static void ShowPreview(LocationRestock.Selection selection)
    {
        if (Pending.TryGetValue(selection.Model.Guid,out var request) && request.Preview is float value &&
            selection.Model.NpcSpawnLayoutModel.BaseLayoutId==request.Layout && ActiveGame()?.GameModel.RandomSeed==request.Seed)
            selection.Panel.m_threatPresenceParent?.SetSliderValue(value);
    }

    private static void Undo(NpcSpawnLayoutModel layout,NpcModel npc)
    {
        if (layout.AliveNpcs.Contains(npc))
            layout.RemoveNpc(npc);
        if (!layout.DeadNpcs.Contains(npc.Guid)) layout.DeadNpcs.Add(npc.Guid);
    }

    internal static void VerifyScene()
    {
        for (int i=Watching.Count-1;i>=0;i--)
            Verify(Watching[i],false);
    }

    private static void Verify(Watch watch,bool disposing)
    {
            var (layout,npc,manager,deadline,rollback,wasCleared)=watch;
            try
            {
                if (manager.NPCIdToCharacterRoots.TryGetValue(npc.Guid,out var root) && root!=null)
                {
                    Watching.Remove(watch);
                }
                else if (disposing || Time.realtimeSinceStartup>=deadline)
                {
                    Watching.Remove(watch);
                    if (layout.DeadNpcs.Contains(npc.Guid)) return;
                    rollback();
                    if (wasCleared && !layout.AliveNpcs.ToArray().Any(n=>n!=null && !n.IsHuman))
                        layout.Cleared=true;
                    if (ActiveGame() is { } game) RefreshPresence(game,layout);
                    log?.Warning($"[Respawn zombies] No scene character for {npc.Guid}, restored death record.");
                }
            }
            catch (Exception ex)
            {
                Watching.Remove(watch);
                log?.Warning($"[Respawn zombies] Verification: {ex.Message}");
            }
    }

    private static bool CanRepopulate(LocationRestock.Selection selection)
    {
        var layout = selection.Model.NpcSpawnLayoutModel;
        return selection.Model.Visited && IsClear(layout);
    }

    private static bool IsClear(NpcSpawnLayoutModel layout)
    {
        if (layout?.PopulationNpcs==null || layout.ClearedReadOnly?.Value != true ||
            layout.AliveNpcs == null || layout.DeadNpcs == null || layout.NpcsToSpawn == null)
            return false;
        // Cleared locations can still contain friendly characters.
        foreach (var npc in layout.AliveNpcs)
            if (npc != null && !npc.IsHuman) return false;
        return true;
    }

    private static HashSet<NpcId> ReservedEventSpawns(NpcSpawnLayoutModel layout)
    {
        var ids = new HashSet<NpcId>();
        if (layout.TriggeredSpawnGroups != null)
            foreach (var group in layout.TriggeredSpawnGroups)
                if (group?.NpcSpawns != null)
                    foreach (var spawn in group.NpcSpawns)
                        if (spawn != null) ids.Add(spawn.NpcGuid);
        return ids;
    }

    private static void PreviewThreat(LocationRestock.Selection selection,GameMain game,Dictionary<NpcId,Original>? requested)
    {
        var location=selection.Model.Guid;
        var layout=selection.Model.NpcSpawnLayoutModel;
        try
        {
            if (requested==null)
            {
                // Estimate a reroll from its original local points without consuming game RNG.
                requested=new();
                var types=ZombieHistory.Definitions();
                var events=ReservedEventSpawns(layout);
                foreach (var p in layout.NpcsToSpawn)
                    if (p!=null && !p.IsGlobalNpc && !p.EnableConversation && !p.EvaluateAlertnessChangesForPlans && !events.Contains(p.NpcGuid) &&
                        layout.DeadNpcs.Contains(p.NpcGuid) && layout.PopulationNpcs.Contains(p.NpcGuid) &&
                        types.TryGetValue(p.NpcTypeConfigGuid.ToString(),out var name) && name.StartsWith("ZombieThreat_",StringComparison.Ordinal))
                        requested.TryAdd(p.NpcGuid,new(100,p.NpcTypeConfigGuid,p.SpawnPosition));
            }
            var preview=new NpcSpawnLayoutModel();
            preview.DifficultyTier=layout.DifficultyTier;
            preview.DifficultyProportion=layout.DifficultyProportion;
            foreach (var id in layout.PopulationNpcs) preview.PopulationNpcs.Add(id);
            foreach (var point in layout.NpcsToSpawn)
                if (point!=null) preview.AddNpcSpawn(point);
            foreach (var n in layout.AliveNpcs)
                if (n!=null) preview.AddNpc(n);
            foreach (var (id,record) in requested)
                preview.AddNpc(new NpcModel(id,record.Health,default,32,false,0f,default,default));
            preview.Cleared=false;
            RefreshPresence(game,preview);
            Pending[location]=Pending[location] with { Preview=preview.MapPresence };
            ShowPreview(selection);
        }
        catch (Exception ex) { log?.Warning($"[Respawn zombies] Threat preview: {ex.Message}"); }
    }

    private static string Repopulate(LocationRestock.Selection selection)
    {
        if (!CanRepopulate(selection) || ActiveGame() is not { } game)
            return "This location is not eligible for repopulation.";
        var id = selection.Model.Guid;
        Pending[id] = new(game.GameModel.RandomSeed,id,selection.Model.NpcSpawnLayoutModel.BaseLayoutId,
            new(),selection.Data);
        PreviewThreat(selection,game,null);
        log?.Msg($"[Respawn zombies] Queued {id} vanilla tier={selection.Model.NpcSpawnLayoutModel.DifficultyTier}");
        return "Zombies queued for your next visit.";
    }

    private static string Generate(LocationRestock.Selection selection, NonPlayableCharacterManager manager, GameMain game)
    {
        if (!CanRepopulate(selection))
            return "This location is not eligible for repopulation.";
        var layout = selection.Model.NpcSpawnLayoutModel;
        var scenario = selection.Data.Scenario;
        var keys = layout.PopulatedLayouts;
        if (scenario == null || keys == null || keys.Count == 0)
            return "The original spawn layout is unavailable.";

        var layouts = new Native.List<INpcSpawnLayoutData>();
        scenario.GetAllNpcSpawnLayoutData(
            keys.Cast<Native.IReadOnlyList<NpcId>>(), layouts);
        if (game.m_npcSpawnPopulator is { } populator)
        {

            // Generate into a temporary model. Keep the saved layout and event groups intact.
            var scratch = new NpcSpawnLayoutModel();
            scratch.DifficultyTier = layout.DifficultyTier;
            scratch.DifficultyProportion = layout.DifficultyProportion;
            var local = new Native.List<NpcModel>();
            var global = new Native.List<NpcModel>();
            var spawns = new Native.List<NpcSpawnModel>();
            var triggers = new Native.List<TriggeredSpawnGroupModel>();
            var dead = new Native.List<NpcId>();
            foreach (var source in layouts)
                populator.PopulateLayout(source, scratch, local, global, spawns, triggers, dead);

            var zombies = new HashSet<NpcId>();
            foreach (var configAsset in Resources.FindObjectsOfTypeAll(Il2CppType.Of<NpcTypeConfigData>()))
                if (configAsset.TryCast<NpcTypeConfigData>() is { IsHuman: false } config &&
                    config.name.StartsWith("ZombieThreat_", StringComparison.Ordinal))
                    zombies.Add(config.Guid);

            var reserved = ReservedEventSpawns(layout);
            foreach (var group in triggers)
                if (group?.NpcSpawns != null)
                    foreach (var item in group.NpcSpawns)
                        if (item != null) reserved.Add(item.NpcGuid);
            foreach (var npc in layout.AliveNpcs)
                if (npc != null) reserved.Add(npc.Guid);
            foreach (var npc in global)
                if (npc != null) reserved.Add(npc.Guid);
            foreach (var id in dead) reserved.Add(id);

            // A dead local zombie's point can be selected again by the native generator.
            // Protect event and unknown deaths, including ones with no spawn record.
            var replaceable = new Dictionary<NpcId,NpcSpawnModel>();
            foreach (var old in layout.NpcsToSpawn)
            {
                if (old == null) continue;
                if (old.IsGlobalNpc || old.EnableConversation || old.EvaluateAlertnessChangesForPlans || !zombies.Contains(old.NpcTypeConfigGuid) ||
                    !layout.DeadNpcs.Contains(old.NpcGuid) || !layout.PopulationNpcs.Contains(old.NpcGuid) ||
                    !replaceable.TryAdd(old.NpcGuid,old))
                    reserved.Add(old.NpcGuid);
            }
            foreach (var id in layout.DeadNpcs)
                if (!replaceable.ContainsKey(id)) reserved.Add(id);

            var models = new Dictionary<NpcId, NpcModel>();
            foreach (var npc in local)
                if (npc != null && !npc.IsHuman && npc.SequenceGuid==default(NpcId) && NpcModelExtensions.CanSpawn(npc)) models[npc.Guid] = npc;
            var changes = new Stack<(NpcSpawnModel Spawn,NpcModel Npc,NpcSpawnModel? Old,bool Member)>();
            try
            {
                foreach (var spawn in spawns)
                {
                    if (spawn == null || spawn.IsGlobalNpc || spawn.EnableConversation || spawn.EvaluateAlertnessChangesForPlans ||
                        !zombies.Contains(spawn.NpcTypeConfigGuid) ||
                        !models.TryGetValue(spawn.NpcGuid,out var npc) || !reserved.Add(spawn.NpcGuid))
                        continue;
                    var id = spawn.NpcGuid;
                    replaceable.TryGetValue(id,out var old);
                    changes.Push((spawn,npc,old,layout.PopulationNpcs.Contains(id)));
                    if (old != null)
                    {
                        layout.RemoveNpcSpawn(old);
                        layout.DeadNpcs.Remove(id);
                    }
                    layout.AddNpcSpawn(spawn);
                    layout.AddNpc(npc);
                    if (!layout.PopulationNpcs.Contains(id)) layout.PopulationNpcs.Add(id);
                    if (!layout.TryGetNpcForGuid(id,out var registered) || registered?.Pointer != npc.Pointer ||
                        !layout.TryGetNpcSpawnForGuid(id,out var point) || point?.Pointer != spawn.Pointer)
                        throw new InvalidOperationException("Generated zombie registration failed.");
                }
            }
            catch
            {
                foreach (var (spawn,npc,old,member) in changes)
                    Rollback(spawn,npc,old,member);
                throw;
            }

            void Rollback(NpcSpawnModel spawn,NpcModel npc,NpcSpawnModel? old,bool member)
                {
                    var id = spawn.NpcGuid;
                    if (layout.AliveNpcs.Contains(npc)) layout.RemoveNpc(npc);
                    if (layout.NpcsToSpawn.Contains(spawn)) layout.RemoveNpcSpawn(spawn);
                    if (old != null)
                    {
                        if (!layout.NpcsToSpawn.Contains(old)) layout.AddNpcSpawn(old);
                        if (!layout.DeadNpcs.Contains(id)) layout.DeadNpcs.Add(id);
                    }
                    else layout.DeadNpcs.Remove(id);
                    if (!member) layout.PopulationNpcs.Remove(id);
                    else if (!layout.PopulationNpcs.Contains(id)) layout.PopulationNpcs.Add(id);
                }
            if (changes.Count == 0) return "No eligible vanilla zombie spawn points were found.";
            foreach (var (spawn,npc,old,member) in changes)
            {
                Watching.Add(new(layout,npc,manager,Time.realtimeSinceStartup+60f,
                    ()=>Rollback(spawn,npc,old,member),true));
            }
            layout.Cleared = false;
            RefreshPresence(game,layout);
            log?.Msg($"[Respawn zombies] Generated {selection.Model.Guid} vanilla tier={layout.DifficultyTier} proportion={layout.DifficultyProportion} count={changes.Count}");
            return $"Vanilla population prepared. Awaiting {changes.Count} scene registrations.";
        }
        return "The game's zombie generator is unavailable.";
    }
    internal static string Apply(LocationRestock.Selection selection)
    {
        if (!selection.Model.Visited)
            return "Complete your first visit before respawning zombies.";

        var layout = selection.Model.NpcSpawnLayoutModel;
        if (layout?.DeadNpcs == null || layout.NpcsToSpawn == null || layout.AliveNpcs == null)
            return "No saved zombie spawn data at this location.";
        if (!CanRepopulate(selection)) return "Clear this location before respawning zombies.";
        if (ActiveGame() is not { } game) return "Current campaign is unavailable.";
        var location=selection.Model.Guid;
        if (game.LocationsManager.CurrentShelterLocationGuid==location)
            return "You cannot repopulate your current shelter.";
        var requested=Plan(game.GameModel,game.ModelMeta,location,layout,out var blocked);
        if (requested.Count==0)
        {
            if (blocked) return "No safe zombie records available for this location.";
            return Repopulate(selection);
        }
        Pending[location]=new(game.GameModel.RandomSeed,location,layout.BaseLayoutId,requested);
        PreviewThreat(selection,game,requested);
        log?.Msg($"[Respawn zombies] Original {location} count={requested.Count} historical={requested.Values.Count(x=>x.Prior!=null)}");
        return $"Zombies queued for your next visit: {requested.Count}.";
    }

    private static bool Common(string name) => name is
        "ZombieThreat_Patrol" or "ZombieThreat_Patrol_Random_Turn" or
        "ZombieThreat_Static" or "ZombieThreat_Static_Random_Turn" or
        "ZombieThreat_Dormant_1s" or "ZombieThreat_Dormant_3s";

    private static bool Special(string name) => name is
        "ZombieThreat_Grabber_Patrol" or "ZombieThreat_Fast_Patrol" or
        "ZombieThreat_Fast_Static_Random_Turn" or "ZombieThreat_Screamer_Static_Random_Turn" or
        "ZombieThreat_Screamer_Patrol_Random_Turn";

    private static Dictionary<NpcId,Original> Plan(GameModel model,GameModelMeta meta,NpcId location,
        NpcSpawnLayoutModel layout,out bool blocked)
    {
        var requested=new Dictionary<NpcId,Original>();
        var reserved=ReservedEventSpawns(layout);
        var names=ZombieHistory.Definitions();
        var configs=new Dictionary<NpcId,NpcId>();
        foreach (var asset in Resources.FindObjectsOfTypeAll(Il2CppType.Of<NpcTypeConfigData>()))
            if (asset.TryCast<NpcTypeConfigData>() is { IsHuman:false } config)
                configs[config.Guid]=config.NpcDataGuid;
        var health=new Dictionary<NpcId,int>();
        foreach (var asset in Resources.FindObjectsOfTypeAll(Il2CppType.Of<NpcData>()))
            if (asset.TryCast<NpcData>() is { } data && data.TryCast<ICharacterData>() is { } stats)
                health[data.Guid]=stats.MaxHealth;

        blocked=false;
        foreach (var group in layout.NpcsToSpawn.ToArray().Where(s=>s!=null).GroupBy(s=>s.NpcGuid))
        {
            var id=group.Key;
            if (!layout.DeadNpcs.Contains(id)) continue;
            var point=group.First();
            if (group.Count()!=1 || reserved.Contains(id) || !layout.PopulationNpcs.Contains(id) ||
                point.IsGlobalNpc || point.EnableConversation || point.EvaluateAlertnessChangesForPlans ||
                !names.TryGetValue(point.NpcTypeConfigGuid.ToString(),out var name) || (!Common(name) && !Special(name)))
            {
                blocked=true;
                continue;
            }
            var prior=history?.FindOriginal(model,meta,location,layout,point);
            // Special variants need a matching living record from before the clear.
            if (Special(name) && prior==null) { blocked=true; continue; }
            int hp=prior!=null ? (int)prior.MaxHealth :
                configs.TryGetValue(point.NpcTypeConfigGuid,out var dataId) ? health.GetValueOrDefault(dataId) : 0;
            if (hp<=0) { blocked=true; continue; }
            requested.Add(id,new(hp,point.NpcTypeConfigGuid,point.SpawnPosition,prior));
        }
        return requested;
    }
}
