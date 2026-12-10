using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

using Barotrauma;
using HarmonyLib;

using Barotrauma.Extensions;
#if CLIENT
using Barotrauma.Tutorials;
#endif
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Xml.Linq;

namespace CleanPatches
{
  public partial class Mod : IAssemblyPlugin
  {
    [ThisIsHowToPatchIt]
    public static void PatchSharedCrewManager()
    {
      // It was removed
      // harmony.Patch(
      //   original: typeof(CrewManager).GetMethod("SaveActiveOrders", AccessTools.all),
      //   prefix: new HarmonyMethod(typeof(Mod).GetMethod("CrewManager_SaveActiveOrders_Replace"))
      // );
    }



  }
}