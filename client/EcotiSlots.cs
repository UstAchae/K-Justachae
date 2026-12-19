using System.Collections.Generic;
using System.IO;
using EFT.UI.DragAndDrop;
using UnityEngine;

namespace EcotiFusion;

// The ECOTI on its host goggles. The hosts' models have no node for the clip-on's slots (mod_ecoti on the PVS-14,
// mod_ecoti_000 / _001 on WTT's PVS-31A and the GPNVG-18's inner tubes), and the game leaves out a slot whose node it can't find: one is added before
// the game attaches the mods, under the node and at the pose the server's db gives (server/db/items.json "hosts", built
// into this DLL: one source for both). The objective's marker (ecoti_thermal_lens) of every ECOTI model made or placed
// is noted, the lens camera stands at the one nearest the eye.
internal static class EcotiSlots
{
    internal const string EcotiId = "6a4e0c0b0000000000000001";

    private struct NodePose
    {
        public string Parent;
        public Vector3 Pos;
        public Quaternion Rot;
    }
    // host template -> its ECOTI slots and their nodes
    private static Dictionary<string, Dictionary<string, NodePose>>? _hosts;
    private static readonly HashSet<string> _logged = new HashSet<string>();

    private static Dictionary<string, Dictionary<string, NodePose>> Hosts()
    {
        if (_hosts != null)
            return _hosts;
        _hosts = new Dictionary<string, Dictionary<string, NodePose>>();
        try
        {
            using Stream? s = typeof(EcotiSlots).Assembly.GetManifestResourceStream("ecoti_items.json");
            if (s == null)
            {
                EnvgFusionPlugin.Log?.LogWarning("ECOTI: the hosts' table is missing from the DLL");
                return _hosts;
            }
            using var reader = new StreamReader(s);
            var db = Newtonsoft.Json.Linq.JObject.Parse(reader.ReadToEnd());
            if (db["hosts"] is Newtonsoft.Json.Linq.JArray hosts)
                foreach (var host in hosts)
                {
                    string? id = (string?)host["id"];
                    if (id == null || host["nodes"] is not Newtonsoft.Json.Linq.JObject nodes)
                        continue;
                    var slots = new Dictionary<string, NodePose>();
                    foreach (var node in nodes.Properties())
                    {
                        var pos = node.Value["pos"];
                        var rot = node.Value["rot"];
                        if (pos == null || rot == null)
                            continue;
                        slots[node.Name] = new NodePose
                        {
                            Parent = (string?)node.Value["parent"] ?? "",
                            Pos = new Vector3((float)pos[0]!, (float)pos[1]!, (float)pos[2]!),
                            Rot = new Quaternion((float)rot[0]!, (float)rot[1]!, (float)rot[2]!, (float)rot[3]!),
                        };
                    }
                    _hosts[id] = slots;
                }
            EnvgFusionPlugin.Log?.LogInfo("ECOTI: " + _hosts.Count + " host goggle(s) known");
        }
        catch (System.Exception e)
        {
            EnvgFusionPlugin.Log?.LogWarning("ECOTI: reading the hosts' table failed: " + e.Message);
        }
        return _hosts;
    }

    internal static bool IsHost(EFT.InventoryLogic.Item? item) => item != null && Hosts().ContainsKey(item.TemplateId.ToString());
    internal static bool IsEcoti(EFT.InventoryLogic.Item? item) => item != null && item.TemplateId.ToString() == EcotiId;

    // the ECOTI's slot on this goggle that holds one, else null (a few slots: no allocation)
    internal static string? EcotiSlotOf(EFT.InventoryLogic.Item? host)
    {
        if (host is not EFT.InventoryLogic.CompoundItem compound || compound.Slots == null)
            return null;
        foreach (EFT.InventoryLogic.Slot slot in compound.Slots)
            if (slot != null && slot.ID.StartsWith("mod_ecoti", System.StringComparison.OrdinalIgnoreCase) && IsEcoti(slot.ContainedItem))
                return slot.ID;
        return null;
    }

