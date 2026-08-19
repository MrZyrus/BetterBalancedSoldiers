using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Artitas;
using Artitas.Utils;
using Common.Components;
using Common.Systems;
using HarmonyLib;
using log4net;
using Xenonauts.Common.Assets.Identifiers;
using Xenonauts.Common.Components;
using Xenonauts.Common.Components.Combatant;
using Xenonauts.Common.Stats;
using Xenonauts.Strategy.Utils;


namespace BetterBalancedSoldiers.Patches
{
    [HarmonyPatch(typeof(ActorGenerationSystem), nameof(ActorGenerationSystem.GenerateActor))]
    public static class GenerateActorPatch
    {
        private static readonly ILog Log = ArtitasLogger.GetLogger(MethodBase.GetCurrentMethod()!.DeclaringType);
        private static readonly Random Rng = new Random();

        private const int BaseTargetStatTotal = 300;

        private static readonly HashSet<Type> CoreStatTypes = new HashSet<Type>
        {
            typeof(HitPoints),
            typeof(TimeUnits),
            typeof(Accuracy),
            typeof(Bravery),
            typeof(Reflexes),
            typeof(Strength)
        };

        private class StatData
        {
            public RangeComponent Component { get; }
            public float MinStat { get; }
            public float MaxStat { get; }

            public StatData(RangeComponent component, float minStat, float maxStat)
            {
                Component = component;
                MinStat = minStat;
                MaxStat = maxStat;
            }
        }

