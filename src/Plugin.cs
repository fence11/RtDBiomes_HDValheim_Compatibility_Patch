using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace RtDBiomesHDFix
{
    // HD Valheim swaps textures purely by texture name. RtDBiomes' Unity Tree Creator trees use atlases
    // literally named "diffuse"/"normal_specular", and HD ships its own "diffuse", so it paints that onto them.
    // HD also dedupes by material name, and 9 different RtD materials are called "Optimized Leaf Material",
    // so only the first one it meets breaks: that is why identical-looking trees differ.
    // Fix: HD leaves RtDBiomes' prefabs, materials and textures alone.
    // All three mods are optional; each fix runs only for the combination that needs it, and the
    // rtdhd_tree command is always available.
    [BepInPlugin(Guid, "RtDBiomes HD Valheim Fix", Version)]
    [BepInDependency(RtdGuid, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(HdGuid, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(SeasonsGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        const string Guid = "hexium.rtdbiomes_hdvalheim_fix";
        const string Version = "1.2.0";
        const string RtdGuid = "soloredis.rtdbiomes";
        const string HdGuid = "Badgers.HDValheimTextures";
        const string SeasonsGuid = "glitnir.valheimseasons";

        internal static ManualLogSource Log;
        static readonly HashSet<GameObject> rtdPrefabs = new HashSet<GameObject>(); // by object: names could collide with vanilla prefabs
        static readonly HashSet<Material> rtdMaterials = new HashSet<Material>();
        static readonly HashSet<Texture> rtdTextures = new HashSet<Texture>();
        static readonly Dictionary<Texture, string> textureOwner = new Dictionary<Texture, string>(); // first prefab using each texture
        static readonly HashSet<string> loggedSkips = new HashSet<string>();
        static readonly HashSet<string> rtdMaterialNames = new HashSet<string>();
        static HashSet<string> rtdOnlyMaterialNames = new HashSet<string>();
        static int skippedObjects, skippedMaterials;
        static readonly HashSet<string> skippedMatNames = new HashSet<string>();
        static FieldInfo processedMatsField;
        static bool active;

        void Awake()
        {
            Log = Logger;
            Log.LogInfo($"RtDBiomes HD Valheim Fix {Version} loading.");
            Harmony harmony = null;
            try
            {
                harmony = new Harmony(Guid);
                var rtd = Loaded(RtdGuid, "RtDBiomes");
                var hd = Loaded(HdGuid, "HD Valheim Textures");
                var seasons = Loaded(SeasonsGuid, "ValheimSeasons");

                if (rtd == null)
                    Log.LogInfo("RtDBiomes is not installed, no fixes needed.");
                else if (hd == null)
                    // RtDBiomes + Seasons works on its own (broken Winter leaves were stale Seasons cache files).
                    Log.LogInfo("HD Valheim Textures is not installed, no fixes needed.");
                else if (CollectRtdAssets(rtd.Instance))
                {
                    Log.LogInfo("HD Valheim Textures found: applying the HD Valheim fix.");
                    ApplyHdFix(harmony);
                    // With HD, Seasons could build a seasonal "diffuse" from HD's texture and reuse it, by name, on RtD leaves.
                    if (seasons != null) { Log.LogInfo("ValheimSeasons found: applying the Seasons fix."); RenameTexturesForSeasons(); }
                    else Log.LogInfo("ValheimSeasons is not installed, no Seasons fix needed.");
                }
            }
            catch (Exception e)
            {
                Log.LogError($"Unexpected error while loading, fixes disabled: {e}");
            }

            // Always available, whichever mods are installed.
            try { (harmony ?? new Harmony(Guid)).CreateClassProcessor(typeof(Diagnostics)).Patch(); }
            catch (Exception e) { Log.LogError($"Could not add diagnostic console command: {e}"); }
        }

        static BepInEx.PluginInfo Loaded(string guid, string name)
        {
            if (Chainloader.PluginInfos.TryGetValue(guid, out var info) && info.Instance != null)
            {
                Log.LogInfo($"Found {name} {info.Metadata.Version}.");
                return info;
            }
            return null;
        }

        static void ApplyHdFix(Harmony harmony)
        {
            var replacer = AccessTools.TypeByName("NS_HDValheimTextures.TextureReplacer");
            if (replacer == null) { Log.LogError("HD Valheim class TextureReplacer not found (HD Valheim changed?). HD Valheim fix disabled."); return; }
            processedMatsField = AccessTools.Field(replacer, "m_ProcessedMats");
            if (processedMatsField == null) Log.LogWarning("HD Valheim field m_ProcessedMats not found; vanilla materials sharing a name with an RtDBiomes material may miss HD textures.");
            PatchOrLog(harmony, replacer, "ReplaceTextures", nameof(ReplaceTexturesPrefix), nameof(ReplaceTexturesPostfix));
            PatchOrLog(harmony, replacer, "ReplaceMaterialTextures", nameof(ReplaceMaterialTexturesPrefix));
            PatchOrLog(harmony, typeof(ZNetScene), "Awake", nameof(ZNetSceneAwakePrefix), nameof(ZNetSceneAwakePostfix));
            active = true;
            Log.LogInfo("HD Valheim fix active.");
        }

        static bool CollectRtdAssets(object rtdPlugin)
        {
            var bundle = AccessTools.Field(rtdPlugin.GetType(), "MyAssets")?.GetValue(rtdPlugin);
            if (bundle == null) { Log.LogError("RtDBiomes asset bundle (field MyAssets) not found or not loaded. Fixes disabled."); return false; }

            // LoadAllAssets via reflection so we don't need UnityEngine.AssetBundleModule as a reference.
            var loadAll = bundle.GetType().GetMethod("LoadAllAssets", new[] { typeof(Type) });
            if (loadAll == null) { Log.LogError("AssetBundle.LoadAllAssets(Type) not found. Fixes disabled."); return false; }
            UnityEngine.Object[] Load(Type t)
            {
                try { return (UnityEngine.Object[])loadAll.Invoke(bundle, new object[] { t }) ?? new UnityEngine.Object[0]; }
                catch (Exception e) { Log.LogError($"Could not load {t.Name} assets from RtDBiomes bundle: {e}"); return new UnityEngine.Object[0]; }
            }

            // Load each prefab by path: that returns the prefab itself. Don't require "no parent": in game most RtD
            // prefabs already sit under a container object (Jotunn), and that filter silently dropped ~500 of them,
            // including both Red Oaks.
            var prefabs = new List<GameObject>();
            var parents = new Dictionary<string, int>();
            try
            {
                var names = (string[])bundle.GetType().GetMethod("GetAllAssetNames", Type.EmptyTypes).Invoke(bundle, null);
                var loadOne = bundle.GetType().GetMethod("LoadAsset", new[] { typeof(string), typeof(Type) });
                int failed = 0, missing = 0;
                foreach (var path in names)
                {
                    if (!path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        if (!(loadOne.Invoke(bundle, new object[] { path, typeof(GameObject) }) is GameObject g) || g == null) { missing++; continue; }
                        if (!rtdPrefabs.Add(g)) continue;
                        prefabs.Add(g);
                        var parent = g.transform.parent ? g.transform.parent.name : "(none)";
                        parents[parent] = parents.TryGetValue(parent, out var n) ? n + 1 : 1;
                    }
                    catch (Exception e) { if (failed++ < 5) Log.LogWarning($"Could not load RtDBiomes prefab {path}: {e.InnerException?.Message ?? e.Message}"); }
                }
                Log.LogInfo($"Prefabs: loaded {prefabs.Count} of the bundle's {names.Length} assets by path ({missing} empty, {failed} failed). " +
                    $"Parents: {string.Join(", ", parents.Select(kv => $"{kv.Key} x{kv.Value}"))}");
            }
            catch (Exception e) { Log.LogError($"Could not load RtDBiomes prefabs by path, some RtDBiomes trees may stay unprotected: {e}"); }

            if (prefabs.Count == 0)
            {
                Log.LogWarning("Falling back to LoadAllAssets for prefabs (may miss some).");
                foreach (var o in Load(typeof(GameObject))) if (o is GameObject g && g.transform.parent == null && rtdPrefabs.Add(g)) prefabs.Add(g);
            }
            foreach (var o in Load(typeof(Material))) if (o is Material m) AddMaterial(m);
            foreach (var o in Load(typeof(Texture2D))) if (o is Texture t) rtdTextures.Add(t);
            Log.LogInfo($"Before reading renderers: {rtdMaterials.Count} materials, {rtdTextures.Count} textures from the bundle asset list.");

            // The bundle's asset list leaves out materials that are only pulled in by prefabs (e.g. every
            // "Optimized Leaf Material"), so collect what the prefabs' renderers actually use.
            int renderers = 0;
            foreach (var prefab in prefabs)
            {
                try
                {
                    foreach (var r in prefab.GetComponentsInChildren<Renderer>(true))
                    {
                        renderers++;
                        foreach (var m in r.sharedMaterials) if (m != null) AddMaterial(m, prefab.name);
                    }
                }
                catch (Exception e) { Log.LogWarning($"Could not read renderers of RtDBiomes prefab {SafeName(prefab)}: {e.Message}"); }
            }
            Log.LogInfo($"Read {renderers} renderers from RtDBiomes prefabs.");
            Log.LogInfo($"RtDBiomes bundle: {rtdPrefabs.Count} prefabs, {rtdMaterials.Count} materials, {rtdTextures.Count} textures will be protected.");

            if (rtdPrefabs.Count == 0 && rtdMaterials.Count == 0)
            { Log.LogError("Nothing found in the RtDBiomes bundle. Fixes disabled."); return false; }
            return true;
        }

        static void AddMaterial(Material m, string owner = null)
        {
            bool isNew = rtdMaterials.Add(m);
            if (isNew) rtdMaterialNames.Add(BaseName(m.name));
            if (!isNew && owner == null) return;
            try
            {
                foreach (var prop in m.GetTexturePropertyNames())
                {
                    var tex = m.GetTexture(prop);
                    if (tex == null) continue;
                    rtdTextures.Add(tex);
                    if (owner != null && !textureOwner.ContainsKey(tex)) textureOwner[tex] = owner;
                }
            }
            catch (Exception e) { Log.LogWarning($"Could not read textures of RtDBiomes material {SafeName(m)}: {e.Message}"); }
        }

        // ValheimSeasons caches its seasonal textures by the original texture's NAME (memory and disk), so all 20
        // RtD textures called "diffuse" (and vanilla's) share one seasonal texture: whichever was painted first.
        // Seasons maps generated textures back to originals by object, so unique names fix it without side effects.
        // Names stay stable between sessions (texture name + first prefab using it), so Seasons' disk cache keeps working.
        static void RenameTexturesForSeasons()
        {
            try
            {
                var used = new HashSet<string>();
                int renamed = 0, skipped = 0;
                // Sort for stable names across sessions (HashSet order isn't guaranteed).
                foreach (var tex in rtdTextures.Where(t => t != null).OrderBy(t => t.name, StringComparer.Ordinal)
                             .ThenBy(t => textureOwner.TryGetValue(t, out var o) ? o : "~", StringComparer.Ordinal).ThenBy(t => t.width).ToList())
                {
                    try
                    {
                        // Jotunn placeholders get swapped for vanilla textures later; never rename those.
                        if (tex.name.StartsWith("JVLmock_") || tex.name.Contains("@")) { skipped++; continue; }
                        var baseName = tex.name + "@" + (textureOwner.TryGetValue(tex, out var owner) ? owner : "RtD");
                        var name = baseName;
                        for (int i = 2; !used.Add(name); i++) name = baseName + "#" + i;
                        tex.name = name;
                        renamed++;
                    }
                    catch (Exception e) { Log.LogWarning($"Could not rename RtDBiomes texture {SafeName(tex)}: {e.Message}"); }
                }
                Log.LogInfo($"Seasons fix: gave {renamed} RtDBiomes textures unique names (e.g. 'diffuse' -> 'diffuse@Oak1_RtD'), {skipped} skipped.");
            }
            catch (Exception e) { Log.LogError($"Seasons fix failed, RtDBiomes leaves may look wrong in Spring, Fall and Winter: {e}"); }
        }

        static void PatchOrLog(Harmony harmony, Type type, string method, string prefix, string postfix = null)
        {
            try
            {
                var target = AccessTools.Method(type, method);
                if (target == null) { Log.LogError($"{type.Name}.{method} not found, that part of the fix is disabled."); return; }
                harmony.Patch(target,
                    prefix: prefix == null ? null : new HarmonyMethod(typeof(Plugin), prefix),
                    postfix: postfix == null ? null : new HarmonyMethod(typeof(Plugin), postfix));
                Log.LogInfo($"Patched {type.Name}.{method}.");
            }
            catch (Exception e)
            {
                Log.LogError($"Failed to patch {type.Name}.{method}: {e}");
            }
        }

        // Skipping the whole object (not just its materials) also keeps RtD material names out of HD's
        // "already processed" list, so vanilla materials with the same name (e.g. swamptree1_bark) still get HD.
        static bool ReplaceTexturesPrefix(GameObject go)
        {
            try
            {
                if (go == null) return true;
                for (var t = go.transform; t != null; t = t.parent)
                {
                    if (!rtdPrefabs.Contains(t.gameObject)) continue;
                    skippedObjects++;
                    if (loggedSkips.Add("go:" + t.name)) Log.LogDebug($"Skipping HD texture replacement for RtDBiomes object {t.name}");
                    return false;
                }
            }
            catch (Exception e) { Log.LogWarning($"Error checking object {SafeName(go)}, letting HD Valheim handle it: {e.Message}"); }
            return true;
        }

        // HD marks a material name as done even when we skipped it; un-mark it so a vanilla material
        // with the same name (e.g. swamptree1_bark, stone) still gets HD textures.
        static void ReplaceTexturesPostfix(object __instance)
        {
            try
            {
                if (skippedMatNames.Count == 0) return;
                if (processedMatsField?.GetValue(__instance) is List<string> list) list.RemoveAll(skippedMatNames.Contains);
            }
            catch (Exception e) { Log.LogWarning($"Could not clean HD processed-material list: {e.Message}"); }
        }

        static bool ReplaceMaterialTexturesPrefix(Material mat, ref List<string> __result)
        {
            try
            {
                if (mat == null || !IsRtdMaterial(mat)) return true;
                skippedMaterials++;
                skippedMatNames.Add(mat.name);
                if (loggedSkips.Add("mat:" + mat.name)) Log.LogDebug($"Skipping HD texture replacement for RtDBiomes material {mat.name}");
                __result = new List<string>();
                return false;
            }
            catch (Exception e)
            {
                Log.LogWarning($"Error checking material {SafeName(mat)}, letting HD Valheim handle it: {e.Message}");
                return true;
            }
        }

        internal static bool IsRtd(Material mat) => mat != null && IsRtdMaterial(mat);
        internal static bool IsRtdTexture(Texture t) => t != null && rtdTextures.Contains(t);

        static string BaseName(string name)
        {
            const string suffix = " (Instance)";
            while (name.EndsWith(suffix)) name = name.Substring(0, name.Length - suffix.Length);
            return name;
        }

        // Runs before HD's ZNetScene pass: material names also used by non-RtD prefabs (e.g. swamptree1_bark, stone)
        // must not be matched by name, or those vanilla objects would lose their HD textures.
        [HarmonyPriority(Priority.First)]
        static void ZNetSceneAwakePrefix(ZNetScene __instance)
        {
            try
            {
                var shared = new HashSet<string>();
                foreach (var prefab in __instance.m_prefabs)
                {
                    if (prefab == null || rtdPrefabs.Contains(prefab)) continue;
                    foreach (var r in prefab.GetComponentsInChildren<Renderer>(true))
                        foreach (var m in r.sharedMaterials)
                            if (m != null && rtdMaterialNames.Contains(BaseName(m.name)) && !rtdMaterials.Contains(m)) shared.Add(BaseName(m.name));
                }
                rtdOnlyMaterialNames = new HashSet<string>(rtdMaterialNames);
                rtdOnlyMaterialNames.ExceptWith(shared);
                Log.LogInfo($"Matching {rtdOnlyMaterialNames.Count} RtDBiomes material names (and their copies); {shared.Count} names also used by other objects are matched by object only: {string.Join(", ", shared)}");
            }
            catch (Exception e)
            {
                Log.LogError($"Could not build RtDBiomes material name list, copies of RtDBiomes materials may still get HD textures: {e}");
            }
        }

        static bool IsRtdMaterial(Material mat)
        {
            if (rtdMaterials.Contains(mat)) return true;
            // Copies like "Optimized Leaf Material2 (Instance)" are new objects, and RtD's textures can't be listed at
            // startup (its shaders are still Jotunn placeholders then), so also match by name.
            if (rtdOnlyMaterialNames.Contains(BaseName(mat.name))) return true;
            foreach (var prop in mat.GetTexturePropertyNames())
            {
                var tex = mat.GetTexture(prop);
                if (tex != null && rtdTextures.Contains(tex)) return true;
            }
            return false;
        }

        // Runs after HD's own ZNetScene.Awake postfix (Priority.Last), when its main pass is done.
        [HarmonyPriority(Priority.Last)]
        static void ZNetSceneAwakePostfix()
        {
            try
            {
                if (!active) return;
                Log.LogInfo($"Protected {skippedObjects} RtDBiomes objects and {skippedMaterials} RtDBiomes materials from HD Valheim so far.");
                CheckForLeaks();
            }
            catch (Exception e) { Log.LogWarning($"Error writing summary: {e.Message}"); }
        }

        // Warns if any RtD material still ended up with a texture that isn't RtD's own (i.e. something replaced it).
        static void CheckForLeaks()
        {
            int leaks = 0;
            // All loaded materials, so runtime copies ("... (Instance)") are checked too.
            foreach (var mat in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (mat == null || !IsRtdMaterial(mat)) continue;
                foreach (var prop in mat.GetTexturePropertyNames())
                {
                    var tex = mat.GetTexture(prop);
                    if (tex == null || rtdTextures.Contains(tex) || tex.name.StartsWith("JVLmock_")) continue;
                    // Vanilla textures swapped in by Jotunn mocks are expected; HD textures are DXT5 with 16x aniso.
                    if (tex is Texture2D t2 && t2.format == TextureFormat.DXT5 && t2.anisoLevel == 16)
                    {
                        leaks++;
                        Log.LogWarning($"RtDBiomes material '{mat.name}' {prop} is using HD texture '{tex.name}' - something bypassed the fix.");
                    }
                }
            }
            if (leaks == 0) Log.LogInfo("Check passed: no RtDBiomes material is using an HD Valheim texture.");
        }

        static string SafeName(UnityEngine.Object o)
        {
            try { return o ? o.name : "null"; } catch { return "?"; }
        }
    }
}
