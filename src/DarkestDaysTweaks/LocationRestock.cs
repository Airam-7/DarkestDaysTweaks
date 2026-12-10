using System.Text.Json;
using HarmonyLib;
using Il2CppDRS.Database.Items;
using Il2CppDRS.Database.Items.ComponentData;
using Il2CppDRS.Database.Levels;
using Il2CppDRS.Database.Levels.Loot;
using Il2CppDRS.Database.Loot;
using Il2CppDRS.Database.Loot.LootSets;
using Il2CppDRS.Database.Visuals.Map;
using Il2CppDRS.Game;
using Il2CppDRS.Game.Inventory;
using Il2CppDRS.Game.Inventory.InventoryOwner;
using Il2CppDRS.Game.Loot;
using Il2CppDRS.Game.Survivor;
using Il2CppDRS.Model.Inventory;
using Il2CppDRS.Model.Location;
using Il2CppDRS.Presentation.UI.Screens.Map;
using Il2CppInterop.Runtime;
using MelonLoader;
using UnityEngine;
using LocationInfo = Il2CppDRS.Presentation.UI.Screens.Map.LocationInfo;
using ItemId = Il2CppDRS.SerializableGuid.SerializableGuid;

namespace DarkestDaysTweaks;

internal sealed class LocationRestock
{
    internal sealed record Selection(LocationInfo Panel, LocationModel Model, LocationData Data, MapPresentationDatabase Presentation)
    {
        internal string Name => Panel.m_header?.m_locationName?.TextComponent?.text is { Length: > 0 } name
            ? name : "Selected location";
    }
    internal sealed record Category(ItemId Id, string Name, int Pips, int Limit);
    private sealed record Candidate(ItemId Item, ItemId Category, float Weight, string Name, bool CanGenerate, bool Multiplies);
    private static LocationRestock? instance;
    private readonly MelonLogger.Instance logger;
    private LootManager? manager;
    private Selection? selection;
    private sealed record Pending(MapPresentationDatabase Presentation, Dictionary<ItemId, int> Targets);
    private readonly Dictionary<ItemId, Pending> pending = new();
    internal LocationRestock(MelonLogger.Instance logger) => this.logger = logger;

    internal Selection? Current => selection is { } value && value.Panel != null &&
        value.Panel.isActiveAndEnabled ? value : null;

    internal void Install(HarmonyLib.Harmony harmony)
    {
        var init = AccessTools.Method(typeof(LootManager), nameof(LootManager.InitializeLootForLocation));
        var dispose = AccessTools.Method(typeof(LootManager), nameof(LootManager.System_IDisposable_Dispose));
        var populate = AccessTools.Method(typeof(LocationInfo), nameof(LocationInfo.Populate));
        var disable = AccessTools.Method(typeof(LocationInfo), nameof(LocationInfo.OnDisable));
        harmony.Patch(AccessTools.Method(typeof(LootManager), nameof(LootManager.SpawnLootPoints)), prefix: Hook(nameof(BeforeSpawn)));
        harmony.Patch(init, postfix: Hook(nameof(RememberManager)));
        harmony.Patch(dispose, postfix: Hook(nameof(AfterDispose)));
        harmony.Patch(populate, postfix: Hook(nameof(AfterPopulate)));
        harmony.Patch(disable, postfix: Hook(nameof(AfterDisable)));
        instance = this;
    }

    private static HarmonyMethod Hook(string name) => new(typeof(LocationRestock), name);

    private static void RememberManager(LootManager __instance)
    {
        if (instance != null) instance.manager = __instance;
    }

    private static void AfterDispose()
    {
        if (instance == null) return;
        instance.pending.Clear();
        instance.manager = null;
        instance.selection = null;
    }

    private static void BeforeSpawn(LootManager __instance, LocationData __0, LocationModel __1)
    {
        LocationZombieRespawn.OnLocationLoad(__1);
        if (instance is not { } feature || !feature.pending.Remove(__1.Guid, out var request)) return;
        try
        {
            feature.manager = __instance;
            var actual = new Selection(null!, __1, __0, request.Presentation);
            string result = feature.WriteSupplies(actual, request.Targets);
            feature.logger.Msg($"[Supplies] Spawn {__1.Guid}: {result}");
        }
        catch (Exception ex) { feature.ReportReadFailure(ex); }
    }

