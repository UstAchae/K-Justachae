using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using Diz.LanguageExtensions;
using EFT.AssetsManager;
using EFT.InventoryLogic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace UstAchae.Justachae;

// The RAILINK rails on a helmet, on every model the game makes (worn, icon, window, loot): the helmet's own side rails
// are taken off and the RAILINK put in their place, laid to that helmet's shape (items/fpano/item: railink_hide.json,
// railink_fit.json), a headset clipped to it where it sits on its own helmet's rails, and the F-PANO's cable plugged into
// its socket. A helmet with no slot of its own for a headset has the server's new one, whose bone is added here.
// (FpanoRailink.cs of 1.0.0, for SPT 5.0.0: set as the slots are filled; a model's way back at its return to the pool.)
internal static class Railink
{
    private const string RailsA = "6a4f9a400000000000000011", RailsB = "6a4f9a400000000000000012";
    private const string MountA = "6a4f9a400000000000000031", MountB = "6a4f9a400000000000000032";
    private const string GoggleA = "6a4f9a400000000000000001", GoggleB = "6a4f9a400000000000000002";
    internal const string NewSlot = "mod_equipment_railink";
    private const string RailsRoot = "fpano_railink_rails_", CutSuffix = " (RAILINK on)", ArmsSuffix = " (RAILINK arms)";
    // What the rails push out of the EXFIL's headset slot goes in the rails' own GearSlot; on bare rails it stands as the
    // EXFIL's ComTac does, from that same slot.
    private const string GearSlot = "mod_equipment_000", GearAs = "66b5f69ea7f72d197e70bcdb";
    private static readonly string[] RealSize = { "mod_flashlight_000", "mod_flashlight_001", "mod_tactical_000", "mod_tactical_001", "mod_mount_000", "mod_mount_001" };
    private static readonly Quaternion SlotTurn = Quaternion.Euler(90f, 0f, 0f);   // what the game gives a part in a slot

    internal static bool IsRails(Item? item) => Il2.Kind(item) is RailsA or RailsB;
    // The F-PANO has its power from the rails (their battery): on the rails themselves, or on a helmet that has them on
    // (or in the old separate mount on such a helmet).
    internal static bool Unpowered(Item goggle)
    {
        Item? holder = goggle.CurrentAddress?.Container?.ParentItem;
        if (Il2.Kind(holder) is MountA or MountB)
            holder = holder!.CurrentAddress?.Container?.ParentItem;
        if (holder == null || IsRails(holder))
            return holder == null;
        if (holder.TryCast<CompoundItem>() is not { } helmet || helmet.Slots == null)
            return true;
        foreach (Slot slot in helmet.Slots)
            if (slot != null && IsRails(slot.ContainedItem))
                return false;
        return true;
    }

    private static bool IsGoggle(string kind) => kind is GoggleA or GoggleB or MountA or MountB;

    // ---- the tables ----
    private struct Fit { public Vector3 Pos, Scale, Left, Right, Back; public Quaternion Rot; public string Shape; }
    private struct Pose { public Vector3 P; public Quaternion R; public Vector3 S; }
    private struct Bend { public Vector3 Axis; public float Top, Clip, NegX, PosX; }
    private sealed class Hide { public string Renderer = "", Mesh = ""; public int Triangles; public readonly HashSet<int> Drop = new(); }
    private sealed class Headset
    {
        public Pose OnHelmet, OnRails, OnGroup;
        public bool HasRails, HasGroup;
        public string RailsAs = "";                                        // bare rails are fitted as on this helmet
        public readonly Dictionary<string, Pose> PerHelmet = new();
        public readonly Dictionary<string, Bend> Bends = new();
        public Dictionary<string, string>? Shapes;                         // helmet -> its whole mesh there (the ComTacs)
        public string BareShape = "";
    }

    private static readonly Dictionary<string, Fit> Fits = new();
    private static readonly Dictionary<string, List<Hide>> Hides = new();
    private static readonly Dictionary<string, Headset> Headsets = new();

