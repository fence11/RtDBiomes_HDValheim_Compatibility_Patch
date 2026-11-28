# RtDBiomes HD Valheim Fix

Compatibility patch between [**RtDBiomes**](https://thunderstore.io/c/valheim/p/Soloredis/RtDBiomes/) and [**Willybach's HD Valheim Textures**](https://www.nexusmods.com/valheim/mods/1030), with optional support for [**Morgnar's ValheimSeasons**](https://valheim.hexium.gg/mods/Morgnar/ValheimSeasons).

## The problem

With both mods installed, some RtDBiomes trees (oaks, cottonwoods, pines, red pines, blossoms and others) show broken leaves: solid dark triangle cards, or leaves covered in a mossy ground texture. Trees of the same kind growing side by side can look different.

HD Valheim decides which texture to replace by the texture's name. Many RtDBiomes tree textures are simply called `diffuse` and `normal_specular`, and HD Valheim has its own texture called `diffuse`, so it puts that onto RtDBiomes leaves. HD Valheim also handles each material name only once, and RtDBiomes has several different materials with the same name. That is why only some trees break.

## The fix

HD Valheim no longer changes RtDBiomes' own objects, materials and textures, so they look the way RtDBiomes made them. Vanilla objects still get HD textures as usual.
If something still has wrong textures applied, make sure to delete the stale cache (from the mod itself and/or Gale).

## ValheimSeasons

RtDBiomes and ValheimSeasons work together without this patch. With HD Valheim installed as well, Seasons could build a seasonal version of HD Valheim's `diffuse` texture and, because it saves seasonal textures by name, reuse it on RtDBiomes leaves. When all three mods are installed, the fix gives RtDBiomes' textures unique names (for example `diffuse@Oak1_RtD`), so each tree gets its own seasonal texture.

If RtDBiomes leaves look blocky in one season, delete the `BepInEx/config/ValheimSeasons/cache` folder once. Seasons may still be using seasonal textures it saved before the fix was installed. It rebuilds the folder automatically.

## Install

Requires BepInExPack for Valheim. Fixes apply when RtDBiomes and HD Valheim Textures are both installed (plus the Seasons fix if ValheimSeasons is installed too); with any other combination the mod only logs that no fix is needed and adds the `rtdhd_tree` command. Put `RtDBiomesHDFix.dll` in `BepInEx/plugins`. Client-side only.

## Logs

Messages from this mod show in the BepInEx console and `LogOutput.log` as `[Info   :RtDBiomes HD Valheim Fix] ...`. At startup the log lists which of RtDBiomes, HD Valheim Textures and ValheimSeasons it found and which fixes it applies. With HD Valheim you will see `HD Valheim fix active.`, the RtDBiomes objects it protects, and `Check passed: no RtDBiomes material is using an HD Valheim texture.` once you load into a world. Errors explain what is missing if the fix had to turn itself off.

## Diagnostics

Open the console (F5), look straight at a tree and type `rtdhd_tree`, or type `rtdhd_tree <name>` (e.g. `rtdhd_tree Oak`) to log every object nearby with that in its name. Their meshes, materials, shaders and textures are written to `LogOutput.log`.