    private static void AfterPopulate(LocationInfo __instance, ALocationInfoPanel.LocationInfoData __0)
    {
        if (instance != null)
            instance.selection = __0.LocationModel == null ? null : new Selection(__instance, __0.LocationModel, __0.LocationData, __0.MapPresentationDatabase);
        if (instance?.selection is { } selected)
        {
            try { LocationZombieRespawn.ShowPreview(selected); }
            catch (Exception ex) { instance.logger.Warning($"[Respawn zombies] Preview: {ex.Message}"); }
        }
    }

    private static void AfterDisable(LocationInfo __instance)
    {
        if (instance is { } feature && feature.selection?.Panel.Pointer == __instance.Pointer)
            feature.selection = null;
    }

    internal void ReportReadFailure(Exception ex) =>
        logger.Warning($"Could not read location supplies: {ex}");

    private static bool IsOrdinary(InventoryItemDefinition definition, bool allowUseConditions = false)
    {
        if (definition.Components == null) return true;
        foreach (var component in definition.Components)
            if (component != null && (component.TryCast<ConsumeOnUnlockComponentData>() != null ||
                component.TryCast<OnReceivedActionsComponentData>() != null ||
                component.TryCast<OnTransferConditionComponentData>() != null ||
                (!allowUseConditions && component.TryCast<OnUseConditionComponentData>() != null))) return false;
        return true;
    }

    private static float SupplyValue(Selection selection, ItemId category) =>
        selection.Model.LootLayoutModel?.LootCategoryLevels?.TryGetValue(category, out float value) == true ? value : 0;

    private static int Pips(Selection selection, ItemId category, float value)
    {
        var data = selection.Presentation.MapCategoryUIData;
        if (data == null || !data.TryGetValue(category, out var ui) || ui?.PipThresholds == null) return 0;
        return Math.Clamp(ui.PipThresholds.GetQuantzForValue(value)?.IntValue ?? 0, 0, 3);
    }

    internal Category[] Categories(Selection selected)
    {
        if (manager == null)
            foreach (var asset in Resources.FindObjectsOfTypeAll(Il2CppType.Of<GameMain>()))
                if (asset.TryCast<GameMain>() is { isActiveAndEnabled: true, m_lootManager: { } active })
                {
                    manager = active;
                    break;
                }
        if (Current != selected || manager == null) throw new InvalidOperationException("Location unavailable.");
        var rows = new List<Category>();
        var nativeCategories = manager.m_mapCategoryDatabase.m_mapCategories;
        for (int i = 0; i < nativeCategories.Count; i++)
        {
            var entry = nativeCategories[i];
            if (entry == null) continue;
            string name = entry.name switch
            {
                "BaseResourcesCategory" => "Base Resources",
                "WeaponsCategory" => "Weapons",
                "MedicalCategory" => "Medical",
                var food when food?.Contains("food", StringComparison.OrdinalIgnoreCase) == true => "Food",
                var assetName => string.IsNullOrWhiteSpace(assetName) ? "Supplies" : assetName
            };
            rows.Add(new Category(entry.Guid, name,
                Pips(selected, entry.Guid, SupplyValue(selected, entry.Guid)), Pips(selected, entry.Guid, float.MaxValue)));
        }
        return rows.OrderBy(row => row.Name switch
        {
            "Base Resources" => 0,
            "Weapons" => 1,
            "Medical" => 2,
            "Food" => 3,
            _ => int.MaxValue
        }).ToArray();
    }

    private sealed record Container(InventoryModel Model, LootPointData Data, Il2CppDRS.Model.Loot.LootPointModel Saved);

    private static bool IsEmpty(InventoryModel model)
    {
        foreach (var stack in model.Contents)
            if (stack != null && stack.Count > 0) return false;
        return true;
    }

    private IEnumerable<Container> Containers(Selection selected)
    {
        var model = selected.Model.LootLayoutModel;
        if (model?.LootPointModels == null || selected.Data?.Scenario == null ||
            !selected.Data.Scenario.TryGetLootLayoutById(model.LootLayoutId, out var layout) || layout?.LootPoints == null)
            yield break;
        foreach (var point in layout.LootPoints)
            if (point != null && model.LootPointModels.TryGetValue(point.Guid, out var saved) &&
                saved?.InventoryModel is { } inventory && !saved.Disabled)
                yield return new Container(inventory, point, saved);
    }

