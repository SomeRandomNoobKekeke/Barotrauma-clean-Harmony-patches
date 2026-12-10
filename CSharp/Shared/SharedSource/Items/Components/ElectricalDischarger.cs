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
using Barotrauma.Networking;
using FarseerPhysics;
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using Barotrauma.Items.Components;

namespace CleanPatches
{
  public partial class Mod : IAssemblyPlugin
  {
    [ThisIsHowToPatchIt]
    public static void PatchSharedElectricalDischarger()
    {
      harmony.Patch(
        original: typeof(ElectricalDischarger).GetMethod("Discharge", AccessTools.all),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("ElectricalDischarger_Discharge_Replace"))
      );
    }

    public static bool ElectricalDischarger_Discharge_Replace(ElectricalDischarger __instance)
    {
      ElectricalDischarger _ = __instance;

      _.ApplyStatusEffects(ActionType.OnUse, 1.0f);
      if (!_.CheckPower())
      {
        // Do another check for the power, because the OnUse status effect might change the power consumption (does not happen in the vanilla content though)
        return false;
      }
      _.reloadTimer = _.Reload;
      // Set the timer again because the status effect might have changed it. Otherwise, it would apply only on the next discharge.
      _.timer = _.CurrentDischargeDuration;
      if (_.PowerConsumption > 0)
      {
        _.TakePower();
      }
      _.FindNodes(_.item.WorldPosition, _.CurrentRange);
      Attack activeAttack = _.Attack;
      if (activeAttack != null)
      {
        foreach ((Character character, ElectricalDischarger.Node node) in _.charactersInRange)
        {
          if (character == null || character.Removed) { continue; }

          float voltageFactor = MathHelper.Clamp(_.Voltage, 1.0f, Powered.MaxOverVoltageFactor);
          Limb targetLimb = character.AnimController.Limbs.MinBy(l => Vector2.DistanceSquared(l.WorldPosition, node.WorldPosition));
          character.ApplyAttack(_.user, node.WorldPosition, activeAttack, voltageFactor,
              impulseDirection: character.WorldPosition - node.WorldPosition, targetLimb: targetLimb);
          activeAttack.ApplyStatusEffects(ActionType.OnSuccess, _.user, targetLimb, node.WorldPosition, voltageFactor);
        }
      }

#if CLIENT
      _.DischargeProjSpecific();
#endif

      _.charging = false;

      return false;
    }

  }
}