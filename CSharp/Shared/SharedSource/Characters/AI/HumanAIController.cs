using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

using Barotrauma;
using HarmonyLib;
using Microsoft.Xna.Framework;

using Barotrauma.Extensions;
using Barotrauma.Items.Components;
using Barotrauma.Networking;
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CleanPatches
{
  public partial class Mod : IAssemblyPlugin
  {

    [ThisIsHowToPatchIt]
    public static void PatchSharedHumanAIController()
    {
      harmony.Patch(
        original: typeof(HumanAIController).GetMethod("Update", AccessTools.all),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("HumanAIController_Update_Replace"))
      );

      harmony.Patch(
        original: typeof(HumanAIController).GetMethod("ReportProblems", AccessTools.all),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("HumanAIController_ReportProblems_Replace"))
      );

      harmony.Patch(
        original: typeof(HumanAIController).GetMethod("StructureDamaged", AccessTools.all),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("HumanAIController_StructureDamaged_Replace"))
      );
    }


    public static bool HumanAIController_StructureDamaged_Replace(HumanAIController __instance, MapEntity structure, float damageAmount, Character attacker)
    {
      HumanAIController _ = __instance;

      const float WarningThreshold = 5.0f;
      const float ArrestThreshold = 20.0f;
      const float KillThreshold = 50.0f;
      const float MarkTeamAsHostileThreshold = 150.0f;

      if (attacker == null || damageAmount <= 0.0f) { return false; }
      if (structure?.Submarine == null || attacker.TeamID == structure.Submarine.TeamID) { return false; }
      //structure not indestructible = something that's "meant" to be destroyed, like an ice wall in mines
      if (structure is Structure { Prefab.IndestructibleInOutposts: false }) { return false; }

      //if the damage is coming from some other sub (player shooting at an outpost with their sub's turrets?)
      //ignore the distance and visibility checks and assume the NPCs know where the damage is coming from
      bool damageFromOutsideOrOtherSub =
          attacker.Submarine == null ||
          (attacker.Submarine != null && attacker.Submarine != structure.Submarine);

      bool reputationLossApplied = false;
      bool someoneSpoke = false;
      float maxAccumulatedDamage = 0.0f;
      foreach (Character otherCharacter in HumanAIController.GetCharactersToReactToOffenses(attacker, structure.Submarine,
          maxDist: damageFromOutsideOrOtherSub ? float.MaxValue : 1000.0f, checkVisibility: !damageFromOutsideOrOtherSub))
      {
        if (otherCharacter.AIController is not HumanAIController otherHumanAI) { continue; }
        //if the damage is coming from outside, the character must be inside the damaged sub/outpost to react
        //otherwise all characters in the same team anywhere in the level would react (e.g. all FriendlyNPC subs turning hostile when one of them is attacked)
        if (damageFromOutsideOrOtherSub &&
            (otherCharacter.Submarine == null || !otherCharacter.Submarine.IsConnectedTo(structure.Submarine)))
        {
          continue;
        }

        otherHumanAI.ShipCommandManager?.StructureDamaged(structure, damageAmount, attacker);
        otherHumanAI.AddStructureDamageToAccumulator(damageAmount, attacker, out float prevAccumulatedDamage, out float accumulatedDamage);
        accumulatedDamage = maxAccumulatedDamage = Math.Max(accumulatedDamage, maxAccumulatedDamage);

        if (GameMain.GameSession?.Campaign is { } campaign && attacker.IsPlayer && !reputationLossApplied)
        {
          Reputation reputation = null;
          if (structure.Submarine?.Faction is { IsEmpty: false } submarineFaction)
          {
            reputation = campaign.GetFaction(submarineFaction)?.Reputation;
          }
          //CurrentLocation is the location we departed from when we're in a level between locations,
          //so only use its reputation if we're in the location's outpost (not e.g. in a beacon station or a wreck)
          if (Level.IsLoadedOutpost && structure.Submarine.Info is { IsOutpost: true })
          {
            reputation ??= campaign.CurrentLocation?.Reputation;
          }
          if (reputation != null)
          {
            float reputationLoss = damageAmount * Reputation.ReputationLossPerWallDamage;
            reputation.AddReputation(-reputationLoss, Reputation.MaxReputationLossFromWallDamage);
          }
          //only apply rep loss per one NPC that witnesses the attack
          reputationLossApplied = true;
        }

        if (accumulatedDamage > MarkTeamAsHostileThreshold)
        {
          otherHumanAI.TryMarkTeamAsHostile(attacker.TeamID, attacker: attacker);
        }

        if (damageFromOutsideOrOtherSub) { continue; }

        if (!attacker.IsCriminal)
        {
          if (accumulatedDamage <= WarningThreshold) { return false; }
          if (accumulatedDamage > WarningThreshold && prevAccumulatedDamage <= WarningThreshold &&
              !someoneSpoke && !attacker.IsIncapacitated && attacker.Stun <= 0.0f)
          {
            //if the damage is still fairly low, wait and see if the character keeps damaging the walls to the point where we need to intervene
            if (accumulatedDamage < ArrestThreshold)
            {
              if (otherHumanAI.ObjectiveManager.CurrentObjective is AIObjectiveIdle idleObjective)
              {
                idleObjective.FaceTargetAndWait(attacker, 5.0f);
              }
            }
            //only say the line about damaging walls if the target is a wall
            if (structure is Structure)
            {
              otherCharacter.Speak(TextManager.Get("dialogdamagewallswarning").Value, null, Rand.Range(0.5f, 1.0f), "damageoutpostwalls".ToIdentifier(), 10.0f);
            }
            someoneSpoke = true;
          }
        }
        // React if we are security
        if (attacker.IsCriminal ||
            (accumulatedDamage > ArrestThreshold && prevAccumulatedDamage <= ArrestThreshold) ||
            (accumulatedDamage > KillThreshold && prevAccumulatedDamage <= KillThreshold))
        {
          var combatMode = accumulatedDamage > KillThreshold ? AIObjectiveCombat.CombatMode.Offensive : AIObjectiveCombat.CombatMode.Arrest;
          if (combatMode == AIObjectiveCombat.CombatMode.Offensive)
          {
            attacker.IsCriminal = true;
          }

          if (!HumanAIController.TriggerSecurity(otherHumanAI, attacker, combatMode))
          {
            // Else call the others
            foreach (Character security in Character.CharacterList.Where(c => c.TeamID == otherCharacter.TeamID).OrderBy(c => Vector2.DistanceSquared(attacker.WorldPosition, c.WorldPosition)))
            {
              if (HumanAIController.TriggerSecurity(security.AIController as HumanAIController, attacker, combatMode))
              {
                // Only alert one guard at a time
                return false;
              }
            }
          }
        }
      }

      return false;
    }



    public static void HumanAIController_ReportProblems_Replace(HumanAIController __instance, ref bool __runOriginal)
    {
      HumanAIController _ = __instance;
      __runOriginal = false;


      Order newOrder = null;
      Hull targetHull = null;

      // for now, escorted characters use the report system to get targets but do not speak. escort-character specific dialogue could be implemented
      bool speak = _.Character.SpeechImpediment < 100 && !_.Character.IsEscorted;
      if (_.Character.CurrentHull != null)
      {
        bool isFighting = _.ObjectiveManager.HasActiveObjective<AIObjectiveCombat>();
        bool isFleeing = _.ObjectiveManager.HasActiveObjective<AIObjectiveFindSafety>();
        foreach (var hull in _.VisibleHulls)
        {
          foreach (Character target in Character.CharacterList)
          {
            if (target.CurrentHull != hull || !target.Enabled || target.InDetectable) { continue; }
            if (AIObjectiveFightIntruders.IsValidTarget(target, _.Character, targetCharactersInOtherSubs: false))
            {
              if (HumanAIController.AddTargets<AIObjectiveFightIntruders, Character>(_.Character, target) && newOrder == null)
              {
                var orderPrefab = OrderPrefab.Prefabs["reportintruders"];
                newOrder = new Order(orderPrefab, hull, targetItem: null, orderGiver: _.Character);
                targetHull = hull;
                if (target.IsEscorted)
                {
                  if (!_.Character.IsPrisoner && target.IsPrisoner)
                  {
                    LocalizedString msg = TextManager.GetWithVariables("orderdialog.prisonerescaped", ("[roomname]", targetHull.DisplayName, FormatCapitals.No));
                    _.Character.Speak(msg.Value, ChatMessageType.Order);
                    speak = false;
                  }
                  else if (!_.IsMentallyUnstable && target.AIController.IsMentallyUnstable)
                  {
                    LocalizedString msg = TextManager.GetWithVariables("orderdialog.mentalcase", ("[roomname]", targetHull.DisplayName, FormatCapitals.No));
                    _.Character.Speak(msg.Value, ChatMessageType.Order);
                    speak = false;
                  }
                }
              }
              if (_.Character.CombatAction == null && !isFighting)
              {
                // Immediately react to enemies when they are spotted. AIObjectiveFightIntruders and AIObjectiveFindSafety would make the bot react to the threats,
                // but the reaction is delayed (and doesn't necessarily target this enemy), and in many cases the reaction would come only when the enemy attacks and triggers AIObjectiveCombat.
                _.AddCombatObjective(
                                    _.ShouldActOffensivelyAgainstTarget(target) ?
                                    AIObjectiveCombat.CombatMode.Offensive :
                                    AIObjectiveCombat.CombatMode.Defensive, target);
              }
            }
          }
          if (AIObjectiveExtinguishFires.IsValidTarget(hull, _.Character))
          {
            if (HumanAIController.AddTargets<AIObjectiveExtinguishFires, Hull>(_.Character, hull) && newOrder == null)
            {
              var orderPrefab = OrderPrefab.Prefabs["reportfire"];
              newOrder = new Order(orderPrefab, hull, targetItem: null, orderGiver: _.Character);
              targetHull = hull;
            }
          }
          if (HumanAIController.IsBallastFloraNoticeable(_.Character, hull) && newOrder == null)
          {
            var orderPrefab = OrderPrefab.Prefabs["reportballastflora"];
            newOrder = new Order(orderPrefab, hull, targetItem: null, orderGiver: _.Character);
            targetHull = hull;
          }
          if (!isFighting)
          {
            foreach (var gap in hull.ConnectedGaps)
            {
              if (AIObjectiveFixLeaks.IsValidTarget(gap, _.Character, allowInAnySub: false, allowInFriendlySubs: true))
              {
                if (HumanAIController.AddTargets<AIObjectiveFixLeaks, Gap>(_.Character, gap) && newOrder == null && !gap.IsRoomToRoom)
                {
                  var orderPrefab = OrderPrefab.Prefabs["reportbreach"];
                  newOrder = new Order(orderPrefab, hull, targetItem: null, orderGiver: _.Character);
                  targetHull = hull;
                }
              }
            }
            if (!isFleeing)
            {
              _.CheckForDraggedCorpses();
              foreach (Character target in Character.CharacterList)
              {
                if (target.CurrentHull != hull) { continue; }
                if (AIObjectiveRescueAll.IsValidTarget(target, _.Character, out bool ignoredAsMinorWounds))
                {
                  if (HumanAIController.AddTargets<AIObjectiveRescueAll, Character>(_.Character, target) && newOrder == null && (!_.Character.IsMedic || _.Character == target) && !_.ObjectiveManager.HasActiveObjective<AIObjectiveRescue>())
                  {
                    var orderPrefab = OrderPrefab.Prefabs["requestfirstaid"];
                    newOrder = new Order(orderPrefab, hull, targetItem: null, orderGiver: _.Character);
                    targetHull = hull;
                  }
                }
              }
              foreach (Item item in Item.RepairableItems)
              {
                if (item.CurrentHull != hull) { continue; }
                if (AIObjectiveRepairItems.IsValidTarget(item, _.Character, allowInAnySub: false, allowInFriendlySubs: true))
                {
                  if (!item.Repairables.Any(r => r.IsBelowRepairIconThreshold)) { continue; }
                  if (HumanAIController.AddTargets<AIObjectiveRepairItems, Item>(_.Character, item) && newOrder == null && !_.ObjectiveManager.HasActiveObjective<AIObjectiveRepairItem>())
                  {
                    var orderPrefab = OrderPrefab.Prefabs["reportbrokendevices"];
                    newOrder = new Order(orderPrefab, hull, item.Repairables?.FirstOrDefault(), orderGiver: _.Character);
                    targetHull = hull;
                  }
                }
              }
            }
          }
        }
      }
      if (newOrder != null && speak)
      {
        string msg = newOrder.GetChatMessage(string.Empty, targetHull?.DisplayName?.Value ?? string.Empty, givingOrderToSelf: false);
        if (_.Character.TeamID == CharacterTeamType.FriendlyNPC)
        {
          _.Character.Speak(msg, ChatMessageType.Default, identifier: $"{newOrder.Prefab.Identifier}{targetHull?.RoomName ?? "null"}".ToIdentifier(), minDurationBetweenSimilar: 60f);
        }
        else if (_.Character.IsOnPlayerTeam && GameMain.GameSession?.CrewManager != null && GameMain.GameSession.CrewManager.AddOrder(newOrder, newOrder.FadeOutTime))
        {
          _.Character.Speak(msg, messageType: ChatMessageType.Order);
#if SERVER
          GameMain.Server.SendOrderChatMessage(new OrderChatMessage(newOrder
              .WithManualPriority(CharacterInfo.HighestManualOrderPriority)
              .WithTargetEntity(targetHull)
              .WithOrderGiver(_.Character), msg, targetCharacter: null, sender: _.Character));
#endif
        }
      }
    }


    // Base call detected, you also need AIController_Update_Replace to run this
    public static bool HumanAIController_Update_Replace(float deltaTime, HumanAIController __instance)
    {
      HumanAIController _ = __instance;

      if (HumanAIController.DisableCrewAI || _.Character.Removed) { return false; }

      bool isIncapacitated = _.Character.IsIncapacitated;
      if (_.freezeAI && !isIncapacitated)
      {
        _.freezeAI = false;
      }
      if (isIncapacitated)
      {
        return false;
      }
      else if (_.incapacitatedAttackResults.Count > 0)
      {
        // Attacks accumulated while incapacitated have already been reacted to, clear them here to prevent double-reaction
        _.incapacitatedAttackResults.Clear();
      }

      _.wasDead = false;

      _.respondToAttackTimer -= deltaTime;
      if (_.respondToAttackTimer <= 0.0f)
      {
        foreach (var previousAttackResult in _.previousAttackResults)
        {
          _.RespondToAttack(previousAttackResult.Key, previousAttackResult.Value);
          if (_.previousHealAmounts.ContainsKey(previousAttackResult.Key))
          {
            //gradually forget past heals
            _.previousHealAmounts[previousAttackResult.Key] = Math.Min(_.previousHealAmounts[previousAttackResult.Key] - 5.0f, 100.0f);
            if (_.previousHealAmounts[previousAttackResult.Key] <= 0.0f)
            {
              _.previousHealAmounts.Remove(previousAttackResult.Key);
            }
          }
        }
        _.previousAttackResults.Clear();
        _.respondToAttackTimer = HumanAIController.RespondToAttackInterval;
      }

      //base.Update(deltaTime);
      AIController_Update_Replace(deltaTime, _);

      foreach (var values in _.knownHulls)
      {
        HumanAIController.HullSafety hullSafety = values.Value;
        hullSafety.Update(deltaTime);
      }

      if (_.unreachableClearTimer > 0)
      {
        _.unreachableClearTimer -= deltaTime;
      }
      else
      {
        _.unreachableClearTimer = HumanAIController.clearUnreachableInterval;
        _.UnreachableHulls.Clear();
        _.IgnoredItems.Clear();
      }

      // Note: returns false when useTargetSub is 'true' and the target is outside (targetSub is 'null')
      bool IsCloseEnoughToTarget(float threshold, bool targetSub = true)
      {
        Entity target = _.SelectedAiTarget?.Entity;
        if (target == null)
        {
          return false;
        }
        if (targetSub)
        {
          if (target.Submarine is Submarine sub)
          {
            target = sub;
            threshold += Math.Max(sub.Borders.Size.X, sub.Borders.Size.Y) / 2;
          }
          else
          {
            return false;
          }
        }
        return Vector2.DistanceSquared(_.Character.WorldPosition, target.WorldPosition) < MathUtils.Pow2(threshold);
      }

      bool isOutside = _.Character.Submarine == null;
      if (!isOutside)
      {
        _.initiateCombatOutsideUntilTime = null;
      }
      if (isOutside)
      {
        _.obstacleRaycastTimer -= deltaTime;
        if (_.obstacleRaycastTimer <= 0)
        {
          bool hasValidPath = _.HasValidPath();
          _.isBlocked = false;
          _.UseLevelWaypoints = false;
          _.obstacleRaycastTimer = _.obstacleRaycastIntervalLong;
          ISpatialEntity spatialTarget = _.SelectedAiTarget?.Entity ?? _.ObjectiveManager.GetLastActiveObjective<AIObjectiveGoTo>()?.Target;
          if (spatialTarget != null && (spatialTarget.Submarine == null || !IsCloseEnoughToTarget(2000, targetSub: false)))
          {
            // If the target is behind a level wall, switch to the pathing to get around the obstacles.
            IEnumerable<FarseerPhysics.Dynamics.Body> ignoredBodies = null;
            Vector2 rayEnd = spatialTarget.SimPosition;
            Submarine targetSub = spatialTarget.Submarine;
            if (targetSub != null)
            {
              rayEnd += targetSub.SimPosition;
              ignoredBodies = targetSub.PhysicsBody.FarseerBody.ToEnumerable();
            }
            var obstacle = Submarine.PickBody(_.SimPosition, rayEnd, ignoredBodies, collisionCategory: Physics.CollisionLevel | Physics.CollisionWall);
            _.isBlocked = obstacle != null;
            // Don't use outside waypoints when blocked by a sub, because we should use the waypoints linked to the sub instead.
            _.UseLevelWaypoints = _.isBlocked && (obstacle.UserData is not Submarine sub || sub.Info.IsRuin);
            bool resetPath = false;
            if (_.UseLevelWaypoints)
            {
              bool isUsingInsideWaypoints = hasValidPath && _.HasValidPath(nodePredicate: n => n.Submarine != null || n.Ruin != null);
              if (isUsingInsideWaypoints)
              {
                resetPath = true;
              }
            }
            else
            {
              bool isUsingOutsideWaypoints = hasValidPath && _.HasValidPath(nodePredicate: n => n.Submarine == null && n.Ruin == null);
              if (isUsingOutsideWaypoints)
              {
                resetPath = true;
              }
            }
            if (resetPath)
            {
              _.PathSteering.ResetPath();
            }
          }
          else if (hasValidPath)
          {
            _.obstacleRaycastTimer = _.obstacleRaycastIntervalShort;
            // Swimming outside and using the path finder -> check that the path is not blocked with anything (the path finder doesn't know about other subs).
            if (Submarine.MainSub != null)
            {
              foreach (var connectedSub in Submarine.MainSub.GetConnectedSubs())
              {
                if (connectedSub == Submarine.MainSub) { continue; }
                Vector2 rayStart = _.SimPosition - connectedSub.SimPosition;
                // Sim units, so the ray ends at the node when it's closer than the max length instead of overshooting into whatever is behind it
                Vector2 toCurrentNode = FarseerPhysics.ConvertUnits.ToSimUnits(_.PathSteering.CurrentPath.CurrentNode.WorldPosition - _.WorldPosition);
                Vector2 rayEnd = rayStart + toCurrentNode.ClampLength(_.Character.AnimController.Collider.GetLocalFront().Length() * 5);
                if (Submarine.CheckVisibility(rayStart, rayEnd, ignoreSubs: true) != null)
                {
                  _.PathSteering.CurrentPath.Unreachable = true;
                  break;
                }
              }
            }
          }
        }
      }
      else
      {
        _.UseLevelWaypoints = false;
        _.isBlocked = false;
      }

      if (isOutside || _.Character.IsOnPlayerTeam && !_.Character.IsEscorted && !_.Character.IsOnFriendlyTeam(_.Character.Submarine.TeamID))
      {
        // Spot enemies while staying outside or inside an enemy ship.
        // does not apply for escorted characters, such as prisoners or terrorists who have their own behavior
        _.enemyCheckTimer -= deltaTime;
        if (_.enemyCheckTimer < 0)
        {
          _.SpotEnemies();
          _.enemyCheckTimer = _.enemyCheckInterval * Rand.Range(0.75f, 1.25f);
        }
      }
      bool useInsideSteering = !isOutside || _.isBlocked || _.HasValidPath() || IsCloseEnoughToTarget(_.steeringBuffer);
      if (useInsideSteering)
      {
        if (_.steeringManager != _.insideSteering)
        {
          _.insideSteering.Reset();
          _.PathSteering.ResetPath();
          _.steeringManager = _.insideSteering;
        }
        if (IsCloseEnoughToTarget(_.maxSteeringBuffer))
        {
          _.steeringBuffer += _.steeringBufferIncreaseSpeed * deltaTime;
        }
        else
        {
          _.steeringBuffer = _.minSteeringBuffer;
        }
      }
      else
      {
        if (_.steeringManager != _.outsideSteering)
        {
          _.outsideSteering.Reset();
          _.steeringManager = _.outsideSteering;
        }
        _.steeringBuffer = _.minSteeringBuffer;
      }
      _.steeringBuffer = Math.Clamp(_.steeringBuffer, _.minSteeringBuffer, _.maxSteeringBuffer);

      if (_.Character.AnimController is HumanoidAnimController humanoidAnimController) { humanoidAnimController.Crouching = _.shouldCrouch; }
      _.CheckCrouching(deltaTime);
      _.Character.ClearInputs();

      if (_.SortTimer > 0.0f)
      {
        _.SortTimer -= deltaTime;
      }
      else
      {
        _.objectiveManager.SortObjectives();
        _.SortTimer = HumanAIController.sortObjectiveInterval;
      }
      _.objectiveManager.UpdateObjectives(deltaTime);

      _.UpdateDragged(deltaTime);

      if (_.reportProblemsTimer > 0)
      {
        _.reportProblemsTimer -= deltaTime;
      }
      if (_.reactTimer > 0.0f)
      {
        _.reactTimer -= deltaTime;
        if (_.findItemState != HumanAIController.FindItemState.None)
        {
          // Update every frame only when seeking items
          _.UnequipUnnecessaryItems();
        }
      }
      else
      {
        _.Character.UpdateTeam();
        if (_.Character.CurrentHull != null)
        {
          if (_.Character.IsOnPlayerTeam)
          {
            foreach (Hull h in _.VisibleHulls)
            {
              HumanAIController.PropagateHullSafety(_.Character, h);
              _.dirtyHullSafetyCalculations.Remove(h);
            }
          }
          else
          {
            foreach (Hull h in _.VisibleHulls)
            {
              _.RefreshHullSafety(h);
              _.dirtyHullSafetyCalculations.Remove(h);
            }
          }
          foreach (Hull h in _.dirtyHullSafetyCalculations)
          {
            _.RefreshHullSafety(h);
          }
        }
        _.dirtyHullSafetyCalculations.Clear();
        if (_.reportProblemsTimer <= 0.0f)
        {
          if (_.Character.Submarine != null && (_.Character.Submarine.TeamID == _.Character.TeamID || _.Character.Submarine.TeamID == _.Character.OriginalTeamID || _.Character.IsEscorted) && !_.Character.Submarine.Info.IsWreck)
          {
            _.ReportProblems();

          }
          else
          {
            bool ignoredAsMinorWounds;
            // Allows bots to heal targets autonomously while swimming outside of the sub.
            if (AIObjectiveRescueAll.IsValidTarget(_.Character, _.Character, out ignoredAsMinorWounds))
            {
              HumanAIController.AddTargets<AIObjectiveRescueAll, Character>(_.Character, _.Character);
            }
          }
          _.reportProblemsTimer = _.reportProblemsInterval;
        }
        _.SpeakAboutIssues();
        _.UnequipUnnecessaryItems();
        _.reactTimer = HumanAIController.GetReactionTime();
      }

      if (_.objectiveManager.CurrentObjective == null) { return false; }

      _.objectiveManager.DoCurrentObjective(deltaTime);
      var currentObjective = _.objectiveManager.CurrentObjective;
      bool run = !currentObjective.ForceWalk && (currentObjective.ForceRun || _.objectiveManager.GetCurrentPriority() > AIObjectiveManager.RunPriority);
      if (currentObjective is AIObjectiveGoTo goTo)
      {
        run = goTo.ShouldRun(run);
      }

      //if someone is grabbing the bot and the bot isn't trying to run anywhere, let them keep dragging and "control" the bot
      if (_.Character.SelectedBy == null || run)
      {
        _.steeringManager.Update(_.Character.AnimController.GetCurrentSpeed(run && _.Character.CanRun));
      }

      bool ignorePlatforms = _.Character.AnimController.TargetMovement.Y < -0.5f && (-_.Character.AnimController.TargetMovement.Y > Math.Abs(_.Character.AnimController.TargetMovement.X));
      if (_.steeringManager == _.insideSteering)
      {
        var currPath = _.PathSteering.CurrentPath;
        if (currPath != null && currPath.CurrentNode != null)
        {
          if (currPath.CurrentNode.SimPosition.Y < _.Character.AnimController.GetColliderBottom().Y)
          {
            // Don't allow to jump from too high.
            float allowedJumpHeight = _.Character.AnimController.ImpactTolerance / 2;
            float height = Math.Abs(currPath.CurrentNode.SimPosition.Y - _.Character.SimPosition.Y);
            ignorePlatforms = height < allowedJumpHeight;
          }
        }
        if (_.Character.IsClimbing && _.PathSteering.IsNextLadderSameAsCurrent)
        {
          _.Character.AnimController.TargetMovement = new Vector2(0.0f, Math.Sign(_.Character.AnimController.TargetMovement.Y));
        }
      }
      _.Character.AnimController.IgnorePlatforms = ignorePlatforms;

      Vector2 targetMovement = _.Character.AnimController.TargetMovement;
      if (!_.Character.AnimController.InWater)
      {
        targetMovement = new Vector2(_.Character.AnimController.TargetMovement.X, MathHelper.Clamp(_.Character.AnimController.TargetMovement.Y, -1.0f, 1.0f));
      }
      _.Character.AnimController.TargetMovement = _.Character.ApplyMovementLimits(targetMovement, _.Character.AnimController.GetCurrentSpeed(run));

      _.flipTimer -= deltaTime;
      if (_.flipTimer <= 0.0f)
      {
        Direction newDir = _.Character.AnimController.TargetDir;
        if (_.Character.IsKeyDown(InputType.Aim))
        {
          var cursorDiffX = _.Character.CursorPosition.X - _.Character.Position.X;
          if (cursorDiffX > 10.0f)
          {
            newDir = Direction.Right;
          }
          else if (cursorDiffX < -10.0f)
          {
            newDir = Direction.Left;
          }
          if (_.Character.SelectedItem != null)
          {
            _.Character.SelectedItem.SecondaryUse(deltaTime, _.Character);
          }
        }
        else if (_.AutoFaceMovement && Math.Abs(_.Character.AnimController.TargetMovement.X) > 0.1f && !_.Character.AnimController.InWater)
        {
          newDir = _.Character.AnimController.TargetMovement.X > 0.0f ? Direction.Right : Direction.Left;
        }
        if (newDir != _.Character.AnimController.TargetDir)
        {
          _.Character.AnimController.TargetDir = newDir;
          _.flipTimer = HumanAIController.FlipInterval;
        }
      }
      _.AutoFaceMovement = true;

      _.MentalStateManager?.Update(deltaTime);
      _.ShipCommandManager?.Update(_.Character, deltaTime);

      return false;
    }



  }
}