    internal string Apply(Selection selected, IReadOnlyDictionary<ItemId, int> targets)
    {
        if (Current != selected) return "Select the location again.";
        string result = WriteSupplies(selected, targets);
        if (!pending.TryGetValue(selected.Model.Guid, out var request))
            pending[selected.Model.Guid] = request = new Pending(selected.Presentation, new());
        foreach (var (category, target) in targets) request.Targets[category] = target;
        selected.Panel.m_lootCategoryParent?.UpdateLootCategories(selected.Model, selected.Presentation);
        logger.Msg($"[Supplies] Apply {selected.Name}: {result}");
        return result;
    }

    private static Dictionary<ItemId, double> FoodWeights(IEnumerable<Container> points)
    {
        var weights = new Dictionary<ItemId, double>();
        var visiting = new HashSet<IntPtr>();
        void Visit(ILootData entry, double chance)
        {
            if (entry == null || !(chance > 0)) return;
            if (entry.TryCast<LootItemData>() is { } item)
            {
                weights[item.ItemGuid] = weights.GetValueOrDefault(item.ItemGuid) + chance;
                return;
            }
            var set = entry.TryCast<LootSetReference>()?.LootSet;
            if (set == null || !visiting.Add(set.Pointer)) return;
            try
            {
                if (set.TryCast<LootSetData>() is { } fixedSet && fixedSet.LootData != null)
                    foreach (var child in fixedSet.LootData) Visit(child, chance);
                if (set.TryCast<RandomSetData>() is { } random && random.LootData != null)
                {
                    double total = 0;
                    foreach (var child in random.LootData) total += Math.Max(0, child.Weight);
                    if (total > 0)
                        foreach (var child in random.LootData) Visit(child.LootData, chance * child.Weight / total);
                }
            }
            finally { visiting.Remove(set.Pointer); }
        }
        foreach (var point in points)
            if (point.Data.LootSetData is { } entries)
                foreach (var entry in entries) Visit(entry, 1);
        return weights;
    }

