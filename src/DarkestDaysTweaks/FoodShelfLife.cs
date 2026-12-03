using HarmonyLib;
using Il2CppDRS.Database.Character.CharacterData.ShelterCharacter.Needs;
using Il2CppDRS.Database.Configs;
using Il2CppDRS.Database.Items.ComponentData;
using Il2CppDRS.Game.Items.Components;
using Il2CppInterop.Runtime;
using Il2CppDRS.Model.Item;

namespace DarkestDaysTweaks;

internal static class FoodShelfLife
{
    private static DrsConfigsData? configs;
    private sealed record Batch(int Phase, int Multiplier, Dictionary<(int End, bool Shelter), int> Existing);

    internal static void Install(HarmonyLib.Harmony harmony)
    {
        var add = AccessTools.Method(typeof(DegradationComponent), "AddDegradeCycles")
            ?? throw new MissingMethodException("DegradationComponent.AddDegradeCycles");
        harmony.Patch(add, prefix: Hook(nameof(BeginFreshCycles)), postfix: Hook(nameof(ExtendFreshCycles)));
        harmony.Patch(AccessTools.Method(typeof(DegradationComponent), "SetDegradeCyclesFromPredecessors"),
            postfix: Hook(nameof(ExtendReplacementCycles)));
        var received = AccessTools.Method(typeof(DegradationComponent), "DRS_Game_Items_Interfaces_IItemOnReceived_ItemReceived");
        harmony.Patch(received, prefix: Hook(nameof(CaptureTransfer)), postfix: Hook(nameof(FinishTransfer)));
#if FOOD_DIAGNOSTICS
        harmony.Patch(AccessTools.Method(typeof(DegradationComponent), "CollectExpiredCycles"),
            postfix: Hook(nameof(AfterExpiry)));
        MelonLoader.MelonLogger.Msg("[FoodTrace] Ready");
#endif
    }

    private static HarmonyMethod Hook(string name) => new(AccessTools.Method(typeof(FoodShelfLife), name));

    private static void ExtendReplacementCycles(DegradationComponent __instance)
    {
        int multiplier = Mod.Current.FoodShelfLifeMultiplier;
        if (multiplier <= 1) return;
        var hunger = GetHungerNeed();
        var components = __instance.m_parent?.Definition?.Components;
        if (hunger == null || components == null) return;
        foreach (var component in components)
        {
            if (component?.TryCast<AlterCharacterNeedComponentData>()?.NeedType?.Pointer != hunger.Pointer) continue;
            // The native routine clears the temporary stack and generates each date anew
            // from its predecessor's expiry, which may be earlier than the current phase.
            var model = __instance.m_model;
            var cycles = model.DegradeCycles;
            bool changed = false;
            for (int i = 0; i < cycles.Count; i++)
            {
                var cycle = cycles[i];
                if (!cycle.UsesShelterDegradation || cycle.CreatedCycle < 0) continue;
                int end = Settings.FreshFoodExpiry(cycle.CreatedCycle, cycle.CreatedCycle, cycle.DegradeCycle, multiplier);
                if (end <= cycle.DegradeCycle) continue;
#if FOOD_DIAGNOSTICS
                MelonLoader.MelonLogger.Msg($"[FoodTrace] replacement item={__instance.m_parent?.Definition?.name} start={cycle.CreatedCycle} vanillaEnd={cycle.DegradeCycle} appliedEnd={end}");
#endif
                cycle.DegradeCycle = end;
                cycles[i] = cycle;
                changed = true;
            }
            if (changed) model.SortByDegradeCycles();
            break;
        }
    }

    private sealed record Transfer(DegradationComponent Source, DegradationCycleModel[] BeforeSource,
        DegradationCycleModel[] BeforeDestination, int Amount);

    private static DegradationCycleModel[] Snapshot(DegradationComponent component)
    {
        var list = component.m_model.DegradeCycles;
        var result = new DegradationCycleModel[list.Count];
        for (int i = 0; i < result.Length; i++) result[i] = list[i];
        return result;
    }

