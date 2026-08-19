using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Reflection;
using Artitas;
using Artitas.Utils;
using Common;
using Common.Components;
using Common.Systems;
using HarmonyLib;
using log4net;
using Xenonauts.Common.Assets.Identifiers;
using Xenonauts.Common.Components.Combatant;
using Xenonauts.Common.Stats;


namespace BetterBalancedSoldiers.Patches
{
    [HarmonyPatch(typeof(ActorGenerationSystem), nameof(ActorGenerationSystem.GenerateActor))]
    public static class GenerateActorPatch
    {
        private static readonly ILog Log = ArtitasLogger.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly Random Rng = new Random();

        // By storing a dictionary of types to getters, we can iteratively fetch the types we need
        // instead of running six loops through the template's component list to find them. --Dalo
        //
        // Turns out we don't need the type anymore. Enum's good for something, though! --Dalo
        private static readonly Dictionary<ExperienceComponent.Attribute, Func<Template, RangeComponent>> CoreStatTypes = new Dictionary<ExperienceComponent.Attribute, Func<Template, RangeComponent>>
        {
            { ExperienceComponent.Attribute.HitPoints, template => template.Get<HitPoints>() },
            { ExperienceComponent.Attribute.TimeUnits, template => template.Get<TimeUnits>() },
            { ExperienceComponent.Attribute.Accuracy, template => template.Get<Accuracy>() },
            { ExperienceComponent.Attribute.Bravery, template => template.Get<Bravery>() },
            { ExperienceComponent.Attribute.Reflexes, template => template.Get<Reflexes>() },
            { ExperienceComponent.Attribute.Strength, template => template.Get<Strength>() }
        };

        private class StatData
        {
            public RangeComponent Component { get; }
            public float MinStat { get; }
            public float MaxStat { get; }
            public float LevelBonus { get; }

            public StatData(RangeComponent component, float minStat, float maxStat, float levelBonus)
            {
                Component = component;
                MinStat = minStat;
                MaxStat = maxStat;
                LevelBonus = levelBonus;
            }
        }

        [HarmonyPostfix]
        public static void Postfix(Template actorData, ref Template __result)
        {
            // Step 1: Guard check — get TargetStatsComponent to detect target total; skip if no nonpositive value exists.
            var bodyIdent = __result.Get<BodyIdentifierComponent>();
            var targetStats = __result.Get<TargetStatsComponent>();
            var progressHistory = __result.Get<ProgressHistoryComponent>();
            if (targetStats == null || targetStats.Value < 1) return;
            
            string soldierName = __result.Get<NameComponent>()?.value ?? "Unnamed Recruit";
            string groupStr = bodyIdent?.group?.ToString() ?? "Unknown Group";
            string speciesStr = bodyIdent?.species?.ToString() ?? "Unknown Species";

            Log.Info($"[BetterBalancedSoldiers] Intercepted actor generation for: '{soldierName}' | Group: {groupStr} | Species: {speciesStr}");

            var templateRef = actorData.Get<Artitas.Components.TemplateReferenceComponent>();
            Log.Info($"[BetterBalancedSoldiers] Template Ref: {templateRef}");
            
            // Step 2: Calculate the final stat total by randomizing inside the provided range.
            int targetStatTotal = targetStats.RandomInt();

            Log.Info($"[BetterBalancedSoldiers] Base Target: {targetStats.ToDisplayString()} | Final Target: {targetStatTotal}");

            // Step 3: Collect the original template stat bounds, the result's rolled stat values, and levelups for all core stats.
            List<StatData> statsToBalance = new List<StatData>();
            float initialSum = 0f;
            foreach (KeyValuePair<ExperienceComponent.Attribute, Func<Template, RangeComponent>> statType in CoreStatTypes)
            {
                var originalStat = statType.Value(actorData);
                var resultStat = statType.Value(__result);
                // Shouldn't ever happen, but just to be safe. --Dalo
                if (resultStat == null) continue;

                // Suspicious: If actorData has originalStat, then why do we ask
                // for resultStat's contribution here? Suggest further investigation. --Dalo
                float minStat = originalStat != null ? originalStat.Minimum : resultStat.Minimum;
                float maxStat = originalStat != null ? originalStat.Maximum : resultStat.Maximum;
                float levelBonus = progressHistory != null ? progressHistory.GetHowMuchGotUpgraded(statType.Key) : 0f;

                statsToBalance.Add(new StatData(resultStat, minStat, maxStat, levelBonus));
                initialSum += resultStat.Value - levelBonus;

                Log.Info($"  -> {statType.Key}: Initial Roll = {resultStat.Value - levelBonus} (Bounds: [{minStat} - {maxStat}]) | Level Bonus = {levelBonus}");
            }

            if (statsToBalance.Count != CoreStatTypes.Count || initialSum <= 0f)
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
                int proposedVal = (int) Math.Round((item.Component.Value - item.LevelBonus) * scaleFactor);
                int clampedVal = Math.Clamp(proposedVal, (int)item.MinStat, (int)item.MaxStat);

                item.Component.Set(item.Component.DefaultMinimum(clampedVal), clampedVal, item.Component.DefaultMaximum(clampedVal));
                postScaleSum += clampedVal;
            }

            // Step 5: Distribute any remaining points (from rounding/clamping) one-by-one to randomly chosen stats that still have headroom.
            int remainder = targetStatTotal - postScaleSum;

            if (remainder != 0)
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

            // Step 6: Reapply level bonuses lost in the previous steps.
            int totalLevelBonus = 0;
            foreach (StatData item in statsToBalance)
            {
                if (item.Component is HitPoints hp) hp.Maximum += item.LevelBonus;
                item.Component.Add(item.LevelBonus);
                totalLevelBonus += (int) item.LevelBonus;
            }

            AccessTools.Method(typeof(ActorGenerationSystem), "UpdateDependentRangesOnCombatant")
                       ?.Invoke(null, new object[] { __result });

            Log.Info($"[BetterBalancedSoldiers] Rebalance complete for '{soldierName}' | Final Total = {postScaleSum} / {targetStatTotal}, plus {totalLevelBonus} from rank progression\n");
        }
    }
}