    internal static void ReadTables()
    {
        if (Il2.Table("railink_fit.json") is { } fits)
            foreach (JsonProperty one in fits.EnumerateObject())
            {
                JsonElement scale = one.Value.GetProperty("scale");
                Fits[one.Name] = new Fit
                {
                    Pos = Il2.Vector(one.Value, "pos"), Rot = Il2.Turn(one.Value, "rot"),
                    Scale = scale.ValueKind == JsonValueKind.Array ? Il2.Vector(scale) : Vector3.one * scale.GetSingle(),
                    Left = Il2.Vector(one.Value, "left"), Right = Il2.Vector(one.Value, "right"), Back = Il2.Vector(one.Value, "back"),
                    Shape = Il2.Text(one.Value, "shape"),
                };
            }
        if (Il2.Table("railink_hide.json") is { } hides)
            foreach (JsonProperty shape in hides.EnumerateObject())
            {
                var list = new List<Hide>();
                foreach (JsonElement one in shape.Value.EnumerateArray())
                {
                    string renderer = Il2.Text(one, "renderer"), mesh = Il2.Text(one, "mesh");
                    // (Each side is an entry of its own.)
                    Hide? hide = list.Find(h => h.Renderer == renderer && h.Mesh == mesh);
                    if (hide == null)
                        list.Add(hide = new Hide { Renderer = renderer, Mesh = mesh, Triangles = one.GetProperty("triangles").GetInt32() });
                    foreach (JsonElement triangle in one.GetProperty("drop").EnumerateArray())
                        hide.Drop.Add(triangle.GetInt32());
                }
                Hides[shape.Name] = list;
            }
        static Pose At(JsonElement of) => new() { P = Il2.Vector(of, "pos"), R = Il2.Turn(of, "rot"), S = new Vector3(Il2.Number(of, "scaleX", 1f), 1f, 1f) };
        if (Il2.Table("railink_headsets.json") is { } headsets)
            foreach (JsonProperty one in headsets.EnumerateObject())
            {
                if (one.Value.ValueKind != JsonValueKind.Object || !one.Value.TryGetProperty("pos", out _))
                    continue;
                var headset = new Headset { OnHelmet = At(one.Value) };
                if (one.Value.TryGetProperty("onRails", out JsonElement bare))
                {
                    headset.OnRails = At(bare);
                    headset.HasRails = true;
                    headset.RailsAs = Il2.Text(bare, "fit");
                }
                if (one.Value.TryGetProperty("onGroup", out JsonElement group))
                {
                    headset.OnGroup = At(group);
                    headset.HasGroup = true;
                }
                if (one.Value.TryGetProperty("perHelmet", out JsonElement helmets))
                    foreach (JsonProperty helmet in helmets.EnumerateObject())
                    {
                        headset.PerHelmet[helmet.Name] = At(helmet.Value);
                        if (helmet.Value.TryGetProperty("bendAxis", out JsonElement axis))
                            headset.Bends[helmet.Name] = new Bend
                            {
                                Axis = Il2.Vector(axis), Top = Il2.Number(helmet.Value, "top", 0f), Clip = Il2.Number(helmet.Value, "clip", 0f),
                                NegX = Il2.Number(helmet.Value, "bendNegX", 0f), PosX = Il2.Number(helmet.Value, "bendPosX", 0f),
                            };
                    }
                Headsets[one.Name] = headset;
            }
        if (Il2.Table("railink_headset_meshes.json") is { } meshes)
            foreach (JsonProperty one in meshes.EnumerateObject())
            {
                if (!Headsets.TryGetValue(one.Name, out Headset? headset))
                    continue;
                headset.BareShape = Il2.Text(one.Value, "bare");
                headset.Shapes = new Dictionary<string, string>();
                foreach (JsonProperty helmet in one.Value.GetProperty("helmets").EnumerateObject())
                    headset.Shapes[helmet.Name] = helmet.Value.GetString() ?? "";
            }
        Plugin.Log?.LogInfo($"RAILINK: {Fits.Count} helmets fitted, {Hides.Count} shapes with rails to take off, {Headsets.Count} headsets.");
    }

