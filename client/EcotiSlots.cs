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

    // The ECOTI on this goggle, null when it has none.
    private static Item? In(Item? goggle)
    {
        if (goggle?.TryCast<CompoundItem>() is not { } compound || compound.Slots == null)
            return null;
        foreach (Slot slot in compound.Slots)
            if (slot != null && slot.ID.StartsWith(Prefix, StringComparison.Ordinal) && slot.ContainedItem is { } there && IsEcoti(there))
                return there;
        return null;
    }

    internal static bool On(Item goggle) => In(goggle) != null;

    // ---- its model on the worn goggle, for the eyepieces ----
    private static readonly List<(Item Of, Transform Model)> Seen = new();
    private static Transform? _fitted;
    private static IntPtr _fittedOn;
    private static int _lookAt;

    internal static void Inserted(Item item, Transform model)
    {
        if (!IsEcoti(item))
            return;
        for (int i = Seen.Count - 1; i >= 0; i--)
            if (Seen[i].Model == null || Il2.Same(Seen[i].Model, model))
                Seen.RemoveAt(i);
        Seen.Add((item, model));
        _lookAt = 0;
    }

    internal static Transform? Fitted(Item? goggle, EFT.Player? wearer)
    {
        if (goggle == null || wearer == null)
            return null;
        if (_fitted != null && _fittedOn == goggle.Pointer && _fitted.gameObject.activeInHierarchy)
            return _fitted;
        // (looked for a few times a second until it is there: the game makes the model a little after)
        if (_fittedOn == goggle.Pointer && Time.frameCount < _lookAt)
            return null;
        _lookAt = Time.frameCount + 15;
        _fittedOn = goggle.Pointer;
        _fitted = null;
        Item? own = In(goggle);
        Transform head = wearer.transform;
        foreach ((Item of, Transform model) in Seen)
            if (model != null && Il2.Same(of, own) && model.gameObject.activeInHierarchy && model.IsChildOf(head))
                _fitted = model;
        return _fitted;
    }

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
