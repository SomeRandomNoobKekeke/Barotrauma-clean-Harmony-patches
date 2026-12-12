using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

using Barotrauma;
using HarmonyLib;
using Microsoft.Xna.Framework;


using Barotrauma.Items.Components;
using Barotrauma.Networking;
using FarseerPhysics;
using FarseerPhysics.Dynamics;
using FarseerPhysics.Dynamics.Contacts;
using Microsoft.Xna.Framework;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Barotrauma.Extensions;
using Barotrauma.MapCreatures.Behavior;
using MoonSharp.Interpreter;
using System.Collections.Immutable;
using Barotrauma.Abilities;

#if CLIENT
using Microsoft.Xna.Framework.Graphics;
#endif


namespace CleanPatches
{
  public partial class Mod : IAssemblyPlugin
  {
    [ThisIsHowToPatchIt]
    public static void PatchSharedItem()
    {
      harmony.Patch(
        original: typeof(Item).GetMethod("Update", AccessTools.all),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("Item_Update_Replace"))
      );

      harmony.Patch(
        original: typeof(Item).GetMethod("Use", AccessTools.all),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("Item_Use_Replace"))
      );

      harmony.Patch(
        original: typeof(Item).GetMethod("SendSignal", AccessTools.all, new Type[]{
          typeof(Signal),
          typeof(Connection),
        }),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("Item_SendSignal_Replace"))
      );
    }

    public static bool Item_Update_Replace(float deltaTime, Camera cam, Item __instance)
    {
      Item _ = __instance;

      if (!_.IsActive || _.IsDisabled || _.IsInRemoveQueue) { return false; }

      if (_.impactQueue != null)
      {
        while (_.impactQueue.TryDequeue(out float impact))
        {
          _.ReceiveImpact(impact);
        }
      }
      if (_.isDroppedStackOwner && _.body != null)
      {
        foreach (var item in _.droppedStack)
        {
          if (item != _)
          {
            item.body.Enabled = false;
            item.body.SetTransformIgnoreContacts(_.SimPosition, _.body.Rotation);
          }
        }
      }

      if (_.aiTarget != null && _.aiTarget.NeedsUpdate)
      {
        _.aiTarget.Update(deltaTime);
      }

      _.ApplyStatusEffects(ActionType.Always, deltaTime, character: (_.parentInventory as CharacterInventory)?.Owner as Character);
      _.ApplyStatusEffects(_.parentInventory == null ? ActionType.OnNotContained : ActionType.OnContained, deltaTime, character: (_.parentInventory as CharacterInventory)?.Owner as Character);

      for (int i = 0; i < _.updateableComponents.Count; i++)
      {
        ItemComponent ic = _.updateableComponents[i];

        bool isParentInActive = ic.InheritParentIsActive && ic.Parent is { IsActive: false };

        if (ic.IsActiveConditionals != null && !isParentInActive)
        {
          if (ic.IsActiveConditionalComparison == PropertyConditional.LogicalOperatorType.And)
          {
            bool shouldBeActive = true;
            foreach (var conditional in ic.IsActiveConditionals)
            {
              if (!_.ConditionalMatches(conditional))
              {
                shouldBeActive = false;
                break;
              }
            }
            ic.IsActive = shouldBeActive;
          }
          else
          {
            bool shouldBeActive = false;
            foreach (var conditional in ic.IsActiveConditionals)
            {
              if (_.ConditionalMatches(conditional))
              {
                shouldBeActive = true;
                break;
              }
            }
            ic.IsActive = shouldBeActive;
          }
        }
#if CLIENT
                if (ic.HasSounds)
                {
                    ic.PlaySound(ActionType.Always);
                    ic.UpdateSounds();
                    if (!ic.WasUsed) { ic.StopSounds(ActionType.OnUse); }
                    if (!ic.WasSecondaryUsed) { ic.StopSounds(ActionType.OnSecondaryUse); }
                }
#endif
        ic.WasUsed = false;
        ic.WasSecondaryUsed = false;

        if (ic.IsActive || ic.UpdateWhenInactive)
        {
          if (!ic.UpdateWhenBroken && _.condition <= 0.0f)
          {
            ic.UpdateBroken(deltaTime, cam);
          }
          else
          {
            ic.Update(deltaTime, cam);
#if CLIENT
                        if (ic.IsActive)
                        {
                            if (ic.IsActiveTimer > 0.02f)
                            {
                                ic.PlaySound(ActionType.OnActive);
                            }
                            ic.IsActiveTimer += deltaTime;
                        }
#endif
          }
        }
      }

      if (_.Removed) { return false; }

      bool needsWaterCheck = _.hasInWaterStatusEffects || _.hasNotInWaterStatusEffects;
      if (_.body != null && _.body.Enabled)
      {
        System.Diagnostics.Debug.Assert(_.body.FarseerBody.FixtureList != null);

        if (Math.Abs(_.body.LinearVelocity.X) > 0.01f || Math.Abs(_.body.LinearVelocity.Y) > 0.01f || _.transformDirty)
        {
          if (_.body.CollisionCategories != Category.None)
          {
            _.UpdateTransform();
          }
          if (_.CurrentHull == null && Level.Loaded != null && _.body.SimPosition.Y < ConvertUnits.ToSimUnits(Level.MaxEntityDepth))
          {
            Item.Spawner?.AddItemToRemoveQueue(_);
            return false;
          }
        }
        needsWaterCheck = true;
        _.UpdateNetPosition(deltaTime);
        if (_.inWater)
        {
          _.ApplyWaterForces();
          _.CurrentHull?.ApplyFlowForces(deltaTime, _);
        }
      }

      if (needsWaterCheck)
      {
        bool wasInWater = _.inWater;
        _.inWater = !_.inWaterProofContainer && _.IsInWater();
        if (_.inWater)
        {
          //the item has gone through the surface of the water
          if (!wasInWater && _.CurrentHull != null && _.body != null && _.body.LinearVelocity.Y < -1.0f)
          {
#if CLIENT
            _.Splash();
#endif
            if (_.GetComponent<Projectile>() is not { IsActive: true })
            {
              //slow the item down (not physically accurate, but looks good enough)
              _.body.LinearVelocity *= 0.2f;
            }
          }
        }
        if ((_.hasInWaterStatusEffects || _.hasNotInWaterStatusEffects) && _.condition > 0.0f)
        {
          _.ApplyStatusEffects(_.inWater ? ActionType.InWater : ActionType.NotInWater, deltaTime, character: _.GetRootInventoryOwner() as Character);
        }
        if (_.inWaterProofContainer && !_.hasNotInWaterStatusEffects)
        {
          needsWaterCheck = false;
        }
      }

      //recheck the containedEffectType here, as it may have been modified by e.g. some StatusEffect or an ItemComponent update
      if (!needsWaterCheck &&
          _.updateableComponents.Count == 0 &&
          (_.aiTarget == null || !_.aiTarget.NeedsUpdate) &&
          !_.HasStatusEffectsOfType(ActionType.Always) &&
          !_.HasStatusEffectsOfType(_.parentInventory == null ? ActionType.OnNotContained : ActionType.OnContained) &&
          (_.body == null || !_.body.Enabled))
      {
#if CLIENT
                _.positionBuffer.Clear();
#endif
        _.IsActive = false;
      }

      return false;
    }

    public static bool Item_Use_Replace(Item __instance, float deltaTime, Character user = null, Limb targetLimb = null, Entity useTarget = null, Character userForOnUsedEvent = null)
    {
      Item _ = __instance;

      if (_.RequireAimToUse && (user == null || !user.IsKeyDown(InputType.Aim)))
      {
        return false;
      }

      if (_.condition <= 0.0f && !_.AllowUseWhenBroken) { return false; }

      bool remove = false;

      foreach (ItemComponent ic in _.components)
      {
        if (!ic.AutoActivateOnUse) { continue; }
        if (_.UseItemComponent(ic, deltaTime, user, targetLimb, useTarget, userForOnUsedEvent))
        {
          if (ic.DeleteOnUse) { remove = true; }
        }
      }

      if (remove)
      {
        Item.Spawner.AddItemToRemoveQueue(_);
      }

      return false;
    }

    public static bool Item_SendSignal_Replace(Signal signal, Connection connection, Item __instance)
    {
      Item _ = __instance;

      _.LastSentSignalRecipients.Clear();
      if (_.connections == null || connection == null) { return false; }

      signal.stepsTaken++;

      //if the signal has been passed through this item multiple times already, interrupt it to prevent infinite loops
      if (signal.stepsTaken > 5 && signal.source != null)
      {
        int duplicateRecipients = 0;
        foreach (var recipient in signal.source.LastSentSignalRecipients)
        {
          if (recipient == connection)
          {
            duplicateRecipients++;
            if (duplicateRecipients > 2) { return false; }
          }
        }
      }

      //use a coroutine to prevent infinite loops by creating a one 
      //frame delay if the "signal chain" gets too long
      if (signal.stepsTaken > 10)
      {
        //if there's an equal signal waiting to be sent
        //to the same connection, don't add a new one
        signal.stepsTaken = 0;
        bool duplicateFound = false;
        foreach (var s in _.delayedSignals)
        {
          if (s.Connection == connection && s.Signal.source == signal.source && s.Signal.value == signal.value && s.Signal.sender == signal.sender)
          {
            duplicateFound = true;
            break;
          }
        }
        if (!duplicateFound)
        {
          _.delayedSignals.Add((signal, connection));
          CoroutineManager.StartCoroutine(_.DelaySignal(signal, connection));
        }
      }
      else
      {
        if (connection.Effects != null && signal.value != "0" && !string.IsNullOrEmpty(signal.value))
        {
          foreach (StatusEffect effect in connection.Effects)
          {
            if (_.condition <= 0.0f && effect.Type != ActionType.OnBroken) { continue; }
            _.ApplyStatusEffect(effect, ActionType.OnUse, (float)Timing.Step);
          }
        }
        signal.source ??= _;
        connection.SendSignal(signal);
      }

      return false;
    }


  }
}