    private string WriteSupplies(Selection selected, IReadOnlyDictionary<ItemId, int> targets)
    {
        if (manager?.LootPopulator?.m_inventoryManager is not { } inventories)
            return "Inventory service unavailable.";
        try
        {
            var points = Containers(selected).Where(p => !p.Data.ActivatedByTrigger &&
                (p.Data.InteractableType == LootPointData.LootPointInteractableType.Default ||
                 (!p.Saved.Locked && p.Saved.HasBeenInteractedWith))).OrderByDescending(p => p.Saved.HasBeenInteractedWith).ToArray();
            if (points.Length == 0) return "This location has no initialized loot containers.";
            var items = new List<Candidate>();
            var foodCategories = new HashSet<ItemId>();
            var database = manager.m_mapCategoryDatabase;
            foreach (var item in inventories.Balancing.m_allItems)
            {
                if (item != null && IsOrdinary(item, allowUseConditions: true) &&
                    database.TryGetMapCategoryDataForItem(item.Guid, out var category, out float weight) &&
                    category != null && targets.ContainsKey(category.Guid) && float.IsFinite(weight) && weight > 0)
                {
                    string name = item.name ?? "";
                    if (category.name?.Contains("food", StringComparison.OrdinalIgnoreCase) == true)
                        foodCategories.Add(category.Guid);
                    bool canGenerate = item.Guid.ToString() != "d6521d7f55ac9381cbbd11d75ad38b41" &&
                        !name.Contains("spoiled", StringComparison.OrdinalIgnoreCase) &&
                        !name.Contains("rotten", StringComparison.OrdinalIgnoreCase) &&
                        !name.Contains("stale", StringComparison.OrdinalIgnoreCase);
                    items.Add(new Candidate(item.Guid, category.Guid, weight, name, canGenerate, LocationLoot.CanMultiply(item)));
                }
            }

            float AccessibleValue(ItemId category)
            {
                float value = 0;
                foreach (var point in points)
                    foreach (var stack in point.Model.Contents)
                        if (stack != null && stack.Count > 0 && database.TryGetMapCategoryDataForItem(stack.ItemId, out var mapped, out float weight) &&
                            mapped != null && mapped.Guid == category) value += weight * stack.Count;
                return value;
            }
            manager.UpdateLocationItemCategoryValue(selected.Model);
            foreach (var (category, target) in targets)
            {
                if (target < 0 || target > 3) continue;
                foreach (var point in points)
                {
                    if (Pips(selected, category, AccessibleValue(category)) == target) break;
                    bool borrowed = inventories.m_allInventories.TryGetValue(point.Model.Guid, out var inventory) && inventory != null;
                    if (!borrowed)
                    {
                        var owner = new InventoryOwnerPopulator(point.Data.OwnerTypeId);
                        inventory = inventories.RequestNewInventory(owner.Cast<IInventoryOwner>(), point.Model, true);
                    }
                    if (inventory == null) continue;
                    try
                    {
                        float value = AccessibleValue(category);
                        bool adding = Pips(selected, category, value) < target;
                        var pool = items.Where(i => i.Category == category && (!adding || i.CanGenerate)).ToArray();
                        if (adding)
                        {
                            bool food = foodCategories.Contains(category);
                            if (food)
                            {
                                var weights = FoodWeights(points);
                                var local = pool.Where(item => weights.ContainsKey(item.Item)).ToArray();
                                if (local.Length > 0)
                                    pool = local.OrderBy(item => -Math.Log(1 - System.Random.Shared.NextDouble()) /
                                        weights[item.Item]).ToArray();
                                else
                                {
                                    var staples = pool.Where(item => item.Name.ToLowerInvariant() is
                                        "meat" or "rawmeat" or "vegetables" or "fruit" or "sardines" ||
                                        item.Name.Contains("canned", StringComparison.OrdinalIgnoreCase)).ToArray();
                                    if (staples.Length > 0) pool = staples;
                                    pool = pool.OrderBy(_ => System.Random.Shared.NextDouble()).ToArray();
                                }
                            }
                            bool reopenAsNew = point.Saved.HasBeenInteractedWith &&
                                point.Data.InteractableType == LootPointData.LootPointInteractableType.Default &&
                                IsEmpty(point.Model);
                            bool progressed;
                            do
                            {
                                progressed = false;
                                for (int i = 0; i < pool.Length; i++)
                                {
                                    int pick = food ? i : System.Random.Shared.Next(i, pool.Length);
                                    (pool[i], pool[pick]) = (pool[pick], pool[i]);
                                    var item = pool[i];
                                    if (Pips(selected, category, value + item.Weight) > target) continue;
                                    int before = point.Model.CountTotal(item.Item);
                                    // Previously emptied boxes can use the ordinary first-opening multiplier.
                                    // In searched boxes with leftovers, scale only the new items.
                                    int amount = point.Saved.HasBeenInteractedWith && !reopenAsNew && item.Multiplies
                                        ? Math.Max(1, Mod.Current.LootMultiplier) : 1;
                                    if (food) amount *= target;
                                    while (amount > 1 && Pips(selected, category, value + item.Weight * amount) > target)
                                        amount--;
                                    inventory.TryAddItemFromData(item.Item, amount);
                                    int inserted = point.Model.CountTotal(item.Item) - before;
                                    if (inserted <= 0) continue;
                                    if (reopenAsNew) point.Saved.HasBeenInteractedWith = false;
                                    logger.Msg($"[Supplies] Added {inserted} {item.Name} to {point.Data.Guid} at {selected.Model.Guid}");
                                    value += inserted * item.Weight;
                                    progressed = true;
                                    if (Pips(selected, category, value) >= target) break;
                                }
                            } while (progressed && Pips(selected, category, value) < target);
                        }
                        else
                        {
                            foreach (var item in pool.OrderBy(i => i.Weight))
                            {
                                value = AccessibleValue(category);
                                if (Pips(selected, category, value) <= target) break;
                                int count = point.Model.CountTotal(item.Item);
                                if (count <= 0) continue;
                                int Level(int n) => Pips(selected, category, Math.Max(0, value - n * item.Weight));
                                int low = 1, high = count;
                                while (low < high)
                                {
                                    int mid = low + (high - low) / 2;
                                    if (Level(mid) <= target) high = mid;
                                    else low = mid + 1;
                                }
                                if (Level(low) < target) low--;
                                if (low > 0) inventory.ConsumeAmount(item.Item, low);
                            }
                        }
                    }
                    finally { if (!borrowed) inventories.ReleaseInventory(inventory); }
                }
            }
            manager.UpdateLocationItemCategoryValue(selected.Model);
            return targets.All(t => Pips(selected, t.Key, AccessibleValue(t.Key)) == t.Value && Pips(selected, t.Key, SupplyValue(selected, t.Key)) == t.Value)
                ? "Supply levels updated." : "Some levels could not be reached with the available containers.";
        }
        catch (Exception ex)
        {
            ReportReadFailure(ex);
            return "Adjustment interrupted. Reopen the location to check its supply levels.";
        }
    }
}
