using Barotrauma.Items.Components;
using System.Reflection;
using static VCE_Smoke.SmokeScreen;

namespace VCE_Smoke;

// Scope queries to perception. Steering, interaction and combat physics share
// several of the vanilla helpers and must continue to see the real world.
[HarmonyPatch]
internal static class SmokePerception
{
    private static bool Hidden(Character? viewer, ISpatialEntity? target) =>
        Any && viewer is { Removed: false, IsAIControlled: true } && target is Character { Removed: false } or Item { Removed: false } or Limb &&
        Blocking(viewer, target) != null;

    private static bool Filter(bool blocked, ref bool result)
    {
        if (!blocked) return true;
        result = false;
        return false;
    }

    [HarmonyPatch]
    private static class VisualQuery
    {

        static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(HumanAIController), "SpotEnemies");
            yield return AccessTools.Method(typeof(HumanAIController), "CheckForDraggedCorpses");
            yield return AccessTools.Method(typeof(AIObjectiveFindThieves), "Update");
            yield return AccessTools.Method(typeof(AIObjectiveCheckStolenItems), "Act");
            yield return AccessTools.Method(typeof(HumanAIController), nameof(HumanAIController.ItemTaken));
            yield return AccessTools.Method(typeof(EnemyAIController), "CanSeeTarget");
        }
        // Replace only the visual call sites. The same vanilla methods are also
        // used to interact with other characters, steer to buttons and use tools.
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var sight = AccessTools.Method(typeof(Character), nameof(Character.CanSeeTarget));
            var camera = AccessTools.Method(typeof(ISpatialEntity), nameof(ISpatialEntity.IsCharacterVisible));
            foreach (var op in instructions)
            {
                if (op.Calls(sight) || op.Calls(camera))
                {
                    op.operand = AccessTools.Method(typeof(VisualQuery), op.Calls(sight) ? nameof(See) : nameof(CameraSees));
                    op.opcode = System.Reflection.Emit.OpCodes.Call;
                }
                yield return op;
            }
        }

        private static bool See(Character viewer, ISpatialEntity target, ISpatialEntity? eye, bool windows, bool facing) =>
            (!Any || !viewer.IsAIControlled || target is not (Character or Item or Limb) ||
                Blocking(eye ?? viewer, target) == null) && viewer.CanSeeTarget(target, eye, windows, facing);

        private static bool CameraSees(Character target, ISpatialEntity eye, bool windows, bool facing) =>
            (!Any || target == null || eye == null || Blocking(eye, target) == null) &&
            ISpatialEntity.IsCharacterVisible(target, eye, windows, facing);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(HumanAIController), "GetCharactersToReactToOffenses")]
    private static void Witnesses(Character __0, bool __3, ref IEnumerable<Character> __result)
    {
        if (__3 && Any) __result = __result.Where(witness => !Hidden(witness, __0));
    }

    [HarmonyPrefix, HarmonyPatch(typeof(AIObjectiveFightIntruders), nameof(AIObjectiveFightIntruders.IsValidTarget),
        typeof(Character), typeof(Character), typeof(bool))]
    private static bool Intruder(Character __0, Character __1, ref bool __result) =>
        Filter(Hidden(__1, __0), ref __result);

    // Do not abandon: the loop objective would blacklist this target for 30 s.
    [HarmonyPrefix, HarmonyPatch(typeof(AIObjectiveCombat), "GetPriority")]
    private static bool Priority(AIObjectiveCombat __instance, ref float __result)
    {
        if (!Hidden(__instance.character, __instance.Enemy)) return true;
        __instance.Priority = __result = 0;
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(AIObjective), nameof(AIObjective.TryComplete))]
    private static bool Execute(AIObjective __instance)
    {
        if (!Any || __instance is not AIObjectiveCombat combat || !Hidden(combat.character, combat.Enemy)) return true;
        combat.canSeeTarget = false;
        combat.visibilityCheckTimer = 0;
        combat.Priority = 0;
        return false;
    }

    [HarmonyPatch]
    private static class Acquisition
    {
        [ThreadStatic] internal static EnemyAIController? Current;
        static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(EnemyAIController), "UpdateTargets");
            yield return AccessTools.Method(typeof(EnemyAIController), "UpdateCurrentMemoryLocation");
        }
        static void Prefix(EnemyAIController __instance, out EnemyAIController? __state)
        {
            __state = Current;
            Current = Any ? __instance : null;
        }
        static void Finalizer(EnemyAIController? __state) => Current = __state;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(EnemyAIController), "CanPerceive")]
    private static bool Perceive(EnemyAIController __instance, AITarget? __0, ref bool __result) =>
        Filter(Acquisition.Current == __instance && Hidden(__instance.Character, __0?.Entity), ref __result);

    [HarmonyPrefix, HarmonyPatch(typeof(EnemyAIController), nameof(EnemyAIController.Update))]
    private static void LoseLock(EnemyAIController __instance)
    {
        if (!Any || __instance.SelectedAiTarget is not { Entity: Character or Item } target ||
            !__instance.Character.IsAIControlled || __instance.State is not (AIState.Attack or AIState.Aggressive
                or AIState.PassiveAggressive or AIState.Observe or AIState.Follow)) return;
        if (Blocking(__instance.Character, target.Entity) is not { } cloud) return;
        __instance.SelectedAiTarget = null;
        __instance.currentTargetMemory = null;
        __instance.State = AIState.Idle;
        __instance.updateTargetsTimer = 0;
        if (!cloud.PreserveLastKnownPosition)
        {
            __instance.targetMemories.Remove(target);
            __instance.ResetAITarget();
        }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(EnemyAIController), "UpdateAttack")]
    private static bool Attack(EnemyAIController __instance) =>
        !Any || !Hidden(__instance.Character, __instance.SelectedAiTarget?.Entity);

    [HarmonyPatch]
    private static class TurretQuery
    {
        [ThreadStatic] internal static Item? Observer;
        static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(Turret), nameof(Turret.CrewAIOperate));
            yield return AccessTools.Method(typeof(Turret), nameof(Turret.UpdateAutoOperate));
        }
        static void Prefix(Turret __instance, out Item? __state)
        {
            __state = Observer;
            Observer = Any ? __instance.Item : null;
            if (Observer != null && __instance.currentTarget is { } target && Blocking(Observer, target, Sense.Turret) != null)
            {
                __instance.currentTarget = null;
                __instance.lastCanSeeTargetCheck = default;
                __instance.aiFindTargetTimer = 0;
            }
        }
        static void Finalizer(Item? __state) => Observer = __state;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(Turret), "IsValidTarget")]
    private static bool TurretTarget(ISpatialEntity? __0, ref bool __result) =>
        Filter(TurretQuery.Observer is { } eye && __0 != null && Blocking(eye, __0, Sense.Turret) != null, ref __result);

    [HarmonyPrefix, HarmonyPatch(typeof(Submarine), nameof(Submarine.IsEntityFoundOnThisSub))]
    private static bool TurretHull(MapEntity __0, ref bool __result) =>
        Filter(TurretQuery.Observer is { } eye && __0 is Hull && Blocking(eye, __0, Sense.Turret) != null, ref __result);

    [HarmonyPatch(typeof(AIObjectiveGetItem), "FindTargetItem")]
    private static class Search
    {
        [ThreadStatic] internal static AIObjectiveGetItem? Current;
        internal static readonly System.Runtime.CompilerServices.ConditionalWeakTable<AIObjectiveGetItem, Item> Masked = new();
        static void Prefix(AIObjectiveGetItem __instance, out AIObjectiveGetItem? __state)
        {
            __state = Current;
            Current = Any ? __instance : null;
            if (__instance.spawnItemIfNotFound && __instance.currentSearchIndex == 0) Masked.Remove(__instance);
        }
        static void Finalizer(AIObjectiveGetItem? __state) => Current = __state;
    }

    private static bool HiddenItem(AIObjectiveGetItem objective, Item item)
    {
        if (item.Removed || item.ParentInventory != null || Blocking(objective.character, item, Sense.ItemSearch) == null)
            return false;
        if (objective.spawnItemIfNotFound && !Search.Masked.TryGetValue(objective, out _)) Search.Masked.AddOrUpdate(objective, item);
        return true;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(AIObjectiveGetItem), "CheckItem")]
    private static void ItemCandidate(AIObjectiveGetItem __instance, Item __0, ref bool __result)
    {
        if (Search.Current == __instance && __result && HiddenItem(__instance, __0)) __result = false;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(AIObjectiveGetItem), "HandlePotentialItems")]
    private static bool CheckCandidates(AIObjectiveGetItem __instance)
    {
        if (Any) __instance.itemCandidates.RemoveAll(pair => HiddenItem(__instance, pair.item));
        // Outpost NPCs may conjure a replacement for a missing item. Do not
        // translate a temporary loss of sight into a missing-item spawn.
        if (!__instance.spawnItemIfNotFound || __instance.itemCandidates.Count != 0 ||
            !Search.Masked.TryGetValue(__instance, out var masked)) return true;
        if (!Any || !HiddenItem(__instance, masked))
        {
            __instance.currentSearchIndex = 0;
            __instance.isDoneSeeking = false;
            Search.Masked.Remove(__instance);
        }
        return false;
    }
}
