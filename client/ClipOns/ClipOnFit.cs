using System;
using System.Collections.Generic;
using EFT.CameraControl;
using UnityEngine;

namespace UstAchae.Justachae;

// Slides a clip-on along the rail so that its rear end butts against the front of the sight behind it on the same weapon: a
// magnified scope, a red dot or holographic sight, or, with no sight in them, the rings or riser that would carry one. With
// nothing behind it, it stays where its slot put it. On a riser, or a stack of them, the lowest one slides and carries the rest.
// Done when a part goes on or off its weapon, once at the end of that frame: a weapon is put together branch by branch.
internal static class ClipOnFit
{
    private const string RiserMarker = "clipon_riser";
    private const float Gap = 0.001f;
    // Forward slots that only take lasers can sit well ahead of the scope, so the reach back is long.
    private const float MinShift = -0.45f, MaxShift = 0.30f;
    // A sight or mount counts when it sits this close to the clip-on's centreline: canted and offset ones are farther out.
    private const float SideTolerance = 0.035f;

    // A model of ours that slides: its children as its prefab has them.
    internal sealed class Rig
    {
        internal Transform Root = null!;
        internal Transform[] Children = Array.Empty<Transform>();
        internal Vector3[] Baked = Array.Empty<Vector3>();
        internal float NearZ, MidZ;   // the rear end (toward the shooter) and the body's middle, not slid
        internal float Shifted;

        internal void Shift(float by)
        {
            if (Shifted == by)
                return;
            Shifted = by;
            for (int i = 0; i < Children.Length; i++)
                if (Children[i] != null)
                    Children[i].localPosition = Baked[i] + new Vector3(0f, 0f, by);
        }
    }

    // the clip-ons' and the risers' items: the PVS-27, the PVS-30, the UTC XII and the risers all begin like this
    private static readonly string[] Items = { "67a0c0de50565327", "67a0c0de50565330", "67a0c0de50565c12", "67a0c0de52495345" };

    internal static bool IsOurs(EFT.InventoryLogic.Item item)
    {
        string kind = Il2.Kind(item);
        foreach (string start in Items)
            if (kind.StartsWith(start, StringComparison.Ordinal))
                return true;
        return false;
    }

    private static readonly List<Rig> Risers = new();
    private static readonly HashSet<ClipOn> Waiting = new();

    internal static Rig? RigOf(Transform model)
    {
        Transform mesh = model.Find(ClipOn.BodyNode);
        MeshFilter? filter = mesh != null ? mesh.GetComponent<MeshFilter>() : null;
        if (filter == null || filter.sharedMesh == null)
            return null;
        int count = model.childCount;
        var rig = new Rig { Root = model, Children = new Transform[count], Baked = new Vector3[count] };
        for (int i = 0; i < count; i++)
        {
            rig.Children[i] = model.GetChild(i);
            rig.Baked[i] = rig.Children[i].localPosition;
        }
        Bounds bounds = filter.sharedMesh.bounds;
        rig.NearZ = mesh!.localPosition.z + bounds.min.z;
        rig.MidZ = mesh.localPosition.z + bounds.center.z;
        return rig;
    }

    private static Rig? Riser(Transform model)
    {
        if (model.Find(RiserMarker) == null)
            return null;
        for (int i = Risers.Count - 1; i >= 0; i--)
        {
            if (Risers[i].Root == null)
                Risers.RemoveAt(i);
            else if (Il2.Same(Risers[i].Root, model))
                return Risers[i];
        }
        Rig? made = RigOf(model);
        if (made != null)
            Risers.Add(made);
        return made;
    }

    // The riser whose slot this one sits in, if any.
    private static Rig? RiserUnder(Transform item)
    {
        Transform slot = item.parent;
        Transform? owner = slot != null ? slot.parent : null;
        return owner != null ? Riser(owner) : null;
    }

    // ---- a part goes on or off ----
    internal static void Inserted(Transform bone, Transform model)
    {
        ClipOn? own = ClipOn.Seen(model);
        if (own != null)
            Again(own);
        else
            Riser(model)?.Shift(0f);
        if (ClipOn.All.Count > 0)
            Touched(bone, model, null);
    }

    internal static void Removing(Transform bone, Transform model)
    {
        if (ClipOn.All.Count == 0)
            return;
        // What goes away goes back to its prefab's place (the game uses the models again), and so do the risers a clip-on leaves.
        foreach (ClipOn one in ClipOn.All)
        {
            if (one.Root == null || !one.Root.IsChildOf(model))
                continue;
            one.Rig?.Shift(0f);
            for (Rig? riser = RiserUnder(one.Root); riser != null; riser = RiserUnder(riser.Root))
                riser.Shift(0f);
            one.Changed();
        }
        Touched(bone, model, model);
    }