    private static void CaptureTransfer(DegradationComponent __instance, Il2CppDRS.Game.Items.InventoryItem __0,
        int __2, out Transfer? __state)
    {
        __state = null;
#if FOOD_DIAGNOSTICS
        BeforeReceive(__instance, __0, __2);
#endif
        if (__0 == null || __2 <= 0 || Mod.Current.FoodShelfLifeMultiplier <= 1 ||
            __0.Pointer == __instance.m_parent.Pointer) return;
        if (!__0.TryGetComponent<DegradationComponent>(out var source, false)) return;
#if FOOD_DIAGNOSTICS
        MelonLoader.MelonLogger.Msg($"[FoodTrace] transfer-source item={__0.Definition.name} destinationItem={__instance.m_parent.Definition.name} dates=[{Dates(source)}]");
#endif
        if (__0.Definition.Guid != __instance.m_parent.Definition.Guid) return;
        var hunger = GetHungerNeed();
        if (hunger == null) return;
        bool food = false;
        foreach (var data in __0.Definition.Components)
            if (data?.TryCast<AlterCharacterNeedComponentData>()?.NeedType?.Pointer == hunger.Pointer) { food = true; break; }
        if (!food) return;
        var dates = Snapshot(source);
        if (dates.Any(c => c.UsesShelterDegradation))
            __state = new Transfer(source, dates, Snapshot(__instance), __2);
    }

    // Match multiplicities because the native receive routine sorts both stacks.
    private static int[] Difference(DegradationCycleModel[] entries, DegradationCycleModel[] existing)
    {
        static (int, int, bool) Key(DegradationCycleModel c) => (c.CreatedCycle, c.DegradeCycle, c.UsesShelterDegradation);
        var counts = existing.GroupBy(Key).ToDictionary(g => g.Key, g => g.Count());
        var indices = new List<int>();
        for (int i = 0; i < entries.Length; i++)
        {
            var key = Key(entries[i]);
            if (counts.TryGetValue(key, out int count) && count > 0) counts[key] = count - 1;
            else indices.Add(i);
        }
        return indices.ToArray();
    }

    private static void FinishTransfer(DegradationComponent __instance, Transfer? __state)
    {
        if (__state != null)
        {
            var after = Snapshot(__instance);
            var moved = Difference(__state.BeforeSource, Snapshot(__state.Source));
            // Some transfer paths notify the destination before removing the source.
            if (moved.Length == 0 && __state.Amount == __state.BeforeSource.Length)
                moved = Enumerable.Range(0, __state.Amount).ToArray();
            var added = Difference(after, __state.BeforeDestination);
#if FOOD_DIAGNOSTICS
            MelonLoader.MelonLogger.Msg($"[FoodTrace] transfer-match amount={__state.Amount} moved={moved.Length} added={added.Length}");
#endif
            if (added.Length == __state.Amount && moved.Length == added.Length &&
                moved.All(i => __state.BeforeSource[i].UsesShelterDegradation) &&
                added.All(i => after[i].UsesShelterDegradation))
            {
                var model = __instance.m_model;
                for (int i = 0; i < added.Length; i++)
                    model.DegradeCycles[added[i]] = __state.BeforeSource[moved[i]];
                model.SortByDegradeCycles();
            }
        }
#if FOOD_DIAGNOSTICS
        AfterReceive(__instance);
#endif
    }

#if FOOD_DIAGNOSTICS
    private static string Dates(DegradationComponent component)
    {
        var dates = new Dictionary<(int Created, int End, bool Shelter), int>();
        foreach (var cycle in component.m_model.DegradeCycles)
        {
            var key = (cycle.CreatedCycle, cycle.DegradeCycle, cycle.UsesShelterDegradation);
            dates[key] = dates.GetValueOrDefault(key) + 1;
        }
        return string.Join(", ", dates.Select(pair => $"{pair.Key} x{pair.Value}"));
    }

