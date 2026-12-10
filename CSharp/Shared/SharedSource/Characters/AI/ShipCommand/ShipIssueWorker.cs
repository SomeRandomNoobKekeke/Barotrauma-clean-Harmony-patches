using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

using Barotrauma;
using HarmonyLib;

using Barotrauma.Items.Components;
using Barotrauma.Extensions;
using Microsoft.Xna.Framework;

namespace CleanPatches
{
  public partial class Mod : IAssemblyPlugin
  {

    [ThisIsHowToPatchIt]
    public static void PatchSharedShipIssueWorker()
    {
      harmony.Patch(
        original: typeof(ShipIssueWorker).GetMethod("SetOrder", AccessTools.all),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("ShipIssueWorker_SetOrder_Replace"))
      );
    }

    public static void ShipIssueWorker_SetOrder_Replace(ShipIssueWorker __instance, ref bool __runOriginal, Character orderedCharacter)
    {
      ShipIssueWorker _ = __instance;
      __runOriginal = false;


      _.OrderedCharacter = orderedCharacter;
      _.TimeSinceLastAttempt = 0f;
      if (_.OrderedCharacter.AIController is not HumanAIController) { return; }
      if (_.OrderedCharacter.GetCurrentOrderWithTopPriority() is Order order &&
          order.MatchesOrder(_.SuggestedOrder.Identifier, _.Option) && order.TargetEntity == _.TargetItem)
      {
        //the character is already doing this as their top priority (e.g. ordered by someone else), no need to reissue
        _.CurrentOrder = order;
      }
      else
      {
        //note that the character may still have this order at a lower priority:
        //reissue it in that case, otherwise the issue would never be considered attended to
        bool orderGivenByDifferentCharacter = orderedCharacter != _.CommandingCharacter;
        if (orderGivenByDifferentCharacter)
        {
          _.CommandingCharacter.Speak(_.SuggestedOrder.GetChatMessage(_.OrderedCharacter.Name, "", givingOrderToSelf: false),
              //large duration between similar: these orders can be reissued frequently if the ordered character is busy doing something else
              minDurationBetweenSimilar: 60,
              identifier: ("GiveOrder." + _.SuggestedOrder.Prefab.Identifier + orderedCharacter.Name).ToIdentifier());
        }
        _.CurrentOrder = _.SuggestedOrder
            .WithOption(_.Option)
            .WithItemComponent(_.TargetItem, _.TargetItemComponent)
            .WithOrderGiver(_.CommandingCharacter)
            .WithManualPriority(CharacterInfo.HighestManualOrderPriority);
        //cheat a bit and force the order to be set: otherwise we might have issues with orders
        //not being issued due to the character being at the other side of the outpost, too far to hear the order
        _.OrderedCharacter.SetOrder(_.CurrentOrder, isNewOrder: _.CommandingCharacter != _.OrderedCharacter, force: true);
        if (orderGivenByDifferentCharacter)
        {
          _.OrderedCharacter.Speak(TextManager.Get("DialogAffirmative").Value, delay: 1.0f,
              minDurationBetweenSimilar: 5,
              identifier: ("ReceiveOrder." + _.SuggestedOrder.Prefab.Identifier).ToIdentifier());
        }
      }
      _.TimeSinceLastAttempt = 0f;
    }

  }
}