    // ---- the slot's bone ----
    // Beside the helmet's goggle bone, as that is given out: the new slot comes after it.
    internal static void BoneGiven(IContainer container, Transform bone)
    {
        if (bone == null || bone.name != "mod_nvg" || container?.TryCast<Slot>()?.ParentItem is not { } helmet || Il2.SlotNamed(helmet, NewSlot) == null)
            return;
        Transform? root = ModelOf(bone);
        if (root == null || root.Find(NewSlot) != null)
            return;
        Transform node = new GameObject(NewSlot).transform;
        node.SetParent(root, false);
        node.gameObject.layer = root.gameObject.layer;
        Il2.Once($"RAILINK: {root.name} given the bone {NewSlot}.");
    }

    // ---- a model put together, slot by slot ----
    internal static void Inserted(Transform bone, Item item, Transform view)
    {
        string kind = Il2.Kind(item);
        if (kind is RailsA or RailsB)
        {
            Place(view, item);
            return;
        }
        if (IsGoggle(kind))
        {
            // Into a helmet or a mount: its cable to the rails on the same helmet, else to its own end.
            Transform? model = ModelOf(bone);
            for (int up = 0; up < 3 && model != null; up++, model = ModelOf(model.parent))
                if (Il2.Deep(model, n => n.StartsWith(RailsRoot, StringComparison.Ordinal)) is { } on)
                {
                    BindCables(model, on);
                    return;
                }
            Cables(view, null);
            return;
        }
        Transform? rails = RailsAbove(bone);
        if (rails == null)
            return;
        // Something onto the rails: a headset (or what the EXFIL's slot takes) is placed, and so may the bare rails be.
        if (Il2.SlotOf(item)?.ParentItem is { } railsItem && IsRails(railsItem) && bone.name is "mod_equipment" or GearSlot)
            Place(rails, Il2.SlotOf(item)!.ParentItem);
        else if (Il2.SlotOf(item)?.ParentItem is { } its && IsRails(its))
            Models.Set(rails, its);
    }

    // The rails out of a helmet: its own back.
    internal static void Removing(Transform bone, Item item)
    {
        if (!IsRails(item) || ModelOf(bone) is not { } root)
            return;
        Unrail(root);
        Cables(root, null);
    }

    // A model as it comes out of the pool and as it goes back: nothing of ours left on it.
    internal static void Clean(Transform root)
    {
        if (Railed.Count > 0 || Swapped.Count > 0 || Models.Count > 0)
        {
            Unrail(root);
            string name = root.name;
            bool ours = name.StartsWith(RailsRoot, StringComparison.Ordinal);
            if (ours)
            {
                Models.Remove(root);
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    Restore(t);
            }
            foreach (UnityEngine.Object one in Swapped.All())
                if (one != null && one.TryCast<MeshFilter>() is { } filter && filter.transform.IsChildOf(root))
                    Unswap(filter);
        }
        if (root.name.StartsWith("nvg_fpano", StringComparison.Ordinal))
            Cables(root, null);
    }

    private static readonly Kept<Item> Models = new();       // the rails' models and their items, for their icons

    private static Transform? ModelOf(Transform? t)
    {
        for (int i = 0; i < 24 && t != null; i++, t = t.parent)
            if (t.GetComponent<AssetPoolObject>() != null)
                return t;
        return null;
    }

    private static Transform? RailsAbove(Transform? t)
    {
        for (int i = 0; i < 8 && t != null; i++, t = t.parent)
            if (t.name.StartsWith(RailsRoot, StringComparison.Ordinal))
                return t;
        return null;
    }

    // ---- places as the prefab has them ----
    private static readonly Kept<Pose> Own = new();

    private static Pose Remember(Transform t)
    {
        if (!Own.TryGet(t, out Pose pose))
            Own.Set(t, pose = new Pose { P = t.localPosition, R = t.localRotation, S = t.localScale });
        return pose;
    }

    private static void Restore(Transform t)
    {
        if (!Own.TryGet(t, out Pose pose))
            return;
        t.localPosition = pose.P;
        t.localRotation = pose.R;
        t.localScale = pose.S;
    }

    private static Vector3 Over(Vector3 a, Vector3 b) => new(a.x / Mathf.Max(b.x, 1e-6f), a.y / Mathf.Max(b.y, 1e-6f), a.z / Mathf.Max(b.z, 1e-6f));

