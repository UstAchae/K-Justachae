using System;
using System.Collections.Generic;
using System.Text.Json;
using Diz.LanguageExtensions;
using EFT.InventoryLogic;
using UnityEngine;

namespace UstAchae.Justachae;

// The ECOTI on a goggle: the goggles' models have no bone for its slots, so each is given one as it is made, where the
// server's data says (items/ecoti/server/db/items.json "hosts"). One ECOTI to a goggle, before either tube of a pair.
internal static class EcotiSlots
{
    internal const string Prefix = "mod_ecoti";
    private const string EcotiId = "6a4e0c0b0000000000000001";

    private struct Bone { public string Name, Parent; public Vector3 Pos; public Quaternion Rot; }

    // By the goggle's model (its root's name), for the model is all there is to go by as it is made.
    private static readonly Dictionary<string, List<Bone>> Hosts = new();
    private static readonly Dictionary<string, string> Models = new()
    {
        ["57235b6f24597759bf5a30f1"] = "nvg_pvs_14",
        ["689b889473ebd6871805edd6"] = "nvg_l3_pvs31a",
        ["5c0558060db834001b735271"] = "nvg_l3_gpnvg-18_anvis",
    };

    internal static void ReadTable()
    {
        if (Il2.Table("ecoti_items.json") is not { } db)
            return;
        foreach (JsonElement host in db.GetProperty("hosts").EnumerateArray())
        {
            if (!Models.TryGetValue(Il2.Text(host, "id"), out string? model))
            {
                Plugin.Log?.LogWarning($"ECOTI: the model of {Il2.Text(host, "name")} is not known.");
                continue;
            }
            var bones = new List<Bone>();
            foreach (JsonProperty node in host.GetProperty("nodes").EnumerateObject())
                bones.Add(new Bone { Name = node.Name, Parent = Il2.Text(node.Value, "parent"), Pos = Il2.Vector(node.Value, "pos"), Rot = Il2.Turn(node.Value, "rot") });
            Hosts[model] = bones;
        }
    }

    internal static void Made(Transform root)
    {
        string name = root.name;
        if (!name.StartsWith("nvg_", StringComparison.Ordinal) || !Hosts.TryGetValue(name.Replace("(Clone)", "").Trim(), out List<Bone>? bones))
            return;
        foreach (Bone bone in bones)
        {
            if (Il2.Deep(root, bone.Name) != null)
                continue;
            Transform parent = Il2.Deep(root, bone.Parent) ?? root;
            Transform node = new GameObject(bone.Name).transform;
            node.SetParent(parent, false);
            node.localPosition = bone.Pos;
            node.localRotation = bone.Rot;
            node.gameObject.layer = parent.gameObject.layer;
            Il2.Once($"ECOTI: {name} given the bone {bone.Name}.");
        }
    }

    internal static bool IsEcoti(Item? item) => Il2.Kind(item) == EcotiId;

    // (The server's "conflicts with itself" is looked at by the game only on worn gear.)
    internal static void Check(Slot slot, Item item, ref Option<bool> result)
    {
        if (slot.ParentItem?.TryCast<CompoundItem>() is not { } goggle || goggle.Slots == null)
            return;
        foreach (Slot other in goggle.Slots)
        {
            if (other == null || Il2.Same(other, slot) || !other.ID.StartsWith(Prefix, StringComparison.Ordinal) || other.ContainedItem is not { } there || Il2.Same(there, item))
                continue;
            result = new Option<bool>(false, new Slot.ConflictingSlotBlockedError(item, slot, other));
            return;
        }
    }
}