        [HarmonyPostfix]
        public static void Postfix(Template actorData, ref Template __result)
        {
            // Step 1: Guard check — verify the generated actor is a Xenonaut human soldier; skip everything otherwise.
            var bodyIdent = __result.Get<BodyIdentifierComponent>(true);
            bool isXenonautSoldier = bodyIdent != null &&
                                     bodyIdent.group.Is(RoleGroup.Xenonaut()) &&
                                     bodyIdent.species.Is(Species.Human()) &&
                                     __result.IsSoldier();
            if (!isXenonautSoldier) return;
            
            string soldierName = __result?.Get<NameComponent>(true)?.value ?? "Unnamed Recruit";
            string groupStr = bodyIdent?.group?.ToString() ?? "Unknown Group";
            string speciesStr = bodyIdent?.species?.ToString() ?? "Unknown Species";

            Log.Info($"[BetterBalancedSoldiers] Intercepted actor generation for: '{soldierName}' | Group: {groupStr} | Species: {speciesStr}");

            var templateRef = actorData.Get<Artitas.Components.TemplateReferenceComponent>(true);
            Log.Info($"[BetterBalancedSoldiers] Template Ref: {templateRef}");
            
            // Step 2: Calculate the target stat total by starting from the base and adding any rank-up promotion bonuses.
            var historyComp = __result.Get<ProgressHistoryComponent>(true);
            float rankStatBonus = 0f;
            if (historyComp != null)
            {
                foreach (Type statType in CoreStatTypes)
                {
                    if (Enum.TryParse<ExperienceComponent.Attribute>(statType.Name, out var attr))
                    {
                        rankStatBonus += historyComp.GetHowMuchGotUpgraded(attr);
                    }
                }
            }
            int targetStatTotal = BaseTargetStatTotal + (int)Math.Round(rankStatBonus);

            Log.Info($"[BetterBalancedSoldiers] Base Target: {BaseTargetStatTotal} | Rank Upgrades Added: {rankStatBonus} | Final Target: {targetStatTotal}");

            // Step 3: Collect the original template stat bounds and the result's rolled stat values for all core stats.
            Dictionary<Type, RangeComponent> originalStats = new Dictionary<Type, RangeComponent>();
            foreach (IComponent originalComp in actorData.GetMergedComponents(null))
            {
                if (originalComp is RangeComponent origStat && CoreStatTypes.Contains(origStat.GetType()))
                {
                    originalStats[origStat.GetType()] = origStat;
                }
            }

            List<StatData> statsToBalance = new List<StatData>();
            float initialSum = 0f;

            foreach (IComponent resultComp in __result.GetMergedComponents(null))
            {
                Type compType = resultComp.GetType();
                if (resultComp is RangeComponent resultStat && CoreStatTypes.Contains(compType))
                {
                    float minStat = originalStats.TryGetValue(resultStat.GetType(), out var origMin) ? origMin.Minimum : resultStat.Minimum;
                    float maxStat = originalStats.TryGetValue(resultStat.GetType(), out var origMax) ? origMax.Maximum : resultStat.Maximum;

                    statsToBalance.Add(new StatData(resultStat, minStat, maxStat));
                    initialSum += resultStat.Value;

                    Log.Info($"  -> {resultStat.GetType().Name}: Initial Roll = {resultStat.Value} (Bounds: [{minStat} - {maxStat}])");
                }
            }

            if (statsToBalance.Count == 0 || initialSum <= 0f)
            {
                Log.Warn($"[BetterBalancedSoldiers] Invalid stat state on '{soldierName}'. Skipping balancing.");
                return;
            }

            Log.Info($"[BetterBalancedSoldiers] Rescaling total stats from {initialSum} to {targetStatTotal}...");

            // Step 4: Proportionally rescale all stats by a single factor to approximate the target total, clamping each to its bounds.
            float scaleFactor = targetStatTotal / initialSum;
            int postScaleSum = 0;

            foreach (StatData item in statsToBalance)
            {
                int proposedVal = (int)Math.Round(item.Component.Value * scaleFactor);
                int clampedVal = (int)Math.Clamp(proposedVal, (int)item.MinStat, (int)item.MaxStat);

                item.Component.Set(item.Component.DefaultMinimum(clampedVal), clampedVal, item.Component.DefaultMaximum(clampedVal));
                postScaleSum += clampedVal;
            }

            // Step 5: Distribute any remaining points (from rounding/clamping) one-by-one to randomly chosen stats that still have headroom.
            int remainder = targetStatTotal - postScaleSum;

            if (remainder != 0 && statsToBalance.Count > 0)
            {
                Log.Info($"[BetterBalancedSoldiers] Distributing remainder ({remainder} pts) 1-by-1 to valid candidates...");
    
                int step = remainder > 0 ? 1 : -1;
                const int initialSafetyLimit = 100;
                int safetyLoopLimit = initialSafetyLimit;

                while (remainder != 0 && safetyLoopLimit > 0)
                {
                    safetyLoopLimit--;

                    List<StatData> validCandidates = statsToBalance.Where(s => 
                        step > 0 ? s.Component.Value < s.MaxStat : s.Component.Value > s.MinStat
                    ).ToList();

                    if (validCandidates.Count == 0)
                    {
                        Log.Warn("[BetterBalancedSoldiers] All stats hit hard bounds before remainder reached zero.");
                        break;
                    }

                    StatData target = validCandidates[Rng.Next(0, validCandidates.Count)];
                    int newVal = (int)target.Component.Value + step;

                    target.Component.Set(target.Component.DefaultMinimum(newVal), newVal, target.Component.DefaultMaximum(newVal));
                    remainder -= step;
                    postScaleSum += step;
                }

                int loopsTaken = initialSafetyLimit - safetyLoopLimit;
                Log.Info($"[BetterBalancedSoldiers] Remainder distribution completed in {loopsTaken} iteration(s). Remaining points left unallocated: {remainder}");
            }

            AccessTools.Method(typeof(ActorGenerationSystem), "UpdateDependentRangesOnCombatant")
                       ?.Invoke(null, new object[] { __result });

            Log.Info($"[BetterBalancedSoldiers] Rebalance complete for '{soldierName}' | Final Total = {postScaleSum} / {targetStatTotal}\n");
        }
    }
}