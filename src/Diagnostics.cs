using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace RtDBiomesHDFix
{
    // Console command "rtdhd_tree": logs everything the object you're looking at renders with,
    // so a broken tree can be compared with a correct one in LogOutput.log.
    [HarmonyPatch(typeof(Terminal), "InitTerminal")]
    static class Diagnostics
    {
        static bool registered;

        static void Postfix()
        {
            if (registered) return;
            try
            {
                new Terminal.ConsoleCommand("rtdhd_tree", "[RtDBiomes HD fix] Log render details of the object you look at, or 'rtdhd_tree <name>' for every object nearby whose name contains <name>", args =>
                {
                    try
                    {
                        var filter = args.Args != null && args.Args.Length > 1 ? string.Join(" ", args.Args.Skip(1)) : null;
                        var found = filter == null ? FindLookedAt() : FindByName(filter);
                        if (found.Count == 0) { args.Context?.AddString(filter == null ? "rtdhd_tree: nothing in view within 150m." : $"rtdhd_tree: nothing named '{filter}' within 150m."); return; }
                        foreach (var go in found) Plugin.Log.LogInfo(Describe(go));
                        args.Context?.AddString($"rtdhd_tree: logged {found.Count} object(s) ({string.Join(", ", found.Select(g => g.name).Distinct())}) to LogOutput.log");
                    }
                    catch (Exception e) { Plugin.Log.LogError($"rtdhd_tree failed: {e}"); args.Context?.AddString("rtdhd_tree failed, see log."); }
                });
                registered = true;
                Plugin.Log.LogInfo("Console command rtdhd_tree registered.");
            }
            catch (Exception e) { Plugin.Log.LogError($"Could not register console command: {e}"); }
        }

        static Transform Cam() => GameCamera.instance ? GameCamera.instance.transform : Camera.main?.transform;

        // Root of a world object: the ZNetView owner if any, else the top of the hierarchy.
        static GameObject RootOf(Component c)
        {
            var nv = c.GetComponentInParent<ZNetView>();
            return nv ? nv.gameObject : c.transform.root.gameObject;
        }

        // Nearest renderer whose bounds the view ray passes through (no physics/colliders needed).
        static List<GameObject> FindLookedAt()
        {
            var cam = Cam();
            var result = new List<GameObject>();
            if (cam == null) return result;
            var ray = new Ray(cam.position, cam.forward);
            Renderer best = null;
            float bestDist = 150f;
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (r == null || !r.isVisible || r.GetComponentInParent<Player>()) continue;
                if (r.bounds.IntersectRay(ray, out var d) && d > 0.5f && d < bestDist) { bestDist = d; best = r; }
            }
            if (best != null) result.Add(RootOf(best));
            return result;
        }

        static List<GameObject> FindByName(string filter)
        {
            var cam = Cam();
            var pos = cam ? cam.position : Vector3.zero;
            return UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None)
                .Where(r => r != null)
                .Select(RootOf)
                .Distinct()
                .Where(g => g.name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 && Vector3.Distance(g.transform.position, pos) < 150f)
                .OrderBy(g => Vector3.Distance(g.transform.position, pos))
                .Take(10)
                .ToList();
        }

        static string Describe(GameObject go)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"=== rtdhd_tree: {go.name} id={go.GetInstanceID()} pos={go.transform.position} scale={go.transform.localScale} parent='{(go.transform.parent ? go.transform.parent.name : "none")}'");
            sb.AppendLine($"  Components: {string.Join(", ", go.GetComponents<Component>().Select(c => c ? c.GetType().Name + (c is Behaviour b && !b.enabled ? "(off)" : "") : "missing"))}");
            var lod = go.GetComponent<LODGroup>();
            if (lod) sb.AppendLine($"  LODGroup enabled={lod.enabled} fade={lod.fadeMode} crossfade={lod.animateCrossFading} size={lod.size} lods=[{string.Join("; ", lod.GetLODs().Select(l => $"{l.screenRelativeTransitionHeight}:{string.Join("/", l.renderers.Select(x => x ? x.name : "null"))}"))}]");
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                var mf = r.GetComponent<MeshFilter>();
                var mesh = mf ? mf.sharedMesh : (r as SkinnedMeshRenderer)?.sharedMesh;
                sb.AppendLine($"  Renderer {r.GetType().Name} '{r.name}' enabled={r.enabled} active={r.gameObject.activeInHierarchy} propertyBlock={r.HasPropertyBlock()}" +
                    $" mesh='{(mesh ? mesh.name : "none")}' meshId={(mesh ? mesh.GetInstanceID() : 0)} verts={(mesh ? mesh.vertexCount.ToString() : "?")} subMeshes={(mesh ? mesh.subMeshCount : 0)} readable={(mesh && mesh.isReadable)}" +
                    $" meshBounds={(mesh ? mesh.bounds.ToString() : "-")} worldBounds={r.bounds} lossyScale={r.transform.lossyScale} shadows={r.shadowCastingMode} layer={r.gameObject.layer}");
                var block = new MaterialPropertyBlock();
                if (r.HasPropertyBlock()) r.GetPropertyBlock(block);
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null) { sb.AppendLine("    Material null"); continue; }
                    sb.AppendLine($"    Material '{m.name}' id={m.GetInstanceID()} rtd={Plugin.IsRtd(m)} shader='{(m.shader ? m.shader.name : "null")}' queue={m.renderQueue}" +
                        $" cutoff={(m.HasProperty("_Cutoff") ? m.GetFloat("_Cutoff").ToString() : "-")} keywords=[{string.Join(",", m.shaderKeywords)}]");
                    foreach (var prop in m.GetTexturePropertyNames())
                    {
                        var t = m.GetTexture(prop);
                        var bt = r.HasPropertyBlock() ? block.GetTexture(prop) : null;
                        if (t == null && bt == null) continue;
                        sb.AppendLine($"      {prop}: {Tex(t)} rtdTex={Plugin.IsRtdTexture(t)} st={m.GetTextureScale(prop)}/{m.GetTextureOffset(prop)}" +
                            (bt != null ? $" BLOCK-OVERRIDE: {Tex(bt)}" : ""));
                    }
                }
            }
            return sb.ToString();
        }

        static string Tex(Texture t)
        {
            if (t == null) return "null";
            var t2 = t as Texture2D;
            return $"'{t.name}' id={t.GetInstanceID()} {t.width}x{t.height} {(t2 ? t2.format.ToString() : t.GetType().Name)} aniso={t.anisoLevel} mips={t.mipmapCount}";
        }
    }
}