    // Every clip-on on the weapon the part belongs to is fitted again.
    private static void Touched(Transform bone, Transform model, Transform? leaving)
    {
        Transform? weapon = null;
        foreach (ClipOn one in ClipOn.All)
        {
            if (one.Root == null)
                continue;
            if (leaving != null && one.Root.IsChildOf(leaving))
                continue;
            if (weapon == null)
                weapon = bone.GetComponentInParent<WeaponPrefab>(true) is { } w && w != null ? w.transform : model;
            if (one.Root.IsChildOf(weapon))
                Again(one);
        }
    }

    private static void Again(ClipOn one)
    {
        one.Changed();
        Waiting.Add(one);
    }

    // How much farther ahead of the sight the player wants it (m), the setting's: every clip-on is fitted again.
    private static float _apart;

    internal static void Apart(float by)
    {
        if (_apart == by)
            return;
        _apart = by;
        _picturesAt = Time.unscaledTime + PicturesAfter;
        foreach (ClipOn one in ClipOn.All)
            if (one.Root != null)
                Again(one);
    }

    // ---- the inventory's pictures of the weapons with one ----
    // The game keeps a picture by the item's number, and asks for it again when told that the item has changed: the distance
    // is part of the number, and the items whose pictures were asked for are told, once the setting has come to rest.
    private const float PicturesAfter = 0.4f;
    private const int MostPictured = 64;
    private static readonly List<EFT.InventoryLogic.Item> PicturedItems = new();
    private static float _picturesAt = -1f;

    internal static int PictureOf(EFT.InventoryLogic.Item weapon)
    {
        bool known = false;
        foreach (EFT.InventoryLogic.Item one in PicturedItems)
            known |= one.Pointer == weapon.Pointer;
        if (!known)
        {
            if (PicturedItems.Count >= MostPictured)
                PicturedItems.RemoveAt(0);
            PicturedItems.Add(weapon);
        }
        return unchecked(Mathf.RoundToInt(_apart * 1000f) * (int)0x9E3779B1);
    }

    private static void PicturesAgain()
    {
        _picturesAt = -1f;
        EFT.InventoryLogic.Item[] items = PicturedItems.ToArray();
        foreach (EFT.InventoryLogic.Item item in items)
            Il2.Safely("Asking for a weapon's picture again", () => item.RaiseRefreshEvent(true, false));
        Il2.Once($"Clip-on sights: {items.Length} weapon picture(s) asked for again after the distance was set.");
    }

    // At the end of the frame.
    internal static void Late()
    {
        if (_picturesAt >= 0f && Time.unscaledTime >= _picturesAt)
            PicturesAgain();
        if (Waiting.Count == 0)
            return;
        foreach (ClipOn one in Waiting)
            if (one.Root != null)
                Il2.Safely("Fitting a clip-on sight to the scope behind it", () => Fit(one));
        Waiting.Clear();
    }

    // A picture is about to be taken of a model just put together, all in one call.
    internal static void Pictured(Transform model)
    {
        foreach (ClipOn one in ClipOn.All)
            if (one.Root != null && Waiting.Contains(one) && one.Root.IsChildOf(model))
            {
                Fit(one);
                Waiting.Remove(one);
            }
    }

    private static void Fit(ClipOn clipOn)
    {
        if (clipOn.Rig is not { } rig)
            return;
        rig.Shift(0f);
        // The lowest riser under it, and the rear end of whatever in the stack reaches farthest back.
        Transform lowest = clipOn.Root;
        Rig moved = rig;
        float near = rig.NearZ;
        for (Rig? next = RiserUnder(clipOn.Root); next != null; next = RiserUnder(next.Root))
        {
            next.Shift(0f);
            near = Mathf.Min(near + next.Root.InverseTransformPoint(lowest.position).z, next.NearZ);
            lowest = next.Root;
            moved = next;
        }
        Transform weapon = clipOn.Weapon;
        // Not on a weapon (on a riser looked at by itself, a handguard being put together): the prefab's place.
        if (Il2.Same(weapon, clipOn.Root))
            return;
        if (FrontOfSightBehind(lowest, moved, weapon, out float front))
            moved.Shift(Mathf.Clamp(front + Gap - near, MinShift, MaxShift) + _apart);
    }

    // ---- the sights behind ----
    private static readonly List<Transform> Queue = new();
    private static readonly List<bool> InSlot = new();

