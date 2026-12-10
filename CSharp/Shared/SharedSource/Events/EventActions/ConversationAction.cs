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
    public static void PatchSharedConversationAction()
    {
      harmony.Patch(
        original: typeof(ConversationAction).GetMethod("ShouldInterrupt", AccessTools.all),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("ConversationAction_ShouldInterrupt_Replace"))
      );
    }

    public static bool ConversationAction_ShouldInterrupt_Replace(ConversationAction __instance, ref bool __result, bool requireTarget)
    {
      ConversationAction _ = __instance;


      IEnumerable<Entity> targets = Enumerable.Empty<Entity>();
      if (requireTarget)
      {
        if (!_.TargetTag.IsEmpty)
        {
          targets = _.ParentEvent.GetTargets(_.TargetTag).Where(e => _.IsValidTarget(e, requireTarget));
          if (!targets.Any()) { __result = true; return false; }
        }
        // Without a TargetTag, the dialog is only shown to the character who interacted with the speaker, so they're the de facto target
        else if (_.invokingCharacter != null)
        {
          if (!_.IsValidTarget(_.invokingCharacter, requireTarget)) { __result = true; return false; }
          targets = _.invokingCharacter.ToEnumerable();
        }
      }

      if (_.Speaker != null)
      {
        if (targets.Any() && !_.IgnoreInterruptDistance)
        {
          if (targets.All(t => Vector2.DistanceSquared(t.WorldPosition, _.Speaker.WorldPosition) > ConversationAction.InterruptDistance * ConversationAction.InterruptDistance)) { __result = true; return false; }
        }
        if (_.Speaker.AIController is HumanAIController humanAI && !humanAI.AllowCampaignInteraction())
        {
          __result = true; return false;
        }
        __result =
            _.Speaker.Removed ||
            _.Speaker.IsDead ||
            // Don't interrupt yet if the speaker just falls unconscious before the conversation even starts, since they can still
            // be revived and have the conversation be started with them
            (_.dialogOpened && _.Speaker.IsIncapacitated);

        return false;
      }

      __result = false; return false;
    }

  }
}