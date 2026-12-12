using System;
using System.Reflection;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

using Barotrauma;
using HarmonyLib;
using Microsoft.Xna.Framework;

using Barotrauma.Items.Components;
using FarseerPhysics;
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;

namespace CleanPatches
{
  public partial class Mod : IAssemblyPlugin
  {
    [ThisIsHowToPatchIt]
    public static void PatchSharedMapEntity()
    {
      harmony.Patch(
        original: typeof(MapEntity).GetMethod("UpdateAll", AccessTools.all),
        prefix: new HarmonyMethod(typeof(Mod).GetMethod("MapEntity_UpdateAll_Replace"))
      );
    }

    public static bool MapEntity_UpdateAll_Replace(float deltaTime, Camera cam)
    {
#if CLIENT
            var sw = new System.Diagnostics.Stopwatch();
            sw.Start();
#endif
      foreach (Hull hull in Hull.HullList)
      {
        hull.Update(deltaTime, cam);
      }
#if CLIENT
            Hull.UpdateCheats(deltaTime, cam);
#endif

      foreach (Structure structure in Structure.WallList)
      {
        structure.Update(deltaTime, cam);
      }

      foreach (Gap gap in Gap.GapList)
      {
        gap.ResetWaterFlowThisFrame();
      }

      //update gaps in random order, because otherwise in rooms with multiple gaps
      //the water/air will always tend to flow through the first gap in the list,
      //which may lead to weird behavior like water draining down only through
      //one gap in a room even if there are several
      MapEntity.gapUpdateList.Clear();
      MapEntity.gapUpdateList.AddRange(Gap.GapList);
      //Fisher-Yates shuffle
      for (int i = MapEntity.gapUpdateList.Count - 1; i > 0; i--)
      {
        int j = Rand.Int(i + 1);
        (MapEntity.gapUpdateList[i], MapEntity.gapUpdateList[j]) = (MapEntity.gapUpdateList[j], MapEntity.gapUpdateList[i]);
      }
      foreach (Gap gap in MapEntity.gapUpdateList)
      {
        gap.Update(deltaTime, cam);
      }

#if CLIENT
            sw.Stop();
            GameMain.PerformanceCounter.AddElapsedTicks("Update:MapEntity:Misc", sw.ElapsedTicks);
            sw.Restart();
#endif
      Powered.UpdatePower(deltaTime);
      Item.UpdatePendingConditionUpdates(deltaTime);
      Item lastUpdatedItem = null;
      try
      {
        foreach (Item item in Item.ItemList)
        {
          lastUpdatedItem = item;
          item.Update(deltaTime, cam);
        }
      }
      catch (InvalidOperationException e)
      {
        GameAnalyticsManager.AddErrorEventOnce(
            "MapEntity.UpdateAll:ItemUpdateInvalidOperation",
            GameAnalyticsManager.ErrorSeverity.Critical,
            $"Error while updating item {lastUpdatedItem?.Name ?? "null"}: {e.Message}");
        throw new InvalidOperationException($"Error while updating item {lastUpdatedItem?.Name ?? "null"}", innerException: e);
      }
#if CLIENT
      MapEntity.UpdateAllProjSpecific(deltaTime);
#endif


#if CLIENT
      sw.Stop();
      GameMain.PerformanceCounter.AddElapsedTicks("Update:MapEntity:Items", sw.ElapsedTicks);
      sw.Restart();
#endif
      MapEntity.Spawner?.Update();

      return false;
    }
  }
}