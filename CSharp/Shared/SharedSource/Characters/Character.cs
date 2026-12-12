// #define CLIENT
// #define SERVER

using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

using Barotrauma;
using HarmonyLib;
using Microsoft.Xna.Framework;

using Barotrauma.Abilities;
using Barotrauma.Extensions;
using Barotrauma.IO;
using Barotrauma.Items.Components;
using Barotrauma.Networking;
using FarseerPhysics;
using FarseerPhysics.Dynamics;
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using System.Xml.Linq;
#if SERVER
using System.Text;
#endif


namespace CleanPatches
{
  public partial class Mod : IAssemblyPlugin
  {

    [ThisIsHowToPatchIt]
    public static void PatchSharedCharacter()
    {
      harmony.Patch(
        original: typeof(Character).GetMethod("ChangeTeam", AccessTools.all),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("Character_ChangeTeam_Replace"))
      );

      harmony.Patch(
        original: typeof(Character).GetMethod("UpdateTeam", AccessTools.all),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("Character_UpdateTeam_Replace"))
      );

      harmony.Patch(
        original: typeof(Character).GetMethod("UpdateAll", AccessTools.all),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("Character_UpdateAll_Replace"))
      );

      harmony.Patch(
        original: typeof(Character).GetMethod("Update", AccessTools.all),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("Character_Update_Replace"))
      );

      harmony.Patch(
        original: typeof(Character).GetMethod("Control", AccessTools.all),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("Character_Control_Replace"))
      );

      harmony.Patch(
        original: typeof(Character).GetMethod("CanInteractWith", AccessTools.all, new Type[]{
          typeof(Character),
          typeof(float),
          typeof(bool),
          typeof(bool),
        }),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("Character_CanInteractWith_Replace"))
      );

      harmony.Patch(
        original: typeof(Character).GetMethod("DamageLimb", AccessTools.all),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("Character_DamageLimb_Replace"))
      );

      harmony.Patch(
        original: typeof(Character).GetMethod("ApplyStatusEffects", AccessTools.all),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("Character_ApplyStatusEffects_Replace"))
      );

      harmony.Patch(
        original: typeof(Character).GetMethod("DoInteractionUpdate", AccessTools.all),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("Character_DoInteractionUpdate_Replace"))
      );

      harmony.Patch(
        original: typeof(Character).GetMethod("CanInteractWith", AccessTools.all, new Type[]{
          typeof(Item),
          typeof(float).MakeByRefType(),
          typeof(bool),
          typeof(bool),
        }),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("Character_CanInteractWith_Item_Replace"))
      );
    }

    public static bool Character_CanInteractWith_Item_Replace(Character __instance, ref bool __result, Item item, out float distanceToItem, bool checkLinked, bool allowHiddenItems = false)
    {
      Character _ = __instance;

      distanceToItem = -1.0f;

      bool hidden = item.IsHidden;
#if CLIENT
      if (Screen.Selected == GameMain.SubEditorScreen) { hidden = false; }
#endif
      Controller controller = item.GetComponent<Controller>();
      if (controller != null && _.IsAnySelectedItem(item) && controller.IsAttachedUser(_))
      {
        __result = true; return false;
      }

      if (!allowHiddenItems && hidden) { __result = false; return false; }
      if (!_.CanInteract || !item.IsInteractable(_, allowHiddenItems)) { __result = false; return false; }

      if (item.ParentInventory != null)
      {
        __result = _.CanAccessInventory(item.ParentInventory); return false;
      }

      Wire wire = item.GetComponent<Wire>();
      if (wire != null && item.GetComponent<ConnectionPanel>() == null)
      {
        //locked wires are never interactable
        if (wire.Locked) { __result = false; return false; }
        if (wire.HiddenInGame && Screen.Selected == GameMain.GameScreen) { __result = false; return false; }

        //wires are interactable if the character has selected an item the wire is connected to,
        //and it's disconnected from the other end
        if (wire.Connections[0]?.Item != null && _.SelectedItem == wire.Connections[0].Item)
        {
          __result = wire.Connections[1] == null; return false;
        }
        if (wire.Connections[1]?.Item != null && _.SelectedItem == wire.Connections[1].Item)
        {
          __result = wire.Connections[0] == null; return false;
        }
        if (_.SelectedItem?.GetComponent<ConnectionPanel>()?.DisconnectedWires.Contains(wire) ?? false)
        {
          __result = wire.Connections[0] == null && wire.Connections[1] == null; return false;
        }
      }

      if (checkLinked && item.DisplaySideBySideWhenLinked)
      {
        foreach (MapEntity linked in item.linkedTo)
        {
          if (linked is Item linkedItem &&
              //if the linked item is inside this container (a modder or sub builder doing smth really weird?)
              //don't check it here because it'd lead to an infinite loop
              linkedItem.ParentInventory?.Owner != item)
          {
            if (_.CanInteractWith(linkedItem, out float distToLinked, checkLinked: false))
            {
              distanceToItem = distToLinked;
              __result = true; return false;
            }
          }
        }
      }

      if (item.InteractDistance == 0.0f && !item.Prefab.Triggers.Any()) { __result = false; return false; }

      Pickable pickableComponent = item.GetComponent<Pickable>();
      if (pickableComponent != null && pickableComponent.Picker != _ && pickableComponent.Picker != null && !pickableComponent.Picker.IsDead) { __result = false; return false; }

      if (_.SelectedItem?.GetComponent<RemoteController>()?.TargetItem == item) { __result = true; return false; }
      //optimization: don't use HeldItems because it allocates memory and this method is executed very frequently
      var heldItem1 = _.Inventory?.GetItemInLimbSlot(InvSlotType.RightHand);
      if (heldItem1?.GetComponent<RemoteController>()?.TargetItem == item) { __result = true; return false; }
      var heldItem2 = _.Inventory?.GetItemInLimbSlot(InvSlotType.LeftHand);
      if (heldItem2?.GetComponent<RemoteController>()?.TargetItem == item) { __result = true; return false; }

      Vector2 characterDirection = Vector2.Transform(
          _.AnimController.RagdollParams.IsSpritesheetOrientationHorizontal ? -Vector2.UnitX : Vector2.UnitY, Matrix.CreateRotationZ(_.AnimController.Collider.Rotation));

      Vector2 upperBodyPosition = _.Position + (characterDirection * 20.0f);
      Vector2 lowerBodyPosition = _.Position - (characterDirection * 60.0f);

      if (_.Submarine != null)
      {
        upperBodyPosition += _.Submarine.Position;
        lowerBodyPosition += _.Submarine.Position;
      }

      bool insideTrigger = item.IsInsideTrigger(upperBodyPosition) || item.IsInsideTrigger(lowerBodyPosition);
      if (item.Prefab.Triggers.Length > 0 && !insideTrigger && item.Prefab.RequireBodyInsideTrigger) { __result = false; return false; }

      Rectangle itemDisplayRect = new Rectangle(item.InteractionRect.X, item.InteractionRect.Y - item.InteractionRect.Height, item.InteractionRect.Width, item.InteractionRect.Height);

      // Get the point along the line between lowerBodyPosition and upperBodyPosition which is closest to the center of itemDisplayRect
      Vector2 playerDistanceCheckPosition =
          lowerBodyPosition.Y < upperBodyPosition.Y ?
          Vector2.Clamp(itemDisplayRect.Center.ToVector2(), lowerBodyPosition, upperBodyPosition) :
          Vector2.Clamp(itemDisplayRect.Center.ToVector2(), upperBodyPosition, lowerBodyPosition);

      // If playerDistanceCheckPosition is inside the itemDisplayRect then we consider the character to within 0 distance of the item
      if (itemDisplayRect.Contains(playerDistanceCheckPosition))
      {
        distanceToItem = 0.0f;
      }
      else
      {
        // Here we get the point on the itemDisplayRect which is closest to playerDistanceCheckPosition
        Vector2 rectIntersectionPoint = new Vector2(
            MathHelper.Clamp(playerDistanceCheckPosition.X, itemDisplayRect.X, itemDisplayRect.Right),
            MathHelper.Clamp(playerDistanceCheckPosition.Y, itemDisplayRect.Y, itemDisplayRect.Bottom));
        distanceToItem = Vector2.Distance(rectIntersectionPoint, playerDistanceCheckPosition);
      }

      float interactDistance = item.InteractDistance;
      if ((_.SelectedSecondaryItem != null || item.IsSecondaryItem) && _.AnimController is HumanoidAnimController c)
      {
        // Use a distance slightly shorter than the arms length to keep the character in a comfortable pose
        float armLength = 0.75f * ConvertUnits.ToDisplayUnits(c.ArmLength);
        interactDistance = Math.Min(interactDistance, armLength);
      }
      if (distanceToItem > interactDistance && item.InteractDistance > 0.0f) { __result = false; return false; }

      Vector2 itemPosition = GetPosition(_.Submarine, item, item.SimPosition);

      if (_.SelectedSecondaryItem != null && !item.IsSecondaryItem)
      {
        //don't allow selecting another Controller if it'd try to turn the character in the opposite direction
        //(e.g. periscope that's facing the wrong way while sitting in a chair)
        if (controller != null && controller.Direction != 0 && controller.Direction != _.AnimController.Direction) { __result = false; return false; }

        //if a Controller that controls the character's pose is selected, 
        //don't allow selecting items that are behind the character's back
        if (_.SelectedSecondaryItem.GetComponent<Controller>() is { ControlCharacterPose: true } selectedController)
        {
          float threshold = ConvertUnits.ToSimUnits(Character.cursorFollowMargin);
          if (_.AnimController.Direction == Direction.Left && _.SimPosition.X + threshold < itemPosition.X) { __result = false; return false; }
          if (_.AnimController.Direction == Direction.Right && _.SimPosition.X - threshold > itemPosition.X) { __result = false; return false; }
        }
      }

      //note that the distance to item should be set to 0 above if the character is within the item's bounding box
      bool closeEnoughToIgnoreVisibilityCheck = distanceToItem <= 0.1f;
      if (!item.Prefab.InteractThroughWalls && Screen.Selected != GameMain.SubEditorScreen && !insideTrigger && !closeEnoughToIgnoreVisibilityCheck)
      {
        var body = Submarine.CheckVisibility(_.SimPosition, itemPosition, ignoreLevel: true);
        bool itemCenterVisible = CanInteractWithItemThroughBody(body, item);

        if (!itemCenterVisible && item.Prefab.RequireCursorInsideTrigger)
        {
          foreach (Rectangle trigger in item.Prefab.Triggers)
          {
            Rectangle transformTrigger = item.TransformTrigger(trigger, world: false);

            RectangleF simRect = new RectangleF(
                x: ConvertUnits.ToSimUnits(transformTrigger.X),
                y: ConvertUnits.ToSimUnits(transformTrigger.Y - transformTrigger.Height),
                width: ConvertUnits.ToSimUnits(transformTrigger.Width),
                height: ConvertUnits.ToSimUnits(transformTrigger.Height));

            simRect.Location = GetPosition(_.Submarine, item, simRect.Location);

            Vector2 closest = ToolBox.GetClosestPointOnRectangle(simRect, _.SimPosition);
            var triggerBody = Submarine.CheckVisibility(_.SimPosition, closest, ignoreLevel: true);

            if (CanInteractWithItemThroughBody(triggerBody, item)) { __result = true; return false; }
          }
        }
        else
        {
          __result = itemCenterVisible; return false;
        }
      }

      __result = true; return false;

      bool CanInteractWithItemThroughBody(Body body, Item item)
      {
        if (body is null) { return true; }

        var otherItem = body.UserData as Item ?? (body.UserData as ItemComponent)?.Item;

        if (otherItem == item ||
            (body.UserData as ItemComponent)?.Item == item ||
            Submarine.LastPickedFixture?.UserData as Item == item)
        {
          // The body belongs to the item that we are interacting with, allow
          return true;
        }

        if (otherItem?.GetComponent<Door>() is { IsOpen: true })
        {
          // Allow interacting through open doors (e.g. duct blocks' colliders stay active despite being open)
          return true;
        }

        if (otherItem?.GetComponent<SelectiveColliderComponent>() is SelectiveColliderComponent selectiveCollider &&
            !selectiveCollider.ShouldBlockCharacter(_))
        {
          // Allow interacting through selective colliders that allow this character to pass through
          return true;
        }

        return false;
      }

      static Vector2 GetPosition(Submarine submarine, Item item, Vector2 simPosition)
      {
        Vector2 position = simPosition;

        Vector2 itemSubPos = item.Submarine?.SimPosition ?? Vector2.Zero;
        Vector2 subPos = submarine?.SimPosition ?? Vector2.Zero;

        if (submarine == null && item.Submarine != null)
        {
          //character is outside, item inside
          position += itemSubPos;
        }
        else if (submarine != null && item.Submarine == null)
        {
          //character is inside, item outside
          position -= subPos;
        }
        else if (submarine != item.Submarine && submarine != null)
        {
          //character and the item are inside different subs
          position += itemSubPos;
          position -= subPos;
        }

        return position;
      }
    }





    public static bool Character_DoInteractionUpdate_Replace(Character __instance, float deltaTime, Vector2 mouseSimPos)
    {
      Character _ = __instance;

      if (_.IsAIControlled) { return false; }

      if (_.DisableInteract)
      {
        _.DisableInteract = false;
        return false;
      }

      if (!_.CanInteract)
      {
        if (!_.IsAttachedToController())
        {
          _.SelectedItem = null;
        }
        _.SelectedSecondaryItem = null;
        _.focusedItem = null;
        if (!_.AllowInput)
        {
          _.FocusedCharacter = null;
          if (_.SelectedCharacter != null) { _.DeselectCharacter(); }
          return false;
        }
      }

#if CLIENT
      if (_.IsLocalPlayer)
      {
        if (!Character.IsMouseOnUI && (_.ViewTarget == null || _.ViewTarget == _) && !_.DisableFocusingOnEntities)
        {
          if (_.findFocusedTimer <= 0.0f || Screen.Selected == GameMain.SubEditorScreen)
          {
            if (!PlayerInput.PrimaryMouseButtonHeld() || Barotrauma.Inventory.DraggingItemToWorld)
            {
              //don't allow focusing on anyone when the health window is open (avoids accidentally selecting someone when closing the window)
              if (CharacterHealth.OpenHealthWindow != null)
              {
                _.FocusedCharacter = null;
              }
              else
              {
                _.FocusedCharacter = _.CanInteract || _.CanEat ? _.FindCharacterAtPosition(mouseSimPos) : null;
                if (_.FocusedCharacter != null && !_.CanSeeTarget(_.FocusedCharacter)) { _.FocusedCharacter = null; }
              }
              float aimAssist = GameSettings.CurrentConfig.AimAssistAmount * (_.AnimController.InWater ? 1.5f : 1.0f);
              if (_.HeldItems.Any(it => it?.GetComponent<Wire>()?.IsActive ?? false))
              {
                //disable aim assist when rewiring to make it harder to accidentally select items when adding wire nodes
                aimAssist = 0.0f;
              }

              _.UpdateInteractablesInRange();

              if (!_.ShowInteractionLabels) // show labels handles setting the focused item in CharacterHUD, so we can click on them boxes
              {
                _.focusedItem = _.CanInteract ? _.FindClosestItem(_.interactablesInRange, mouseSimPos, aimAssist) : null;
              }

              if (_.focusedItem != null)
              {
                //pets' "play" interaction can interfere with interacting with items, so let's remove focus from the pet if the cursor is closer to a highlighted item
                bool characterHasSpecialInteraction =
                    _.FocusedCharacter != null &&
                    (_.FocusedCharacter.IsPet || _.FocusedCharacter.CampaignInteractionType != CampaignMode.InteractionType.None);

                if (_.focusedItem.CampaignInteractionType != CampaignMode.InteractionType.None ||
                    characterHasSpecialInteraction && Vector2.DistanceSquared(_.focusedItem.SimPosition, mouseSimPos) < Vector2.DistanceSquared(_.FocusedCharacter.SimPosition, mouseSimPos))
                {
                  _.FocusedCharacter = null;
                }
              }
              _.findFocusedTimer = 0.05f;
            }
            else
            {
              if (_.focusedItem != null && !_.CanInteractWith(_.focusedItem)) { _.focusedItem = null; }
              if (_.FocusedCharacter != null && !_.CanInteractWith(_.FocusedCharacter)) { _.FocusedCharacter = null; }
            }
          }
        }
        else
        {
          _.FocusedCharacter = null;
          _.focusedItem = null;
        }
        _.findFocusedTimer -= deltaTime;
        _.DisableFocusingOnEntities = false;
      }
#endif
      var head = _.AnimController.GetLimb(LimbType.Head);
      bool headInWater = head == null ?
          _.AnimController.InWater :
          head.InWater;
      //climb ladders automatically when pressing up/down inside their trigger area
      Ladder currentLadder = _.SelectedSecondaryItem?.GetComponent<Ladder>();
      if ((_.SelectedSecondaryItem == null || currentLadder != null) &&
          !headInWater && Screen.Selected != GameMain.SubEditorScreen)
      {
        bool climbInput = _.IsKeyDown(InputType.Up) || _.IsKeyDown(InputType.Down);
        bool isControlled = Character.Controlled == _;

        Ladder nearbyLadder = null;
        if (isControlled || climbInput)
        {
          float minDist = float.PositiveInfinity;
          foreach (Ladder ladder in Ladder.List)
          {
            if (ladder == currentLadder)
            {
              continue;
            }
            else if (currentLadder != null)
            {
              //only switch from ladder to another if the ladders are above the current ladders and pressing up, or vice versa
              if (ladder.Item.WorldPosition.Y > currentLadder.Item.WorldPosition.Y != _.IsKeyDown(InputType.Up))
              {
                continue;
              }
            }

            if (_.CanInteractWith(ladder.Item, out float dist, checkLinked: false) && dist < minDist)
            {
              minDist = dist;
              nearbyLadder = ladder;
              if (isControlled)
              {
                ladder.Item.IsHighlighted = true;
              }
              break;
            }
          }
        }

        if (nearbyLadder != null && climbInput)
        {
          if (nearbyLadder.Select(_))
          {
            _.SelectedSecondaryItem = nearbyLadder.Item;
          }
        }
      }

      bool selectInputSameAsDeselect = false;
#if CLIENT
      selectInputSameAsDeselect = GameSettings.CurrentConfig.KeyMap.Bindings[InputType.Select] == GameSettings.CurrentConfig.KeyMap.Bindings[InputType.Deselect];
#endif

      if (_.SelectedCharacter != null && (_.IsKeyHit(InputType.Grab) || _.IsKeyHit(InputType.Health))) //Let people use ladders and buttons and stuff when dragging chars
      {
        _.DeselectCharacter();
      }
      else if (_.FocusedCharacter != null && _.IsKeyHit(InputType.Grab) && _.FocusedCharacter.CanBeDraggedBy(_) && (_.CanInteract || _.FocusedCharacter.IsDead && _.CanEat))
      {
        _.SelectCharacter(_.FocusedCharacter);
      }
      else if (_.FocusedCharacter is { IsIncapacitated: false } && _.IsKeyHit(InputType.Use) && _.FocusedCharacter.IsPet && _.CanInteract)
      {
        (_.FocusedCharacter.AIController as EnemyAIController).PetBehavior.Play(_);
      }
      else if (_.FocusedCharacter != null && _.IsKeyHit(InputType.Health) && _.FocusedCharacter.CanBeHealedBy(_))
      {
        if (_.FocusedCharacter == _.SelectedCharacter)
        {
          _.DeselectCharacter();
#if CLIENT
          if (Character.Controlled == _)
          {
            CharacterHealth.OpenHealthWindow = null;
          }
#endif
        }
        else
        {
          _.SelectCharacter(_.FocusedCharacter);
#if CLIENT
          if (Character.Controlled == _)
          {
            HealingCooldown.PutOnCooldown();
            CharacterHealth.OpenHealthWindow = _.FocusedCharacter.CharacterHealth;
          }
#elif SERVER
          if (GameMain.Server?.ConnectedClients is { } clients)
          {
            foreach (Client c in clients)
            {
              if (c.Character != _) { continue; }

              HealingCooldown.SetCooldown(c);
              break;
            }
          }
#endif
        }
      }
      else if (_.FocusedCharacter != null && _.IsKeyHit(InputType.Use) && _.FocusedCharacter.onCustomInteract != null && _.FocusedCharacter.AllowCustomInteract)
      {
        _.FocusedCharacter.onCustomInteract(_.FocusedCharacter, _);
      }
      else if (_.IsKeyHit(InputType.Deselect) && _.SelectedItem != null &&
          (_.focusedItem == null || _.focusedItem == _.SelectedItem || !selectInputSameAsDeselect))
      {
        _.SelectedItem = null;
#if CLIENT
        CharacterHealth.OpenHealthWindow = null;
#endif
      }
      else if (_.IsKeyHit(InputType.Deselect) && _.SelectedSecondaryItem != null && _.SelectedSecondaryItem.GetComponent<Ladder>() == null &&
          (_.focusedItem == null || _.focusedItem == _.SelectedSecondaryItem || !selectInputSameAsDeselect))
      {
        _.ReleaseSecondaryItem();
#if CLIENT
        CharacterHealth.OpenHealthWindow = null;
#endif
      }
      else if (_.IsKeyHit(InputType.Health) && _.SelectedItem != null)
      {
        _.SelectedItem = null;
      }
      else if (_.focusedItem != null)
      {
#if CLIENT
        if (CharacterInventory.DraggingItemToWorld) { return false; }
        if (selectInputSameAsDeselect)
        {
          _.keys[(int)InputType.Deselect].Reset();
        }
#endif
        bool canInteract = _.focusedItem.TryInteract(_);
#if CLIENT
        if (Character.Controlled == _)
        {
          _.focusedItem.IsHighlighted = true;
          if (canInteract)
          {
            CharacterHealth.OpenHealthWindow = null;
          }
        }
#endif
      }

      return false;
    }

    public static bool Character_ApplyStatusEffects_Replace(Character __instance, ActionType actionType, float deltaTime, Limb targetLimb = null, ISerializableEntity useTarget = null)
    {
      Character _ = __instance;

      if (actionType == ActionType.OnEating)
      {
        float eatingRegen = _.Params.Health.HealthRegenerationWhenEating;
        if (eatingRegen > 0)
        {
          _.CharacterHealth.ReduceAfflictionOnAllLimbs(AfflictionPrefab.DamageType, eatingRegen * deltaTime);
        }
      }
      if (_.statusEffects.TryGetValue(actionType, out var statusEffectList))
      {
        foreach (StatusEffect statusEffect in statusEffectList)
        {
          bool targetsNearbyEntities =
              statusEffect.HasTargetType(StatusEffect.TargetType.NearbyItems) ||
              statusEffect.HasTargetType(StatusEffect.TargetType.NearbyCharacters);
          if (statusEffect.Type == ActionType.OnDamaged)
          {
            if (!statusEffect.HasRequiredAfflictions(_.LastDamage)) { continue; }
            if (statusEffect.OnlyWhenDamagedByPlayer)
            {
              if (_.LastAttacker == null || !_.LastAttacker.IsPlayer)
              {
                continue;
              }
            }
          }
          if (targetsNearbyEntities)
          {
            _.targets.Clear();
            statusEffect.AddNearbyTargets(_.WorldPosition, _.targets);
            if (_.targets.Any())
            {
              if (statusEffect.HasTargetType(StatusEffect.TargetType.This) || statusEffect.HasTargetType(StatusEffect.TargetType.Character))
              {
                _.targets.Add(_);
              }
            }
            statusEffect.Apply(actionType, deltaTime, _, _.targets);
          }
          else if (targetLimb != null && statusEffect.HasTargetType(StatusEffect.TargetType.Limb))
          {
            ApplyToLimb(actionType, deltaTime, statusEffect, _, targetLimb);
          }
          else if (statusEffect.targetLimbs != null)
          {
            foreach (var limbType in statusEffect.targetLimbs)
            {
              if (statusEffect.HasTargetType(StatusEffect.TargetType.AllLimbs))
              {
                // Target all matching limbs
                foreach (var limb in _.AnimController.Limbs)
                {
                  if (limb.IsSevered) { continue; }
                  if (limb.type == limbType)
                  {
                    ApplyToLimb(actionType, deltaTime, statusEffect, _, limb);
                  }
                }
              }
              else if (statusEffect.HasTargetType(StatusEffect.TargetType.Limb))
              {
                // Target just the first matching limb
                Limb limb = _.AnimController.GetLimb(limbType);
                if (limb != null)
                {
                  ApplyToLimb(actionType, deltaTime, statusEffect, _, limb);
                }
              }
              else if (statusEffect.HasTargetType(StatusEffect.TargetType.LastLimb))
              {
                // Target just the last matching limb
                Limb limb = _.AnimController.Limbs.LastOrDefault(l => l.type == limbType && !l.IsSevered && !l.Hidden);
                if (limb != null)
                {
                  ApplyToLimb(actionType, deltaTime, statusEffect, _, limb);
                }
              }
            }
          }
          else if (statusEffect.HasTargetType(StatusEffect.TargetType.AllLimbs))
          {
            // Target all limbs
            foreach (var limb in _.AnimController.Limbs)
            {
              if (limb.IsSevered) { continue; }
              ApplyToLimb(actionType, deltaTime, statusEffect, character: _, limb);
            }
          }
          //targeting self is already handled earlier in the method if we're also targeting nearby entities (passing self + the nearby entities to the Apply method in one go)
          if ((statusEffect.HasTargetType(StatusEffect.TargetType.This) || statusEffect.HasTargetType(StatusEffect.TargetType.Character)) && !targetsNearbyEntities)
          {
            statusEffect.Apply(actionType, deltaTime, _, _);
          }
          if (statusEffect.HasTargetType(StatusEffect.TargetType.Hull) && _.CurrentHull != null)
          {
            statusEffect.Apply(actionType, deltaTime, _, _.CurrentHull);
          }
          if (statusEffect.HasTargetType(StatusEffect.TargetType.UseTarget) && useTarget != null)
          {
            statusEffect.Apply(actionType, deltaTime, _, target: useTarget);
          }
          if (statusEffect.HasTargetType(StatusEffect.TargetType.Contained) && _.Inventory != null)
          {
            foreach (var item in _.Inventory.AllItemsMod)
            {
              statusEffect.Apply(actionType, deltaTime, _, item.AllPropertyObjects);
            }
          }
        }
        if (actionType != ActionType.OnDamaged && actionType != ActionType.OnSevered)
        {
          // OnDamaged is called only for the limb that is hit.
          foreach (Limb limb in _.AnimController.Limbs)
          {
            limb.ApplyStatusEffects(actionType, deltaTime);
          }
        }
      }
      //OnActive effects are handled by the afflictions themselves
      if (actionType != ActionType.OnActive)
      {
        _.CharacterHealth.ApplyAfflictionStatusEffects(actionType);
      }

      static void ApplyToLimb(ActionType actionType, float deltaTime, StatusEffect statusEffect, Character character, Limb limb)
      {
        statusEffect.sourceBody = limb.body;
        statusEffect.Apply(actionType, deltaTime, entity: character, target: limb);
      }

      return false;
    }








    public static bool Character_DamageLimb_Replace(Character __instance, ref AttackResult __result, Vector2 worldPosition, Limb hitLimb, IEnumerable<Affliction> afflictions, float stun, bool playSound, Vector2 attackImpulse, Character attacker = null, float damageMultiplier = 1, bool allowStacking = true, float penetration = 0f, bool shouldImplode = false, bool ignoreDamageOverlay = false, bool recalculateVitality = true)
    {
      Character _ = __instance;


      if (_.Removed) { __result = new AttackResult(); return false; }


      _.SetStun(stun);

      if (attacker != null && attacker != _ &&
          attacker.IsOnPlayerTeam &&
          GameMain.NetworkMember != null &&
          !GameMain.NetworkMember.ServerSettings.AllowFriendlyFire)
      {
        if (attacker.TeamID == _.TeamID)
        {
          if (afflictions.None(a => a.Prefab.IsBuff)) { __result = new AttackResult(); return false; }
        }
      }

      Vector2 dir = hitLimb.WorldPosition - worldPosition;
      if (attackImpulse.LengthSquared() > 0.0f)
      {
        Vector2 diff = dir;
        if (diff == Vector2.Zero) { diff = Rand.Vector(1.0f); }
        Vector2 hitPos = hitLimb.SimPosition + ConvertUnits.ToSimUnits(diff);
        hitLimb.body?.ApplyLinearImpulse(attackImpulse, hitPos, maxVelocity: NetConfig.MaxPhysicsBodyVelocity * 0.5f);
        var mainLimb = hitLimb.character.AnimController.MainLimb;
        if (hitLimb != mainLimb)
        {
          // Always add force to mainlimb
          mainLimb.body?.ApplyLinearImpulse(attackImpulse, hitPos, maxVelocity: NetConfig.MaxPhysicsBodyVelocity);
        }
      }
      bool wasDead = _.IsDead;
      Vector2 simPos = hitLimb.SimPosition + ConvertUnits.ToSimUnits(dir);
      AttackResult attackResult = hitLimb.AddDamage(simPos, afflictions, playSound, damageMultiplier: damageMultiplier, penetration: penetration, attacker: attacker);
      _.CharacterHealth.ApplyDamage(hitLimb, attackResult, allowStacking, recalculateVitality);
      if (shouldImplode)
      {
        // Only used by assistant's True Potential talent. Has to run here in order to properly give kill credit when it activates.
        _.Implode();
      }

      if (attacker != _)
      {
        if (GameMain.GameSession is { } gameSession)
        {
          foreach (var mission in gameSession.Missions)
          {
            mission.CharacterAttacked(_, attacker, attackResult);
          }
        }
        bool wasDamageOverlayVisible = _.CharacterHealth.ShowDamageOverlay;
        if (ignoreDamageOverlay)
        {
          // Temporarily ignore damage overlay (husk transition damage)
          _.CharacterHealth.ShowDamageOverlay = false;
        }
        _.OnAttacked?.Invoke(attacker, attackResult);
        _.OnAttackedProjSpecific(attacker, attackResult, stun);
        // Reset damage overlay
        _.CharacterHealth.ShowDamageOverlay = wasDamageOverlayVisible;
        if (!wasDead)
        {
          _.TryAdjustAttackerSkill(attacker, attackResult);
        }
      }
      if (attackResult.Damage > 0)
      {
        _.LastDamage = attackResult;
        _.LastDamageTime = Timing.TotalTime;
        if (attacker != null && attacker != _ && !attacker.Removed)
        {
          _.AddAttacker(attacker, attackResult.Damage);
          if (_.IsOnPlayerTeam)
          {
            CreatureMetrics.AddEncounter(attacker.SpeciesName);
          }
          if (attacker.IsOnPlayerTeam)
          {
            CreatureMetrics.AddEncounter(_.SpeciesName);
          }
        }
        _.ApplyStatusEffects(ActionType.OnDamaged, 1.0f);
        hitLimb.ApplyStatusEffects(ActionType.OnDamaged, 1.0f);
      }
#if CLIENT
      if (_.Params.UseBossHealthBar && Character.Controlled != null && Character.Controlled.teamID == attacker?.teamID)
      {
        CharacterHUD.ShowBossHealthBar(_, attackResult.Damage);
      }
#endif
      __result = attackResult; return false;
    }


    public static bool Character_CanInteractWith_Replace(Character __instance, ref bool __result, Character c, float maxDist = Character.MaxCharacterInteractionDistance, bool checkVisibility = true, bool skipDistanceCheck = false)
    {
      Character _ = __instance;

      if (c == _ || _.Removed || !c.Enabled || !c.CanBeSelected || c.InvisibleTimer > 0.0f) { __result = false; return false; }
      if (!c.CharacterHealth.UseHealthWindow && !c.IsDraggable && (c.onCustomInteract == null || !c.AllowCustomInteract)) { __result = false; return false; }

      if (!skipDistanceCheck)
      {
        maxDist = Math.Max(ConvertUnits.ToSimUnits(maxDist), c.AnimController.Collider.GetMaxExtent());
        if (Vector2.DistanceSquared(_.SimPosition, c.SimPosition) > maxDist * maxDist &&
            Vector2.DistanceSquared(_.SimPosition, c.AnimController.MainLimb.SimPosition) > maxDist * maxDist)
        {
          __result = false; return false;
        }
      }

      __result = !checkVisibility || _.CanSeeTarget(c); return false;
    }


    public static void Character_ChangeTeam_Replace(Character __instance, ref bool __runOriginal, CharacterTeamType newTeam)
    {
      Character _ = __instance;
      __runOriginal = false;


      if (newTeam == _.teamID) { return; }
      _.originalTeamID ??= _.teamID;
      _.TeamID = newTeam;
      if (GameMain.NetworkMember != null && GameMain.NetworkMember.IsClient)
      {
        return;
      }
      if (_.AIController is HumanAIController)
      {
        // clear up any duties the character might have had from its old team (autonomous objectives are automatically recreated)
        var order = OrderPrefab.Dismissal.CreateInstance(OrderPrefab.OrderTargetType.Entity, orderGiver: _).WithManualPriority(CharacterInfo.HighestManualOrderPriority);
        _.SetOrder(order, isNewOrder: true, speak: false);
      }
#if SERVER
      GameMain.NetworkMember.CreateEntityEvent(_, new Character.TeamChangeEventData());
#endif
    }


    public static void Character_UpdateTeam_Replace(Character __instance, ref bool __runOriginal)
    {
      Character _ = __instance;
      __runOriginal = false;


      if (_.currentTeamChange == null)
      {
        return;
      }

      ActiveTeamChange bestTeamChange = _.currentTeamChange;
      foreach (var desiredTeamChange in _.activeTeamChanges) // order of iteration matters because newest is preferred when multiple same-priority team changes exist
      {
        if (bestTeamChange.TeamChangePriority < desiredTeamChange.Value.TeamChangePriority)
        {
          bestTeamChange = desiredTeamChange.Value;
        }
      }
      if (_.TeamID != bestTeamChange.DesiredTeamId)
      {
        _.ChangeTeam(bestTeamChange.DesiredTeamId);
        _.currentTeamChange = bestTeamChange;

        // this seemed like the least disruptive way to induce aggressive behavior on human characters
        if (bestTeamChange.AggressiveBehavior && _.AIController is HumanAIController)
        {
          var order = OrderPrefab.Prefabs["fightintruders"].CreateInstance(OrderPrefab.OrderTargetType.Entity, orderGiver: _).WithManualPriority(CharacterInfo.HighestManualOrderPriority);
          _.SetOrder(order, isNewOrder: true, speak: false);
        }
      }
    }


    public static bool Character_UpdateAll_Replace(float deltaTime, Camera cam)
    {
      if (GameMain.NetworkMember == null || !GameMain.NetworkMember.IsClient) // single player or server
      {
        foreach (Character c in Character.CharacterList)
        {
          // TODO: The logic below seems to be overly complicated and quite confusing
          if (c is not AICharacter && !c.IsRemotePlayer) { continue; } // confusing -> what this line is intended for? local player? But that's handled below...
          if (c.IsRemotePlayer)
          {
            // Let the client tell when to enable the character. If we force it enabled here, it may e.g. get killed while still loading a round.
            continue;
          }
          if (c.IsLocalPlayer || (c.IsBot && !c.IsDead))
          {
            c.Enabled = true;
          }
          else if (GameMain.NetworkMember != null && GameMain.NetworkMember.IsServer) // mp server
          {
            //disable AI characters that are far away from all clients and the host's character and not controlled by anyone
            float closestPlayerDist = c.GetDistanceToClosestPlayer();
            if (closestPlayerDist > c.Params.DisableDistance)
            {
              c.Enabled = false;
              if (c.IsDead && c.AIController is EnemyAIController)
              {
                Character.Spawner?.AddEntityToRemoveQueue(c);
              }
            }
            else if (closestPlayerDist < c.Params.DisableDistance * 0.9f)
            {
              c.Enabled = true;
            }
          }
          else if (Submarine.MainSub != null) // sp only?
          {
            //disable AI characters that are far away from the sub and the controlled character
            float distSqr = Vector2.DistanceSquared(Submarine.MainSub.WorldPosition, c.WorldPosition);
            if (Character.Controlled != null)
            {
              distSqr = Math.Min(distSqr, Vector2.DistanceSquared(Character.Controlled.WorldPosition, c.WorldPosition));
            }
            else
            {
              distSqr = Math.Min(distSqr, Vector2.DistanceSquared(GameMain.GameScreen.Cam.GetPosition(), c.WorldPosition));
            }

            if (distSqr > MathUtils.Pow2(c.Params.DisableDistance))
            {
              c.Enabled = false;
              if (c.IsDead && c.AIController is EnemyAIController)
              {
                Entity.Spawner?.AddEntityToRemoveQueue(c);
              }
            }
            else if (distSqr < MathUtils.Pow2(c.Params.DisableDistance * 0.9f))
            {
              c.Enabled = true;
            }
          }
        }
      }

      foreach (Character character in Character.CharacterList)
      {
        Debug.Assert(character is { Removed: false });
        character.Update(deltaTime, cam);
      }

      return false;
    }



    public static bool Character_Update_Replace(Character __instance, float deltaTime, Camera cam)
    {
      Character _ = __instance;

      // Note: #if CLIENT is needed because on server side UpdateProjSpecific isn't compiled 
#if CLIENT
      _.UpdateProjSpecific(deltaTime, cam);
#endif

      if (_.TextChatVolume > 0)
      {
        _.TextChatVolume -= 0.2f * deltaTime;
      }

      if (_.InvisibleTimer > 0.0f)
      {
        if (Character.Controlled == null || Character.Controlled == _ || (Character.Controlled.CharacterHealth.GetAffliction("psychosis")?.Strength ?? 0.0f) <= 0.0f)
        {
          _.InvisibleTimer = Math.Min(_.InvisibleTimer, 1.0f);
        }
        _.InvisibleTimer -= deltaTime;
      }

      if (_.ForceDisableTargetingTimer > 0.0f)
      {
        _.ForceDisableTargetingTimer -= deltaTime;
      }

      _.KnockbackCooldownTimer -= deltaTime;

      if (GameMain.NetworkMember != null && GameMain.NetworkMember.IsClient && _ == Character.Controlled && !_.isSynced) { return false; }

      _.UpdateDespawn(deltaTime);

      if (!_.Enabled) { return false; }

      if (Level.Loaded != null)
      {
        if (_.WorldPosition.Y < Level.MaxEntityDepth ||
            (_.Submarine != null && _.Submarine.WorldPosition.Y < Level.MaxEntityDepth))
        {
          _.Enabled = false;
          _.Kill(CauseOfDeathType.Pressure, null);
          return false;
        }
      }

      _.ApplyStatusEffects(ActionType.Always, deltaTime);

      _.PreviousHull = _.CurrentHull;
      _.CurrentHull = Hull.FindHull(_.WorldPosition, _.CurrentHull, useWorldCoordinates: true);

      _.obstructVisionAmount = Math.Max(_.obstructVisionAmount - deltaTime, 0.0f);

      if (_.Inventory != null && Vector2.DistanceSquared(_.lastInventoryItemSetTransformPosition, _.Position) > 0.1f)
      {
        //do not check for duplicates: this is code is called very frequently, and duplicates don't matter here,
        //so it's better just to avoid the relatively expensive duplicate check
        foreach (Item item in _.Inventory.GetAllItems(checkForDuplicates: false))
        {
          if (item.body == null || item.body.Enabled) { continue; }
          item.SetTransform(_.SimPosition, 0.0f);
          item.Submarine = _.Submarine;
        }
        _.lastInventoryItemSetTransformPosition = _.Position;
      }

      _.HideFace = false;
      _.IgnoreMeleeWeapons = false;

      _.UpdateSightRange(deltaTime);
      _.UpdateSoundRange(deltaTime);

      _.UpdateAttackers(deltaTime);

      //use a for loop instead of foreach because talents can unlock other talents via StatusEffectAction (see #17328)
      //this way we'll just add them to the end of the list without causing a collection was modified exception
      for (int i = 0; i < _.characterTalents.Count; i++)
      {
        _.characterTalents[i].UpdateTalent(deltaTime);
      }

      if (_.IsDead) { return false; }

      if (GameMain.NetworkMember != null)
      {
        _.UpdateNetInput();
      }
      else
      {
        _.AnimController.Frozen = false;
      }

      _.DisableImpactDamageTimer -= deltaTime;

      if (!_.speechImpedimentSet)
      {
        //if no statuseffect or anything else has set a speech impediment, allow speaking normally
        _.speechImpediment = 0.0f;
      }
      _.speechImpedimentSet = false;

      if (_.NeedsAir)
      {
        //implode if not protected from pressure, and either outside or in a high-pressure hull
        if (!_.IsProtectedFromPressure && (_.AnimController.CurrentHull == null || _.AnimController.CurrentHull.LethalPressure >= 80.0f))
        {
          if (_.PressureTimer > _.CharacterHealth.PressureKillDelay * 0.1f)
          {
            //after a brief delay, start doing increasing amounts of organ damage
            _.CharacterHealth.ApplyAffliction(
                targetLimb: _.AnimController.MainLimb,
                new Affliction(AfflictionPrefab.OrganDamage, _.PressureTimer / 10.0f * deltaTime));
          }

          if (_.CharacterHealth.PressureKillDelay <= 0.0f)
          {
            _.PressureTimer = 100.0f;
          }
          else
          {
            _.PressureTimer += ((_.AnimController.CurrentHull == null) ?
                100.0f : _.AnimController.CurrentHull.LethalPressure) / _.CharacterHealth.PressureKillDelay * deltaTime;
          }

          if (_.PressureTimer >= 100.0f)
          {
            if (Character.Controlled == _) { cam.Zoom = 5.0f; }
            if (GameMain.NetworkMember == null || !GameMain.NetworkMember.IsClient)
            {
              _.Implode();
              if (_.IsDead) { return false; }
            }
          }
        }
        else
        {
          _.PressureTimer = 0.0f;
        }
      }
      else if ((GameMain.NetworkMember == null || !GameMain.NetworkMember.IsClient) && !_.IsProtectedFromPressure)
      {
        float realWorldDepth = Level.Loaded?.GetRealWorldDepth(_.WorldPosition.Y) ?? 0.0f;
        if (_.PressureProtection < realWorldDepth && realWorldDepth > _.CharacterHealth.CrushDepth)
        {
          //implode if below crush depth, and either outside or in a high-pressure hull                
          if (_.AnimController.CurrentHull == null || _.AnimController.CurrentHull.LethalPressure >= 80.0f)
          {
            _.Implode();
            if (_.IsDead) { return false; }
          }
        }
      }

      _.ApplyStatusEffects(_.AnimController.InWater ? ActionType.InWater : ActionType.NotInWater, deltaTime);
      _.ApplyStatusEffects(ActionType.OnActive, deltaTime);

      //wait 0.1 seconds so status effects that continuously set InDetectable to true can keep the character InDetectable
      if (_.aiTarget != null && Timing.TotalTime > _.aiTarget.InDetectableSetTime + 0.1f)
      {
        _.aiTarget.InDetectable = false;
      }

      // Note: #if CLIENT is needed because on server side UpdateControlled isn't compiled 
#if CLIENT
      _.UpdateControlled(deltaTime, cam);
#endif

      //Health effects
      if (_.NeedsOxygen)
      {
        _.UpdateOxygen(deltaTime);
      }

      _.CalculateHealthMultiplier();
      _.CharacterHealth.Update(deltaTime);

      if (_.IsIncapacitated)
      {
        _.Stun = Math.Max(5.0f, _.Stun);
        _.AnimController.ResetPullJoints();
        _.SelectedItem = _.SelectedSecondaryItem = null;
        return false;
      }

      _.UpdateAIChatMessages(deltaTime);

      bool wasRagdolled = _.IsRagdolled;
      if (_.IsForceRagdolled)
      {
        _.IsRagdolled = _.IsForceRagdolled;
      }
      else if (_ != Character.Controlled)
      {
        wasRagdolled = _.IsRagdolled;
        _.IsRagdolled = _.IsKeyDown(InputType.Ragdoll);
        if (_.IsRagdolled && _.IsPlayer && GameMain.NetworkMember is not { IsClient: true })
        {
          _.ClearInput(InputType.Ragdoll);
        }
      }
      else
      {
        bool tooFastToUnragdoll = bodyMovingTooFast(_.AnimController.Collider) || bodyMovingTooFast(_.AnimController.MainLimb.body);
        bool bodyMovingTooFast(PhysicsBody body)
        {
          return
              body.LinearVelocity.LengthSquared() > 8.0f * 8.0f ||
              //falling down counts as going too fast
              (!_.InWater && body.LinearVelocity.Y < -5.0f);
        }
        if (_.ragdollingLockTimer > 0.0f)
        {
          _.ragdollingLockTimer -= deltaTime;
        }
        else if (!tooFastToUnragdoll)
        {
          _.IsRagdolled = _.IsKeyDown(InputType.Ragdoll); //Handle _ here instead of Control because we can stop being ragdolled ourselves
          if (wasRagdolled != _.IsRagdolled && !_.AnimController.IsHangingWithRope)
          {
            _.ragdollingLockTimer = 0.2f;
          }
        }
        _.SetInput(InputType.Ragdoll, false, _.IsRagdolled);
      }
      if (!wasRagdolled && _.IsRagdolled && !_.AnimController.IsHangingWithRope)
      {
        _.CheckTalents(AbilityEffectType.OnRagdoll);
      }

      _.lowPassMultiplier = MathHelper.Lerp(_.lowPassMultiplier, 1.0f, 0.1f);

      if (_.IsRagdolled || !_.CanMove)
      {
        if (_.AnimController is HumanoidAnimController humanAnimController)
        {
          humanAnimController.Crouching = false;
        }
        //ragdolling manually makes the character go through platforms
        //EXCEPT if the character is controlled by the server (i.e. remote player or bot),
        //in that case the server decides whether platforms should be ignored or not
        bool isControlledByRemotelyByServer = GameMain.NetworkMember is { IsClient: true } && _.IsRemotelyControlled;
        if (_.IsRagdolled &&
            !isControlledByRemotelyByServer)
        {
          _.AnimController.IgnorePlatforms = true;
        }
        _.AnimController.ResetPullJoints();

        // Prevent us from detaching from the controller if we are attached to it OR detach if we
        // manually ragdoll, in this case it should be similar to us deselecting the controller
        if (!_.IsAttachedToController() ||
            (_.IsKeyDown(InputType.Ragdoll)
            // Let only the server do this check since the Ragdoll input for other clients is set to be held
            // for stunned characters even if a character isn't manually ragdolling
            && (GameMain.NetworkMember == null || GameMain.NetworkMember is { IsServer: true })))
        {
          _.SelectedItem = null;
        }

        _.SelectedSecondaryItem = null;
        return false;
      }

      //AI and control stuff

      _.Control(deltaTime, cam);

      if (_.IsRemotePlayer)
      {
        Vector2 mouseSimPos = ConvertUnits.ToSimUnits(_.cursorPosition);
        _.DoInteractionUpdate(deltaTime, mouseSimPos);
      }

      if (MustDeselect(_.SelectedItem))
      {
        _.SelectedItem = null;
      }
      if (MustDeselect(_.SelectedSecondaryItem))
      {
        _.ReleaseSecondaryItem();
      }

      if (!_.IsDead) { _.LockHands = false; }

      bool MustDeselect(Item item)
      {
        if (item == null) { return false; }

        // Prevent creatures from deselecting the controller if they are attached to it
        if (_.IsAIControlled && !_.CanInteract && _.IsAttachedToController())
        {
          return false;
        }

        if (!_.CanInteractWith(item)) { return true; }
        bool hasSelectableComponent = false;
        foreach (var component in item.Components)
        {
          //the "selectability" of an item can change e.g. if the player unequips another item that's required to access it
          if (component.CanBeSelected && component.HasRequiredItems(_, addMessage: false))
          {
            hasSelectableComponent = true;
            break;
          }
        }
        return !hasSelectableComponent;
      }

      return false;
    }



    public static bool Character_Control_Replace(Character __instance, float deltaTime, Camera cam)
    {
      Character _ = __instance;

      _.ViewTarget = null;
      if (!_.AllowInput) { return false; }

      if (Character.Controlled == _ || (GameMain.NetworkMember != null && GameMain.NetworkMember.IsServer))
      {
        _.SmoothedCursorPosition = _.cursorPosition;
      }
      else
      {
        //apply some smoothing to the cursor positions of remote players when playing as a client
        //to make aiming look a little less choppy
        Vector2 smoothedCursorDiff = _.cursorPosition - _.SmoothedCursorPosition;
        smoothedCursorDiff = NetConfig.InterpolateCursorPositionError(smoothedCursorDiff);
        _.SmoothedCursorPosition = _.cursorPosition - smoothedCursorDiff;
      }

      bool aiControlled = _ is AICharacter && Character.Controlled != _ && !_.IsRemotePlayer;
      bool controlledByServer = GameMain.NetworkMember is { IsClient: true } && _.IsRemotelyControlled;
      if (!aiControlled && !controlledByServer)
      {
        Vector2 targetMovement = _.GetTargetMovement();
        _.AnimController.TargetMovement = targetMovement;
        if (_.SelectedItem?.GetComponent<Controller>() is not { ControlCharacterPose: true })
        {
          _.AnimController.IgnorePlatforms = _.AnimController.TargetMovement.Y < -0.1f || _.IsClimbing;
        }
      }
      else
      {
        _.CalculateSpeedMultiplier();
      }

      if (_.AnimController is HumanoidAnimController humanAnimController)
      {
        humanAnimController.Crouching =
            humanAnimController.ForceSelectAnimationType == AnimationType.Crouch ||
            _.IsKeyDown(InputType.Crouch);
        if (Screen.Selected is not { IsEditor: true })
        {
          humanAnimController.ForceSelectAnimationType = AnimationType.NotDefined;
        }
      }

      if (!aiControlled &&
          !_.AnimController.IsUsingItem &&
          _.AnimController.Anim != AnimController.Animation.CPR &&
          (GameMain.NetworkMember == null || !GameMain.NetworkMember.IsClient || Character.Controlled == _) &&
          ((!_.IsClimbing && _.AnimController.OnGround) || (_.IsClimbing && _.IsKeyDown(InputType.Aim))) &&
          !_.AnimController.InWater)
      {
        if (!_.FollowCursor)
        {
          _.AnimController.TargetDir = Direction.Right;
        }
        //only humanoids' flipping is controlled by the cursor, monster flipping is driven by their movement in FishAnimController
        else if (_.AnimController is HumanoidAnimController)
        {
          if (_.CursorPosition.X < _.AnimController.Collider.Position.X - Character.cursorFollowMargin)
          {
            _.AnimController.TargetDir = Direction.Left;
          }
          else if (_.CursorPosition.X > _.AnimController.Collider.Position.X + Character.cursorFollowMargin)
          {
            _.AnimController.TargetDir = Direction.Right;
          }
        }
      }

      // Try to detach from the controller if we are currently attached to something that is dangerous for our character
      if (aiControlled && _.Stun <= 0f && !_.IsKnockedDownOrRagdolled && !_.BothHandsDisabled && _.ShouldAvoidStayingAttachedToController())
      {
        _.SelectedItem = null;
      }

      if (GameMain.NetworkMember != null)
      {
        if (GameMain.NetworkMember.IsServer)
        {
          if (!aiControlled)
          {
            if (_.dequeuedInput.HasFlag(Character.InputNetFlags.FacingLeft))
            {
              _.AnimController.TargetDir = Direction.Left;
            }
            else
            {
              _.AnimController.TargetDir = Direction.Right;
            }
          }
        }
        else if (GameMain.NetworkMember.IsClient && Character.Controlled != _)
        {
          if (_.memState.Count > 0)
          {
            _.AnimController.TargetDir = _.memState[0].Direction;
          }
        }
      }

#if DEBUG && CLIENT
      if (PlayerInput.KeyHit(Microsoft.Xna.Framework.Input.Keys.F))
      {
        _.AnimController.ReleaseStuckLimbs();
        if (AIController != null && AIController is EnemyAIController enemyAI)
        {
          enemyAI.LatchOntoAI?.DeattachFromBody(reset: true);
        }
      }
#endif

      if (GameMain.NetworkMember != null && GameMain.NetworkMember.IsClient && Character.Controlled != _ && _.IsKeyDown(InputType.Aim))
      {
        if (_.currentAttackTarget.AttackLimb?.attack is Attack { Ranged: true } attack && _.AIController is EnemyAIController enemyAi)
        {
          enemyAi.AimRangedAttack(attack, _.currentAttackTarget.DamageTarget as Entity);
        }
      }

      if (_.attackCoolDown > 0.0f)
      {
        _.attackCoolDown -= deltaTime;
      }
      else if (_.IsKeyDown(InputType.Attack) && !_.IsAttachedToController())
      {
        //normally the attack target, where to aim the attack and such is handled by EnemyAIController,
        //but in the case of player-controlled monsters, we handle it here
        if (_.IsPlayer)
        {
          float dist = -1;
          Vector2 attackPos = _.SimPosition + ConvertUnits.ToSimUnits(_.cursorPosition - _.Position);
          List<Body> ignoredBodies = _.AnimController.GetAllPhysicsBodies(includeSeveredLimbs: true).ToList();

          var body = Submarine.PickBody(
              _.SimPosition,
              attackPos,
              ignoredBodies,
              Physics.CollisionCharacter | Physics.CollisionWall);

          IDamageable attackTarget = null;
          if (body != null)
          {
            attackPos = Submarine.LastPickedPosition;

            if (body.UserData is Submarine sub)
            {
              body = Submarine.PickBody(
                  _.SimPosition - ((Submarine)body.UserData).SimPosition,
                  attackPos - ((Submarine)body.UserData).SimPosition,
                  ignoredBodies,
                  Physics.CollisionWall);

              if (body != null)
              {
                attackPos = Submarine.LastPickedPosition + sub.SimPosition;
                attackTarget = body.UserData as IDamageable;
              }
            }
            else
            {
              if (body.UserData is IDamageable damageable)
              {
                attackTarget = damageable;
              }
              else if (body.UserData is Limb limb)
              {
                attackTarget = limb.character;
              }
            }
          }
          var currentContexts = _.GetAttackContexts();
          var attackLimbs = _.AnimController.Limbs.Where(static l => l.attack != null);
          bool hasAttacksWithoutRootForce = attackLimbs.Any(static l => !l.attack.HasRootForce);
          var validLimbs = attackLimbs.Where(l =>
          {
            if (l.IsSevered || l.IsStuck) { return false; }
            if (l.Disabled) { return false; }
            var attack = l.attack;
            if (attack.CoolDownTimer > 0) { return false; }
            //disallow attacks with root force if there's any other attacks available
            if (hasAttacksWithoutRootForce && attack.HasRootForce) { return false; }
            if (!attack.IsValidContext(currentContexts)) { return false; }
            if (attackTarget != null)
            {
              if (!attack.IsValidTarget(attackTarget as Entity)) { return false; }
              if (attackTarget is ISerializableEntity se and Character)
              {
                if (attack.Conditionals.Any(c => !c.TargetSelf && !c.Matches(se))) { return false; }
              }
            }
            if (attack.Conditionals.Any(c => c.TargetSelf && !c.Matches(_))) { return false; }
            return true;
          });
          var sortedLimbs = validLimbs.OrderBy(l => Vector2.DistanceSquared(ConvertUnits.ToDisplayUnits(l.SimPosition), _.cursorPosition));
          // Select closest
          var attackLimb = sortedLimbs.FirstOrDefault();
          if (attackLimb != null)
          {
            if (attackTarget is Character targetCharacter)
            {
              dist = ConvertUnits.ToDisplayUnits(Vector2.Distance(Submarine.LastPickedPosition, attackLimb.SimPosition));
              foreach (Limb limb in targetCharacter.AnimController.Limbs)
              {
                if (limb.IsSevered || limb.Removed) { continue; }
                float tempDist = ConvertUnits.ToDisplayUnits(Vector2.Distance(limb.SimPosition, attackLimb.SimPosition));
                if (tempDist < dist)
                {
                  dist = tempDist;
                }
              }
            }
            attackLimb.UpdateAttack(deltaTime, attackPos, attackTarget, out AttackResult attackResult, dist);
            if (!attackLimb.attack.IsRunning)
            {
              _.attackCoolDown = 1.0f;
            }
          }
        }
        else if (GameMain.NetworkMember is { IsClient: true } && Character.Controlled != _)
        {
          if (_.currentAttackTarget.DamageTarget is Entity { Removed: true })
          {
            _.currentAttackTarget = default;
          }

          AttackResult attackResult;
          _.currentAttackTarget.AttackLimb?.UpdateAttack(deltaTime, _.currentAttackTarget.AttackPos, _.currentAttackTarget.DamageTarget, out attackResult);
        }
      }

      if (_.Inventory != null)
      {
        //this doesn't need to be run by the server, clients sync the contents of their inventory with the server instead of the inputs used to manipulate the inventory
#if CLIENT
        if (_.IsKeyHit(InputType.DropItem) && Screen.Selected is { IsEditor: false } && CharacterHUD.ShouldDrawInventory(_))
        {
          foreach (Item item in _.HeldItems)
          {
            if (!_.CanInteractWith(item)) { continue; }

            if (_.SelectedItem?.OwnInventory != null && !_.SelectedItem.OwnInventory.Locked && _.SelectedItem.OwnInventory.CanBePut(item))
            {
              _.SelectedItem.OwnInventory.TryPutItem(item, _);
            }
            else
            {
              item.Drop(_);
            }
            //only drop one held item per key hit
            break;
          }
        }
#endif
        bool CanUseItemsWhenSelected(Item item) => item == null || !item.Prefab.DisableItemUsageWhenSelected;
        if (CanUseItemsWhenSelected(_.SelectedItem) && CanUseItemsWhenSelected(_.SelectedSecondaryItem))
        {
          foreach (Item item in _.HeldItems)
          {
            tryUseItem(item, deltaTime);
          }
          foreach (Item item in _.Inventory.AllItems)
          {
            if (item.GetComponent<Wearable>() is { AllowUseWhenWorn: true } && _.HasEquippedItem(item))
            {
              tryUseItem(item, deltaTime);
            }
          }
        }
      }

      void tryUseItem(Item item, float deltaTime)
      {
        if (_.IsKeyDown(InputType.Aim) || !item.RequireAimToSecondaryUse)
        {
          item.SecondaryUse(deltaTime, _);
        }
        if (_.IsKeyDown(InputType.Use) && !item.IsShootable)
        {
          if (!item.RequireAimToUse || _.IsKeyDown(InputType.Aim))
          {
            item.Use(deltaTime, user: _);
          }
        }
        if (_.IsKeyDown(InputType.Shoot) && item.IsShootable)
        {
          if (!item.RequireAimToUse || _.IsKeyDown(InputType.Aim))
          {
            item.Use(deltaTime, user: _);
          }
#if CLIENT
          else if (item.RequireAimToUse && !_.IsKeyDown(InputType.Aim))
          {
            HintManager.OnShootWithoutAiming(_, item);
          }
#endif
        }
      }

      if (_.SelectedItem != null)
      {
        tryUseItem(_.SelectedItem, deltaTime);
      }

      if (_.SelectedCharacter != null)
      {
        if (!_.SelectedCharacter.CanBeSelected ||
            (Vector2.DistanceSquared(_.SelectedCharacter.WorldPosition, _.WorldPosition) > Character.MaxDragDistance * Character.MaxDragDistance &&
            _.SelectedCharacter.GetDistanceToClosestLimb(_.GetRelativeSimPosition(_.selectedCharacter, _.WorldPosition)) > ConvertUnits.ToSimUnits(Character.MaxDragDistance)))
        {
          _.DeselectCharacter();
        }
      }

      if (_.IsRemotelyControlled && _.keys != null)
      {
        foreach (Key key in _.keys)
        {
          key.ResetHit();
        }
      }

      return false;
    }

  }
}