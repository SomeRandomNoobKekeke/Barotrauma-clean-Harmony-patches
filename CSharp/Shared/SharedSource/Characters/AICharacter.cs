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
    public static void PatchSharedAICharacter()
    {
      harmony.Patch(
        original: typeof(AICharacter).GetMethod("Update", AccessTools.all),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("AICharacter_Update_Replace"))
      );
    }

    // ACHTUNG! Base call detected!
    // if you want this then you also need Character_Update_Replace
    public static bool AICharacter_Update_Replace(float deltaTime, Camera cam, AICharacter __instance)
    {
      AICharacter _ = __instance;

      //base.Update(deltaTime, cam);
      Character_Update_Replace(_, deltaTime, cam);

      if (!_.Enabled) { return false; }
      if (!_.IsRemotePlayer && _.AIController is EnemyAIController enemyAi)
      {
        enemyAi.PetBehavior?.Update(deltaTime);
      }
      if (_.IsDead || _.IsUnconscious || _.IsIncapacitated ||
          //only check "real" stuns here, ignoring ragdolling, so the AI can run and decide whether to ragdoll or unragdoll
          _.CharacterHealth.Stun > 0.0f)
      {
        //don't enable simple physics on dead/incapacitated characters
        //the ragdoll controls the movement of incapacitated characters instead of the collider,
        //but in simple physics mode the ragdoll would get disabled, causing the character to not move at all
        _.AnimController.SimplePhysicsEnabled = false;
        return false;
      }

      if (_.IsRemotePlayer)
      {
        //remotely controlled characters should never be in simple-physics mode
        _.AnimController.SimplePhysicsEnabled = false;
      }
      else
      {
        if (Ragdoll.ForceSimplePhysics)
        {
          _.AnimController.SimplePhysicsEnabled = true;
        }
        else
        {
          float simplePhysicsDistance = _.CurrentHull == null ? _.Params.SimplePhysicsDistanceOutdoors : _.Params.SimplePhysicsDistanceIndoors;
#if SERVER
          //server bases the simple physics distance on the distance to the closest player
          float characterDistSqr = _.GetDistanceSqrToClosestPlayer();
#else
          //clients base the simple physics distance on the distance to controlled character or camera
          float characterDistSqr = Vector2.DistanceSquared(Character.Controlled?.WorldPosition ?? Screen.Selected.Cam.WorldViewCenter, _.WorldPosition);
#endif
#if CLIENT
                    //on-screen characters must never be in simple-physics mode client-side, no matter how far from the character or camera
                    if (!IsOffscreen(distance: 0.0f))
                    {
                        _.AnimController.SimplePhysicsEnabled = false;
                    }
                    else
#endif
          if (characterDistSqr > MathUtils.Pow2(simplePhysicsDistance))
          {
            _.AnimController.SimplePhysicsEnabled = true;
          }
          //don't re-enable until the character comes to 90% of the distance threshold,
          //to avoid toggling simple physics on and off when the character is moving around the threshold distance
          else if (characterDistSqr < MathUtils.Pow2(simplePhysicsDistance * 0.9f))
          {
            if (_.Params.SimplePhysicsDistanceOffscreen > 0.0f && GameMain.NetworkMember is not { IsServer: true })
            {
              //same thing here: use a higher threshold for disabling simple physics than for enabling it,
              //to avoid toggling when the character is moving around the threshold distance
              if (IsOffscreen(distance: _.Params.SimplePhysicsDistanceOffscreen * 1.5f))
              {
                _.AnimController.SimplePhysicsEnabled = true;

              }
              else if (!IsOffscreen(distance: _.Params.SimplePhysicsDistanceOffscreen))
              {
                _.AnimController.SimplePhysicsEnabled = false;
              }
            }
            else
            {
              _.AnimController.SimplePhysicsEnabled = false;
            }
          }
        }

        bool IsOffscreen(float distance)
        {
          return
              Math.Abs(_.WorldPosition.X - cam.WorldViewCenter.X) > cam.WorldView.Width / 2 + distance ||
              Math.Abs(_.WorldPosition.Y - cam.WorldViewCenter.Y) > cam.WorldView.Height / 2 + distance;
        }
      }

      if (GameMain.NetworkMember != null && !GameMain.NetworkMember.IsServer) { return false; }
      if (Character.Controlled == _) { return false; }

      if (!_.IsRemotelyControlled && _.aiController != null && _.aiController.Enabled)
      {
        _.aiController.Update(deltaTime);
      }

      return false;
    }

  }
}