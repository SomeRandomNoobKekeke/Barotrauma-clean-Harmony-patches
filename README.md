## Updated to v1.15.38.1 (DLC Companion Update Hotfix 1)

It was updated from luatrauma to vanilla so i might've missed some lua stuff  

Also it might be the last update, i reworked the main consumer "showperf extensions" to not depend on them
I've updated this only because uber explicitly asked me to  

Idk if anyone actually depend on this, someone should automate this, it's very taxing to update

## What is this?
C# mod for Barotrauma that replaces Barotrauma code with identical Harmony patches

Designed to be used as template for other c# mods

If you need some method thats not here just ask me to convert it or make a pr, it's easy
## Why???
To reuse this code whenever i want to rewrite some old mod from scratch or start a new one that depends on these methods

Also i merge all barotrauma changes here so i wouldn't have to check the whole barotrauma diff for each mod to see if i need to update

## How???
Secret method:
- Copy paste original method, make it public static bool
- Copy paste using statements from original file
- Add to parameters __instance if original isn't static and "ref __result" if original isn't void
- Replace all "return x" with "__result = x; return false;"
- Add final "return false;"
- Add "OriginalClassType" _ = __instance; (or don't)
- cl_reloadlua and get a lot of errors
- Add _. to all missing var names
- Still missing names? Add OriginalClassType. to missing vars
- Improvise

Optional:
- Add using static of the target class
- Copy paste il from ILSpy, it's ugly but often works out of the box
- use https://github.com/SomeRandomNoobKekeke/External-Compilers/tree/main/Companion%20Project for faster ide hint, nuget a lil outdated, ask barodevs why

Sometimes there are calls to base classes, and you might not have access to base classes, sometimes vars are passed by ref, some methods might get inlined, types defined in nested namespace might not see Barotrauma namespace for some reason, and so on

Also note that i was too lazy to test #if DEBUG stuff so it's broken