    private static void BeforeReceive(DegradationComponent __instance, Il2CppDRS.Game.Items.InventoryItem __0, int __2) =>
        MelonLoader.MelonLogger.Msg($"[FoodTrace] receive-before item={__instance.m_parent.Definition.name} source={__0?.Pointer} destination={__instance.m_parent.Pointer} added={__2} dates=[{Dates(__instance)}]");

    private static void AfterReceive(DegradationComponent __instance) =>
        MelonLoader.MelonLogger.Msg($"[FoodTrace] receive-after item={__instance.m_parent.Definition.name} destination={__instance.m_parent.Pointer} phase={__instance.m_cyclesPassedProvider.CyclesPassed} dates=[{Dates(__instance)}]");

    private static void AfterExpiry(DegradationComponent __instance, int __0, int __result)
    {
        if (__result > 0)
            MelonLoader.MelonLogger.Msg($"[FoodTrace] expired item={__instance.m_parent.Definition.name} stack={__instance.m_parent.Pointer} phase={__0} count={__result}");
    }
#endif

    private static CharacterNeedType? GetHungerNeed()
    {
        if (configs != null) return configs.ShelterCharacterConfig?.HungerNeedType;
        var loaded = UnityEngine.Resources.FindObjectsOfTypeAll(Il2CppType.Of<DrsConfigsData>());
        foreach (var asset in loaded)
        {
            var candidate = asset?.TryCast<DrsConfigsData>();
            var hunger = candidate?.ShelterCharacterConfig?.HungerNeedType;
            if (hunger == null) continue;
            configs = candidate;
            return hunger;
        }
        return null;
    }

    private static void BeginFreshCycles(DegradationComponent __instance, out Batch? __state)
    {
        __state = null;
        int multiplier = Mod.Current.FoodShelfLifeMultiplier;
        if (multiplier <= 1 || __instance.m_model?.DegradeCycles is not { } cycles) return;
        var components = __instance.m_parent?.Definition?.Components;
        var hunger = GetHungerNeed();
        if (components == null || hunger == null) return;
        foreach (var component in components)
        {
            if (component?.TryCast<AlterCharacterNeedComponentData>()?.NeedType?.Pointer != hunger.Pointer) continue;
            int phase = __instance.m_cyclesPassedProvider.CyclesPassed;
            var existing = new Dictionary<(int, bool), int>();
            foreach (var cycle in cycles)
            {
                if (cycle.CreatedCycle != phase) continue;
                var key = (cycle.DegradeCycle, cycle.UsesShelterDegradation);
                existing[key] = existing.GetValueOrDefault(key) + 1;
            }
            __state = new Batch(phase, multiplier, existing);
            break;
        }
    }

    private static void ExtendFreshCycles(DegradationComponent __instance, Batch? __state)
    {
        if (__state == null) return;
        var model = __instance.m_model;
        var cycles = model.DegradeCycles;
        bool changed = false;
        // The game sorts the combined list before returning, so new entries can occur anywhere.
        for (int i = 0; i < cycles.Count; i++)
        {
            var cycle = cycles[i];
            if (cycle.CreatedCycle != __state.Phase) continue;
            var key = (cycle.DegradeCycle, cycle.UsesShelterDegradation);
            if (__state.Existing.TryGetValue(key, out int count) && count > 0)
            {
                __state.Existing[key] = count - 1;
                continue;
            }
            int end = Settings.FreshFoodExpiry(__state.Phase, cycle.CreatedCycle, cycle.DegradeCycle, __state.Multiplier);
#if FOOD_DIAGNOSTICS
            MelonLoader.MelonLogger.Msg($"[FoodTrace] fresh item={__instance.m_parent.Definition.name} stack={__instance.m_parent.Pointer} phase={__state.Phase} vanillaEnd={cycle.DegradeCycle} appliedEnd={end} multiplier={__state.Multiplier}");
#endif
            if (end <= cycle.DegradeCycle) continue;
            cycle.DegradeCycle = end;
            cycles[i] = cycle;
            changed = true;
        }
        if (changed) model.SortByDegradeCycles();
    }
}