    internal static void Patch(HarmonyLib.Harmony harmony)
    {
        int patched = 0;
        var attach = HarmonyLib.AccessTools.Method(typeof(EFT.ObjectsFactory), "AttachMods");
        if (attach != null)
            try { harmony.Patch(attach, prefix: new HarmonyLib.HarmonyMethod(typeof(EcotiSlots), nameof(BeforeAttach))); patched++; } catch (System.Exception e) { EnvgFusionPlugin.Log?.LogWarning("ECOTI: AttachMods not hooked: " + e.Message); }
        var insert = HarmonyLib.AccessTools.Method(typeof(ContainerCollectionView.SlotView), nameof(ContainerCollectionView.SlotView.InsertItem));
        if (insert != null)
            try { harmony.Patch(insert, postfix: new HarmonyLib.HarmonyMethod(typeof(EcotiSlots), nameof(AfterInsert))); patched++; } catch (System.Exception e) { EnvgFusionPlugin.Log?.LogWarning("ECOTI: InsertItem not hooked: " + e.Message); }
        var post = new HarmonyLib.HarmonyMethod(typeof(EcotiSlots), nameof(AfterMade));
        foreach (string name in new[] { "CreateItem", "CreateLootPrefab", "CreateCleanLootPrefab" })
            foreach (var m in typeof(EFT.ObjectsFactory).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static))
            {
                if (m.Name != name || m.ReturnType != typeof(GameObject))
                    continue;
                var ps = m.GetParameters();
                if (ps.Length == 0 || ps[0].ParameterType != typeof(EFT.InventoryLogic.Item))
                    continue;
                try { harmony.Patch(m, postfix: post); patched++; } catch (System.Exception) { }
            }
        var made = HarmonyLib.AccessTools.Method(typeof(EFT.ObjectsFactory), "CreateItemAsync");
        if (made != null && made.ReturnType == typeof(System.Threading.Tasks.Task<GameObject>))
            try { harmony.Patch(made, postfix: new HarmonyLib.HarmonyMethod(typeof(EcotiSlots), nameof(AfterMadeAsync))); patched++; } catch (System.Exception) { }
        EnvgFusionPlugin.Log?.LogInfo("ECOTI: slots and models hooked (" + patched + " places)");
    }

    // a host goggle whose model has no node for an ECOTI slot: one added under its node, at the db's pose
    private static void BeforeAttach(EFT.InventoryLogic.ContainerCollection __0, ContainerCollectionView __1)
    {
        try
        {
            if (__0 is not EFT.InventoryLogic.CompoundItem compound || compound.Slots == null || __1 == null || __1.GameObject == null)
                return;
            if (!Hosts().TryGetValue(compound.TemplateId.ToString(), out var nodes))
                return;
            Transform root = __1.GameObject.transform;
            foreach (EFT.InventoryLogic.Slot slot in compound.Slots)
            {
                if (slot == null || !nodes.TryGetValue(slot.ID, out NodePose pose))
                    continue;
                if (Deep(root, slot.ID) != null)
                    continue;
                Transform parent = pose.Parent.Length > 0 ? Deep(root, pose.Parent) ?? root : root;
                var node = new GameObject(slot.ID);
                node.transform.SetParent(parent, false);
                node.transform.localPosition = pose.Pos;
                node.transform.localRotation = pose.Rot;
                if (_logged.Add("node/" + compound.TemplateId + "/" + slot.ID))
                    EnvgFusionPlugin.Log?.LogInfo("ECOTI: host " + compound.TemplateId + " (" + __1.GameObject.name + ") had no " + slot.ID + " node: one added under " + parent.name);
            }
        }
        catch (System.Exception e) { EnvgFusionPlugin.Log?.LogWarning("ECOTI: adding the slot node failed: " + e.Message); }
    }

    // ---- the objective's marker of every ECOTI model made or placed (the worn one is the one at the eye) ----
    internal static readonly HashSet<Transform> LensMarkers = new HashSet<Transform>();
    private static void NoteLens(Transform root)
    {
        Transform? marker = root.name == "ecoti_thermal_lens" ? root : Deep(root, "ecoti_thermal_lens");
        if (marker != null)
            LensMarkers.Add(marker);
    }

    private static void AfterInsert(ContainerCollectionView.SlotView __instance, EFT.InventoryLogic.Item item, GameObject itemView)
    {
        try
        {
            if (item == null || itemView == null)
                return;
            EnvgFusion.GlassDirty = true;
            if (IsEcoti(item) || IsHost(item))
                NoteLens(itemView.transform);
        }
        catch (System.Exception) { }
    }

    private static void AfterMade(EFT.InventoryLogic.Item __0, GameObject __result)
    {
        try
        {
            if (__0 != null && __result != null && (IsEcoti(__0) || IsHost(__0)))
                NoteLens(__result.transform);
        }
        catch (System.Exception) { }
    }

    private static void AfterMadeAsync(EFT.InventoryLogic.Item __0, ref System.Threading.Tasks.Task<GameObject> __result)
    {
        if (__0 != null && __result != null && (IsEcoti(__0) || IsHost(__0)))
            __result = FinishMade(__0, __result);
    }
    private static async System.Threading.Tasks.Task<GameObject> FinishMade(EFT.InventoryLogic.Item item, System.Threading.Tasks.Task<GameObject> making)
    {
        GameObject model = await making;
        if (model != null)
            AfterMade(item, model);
        return model;
    }

    // the first node of that name under root (not root itself), breadth first
    private static readonly List<Transform> _queue = new List<Transform>();
    private static Transform? Deep(Transform root, string name)
    {
        _queue.Clear();
        _queue.Add(root);
        for (int i = 0; i < _queue.Count; i++)
        {
            Transform t = _queue[i];
            if (i > 0 && string.Equals(t.name, name, System.StringComparison.OrdinalIgnoreCase))
            {
                _queue.Clear();
                return t;
            }
            for (int c = 0; c < t.childCount; c++)
                _queue.Add(t.GetChild(c));
        }
        _queue.Clear();
        return null;
    }
}
