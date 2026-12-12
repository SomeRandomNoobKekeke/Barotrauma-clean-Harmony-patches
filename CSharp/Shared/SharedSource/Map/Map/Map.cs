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
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Voronoi2;



namespace CleanPatches
{
  public partial class Mod : IAssemblyPlugin
  {
    [ThisIsHowToPatchIt]
    public static void PatchSharedMap()
    {

      // it's been splitted, idk if i still need it
      // harmony.Patch(
      //   original: typeof(Map).GetMethod("ProgressWorld", AccessTools.all, new Type[]{
      //     typeof(CampaignMode),
      //     typeof(CampaignMode.TransitionType),
      //     typeof(float),
      //   }),
      //   prefix: new HarmonyMethod(typeof(Mod).GetMethod("Map_ProgressWorld_Replace"))
      // );
    }




  }
}
