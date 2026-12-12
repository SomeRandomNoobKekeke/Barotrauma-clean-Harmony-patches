using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

using Barotrauma;
using HarmonyLib;
using Microsoft.Xna.Framework;

using FarseerPhysics;
using FarseerPhysics.Dynamics;
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using Barotrauma.Extensions;
using Barotrauma.MapCreatures.Behavior;
using Barotrauma.Items.Components;

namespace CleanPatches
{
  public partial class Mod : IAssemblyPlugin
  {
    [ThisIsHowToPatchIt]
    public static void PatchSharedRepairTool()
    {
      harmony.Patch(
        original: typeof(RepairTool).GetMethod("Use", AccessTools.all),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("RepairTool_Use_Replace"))
      );

      harmony.Patch(
        original: typeof(RepairTool).GetMethod("Repair", AccessTools.all),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("RepairTool_Repair_Replace"))
      );

      harmony.Patch(
        original: typeof(RepairTool).GetMethod("FixBody", AccessTools.all),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("RepairTool_FixBody_Replace"))
      );
    }

    public static bool RepairTool_Use_Replace(RepairTool __instance, ref bool __result, float deltaTime, Character character = null)
    {
      RepairTool _ = __instance;

      if (character != null)
      {
        if (_.DisallowUsingByCharacters) { __result = false; return false; }
        if (_.item.RequireAimToUse && !character.IsKeyDown(InputType.Aim)) { __result = false; return false; }
      }

      float degreeOfSuccess = character == null ? 0.5f : _.DegreeOfSuccess(character);

      bool failed = false;
      if (Rand.Range(0.0f, 0.5f) > degreeOfSuccess)
      {
        _.ApplyStatusEffects(ActionType.OnFailure, deltaTime, character);
        failed = true;
      }
      if (_.UsableIn == RepairTool.UseEnvironment.None)
      {
        _.ApplyStatusEffects(ActionType.OnFailure, deltaTime, character);
        failed = true;
      }
      if (_.item.InWater)
      {
        if (_.UsableIn == RepairTool.UseEnvironment.Air)
        {
          _.ApplyStatusEffects(ActionType.OnFailure, deltaTime, character);
          failed = true;
        }
      }
      else
      {
        if (_.UsableIn == RepairTool.UseEnvironment.Water)
        {
          _.ApplyStatusEffects(ActionType.OnFailure, deltaTime, character);
          failed = true;
        }
      }
      if (failed)
      {
        // Always apply ActionType.OnUse. If doesn't fail, the effect is called later.
        _.ApplyStatusEffects(ActionType.OnUse, deltaTime, character);
        __result = false; return false;
      }

      _.isFiring = true;

      Vector2 rayStart;
      Vector2 rayStartWorld;
      Vector2 sourcePos = character?.AnimController == null ? _.item.SimPosition : character.AnimController.AimSourceSimPos;

      Vector2 turretFiringPosWorld = _.turret == null ? Vector2.Zero : _.turret.GetFiringPosition();

      Vector2 barrelPos =
          _.turret == null ?
          _.item.SimPosition + ConvertUnits.ToSimUnits(_.TransformedBarrelPos) :
          _.item.SimPosition + ConvertUnits.ToSimUnits(turretFiringPosWorld - _.item.WorldPosition);
      //make sure there's no obstacles between the base of the item (or the shoulder of the character) and the end of the barrel
      if (Submarine.PickBody(sourcePos, barrelPos, collisionCategory: Physics.CollisionWall | Physics.CollisionLevel | Physics.CollisionItemBlocking) == null)
      {
        //no obstacles -> we start the raycast at the end of the barrel
        rayStart =
            _.turret == null ?
            ConvertUnits.ToSimUnits(_.item.Position + _.TransformedBarrelPos) :
            ConvertUnits.ToSimUnits(_.item.Position + turretFiringPosWorld - _.item.WorldPosition);
        rayStartWorld =
            _.turret == null ?
            ConvertUnits.ToSimUnits(_.item.WorldPosition + _.TransformedBarrelPos) :
            ConvertUnits.ToSimUnits(turretFiringPosWorld);
      }
      else
      {
        rayStart = rayStartWorld = Submarine.LastPickedPosition + Submarine.LastPickedNormal * 0.1f;
        if (_.item.Submarine != null) { rayStartWorld += _.item.Submarine.SimPosition; }
      }

      //if the calculated barrel pos is in another hull, use the origin of the item to make sure the particles don't end up in an incorrect hull
      if (_.item.CurrentHull != null)
      {
        var barrelHull = Hull.FindHull(ConvertUnits.ToDisplayUnits(rayStartWorld), _.item.CurrentHull, useWorldCoordinates: true);
        if (barrelHull != null && barrelHull != _.item.CurrentHull)
        {
          if (MathUtils.GetLineWorldRectangleIntersection(ConvertUnits.ToDisplayUnits(sourcePos), ConvertUnits.ToDisplayUnits(rayStart), _.item.CurrentHull.Rect, out Vector2 hullIntersection))
          {
            if (!_.item.CurrentHull.ConnectedGaps.Any(g => g.Open > 0.0f && Submarine.RectContains(g.Rect, hullIntersection)))
            {
              Vector2 rayDir = rayStart.NearlyEquals(sourcePos) ? Vector2.Zero : Vector2.Normalize(rayStart - sourcePos);
              rayStartWorld = ConvertUnits.ToSimUnits(hullIntersection - rayDir * 5.0f);
              if (_.item.Submarine != null) { rayStartWorld += _.item.Submarine.SimPosition; }
            }
          }
        }
      }

      float spread = MathHelper.ToRadians(MathHelper.Lerp(_.UnskilledSpread, _.Spread, degreeOfSuccess));

      float angle = MathHelper.ToRadians(_.BarrelRotation) + _.TurretRotation + spread * Rand.Range(-0.5f, 0.5f);
      float dir = 1;
      if (_.item.body != null)
      {
        angle += _.item.body.Rotation;
        dir = _.item.body.Dir;
      }

      Vector2 ray = ConvertUnits.ToSimUnits(new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * _.Range * dir);
      Vector2 rayEnd = rayStartWorld + ray;

      _.ignoredBodies.Clear();
      if (character != null)
      {
        foreach (Limb limb in character.AnimController.Limbs)
        {
          if (Rand.Range(0.0f, 0.5f) > degreeOfSuccess) { continue; }
          _.ignoredBodies.Add(limb.body.FarseerBody);
        }
        _.ignoredBodies.Add(character.AnimController.Collider.FarseerBody);
      }

      _.IsActive = true;
      _.activeTimer = 0.1f;

      _.debugRayStartPos = ConvertUnits.ToDisplayUnits(rayStartWorld);
      _.debugRayEndPos = ConvertUnits.ToDisplayUnits(rayEnd);

      Submarine parentSub = character?.Submarine ?? _.item.Submarine;
      if (parentSub == null || _.item.CurrentHull == null)
      {
        //item is outside -> need to do the ray cast in nearby subs' coordinate spaces too
        //characters outside subs are in world space, so the casts in the subs' coordinate spaces can't see them:
        //check how far the ray can go before hitting one, so the walls behind the character don't get hit
        float maxFractionInSubs = 1.0f;
        if (!_.RepairMultiple && !_.IgnoreCharacters &&
            Submarine.PickBody(rayStartWorld, rayEnd, _.ignoredBodies, Physics.CollisionCharacter) != null)
        {
          maxFractionInSubs = Submarine.LastPickedFraction;
        }
        foreach (Submarine sub in Submarine.Loaded)
        {
          Rectangle subBorders = sub.Borders;
          subBorders.Location += new Point((int)sub.WorldPosition.X, (int)sub.WorldPosition.Y - sub.Borders.Height);
          if (!MathUtils.CircleIntersectsRectangle(_.item.WorldPosition, _.Range * 5.0f, subBorders))
          {
            continue;
          }
          _.Repair(rayStartWorld - sub.SimPosition, rayEnd - sub.SimPosition, deltaTime, character, degreeOfSuccess, _.ignoredBodies, maxFractionInSubs);
        }
        _.Repair(rayStartWorld, rayEnd, deltaTime, character, degreeOfSuccess, _.ignoredBodies);
      }
      else
      {
        _.Repair(rayStartWorld - parentSub.SimPosition, rayEnd - parentSub.SimPosition, deltaTime, character, degreeOfSuccess, _.ignoredBodies);
      }

#if CLIENT
      _.UseProjSpecific(deltaTime, rayStartWorld, rayStartWorld + ray * _.lastPickedFraction);
#endif


      __result = true; return false;
    }

    public static bool RepairTool_Repair_Replace(RepairTool __instance, Vector2 rayStart, Vector2 rayEnd, float deltaTime, Character user, float degreeOfSuccess, List<Body> ignoredBodies, float maxFraction = 1.0f)
    {
      RepairTool _ = __instance;

      var collisionCategories = Physics.CollisionWall | Physics.CollisionItem | Physics.CollisionLevel | Physics.CollisionRepairableWall | Physics.CollisionItemBlocking;
      if (!_.IgnoreCharacters)
      {
        collisionCategories |= Physics.CollisionCharacter;
      }

      //if the item can cut off limbs, activate nearby bodies to allow the raycast to hit them
      if (CanSeverJoints(ActionType.OnUse) || CanSeverJoints(ActionType.OnSuccess))
      {
        float rangeSqr = ConvertUnits.ToSimUnits(_.Range);
        rangeSqr *= rangeSqr;
        foreach (Character c in Character.CharacterList)
        {
          if (!c.Enabled || !c.AnimController.BodyInRest) { continue; }
          //do a broad check first
          if (Math.Abs(c.WorldPosition.X - _.item.WorldPosition.X) > 1000.0f) { continue; }
          if (Math.Abs(c.WorldPosition.Y - _.item.WorldPosition.Y) > 1000.0f) { continue; }
          foreach (Limb limb in c.AnimController.Limbs)
          {
            if (Vector2.DistanceSquared(limb.SimPosition, _.item.SimPosition) < rangeSqr && Vector2.Dot(rayEnd - rayStart, limb.SimPosition - rayStart) > 0)
            {
              c.AnimController.BodyInRest = false;
              break;
            }
          }
        }
      }

      bool CanSeverJoints(ActionType type)
      {
        foreach (StatusEffect statusEffect in _.GetStatusEffectsOfType(type))
        {
          if (statusEffect.SeverLimbsProbability > 0) { return true; }
        }
        if (_.turret?.GetActiveTurretAmmo() is TurretAmmo turretAmmo)
        {
          foreach (StatusEffect statusEffect in turretAmmo.GetHitStatusEffects(type))
          {
            if (statusEffect.SeverLimbsProbability > 0) { return true; }
          }
        }
        return false;
      }

      _.lastPickedFraction = 0.0f;
      if (_.RepairMultiple)
      {
        var bodies = Submarine.PickBodies(rayStart, rayEnd, ignoredBodies, collisionCategories,
            ignoreSensors: false,
            customPredicate: (Fixture f) =>
            {
              if (TriggerComponent.IsTriggerComponentSensor(f)) { return false; }
              if (f.IsSensor || f.CollisionCategories == Physics.CollisionRepairableWall)
              {
                if (_.RepairThroughHoles && f.Body?.UserData is Structure) { return false; }
                if (f.Body?.UserData is PhysicsBody) { return false; }
              }
              if (_.item.StaticFixtures.Contains(f)) { return false; }
              if (f.Body?.UserData is Item it && it.GetComponent<Planter>() != null) { return false; }
              if (f.Body?.UserData as string == "ruinroom") { return false; }
              if (f.Body?.UserData is VineTile && !(_.FireDamage > 0)) { return false; }
              return true;
            },
            allowInsideFixture: true);

        RepairTool.hitBodies.Clear();
        RepairTool.hitBodies.AddRange(bodies.Distinct());

        _.lastPickedFraction = Submarine.LastPickedFraction;
        Type lastHitType = null;
        _.hitCharacters.Clear();
        foreach (Body body in RepairTool.hitBodies)
        {
          //trigger hitboxes should block the ray the same way as the item itself would
          Type bodyType = body.UserData is TriggerComponent ? typeof(Item) : body.UserData?.GetType();
          if (!_.RepairThroughWalls && bodyType != null && bodyType != lastHitType)
          {
            //stop the ray if it already hit a door/wall and is now about to hit some other type of entity
            if (lastHitType == typeof(Item) || lastHitType == typeof(Structure)) { break; }
          }
          if (!_.RepairMultipleWalls && (bodyType == typeof(Structure) || (body.UserData as Item)?.GetComponent<Door>() != null)) { break; }

          Character hitCharacter = null;
          if (body.UserData is Limb limb)
          {
            hitCharacter = limb.character;
          }
          else if (body.UserData is Character character)
          {
            hitCharacter = character;
          }
          //only do damage once to each character even if they ray hit multiple limbs
          if (hitCharacter != null)
          {
            if (_.hitCharacters.Contains(hitCharacter)) { continue; }
            _.hitCharacters.Add(hitCharacter);
          }

          //if repairing through walls is not allowed and the next wall is more than 100 pixels away from the previous one, stop here
          //(= repairing multiple overlapping walls is allowed as long as the edges of the walls are less than MaxOverlappingWallDist pixels apart)
          float thisBodyFraction = Submarine.LastPickedBodyDist(body);
          if (!_.RepairThroughWalls && lastHitType == typeof(Structure) && _.Range * (thisBodyFraction - _.lastPickedFraction) > _.MaxOverlappingWallDist)
          {
            break;
          }
          _.pickedPosition = rayStart + (rayEnd - rayStart) * thisBodyFraction;
          if (_.FixBody(user, _.pickedPosition, deltaTime, degreeOfSuccess, body))
          {
            _.lastPickedFraction = thisBodyFraction;
            if (bodyType != null) { lastHitType = bodyType; }
          }
        }
      }
      else
      {
        var pickedBody = Submarine.PickBody(rayStart, rayEnd,
            ignoredBodies, collisionCategories,
            ignoreSensors: false,
            customPredicate: (Fixture f) =>
            {
              if (f.Body?.UserData is Gap) { return false; }
              if (TriggerComponent.IsTriggerComponentSensor(f)) { return false; }
              if (f.IsSensor || f.CollisionCategories == Physics.CollisionRepairableWall)
              {
                if (_.RepairThroughHoles && f.Body?.UserData is Structure) { return false; }
                if (f.Body?.UserData is PhysicsBody) { return false; }
              }
              if (f.Body?.UserData as string == "ruinroom") { return false; }
              if (f.Body?.UserData is VineTile && !(_.FireDamage > 0)) { return false; }
              if (_.item.StaticFixtures.Contains(f)) { return false; }

              if ((f.Body?.UserData as Item ?? TriggerComponent.GetTriggerComponentItem(f)) is Item targetItem)
              {
                if (!_.HitItems) { return false; }
                if (_.HitBrokenDoors)
                {
                  if (targetItem.GetComponent<Door>() == null && targetItem.Condition <= 0) { return false; }
                }
                else
                {
                  if (targetItem.Condition <= 0) { return false; }
                }
              }
              return f.Body?.UserData != null;
            },
            allowInsideFixture: true);
        _.pickedPosition = Submarine.LastPickedPosition;
        if (Submarine.LastPickedFraction <= maxFraction)
        {
          _.FixBody(user, _.pickedPosition, deltaTime, degreeOfSuccess, pickedBody);
        }
        _.lastPickedFraction = Submarine.LastPickedFraction;
      }

      if (_.ExtinguishAmount > 0.0f && _.item.CurrentHull != null)
      {
        _.fireSourcesInRange.Clear();
        //step along the ray in 10% intervals, collecting all fire sources in the range
        for (float x = 0.0f; x <= _.lastPickedFraction; x += 0.1f)
        {
          Vector2 displayPos = ConvertUnits.ToDisplayUnits(rayStart + (rayEnd - rayStart) * x);
          if (_.item.CurrentHull.Submarine != null) { displayPos += _.item.CurrentHull.Submarine.Position; }

          Hull hull = Hull.FindHull(displayPos, _.item.CurrentHull);
          if (hull == null) continue;
          foreach (FireSource fs in hull.FireSources)
          {
            if (fs.IsInDamageRange(displayPos, 100.0f) && !_.fireSourcesInRange.Contains(fs))
            {
              _.fireSourcesInRange.Add(fs);
            }
          }
          foreach (FireSource fs in hull.FakeFireSources)
          {
            if (fs.IsInDamageRange(displayPos, 100.0f) && !_.fireSourcesInRange.Contains(fs))
            {
              _.fireSourcesInRange.Add(fs);
            }
          }
        }

        foreach (FireSource fs in _.fireSourcesInRange)
        {
          fs.Extinguish(deltaTime, _.ExtinguishAmount);
#if SERVER
          if (!(fs is DummyFireSource))
          {
            GameMain.Server.KarmaManager.OnExtinguishingFire(user, deltaTime);
          }
#endif
        }
      }

      if (_.WaterAmount > 0.0f
          && (_.UsableIn != RepairTool.UseEnvironment.Air || !_.item.InWater)) // if the watering tool itself is in water, respect the UsableIn definition
      {
        _.ApplySprayToPlanters(rayStart, collisionCategories, watering: true, fertilizing: false, deltaTime, user);
      }

      if (_.FertilizerAmount > 0.0f)
      {
        _.ApplySprayToPlanters(rayStart, collisionCategories, watering: false, fertilizing: true, deltaTime, user);
      }

      if (GameMain.NetworkMember == null || GameMain.NetworkMember.IsServer)
      {
        if (Rand.Range(0.0f, 1.0f) < _.FireProbability * deltaTime && _.item.CurrentHull != null)
        {
          Vector2 displayPos = ConvertUnits.ToDisplayUnits(rayStart + (rayEnd - rayStart) * _.lastPickedFraction * 0.9f);
          if (_.item.CurrentHull.Submarine != null) { displayPos += _.item.CurrentHull.Submarine.Position; }
          new FireSource(displayPos, sourceCharacter: user);
        }
      }

      return false;
    }

    public static bool RepairTool_FixBody_Replace(RepairTool __instance, ref bool __result, Character user, Vector2 hitPosition, float deltaTime, float degreeOfSuccess, Body targetBody)
    {
      RepairTool _ = __instance;

      if (targetBody?.UserData == null) { __result = false; return false; }

      float prevItemCondition = 0.0f;
      float prevDoorStuck = 0.0f;

      if (targetBody.UserData is Structure targetStructure)
      {
        if (targetStructure.IsPlatform) { __result = false; return false; }
        int sectionIndex = targetStructure.FindSectionIndex(ConvertUnits.ToDisplayUnits(_.pickedPosition));
        if (sectionIndex < 0) { __result = false; return false; }

        if (!_.fixableEntities.Contains("structure") && !_.fixableEntities.Contains(targetStructure.Prefab.Identifier)) { __result = true; return false; }
        if (_.nonFixableEntities.Contains(targetStructure.Prefab.Identifier) || _.nonFixableEntities.Any(t => targetStructure.Tags.Contains(t))) { __result = false; return false; }

        _.ApplyStatusEffectsOnTarget(user, deltaTime, ActionType.OnUse, structure: targetStructure);
        _.ApplyStatusEffectsOnTarget(user, deltaTime, ActionType.OnSuccess, structure: targetStructure);
#if CLIENT
      _.FixStructureProjSpecific(user, deltaTime, targetStructure, sectionIndex);
#endif



        float structureFixAmount = _.StructureFixAmount * (_.turret?.GetActiveTurretAmmo()?.StructureFixAmountMultiplier ?? 1.0f);
        if (user != null)
        {
          if (structureFixAmount >= 0f)
          {
            structureFixAmount *= 1 + user.GetStatValue(StatTypes.RepairToolStructureRepairMultiplier);
            structureFixAmount *= 1 + _.item.GetQualityModifier(Quality.StatType.RepairToolStructureRepairMultiplier);
          }
          else
          {
            structureFixAmount *= 1 + user.GetStatValue(StatTypes.RepairToolStructureDamageMultiplier);
            structureFixAmount *= 1 + _.item.GetQualityModifier(Quality.StatType.RepairToolStructureDamageMultiplier);
          }
        }

        var didLeak = targetStructure.SectionIsLeakingFromOutside(sectionIndex);

        targetStructure.AddDamage(sectionIndex, -structureFixAmount * degreeOfSuccess, user);

        if (didLeak && !targetStructure.SectionIsLeakingFromOutside(sectionIndex))
        {
          user.CheckTalents(AbilityEffectType.OnRepairedOutsideLeak);
        }

        //if the next section is small enough, apply the effect to it as well
        //(to make it easier to fix a small "left-over" section)
        for (int i = -1; i < 2; i += 2)
        {
          int nextSectionLength = targetStructure.SectionLength(sectionIndex + i);
          if ((sectionIndex == 1 && i == -1) ||
              (sectionIndex == targetStructure.SectionCount - 2 && i == 1) ||
              (nextSectionLength > 0 && nextSectionLength < Structure.WallSectionSize * 0.3f))
          {
            //targetStructure.HighLightSection(sectionIndex + i);
            targetStructure.AddDamage(sectionIndex + i, -structureFixAmount * degreeOfSuccess);
          }
        }
        __result = true; return false;
      }
      else if (targetBody.UserData is Voronoi2.VoronoiCell cell && cell.IsDestructible)
      {
        if (Level.Loaded?.ExtraWalls.Find(w => w.Body == cell.Body) is DestructibleLevelWall levelWall)
        {
          levelWall.AddDamage(-_.LevelWallFixAmount * deltaTime, ConvertUnits.ToDisplayUnits(hitPosition));
        }
        __result = true; return false;
      }
      else if (targetBody.UserData is LevelObject levelObject && levelObject.Prefab.TakeLevelWallDamage)
      {
        levelObject.AddDamage(-_.LevelWallFixAmount, deltaTime, _.item);
        __result = true; return false;
      }
      else if (targetBody.UserData is Character targetCharacter)
      {
        if (targetCharacter.Removed) { __result = false; return false; }
        targetCharacter.LastDamageSource = _.item;
        Limb closestLimb = null;
        float closestDist = float.MaxValue;
        foreach (Limb limb in targetCharacter.AnimController.Limbs)
        {
          if (limb.Removed || limb.IgnoreCollisions || limb.Hidden || limb.IsSevered) { continue; }
          float dist = Vector2.DistanceSquared(_.item.SimPosition, limb.SimPosition);
          if (dist < closestDist)
          {
            closestLimb = limb;
            closestDist = dist;
          }
        }

        if (closestLimb != null && !MathUtils.NearlyEqual(_.TargetForce, 0.0f))
        {
          Vector2 dir = closestLimb.WorldPosition - _.item.WorldPosition;
          dir = dir.LengthSquared() < 0.0001f ? Vector2.UnitY : Vector2.Normalize(dir);
          closestLimb.body.ApplyForce(dir * _.TargetForce, maxVelocity: 10.0f);
        }

        _.ApplyStatusEffectsOnTarget(user, deltaTime, ActionType.OnUse, character: targetCharacter, limb: closestLimb);
        _.ApplyStatusEffectsOnTarget(user, deltaTime, ActionType.OnSuccess, character: targetCharacter, limb: closestLimb);
#if CLIENT
        _.FixCharacterProjSpecific(user, deltaTime, targetCharacter);
#endif
        __result = true; return false;
      }
      else if (targetBody.UserData is Limb targetLimb)
      {
        if (targetLimb.character == null || targetLimb.character.Removed) { __result = false; return false; }

        if (!MathUtils.NearlyEqual(_.TargetForce, 0.0f))
        {
          Vector2 dir = targetLimb.WorldPosition - _.item.WorldPosition;
          dir = dir.LengthSquared() < 0.0001f ? Vector2.UnitY : Vector2.Normalize(dir);
          targetLimb.body.ApplyForce(dir * _.TargetForce, maxVelocity: 10.0f);
        }

        targetLimb.character.LastDamageSource = _.item;
        _.ApplyStatusEffectsOnTarget(user, deltaTime, ActionType.OnUse, character: targetLimb.character, limb: targetLimb);
        _.ApplyStatusEffectsOnTarget(user, deltaTime, ActionType.OnSuccess, character: targetLimb.character, limb: targetLimb);
#if CLIENT
        _.FixCharacterProjSpecific(user, deltaTime, targetLimb.character);
#endif
        __result = true; return false;
      }
      else if (targetBody.UserData is Barotrauma.Item or Holdable or TriggerComponent)
      {
        //sensor triggers are filtered out when picking the bodies, so any trigger here is a hitbox of the item
        Item targetItem = targetBody.UserData switch
        {
          Holdable holdable => holdable.Item,
          TriggerComponent trigger => trigger.Item,
          _ => (Item)targetBody.UserData
        };
        if (!_.HitItems || !targetItem.IsInteractable(user)) { __result = false; return false; }

        prevDoorStuck = targetItem.GetComponent<Door>()?.Stuck ?? 0.0f;
        prevItemCondition = targetItem.Condition;

        var levelResource = targetItem.GetComponent<LevelResource>();
        if (levelResource != null && levelResource.Attached &&
            levelResource.RequiredItems.Any() &&
            (SelfMatchesRequiredItems(levelResource) || levelResource.HasRequiredItems(user, addMessage: false)))
        {
          //user can be null if the tool isn't operated by a character (e.g. turret-mounted cutters)
          float addedDetachTime = deltaTime *
              _.DeattachSpeed *
              (1f + (user?.GetStatValue(StatTypes.RepairToolDeattachTimeMultiplier) ?? 0f)) *
              (1f + _.item.GetQualityModifier(Quality.StatType.RepairToolDeattachTimeMultiplier));
          levelResource.DeattachTimer += addedDetachTime;
#if CLIENT
                    if (targetItem.Prefab.ShowHealthBar && Character.Controlled != null &&
                        (user == Character.Controlled || Character.Controlled.CanSeeTarget(_.item)))
                    {
                        Character.Controlled.UpdateHUDProgressBar(
                            _,
                            targetItem.WorldPosition,
                            levelResource.DeattachTimer / levelResource.DeattachDuration,
                            GUIStyle.Red, GUIStyle.Green, "progressbar.deattaching");
                    }
#endif
#if CLIENT
          _.FixItemProjSpecific(user, deltaTime, targetItem, showProgressBar: false);
#endif

          __result = true; return false;
        }

        //does this item itself match the requirements of the levelresource
        bool SelfMatchesRequiredItems(LevelResource levelResource)
        {
          if (!levelResource.RequiredItems.TryGetValue(RelatedItem.RelationType.Equipped, out List<RelatedItem> requiredItems)) { return false; }
          return requiredItems.Any(ri => ri.MatchesItem(_.item));
        }

        if (targetItem.Prefab.DamagedByRepairTools)
        {
          if (_.HitBrokenDoors)
          {
            if (targetItem.GetComponent<Door>() == null && targetItem.Condition <= 0) { __result = false; return false; }
          }
          else
          {
            if (targetItem.Condition <= 0) { __result = false; return false; }
          }

          targetItem.IsHighlighted = true;

          _.ApplyStatusEffectsOnTarget(user, deltaTime, ActionType.OnUse, targetItem);
          _.ApplyStatusEffectsOnTarget(user, deltaTime, ActionType.OnSuccess, targetItem);

          if (targetItem.body != null && !MathUtils.NearlyEqual(_.TargetForce, 0.0f))
          {
            Vector2 dir = targetItem.WorldPosition - _.item.WorldPosition;
            dir = dir.LengthSquared() < 0.0001f ? Vector2.UnitY : Vector2.Normalize(dir);
            targetItem.body.ApplyForce(dir * _.TargetForce, maxVelocity: 10.0f);
          }

#if CLIENT
          _.FixItemProjSpecific(user, deltaTime, targetItem, showProgressBar: false);
          _.FixItemProjSpecific(user, deltaTime, targetItem, showProgressBar: true);
#endif
        }

        float currentDoorStuck = targetItem.GetComponent<Door>()?.Stuck ?? 0.0f;

        targetItem.Components
            .OfType<IRepairToolDamageable>()
            .ForEach(c => c.OnDamageRepairTool(_, user, hitPosition,
            //react to welding doors as if it was damage, since it's also a harmful action
            damage: (prevItemCondition - targetItem.Condition) + (currentDoorStuck - prevDoorStuck),
            deltaTime, degreeOfSuccess, targetBody));

        __result = targetItem.Prefab.DamagedByRepairTools; return false;
      }
      else if (targetBody.UserData is BallastFloraBranch branch)
      {
        if (branch.ParentBallastFlora is { } ballastFlora)
        {
          ballastFlora.DamageBranch(branch, _.FireDamage * deltaTime, BallastFloraBehavior.AttackType.Fire, user);
        }
      }

      __result = false; return false;
    }

  }
}