    // How far forward the sights and mounts behind the clip-on reach, in the clip-on's frame: the front-most of them, so a scope
    // in rings counts with its objective, and bare rings with their own front. "Behind" goes by the body, not the mounting point.
    // They are parts in a scope, mount or sight slot that hold a sight, or have a scope slot of their own (rings, risers).
    private static bool FrontOfSightBehind(Transform clipOn, Rig rig, Transform weapon, out float front)
    {
        front = float.MinValue;
        Queue.Clear();
        InSlot.Clear();
        Queue.Add(weapon);
        InSlot.Add(false);
        for (int i = 0; i < Queue.Count; i++)
        {
            Transform t = Queue[i];
            if (Il2.Same(t, clipOn))
                continue;   // (nothing on it is behind it)
            string name = t.name;
            bool bone = name.StartsWith("mod_", StringComparison.Ordinal);
            if (InSlot[i] && !bone && !clipOn.IsChildOf(t) && Carries(t)
                && Mathf.Abs(clipOn.InverseTransformPoint(t.position).x) <= SideTolerance
                && BodyRange(clipOn, t, out float rear, out float ahead) && rear < rig.MidZ && ahead > front)
                front = ahead;
            bool slot = name.StartsWith("mod_scope", StringComparison.Ordinal) || name.StartsWith("mod_mount", StringComparison.Ordinal) || name.StartsWith("mod_sight", StringComparison.Ordinal);
            for (int c = 0, n = t.childCount; c < n; c++)
            {
                Queue.Add(t.GetChild(c));
                InSlot.Add(slot);
            }
        }
        Queue.Clear();
        InSlot.Clear();
        return front > float.MinValue;
    }

    private static bool Carries(Transform part)
    {
        for (int c = 0, n = part.childCount; c < n; c++)
            if (part.GetChild(c).name.StartsWith("mod_scope", StringComparison.Ordinal))
                return true;
        return part.GetComponentInChildren<OpticSight>(true) != null || part.GetComponentInChildren<CollimatorSight>(true) != null;
    }

    // Rear-most and front-most points of the part's own meshes, without anything mounted on its slots.
    private static bool BodyRange(Transform clipOn, Transform part, out float rear, out float front)
    {
        rear = float.MaxValue;
        front = float.MinValue;
        foreach (MeshFilter filter in part.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null || OnNestedSlot(filter.transform, part))
                continue;
            Corners(filter, clipOn, out Vector3 lo, out Vector3 hi);
            rear = Mathf.Min(rear, lo.z);
            front = Mathf.Max(front, hi.z);
        }
        return front > float.MinValue;
    }

    private static void Corners(MeshFilter filter, Transform into, out Vector3 lo, out Vector3 hi)
    {
        Bounds b = filter.sharedMesh.bounds;
        Matrix4x4 to = into.worldToLocalMatrix * filter.transform.localToWorldMatrix;
        lo = Vector3.one * float.MaxValue;
        hi = -lo;
        for (int i = 0; i < 8; i++)
        {
            Vector3 p = to.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f)));
            lo = Vector3.Min(lo, p);
            hi = Vector3.Max(hi, p);
        }
    }

    private static bool OnNestedSlot(Transform t, Transform part)
    {
        for (Transform p = t.parent; p != null && !Il2.Same(p, part); p = p.parent)
            if (p.name.StartsWith("mod_", StringComparison.Ordinal))
                return true;
        return false;
    }

    // ---- the inspect view and the icons ----
    // The inspect view centres an item on the middle saved in its own model. A riser is small and what it carries is large and
    // on top, so a loaded riser is centred on the whole of it (the user's word, 2026-12-21).
    internal static void Centre(Transform item)
    {
        if (item.Find(RiserMarker) == null)
            return;
        Transform slot = item.Find("mod_scope");
        if (slot == null || slot.childCount == 0)
            return;
        Vector3 min = Vector3.one * float.MaxValue, max = -min;
        foreach (MeshFilter filter in item.GetComponentsInChildren<MeshFilter>(false))
        {
            Renderer renderer = filter.GetComponent<Renderer>();
            if (filter.sharedMesh == null || renderer == null || !renderer.enabled)
                continue;
            Corners(filter, item, out Vector3 lo, out Vector3 hi);
            min = Vector3.Min(min, lo);
            max = Vector3.Max(max, hi);
        }
        if (min.x <= max.x)
            item.localPosition = (min + max) * -0.5f;
    }

    // For an icon the game swaps every shader for one of its own, which draws our glass plain white: ours, which need no light
    // of the scene, are put back.
    internal static void KeepShaders(Transform model)
    {
        foreach (ClipOn one in ClipOn.All)
        {
            if (one.Root == null || !one.Root.IsChildOf(model))
                continue;
            foreach ((Renderer of, int at, Shader own) in one.OwnShaders)
            {
                if (of == null || own == null)
                    continue;
                var materials = of.materials;   // (the renderer's own copies, which the game has changed)
                if (at < materials.Length && materials[at] != null && !Il2.Same(materials[at].shader, own))
                    materials[at].shader = own;
            }
        }
    }
}