    // ---- the rails placed ----
    private static void Place(Transform rails, Item railsItem)
    {
        Models.Set(rails, railsItem);
        Transform? group = rails.Find("fpano_railink"), railsNvg = rails.Find("mod_nvg"), gearNode = rails.Find(GearSlot);
        if (group == null)
        {
            Il2.Once($"RAILINK: {rails.name} has no fpano_railink; left as it is.");
            return;
        }
        Remember(group);
        if (railsNvg != null)
            Remember(railsNvg);
        Item? helmet = Il2.SlotOf(railsItem)?.ParentItem;
        string helmetId = Il2.Kind(helmet);
        Transform? helmetRoot = helmet != null ? ModelOf(rails.parent) : null;
        Transform? helmetNvg = helmetRoot != null ? Il2.Deep(helmetRoot, "mod_nvg", rails) : null;
        Item? headset = Il2.SlotNamed(railsItem, "mod_equipment")?.ContainedItem, gear = Il2.SlotNamed(railsItem, GearSlot)?.ContainedItem;
        string bareAs = headset != null ? Il2.Kind(headset) : gear != null ? GearAs : "";
        if (gearNode != null)
        {
            Remember(gearNode);
            Restore(gearNode);
            if (helmetNvg == null && gear != null && headset == null && Headsets.TryGetValue(GearAs, out Headset? as_) && as_.HasRails)
            {
                gearNode.localPosition = as_.OnRails.P;
                gearNode.localRotation = as_.OnRails.R;
            }
        }
        Fit fit = default;
        bool known;
        if (helmetNvg != null)
        {
            known = Fits.TryGetValue(helmetId, out fit);
            if (!known)
                fit = new Fit { Rot = Quaternion.identity, Scale = Vector3.one };
            // An F-PANO on the rails stands where one in the helmet's own slot would.
            if (railsNvg != null)
                railsNvg.SetPositionAndRotation(helmetNvg.position, helmetNvg.rotation);
            group.SetPositionAndRotation(helmetNvg.TransformPoint(SlotTurn * fit.Pos), helmetNvg.rotation * SlotTurn * fit.Rot);
            Vector3 there = helmetNvg.lossyScale, above = group.parent.lossyScale;
            group.localScale = Over(Vector3.Scale(fit.Scale, there), above);
        }
        else
        {
            if (railsNvg != null)
                Restore(railsNvg);
            // Bare, with a headset: as on that headset's own helmet.
            known = Headsets.TryGetValue(bareAs, out Headset? as_) && Fits.TryGetValue(as_.RailsAs, out fit);
            if (known)
            {
                group.localPosition = fit.Pos;
                group.localRotation = fit.Rot;
                group.localScale = fit.Scale;
            }
            else
                Restore(group);
        }
        foreach (Transform t in group.GetComponentsInChildren<Transform>(true))
        {
            string name = t.name;
            if (name is "fpano_railink_L" or "fpano_railink_R" or "fpano_railink_back")
            {
                Remember(t);
                t.localPosition = !known ? Vector3.zero : name == "fpano_railink_L" ? fit.Left : name == "fpano_railink_R" ? fit.Right : fit.Back;
                t.localRotation = Quaternion.identity;
                t.localScale = Vector3.one;
            }
            else if (Array.IndexOf(RealSize, name) >= 0)
                // What hangs there keeps its own size. (The right-hand slots are the left ones mirrored, x = -1.)
                t.localScale = Over(Remember(t).S, group.localScale);
        }
        Transform? headsetNode = group.Find("mod_equipment");
        if (headsetNode != null)
            PlaceHeadset(headsetNode, headset, helmetNvg != null ? helmetRoot : null, rails, helmetId);
        if (helmetNvg != null)
            Rail(helmetRoot!, ShapeOf(helmet!), rails);
        int cables = BindCables(helmetNvg != null ? helmetRoot! : rails, rails);
        Il2.Once($"RAILINK: {rails.name} {(helmetNvg == null ? "on no helmet" : $"on {helmetRoot!.name}, {(known ? "fitted" : "no fit known for it")}")}{(cables > 0 ? ", the F-PANO's cable plugged in" : "")}.");
    }

    // ---- a headset on the rails ----
    private static void PlaceHeadset(Transform node, Item? headset, Transform? helmetRoot, Transform railsRoot, string helmetId)
    {
        Pose own = Remember(node);
        Restore(node);
        string id = Il2.Kind(headset);
        if (id.Length == 0)
            return;
        if (!Headsets.TryGetValue(id, out Headset? known))
        {
            Il2.Once($"RAILINK: headset {id} not known: where the model has its slot.");
            return;
        }
        Vector3 group = node.parent.localScale;
        if (known.Shapes != null)
        {
            // Its whole shape there made beforehand, as seen from the helmet's root.
            string shape = known.BareShape;
            if (helmetRoot != null)
            {
                node.SetPositionAndRotation(helmetRoot.TransformPoint(known.OnHelmet.P), helmetRoot.rotation * known.OnHelmet.R);
                node.localScale = Over(helmetRoot.lossyScale, node.parent.lossyScale);
                known.Shapes.TryGetValue(helmetId, out shape!);
            }
            else if (known.HasRails)
            {
                node.SetPositionAndRotation(railsRoot.TransformPoint(known.OnRails.P), railsRoot.rotation * known.OnRails.R);
                node.localScale = Over(own.S, group);
            }
            Mesh? made = Effects.HeadsetMesh(shape ?? "");
            Il2.Once($"RAILINK: headset {id} on {(helmetRoot != null ? helmetId : "bare rails")}: {(made != null ? shape : $"its shape ({shape}) was not found, left as it is")}.");
            Dress(node, _ => made);
            return;
        }
        string on = helmetRoot != null ? helmetId : known.RailsAs;
        if (known.PerHelmet.TryGetValue(on, out Pose at))
        {
            // With the rails, but at its own size.
            node.localPosition = at.P;
            node.localRotation = at.R;
            node.localScale = Over(Vector3.Scale(at.S, own.S), group);
            if (known.Bends.TryGetValue(on, out Bend bend))
                Dress(node, filter => Bent(filter, id + "/" + on, bend, node));
            Il2.Once($"RAILINK: headset {id} on {(helmetRoot != null ? helmetId : "bare rails")}, its arms to the rails.");
            return;
        }
        if (helmetRoot != null && known.HasGroup)
        {
            node.localPosition = known.OnGroup.P;
            node.localRotation = known.OnGroup.R;
            node.localScale = Over(own.S, group);
        }
        else if (helmetRoot != null)
            node.SetPositionAndRotation(helmetRoot.TransformPoint(known.OnHelmet.P), helmetRoot.rotation * known.OnHelmet.R);
        else if (known.HasRails)
        {
            node.SetPositionAndRotation(railsRoot.TransformPoint(known.OnRails.P), railsRoot.rotation * known.OnRails.R);
            node.localScale = Over(own.S, group);
        }
        Dress(node, _ => null);
    }

    // The headset's meshes under its slot changed for those given (null: its own).
    private static readonly Kept<(Mesh Own, Mesh Ours)> Swapped = new();
    private static readonly Copies Arms = new();

    private static void Dress(Transform node, Func<MeshFilter, Mesh?> with)
    {
        foreach (MeshFilter filter in node.GetComponentsInChildren<MeshFilter>(true))
        {
            Unswap(filter);
            Mesh own = filter.sharedMesh;
            if (own == null || with(filter) is not { } ours || ours == null)
                continue;
            filter.sharedMesh = ours;
            Swapped.Set(filter, (own, ours));
        }
    }

    private static void Unswap(MeshFilter filter)
    {
        if (!Swapped.TryGet(filter, out var swap))
            return;
        if (swap.Own != null && Il2.Same(filter.sharedMesh, swap.Ours))
            filter.sharedMesh = swap.Own;
        Swapped.Remove(filter);
    }

    // Its arms bent onto the rails: above the band's top nothing moves, from the clips down each side moves whole.
    private static Mesh? Bent(MeshFilter filter, string key, Bend bend, Transform node)
    {
        Mesh from = filter.sharedMesh;
        if (Arms.TryGet(from, key, out Mesh? kept))
            return kept;
        Transform root = filter.transform;
        while (root.parent != null && !Il2.Same(root.parent, node))
            root = root.parent;
        Matrix4x4 toRoot = root.worldToLocalMatrix * filter.transform.localToWorldMatrix, back = toRoot.inverse;
        float span = Mathf.Max(bend.Top - bend.Clip, 1e-5f);
        Mesh? made = MeshEdit.Copy(from, from.name + ArmsSuffix, null, p =>
        {
            Vector3 r = toRoot.MultiplyPoint3x4(p);
            float t = Mathf.Clamp01((bend.Top - Vector3.Dot(r, bend.Axis)) / span);
            r.x += (r.x < 0f ? bend.NegX : bend.PosX) * t * t * (3f - 2f * t);
            return back.MultiplyPoint3x4(r);
        });
        if (made == null)
            Plugin.Log?.LogWarning($"RAILINK: {from.name} could not be read; its arms are left as they are.");
        Arms.Add(from, key, made);
        return made;
    }

    // ---- the helmet's own rails ----
    private sealed class RailedHelmet { public string Shape = ""; public readonly List<(MeshFilter Filter, Mesh Own, Mesh Cut)> Meshes = new(); public LODGroup? Lod; }
    private static readonly Kept<RailedHelmet> Railed = new();
    private static readonly Copies Cuts = new();

    private static string ShapeOf(Item helmet)
    {
        if (Fits.TryGetValue(Il2.Kind(helmet), out Fit fit))
            return fit.Shape;
        string[] path = (helmet.Template?.Prefab?.path ?? "").Split('/');
        return path.Length >= 2 ? path[^2] : "";
    }

    private static void Rail(Transform helmetRoot, string shape, Transform? rails)
    {
        if (!Hides.TryGetValue(shape, out List<Hide>? hides))
        {
            Il2.Once($"RAILINK: no rails known to take off for {shape}.");
            return;
        }
        if (!Railed.TryGet(helmetRoot, out RailedHelmet railed))
            Railed.Set(helmetRoot, railed = new RailedHelmet { Shape = shape });
        foreach (MeshFilter filter in helmetRoot.GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh shown = filter.sharedMesh;
            if (shown == null || rails is not null && filter.transform.IsChildOf(rails))
                continue;
            string name = filter.name, mesh = shown.name;
            if (hides.Find(h => h.Renderer == name && h.Mesh == mesh) is not { } hide || CutOf(shown, hide) is not { } cut)
                continue;
            railed.Meshes.RemoveAll(m => Il2.Same(m.Filter, filter));
            railed.Meshes.Add((filter, shown, cut));
            filter.sharedMesh = cut;
        }
        // (The table is of the nearest model.)
        if (railed.Lod is null && helmetRoot.GetComponent<LODGroup>() is { } lod && lod != null)
        {
            railed.Lod = lod;
            lod.ForceLOD(0);
        }
        if (railed.Meshes.Count == 0)
        {
            var seen = new StringBuilder();
            foreach (MeshFilter filter in helmetRoot.GetComponentsInChildren<MeshFilter>(true))
                if (filter.sharedMesh != null && (rails is null || !filter.transform.IsChildOf(rails)))
                    seen.Append($" [{filter.name} / {filter.sharedMesh.name}]");
            Il2.Once($"RAILINK: {helmetRoot.name}: its own rails were not found, it shows{seen}.");
        }
        else
            Il2.Once($"RAILINK: {helmetRoot.name}: its own rails taken off.");
    }

    private static Mesh? CutOf(Mesh from, Hide hide)
    {
        if (Cuts.TryGet(from, "", out Mesh? kept))
            return kept;
        int has = MeshEdit.Triangles(from);
        Mesh? made = has == hide.Triangles ? MeshEdit.Copy(from, from.name + CutSuffix, hide.Drop, null) : null;
        if (made == null)
            Plugin.Log?.LogWarning($"RAILINK: {from.name} {(has == hide.Triangles ? "could not be read" : $"has {has} triangles, not {hide.Triangles}")}; its own rails stay on.");
        else
            Il2.Once($"RAILINK: {from.name}: {hide.Drop.Count} of {has} triangles left out.");
        Cuts.Add(from, "", made);
        return made;
    }

    private static void Unrail(Transform helmetRoot)
    {
        if (!Railed.TryGet(helmetRoot, out RailedHelmet railed))
            return;
        Railed.Remove(helmetRoot);
        foreach (var (filter, own, cut) in railed.Meshes)
            if (filter != null && own != null && Il2.Same(filter.sharedMesh, cut))
                filter.sharedMesh = own;
        if (railed.Lod is not null && railed.Lod != null)
            railed.Lod.ForceLOD(-1);
    }

    // The game changed the helmet's mesh (for a face cover and the like): the rails off the one it shows now.
    internal static void MeshChanged(Transform part)
    {
        if (Railed.Count > 0 && ModelOf(part) is { } root && Railed.TryGet(root, out RailedHelmet railed))
            Rail(root, railed.Shape, null);
    }

    // ---- the F-PANO's cable ----
    private static int BindCables(Transform model, Transform rails)
    {
        Transform? socket = rails.Find("fpano_railink/fpano_railink_L/fpano_power_socket");
        return socket != null ? Cables(model, socket) : 0;
    }

    // Every cable under root to the socket (none: to the goggle's own end of it, and not shown). How many.
    private static int Cables(Transform root, Transform? socket)
    {
        int n = 0;
        foreach (SkinnedMeshRenderer skin in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (!skin.name.StartsWith("fpano_power_cable", StringComparison.Ordinal))
                continue;
            Il2CppReferenceArray<Transform> bones = skin.bones;
            if (bones.Length < 2)
                continue;
            Transform? to = socket;
            for (Transform? t = skin.transform; to == null && t != null; t = t.parent)
                to = t.Find("fpano_power_socket");
            n++;
            // (Off as an object: an icon is framed round every renderer of an active one, shown or not.)
            bool plugged = socket != null;
            if (skin.gameObject.activeSelf != plugged)
                skin.gameObject.SetActive(plugged);
            if (to == null || Il2.Same(bones[1], to))
                continue;
            if (Il2.Same(skin.rootBone, bones[1]))
                skin.rootBone = to;
            bones[1] = to;
            skin.bones = bones;
        }
        return n;
    }

    // ---- the rules ----
    // One device at the helmet's front: in its own slot or on the rails, not both. With the rails on, adapters go on their
    // two mounts, not on the helmet's own.
    internal static void Check(Slot slot, Item item, ref Option<bool> result)
    {
        string id = slot.ID;
        bool refused = false;
        if (id == "mod_nvg")
        {
            Item? holder = slot.ParentItem;
            refused = IsRails(holder)
                ? HoldsOther(Il2.SlotNamed(Il2.SlotOf(holder)?.ParentItem, id), item)
                : HoldsOther(Il2.SlotNamed(RailsOn(holder), id), item);
        }
        else if (id == "mod_mount")
            refused = !IsRails(slot.ParentItem) && RailsOn(slot.ParentItem) != null;
        else if (id.StartsWith("mod_equipment", StringComparison.Ordinal) && IsRails(item))
            refused = Il2.SlotNamed(slot.ParentItem, "mod_mount")?.ContainedItem != null
                || Il2.SlotNamed(item, "mod_nvg")?.ContainedItem is { } carried && HoldsOther(Il2.SlotNamed(slot.ParentItem, "mod_nvg"), carried);
        if (refused)
            result = new Option<bool>(false, new Slot.ItemFiltersWontAllowError(item, slot));
    }

    private static bool HoldsOther(Slot? slot, Item item) => slot?.ContainedItem is { } there && !Il2.Same(there, item);

    private static Item? RailsOn(Item? helmet)
    {
        if (helmet?.TryCast<CompoundItem>() is not { } compound || compound.Slots == null)
            return null;
        foreach (Slot slot in compound.Slots)
            if (slot?.ContainedItem is { } inside && IsRails(inside))
                return inside;
        return null;
    }

    // ---- the rails' icon ----
    // The prefab's framing is for the rails alone. With anything on them the real outline is taken once for what is there,
    // and the picture set to fill the cell. (Everything back once the picture is posed again with nothing on.)
    private const float IconMargin = 1.06f, IconAspect = 2f;
    private static readonly Dictionary<string, (Vector3 Pos, float Scale)> Framed = new();
    private static readonly Dictionary<string, (Vector3 Pos, bool Offset, float Scale)> OwnFrame = new();
    private static Mesh? _outline;

    internal static void PoseIcon(GameObject model, PreviewPivot.IconSettings settings)
    {
        Transform rails = model.transform;
        string name = rails.name;
        if (settings == null || !name.StartsWith(RailsRoot, StringComparison.Ordinal) || !Models.TryGet(rails, out Item item))
            return;
        name = name.Replace("(Clone)", "");
        if (!OwnFrame.TryGetValue(name, out var own))
            OwnFrame[name] = own = (settings.position, settings.hasOffset, settings.boundsScale);
        var key = new StringBuilder(Il2.Kind(item));
        if (!Contents(item, key))
        {
            settings.position = own.Pos;
            settings.hasOffset = own.Offset;
            settings.boundsScale = own.Scale;
            return;
        }
        string what = key.ToString();
        if (!Framed.TryGetValue(what, out var fit))
            Framed[what] = fit = Outline(rails, settings.rotation);
        if (fit.Scale <= 0f)
            return;
        settings.boundsScale = fit.Scale;
        settings.position = fit.Pos;
        settings.hasOffset = true;
    }

    // What is on it, its own lights too, all the way down.
    private static bool Contents(Item item, StringBuilder key)
    {
        bool any = false;
        if (item.TryCast<CompoundItem>() is { } compound && compound.Slots != null)
            foreach (Slot slot in compound.Slots)
            {
                if (slot?.ContainedItem is not { } inside)
                    continue;
                any = true;
                key.Append('|').Append(slot.ID).Append('=').Append(Il2.Kind(inside));
                if (inside.GetItemComponent<TogglableComponent>() is { } toggle && toggle.On)
                    key.Append('+');
                Contents(inside, key);
            }
        return any;
    }

    private static (Vector3, float) Outline(Transform root, Quaternion rotation)
    {
        Vector3 position = root.position;
        Quaternion turn = root.rotation;
        try
        {
            root.SetPositionAndRotation(Vector3.zero, rotation);
            Bounds boxes = default, real = default;
            bool any = false, anyReal = false;
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(false))
            {
                Bounds box = renderer.bounds;
                if (renderer.name.Contains("linza") || box.extents == Vector3.zero)
                    continue;
                if (any) boxes.Encapsulate(box); else { boxes = box; any = true; }
                Mesh? mesh = null;
                Matrix4x4 at = renderer.transform.localToWorldMatrix;
                if (renderer.TryCast<SkinnedMeshRenderer>() is { } skin)
                {
                    if (skin.sharedMesh != null && skin.sharedMesh.isReadable)
                    {
                        _outline ??= new Mesh { name = "Justachae RAILINK outline", hideFlags = HideFlags.HideAndDontSave };
                        skin.BakeMesh(_outline, true);
                        mesh = _outline;
                        at = Matrix4x4.TRS(renderer.transform.position, renderer.transform.rotation, Vector3.one);
                    }
                }
                else if (renderer.GetComponent<MeshFilter>() is { } filter && filter != null && filter.sharedMesh != null && filter.sharedMesh.isReadable)
                    mesh = filter.sharedMesh;
                if (mesh == null)
                {
                    if (anyReal) real.Encapsulate(box); else { real = box; anyReal = true; }
                    continue;
                }
                Vector3[] points = mesh.vertices;
                foreach (Vector3 point in points)
                {
                    Vector3 p = at.MultiplyPoint3x4(point);
                    if (anyReal) real.Encapsulate(p); else { real = new Bounds(p, Vector3.zero); anyReal = true; }
                }
            }
            if (!anyReal || real.extents.y <= 0f)
                return (Vector3.zero, 0f);
            float size = boxes.extents.x / Mathf.Max(boxes.extents.y, 1e-6f) > IconAspect ? boxes.extents.x / IconAspect : boxes.extents.y;
            float need = Mathf.Max(real.extents.y, real.extents.x / IconAspect) * IconMargin;
            Vector3 off = boxes.center - real.center;
            return (new Vector3(off.x, off.y, 0f), size / Mathf.Max(need, 1e-6f));
        }
        finally
        {
            root.SetPositionAndRotation(position, turn);
        }
    }
}
