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
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Barotrauma.Extensions;


namespace CleanPatches
{
  public partial class Mod : IAssemblyPlugin
  {

    [ThisIsHowToPatchIt]
    public static void PatchSharedAttack()
    {
      harmony.Patch(
        original: typeof(Attack).GetMethod("DoDamageToLimb", AccessTools.all),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("Attack_DoDamageToLimb_Replace"))
      );
    }

    public static bool Attack_DoDamageToLimb_Replace(Attack __instance, ref AttackResult __result, Character attacker, Limb targetLimb, Vector2 worldPosition, float deltaTime, bool playSound = true, PhysicsBody sourceBody = null, Limb sourceLimb = null)
    {
      Attack _ = __instance;


      if (targetLimb == null)
      {
        __result = new AttackResult();
        return false;
      }

      if (_.OnlyHumans)
      {
        if (targetLimb.character != null && !targetLimb.character.IsHuman)
        {
          __result = new AttackResult();
          return false;
        }
      }

      _.SetUser(attacker);

#if CLIENT
      _.DamageParticles(deltaTime, worldPosition);
#endif

      float penetration = _.Penetration;

      RangedWeapon weapon =
          _.SourceItem?.GetComponent<RangedWeapon>() ??
          _.SourceItem?.GetComponent<Projectile>()?.Launcher?.GetComponent<RangedWeapon>();
      float? penetrationValue = weapon?.Penetration;
      if (penetrationValue.HasValue)
      {
        penetration += penetrationValue.Value;
      }

      Vector2 impulseDirection = _.GetImpulseDirection(targetLimb, worldPosition, _.SourceItem);
      var attackResult = targetLimb.character.ApplyAttack(attacker, worldPosition, _, deltaTime, impulseDirection, playSound, targetLimb, penetration);
      ActionType conditionalEffectType = attackResult.Damage > 0.0f ? ActionType.OnSuccess : ActionType.OnFailure;

      _.ApplyStatusEffects(conditionalEffectType, attacker, targetLimb, worldPosition, deltaTime, playSound, sourceBody, sourceLimb);

      __result = attackResult;
      return false;
    }

  }
}