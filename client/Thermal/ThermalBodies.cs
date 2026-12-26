using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.SynchronizableObjects;
using EFT.Visual;
using UnityEngine;
using UnityEngine.Rendering;

namespace UstAchae.Justachae;

// Body heat: the people in the game world (its own list of the living), their body and gear drawn again over the frame's
// depth into a mask; the dead, cooling; and the machines the thermal sees warm. Each one's renderers are collected once,
// and again only when what it wears changes.
internal static class ThermalBodies
{
    // a renderer, how warm it shows between the air (0) and bare skin (1), and whether it is the body's own mesh (with the hands)
    private struct Piece { public Renderer Of; public float Warm; public bool Own; public int Subs; }

    private sealed class Worn
    {
        public Player? Of;
        public Piece[] Pieces = Array.Empty<Piece>();
        public int Stamp;
        public double DiedAt = -1.0;   // (in the game's own seconds)
        public int Seen;               // the frame it was last on the list of the living
        public bool Again;
    }

    private static readonly Dictionary<IntPtr, Worn> Known = new();
    private static readonly List<IntPtr> Gone = new();
    private static IntPtr _world;
    private static bool _saidBodies, _saidCorpse;
    private static readonly HashSet<string> SaidMachines = new();

    private static readonly int PartId = Shader.PropertyToID("_EnvgBodyPart"), PalmLId = Shader.PropertyToID("_EnvgPalmL"), PalmRId = Shader.PropertyToID("_EnvgPalmR"), CoolId = Shader.PropertyToID("_EnvgBodyCool");
    private static readonly int FullId = Shader.PropertyToID("_EnvgBodyFull"), BodyId = Shader.PropertyToID("_EnvgBody");

    private static readonly EquipmentSlot[] Gear =
    {
        EquipmentSlot.TacticalVest, EquipmentSlot.ArmorVest, EquipmentSlot.Backpack, EquipmentSlot.Headwear, EquipmentSlot.Earpiece, EquipmentSlot.FaceCover, EquipmentSlot.Eyewear,
    };
    private static readonly EBodyModelPart[] Skins = { EBodyModelPart.Head, EBodyModelPart.Body, EBodyModelPart.Feet, EBodyModelPart.Hands };

    internal static void Forget()
    {
        Known.Clear();
        Machines.Clear();
        _world = IntPtr.Zero;
    }

    // What someone wears now, by its models: the game brings them one by one after the person is there, and again when
    // something is put on or taken off.
    private static int StampOf(PlayerBody body)
    {
        int stamp = 17;
        foreach (EquipmentSlot slot in Gear)
            stamp = stamp * 31 + (body.SlotViews.TryGetByKey(slot, out PlayerBody.SlotView? view) && view != null && view.Model != null ? view.Model.Pointer.GetHashCode() : 0);
        return stamp;
    }

    // What a thermal picture shows of a person (the maker's ECOTI video, patrol white hot, 3:12): face and hands bright,
    // trousers about half way to the air, the jacket less, glasses a dark band over the face, the rifle the air's own.
    // Of the one looking only the hands: the head and body stand unseen about the camera and would cover the view.
    private static void Dress(Worn worn, PlayerBody body, bool own)
    {
        var pieces = new List<Piece>();
        var at = new Dictionary<IntPtr, int>();
        void Add(Renderer? r)
        {
            if (r == null || at.ContainsKey(r.Pointer) || r.TryCast<MeshRenderer>() == null && r.TryCast<SkinnedMeshRenderer>() == null)
                return;
            if (InTheAir(r))
                return;
            at[r.Pointer] = pieces.Count;
            pieces.Add(new Piece { Of = r, Warm = 0.08f, Subs = Mathf.Max(1, r.sharedMaterials.Length) });   // (the rifle, and whatever is not named below)
        }
        if (!own)
            foreach (Renderer r in body.GetComponentsInChildren<Renderer>(true))
                Add(r);
        foreach (EBodyModelPart part in Skins)
        {
            if (own && part != EBodyModelPart.Hands || !body.BodySkins.TryGetValue(part, out LoddedSkin skin) || skin == null)
                continue;
            var of = new Il2CppSystem.Collections.Generic.List<Renderer>();
            of.AddRange(skin.GetRenderers());
            float warm = part == EBodyModelPart.Head ? 1f : part == EBodyModelPart.Feet ? 0.55f : 0.45f;
            for (int i = 0; i < of.Count; i++)
            {
                if (own)
                    Add(of[i]);
                if (of[i] == null || !at.TryGetValue(of[i].Pointer, out int k))
                    continue;
                Piece p = pieces[k];
                p.Warm = warm;
                p.Own = part is EBodyModelPart.Body or EBodyModelPart.Hands;
                pieces[k] = p;
            }
        }
        if (!own)
            foreach (EquipmentSlot slot in Gear)
            {
                if (!body.SlotViews.TryGetByKey(slot, out PlayerBody.SlotView? view) || view == null)
                    continue;
                float warm = slot switch
                {
                    EquipmentSlot.FaceCover => 0.6f,   // (cloth on the skin, warmed by the breath)
                    EquipmentSlot.Eyewear => 0.25f,
                    EquipmentSlot.Backpack => 0.15f,
                    _ => 0.22f,
                };
                void Warm(Renderer? r)
                {
                    if (r == null || !at.TryGetValue(r.Pointer, out int k))
                        return;
                    Piece p = pieces[k];
                    p.Warm = warm;
                    pieces[k] = p;
                }
                if (view.Model != null)
                    foreach (Renderer r in view.Model.GetComponentsInChildren<Renderer>(true))
                        Warm(r);
                if (view.Renderers != null)
                    foreach (Renderer r in view.Renderers)
                        Warm(r);
            }
        // (the warm ones first: the glasses' lens leaves no depth, and drawn before the face the face would cover it)
        var sorted = pieces.ToArray();
        var order = new int[sorted.Length];
        for (int i = 0; i < order.Length; i++)
            order[i] = i;
        Array.Sort(order, (a, b) => sorted[a].Warm != sorted[b].Warm ? sorted[b].Warm.CompareTo(sorted[a].Warm) : a.CompareTo(b));
        worn.Pieces = Array.ConvertAll(order, i => sorted[i]);
        worn.Stamp = StampOf(body);
        worn.Again = false;
    }

    // K-3PS-C's light in the air before a goggle's eyepieces hangs on the goggles, and is no part of anyone. Its sheets are
    // two metres wide until its own shader sets them by the lens: drawn with ours they stood as a box over an enemy whose
    // night vision was on (the user's picture, 2026-12-26).
    private static bool InTheAir(Renderer r)
    {
        Material? material = r.sharedMaterial;
        if (material == null || material.shader == null || material.shader.name != "Justachae/NVG/AirLight")
            return false;
        Il2.Once("Body heat: the light in the air before someone's eyepieces left out of the heat.");
        return true;
    }

    // ---- the dead ----
    // Times on the game's own clock (seven times real time in a raid), as the day's heat and the night's cooling: bare skin
    // and the eyes reach the air in about one and a half to two hours (post-mortem infrared studies), a clothed trunk more
    // slowly, heat still coming through from inside: an exponential with two and a half hours.
    private const float Cooling = 150f * 60f;

    private static double Now()
    {
        GameDateTime? clock = Singleton<GameWorld>.Instance?.GameDateTime;
        return clock != null ? clock.Calculate().Ticks / 1e7 : Time.time;
    }

    // ---- machines ----
    // The game's own method gives them the colour of their paint, as cold as a wall: the BTR (its engine runs all raid and
    // warms the hull through), the airdrop's plane (its engines, against the cold sky) and a landed crate's burning flare.
    private static readonly Dictionary<IntPtr, (GameObject Of, Piece[] Pieces)> Machines = new();

    // What only darkens the ground is no part of a machine: the BTR stands on a see-through box wider than itself, on which the
    // game paints its soft shadow (BTRShadow/ShadowCube), and it was drawn warm with the hull: a rectangle on the ground (the
    // user's picture, 2026-12-26). Nor are the unseen meshes that only cast a shadow.
    private static bool OnlyShadow(Renderer r)
    {
        if (r.shadowCastingMode == ShadowCastingMode.ShadowsOnly)
            return true;
        Material? material = r.sharedMaterial;
        return material != null && material.shader != null && material.shader.name == "Global Fog/Transparent Blob Shadow";
    }

    private static void Machine(CommandBuffer cb, Material material, GameObject machine, float warm, string what)
    {
        if (!Machines.TryGetValue(machine.Pointer, out var known) || known.Of == null)
        {
            var pieces = new List<Piece>();
            foreach (Renderer r in machine.GetComponentsInChildren<Renderer>(true))
                if (r != null && (r.TryCast<MeshRenderer>() != null || r.TryCast<SkinnedMeshRenderer>() != null) && !OnlyShadow(r))
                    pieces.Add(new Piece { Of = r, Subs = Mathf.Max(1, r.sharedMaterials.Length) });
            if (Machines.Count > 16)
                Machines.Clear();
            Machines[machine.Pointer] = known = (machine, pieces.ToArray());
            if (SaidMachines.Add(what))
                Plugin.Log?.LogInfo($"Body heat: the {what} is warm in the picture ({pieces.Count} renderers).");
        }
        cb.SetGlobalVector(PartId, new Vector4(warm, 0f, 0f, 0f));
        foreach (Piece p in known.Pieces)
            if (Shown(p.Of))
                for (int sub = 0; sub < p.Subs; sub++)
                    cb.DrawRenderer(p.Of, material, sub, 0);
    }

    private static bool Shown(Renderer r) => r != null && r.isVisible && r.enabled && r.gameObject.activeInHierarchy;

    private static Vector4 Palm(Transform? palm)
    {
        if (palm == null)
            return Vector4.zero;
        Vector3 p = palm.position;
        return new Vector4(p.x, p.y, p.z, 1f);
    }

    private static int Draw(CommandBuffer cb, Material material, Worn worn, Player owner, bool own)
    {
        int drawn = 0;
        Transform? body = null;
        foreach (Piece p in worn.Pieces)
        {
            if (p.Of == null)
            {
                worn.Again = true;
                continue;
            }
            if (!Shown(p.Of))
                continue;
            if (!own)
            {
                body ??= owner.PlayerBody.transform;
                // Gear taken off someone: the game may keep the very same model and put it on whoever wears it next.
                // Glasses looted off a body sat on the player's own head and were still drawn as that body's warm skin.
                if (!p.Of.transform.IsChildOf(body))
                {
                    worn.Again = true;
                    continue;
                }
            }
            if (drawn == 0)
            {
                PlayerBones? bones = own ? null : owner.PlayerBones;
                if (bones != null)
                {
                    cb.SetGlobalVector(PalmLId, Palm(bones.LeftPalm));
                    cb.SetGlobalVector(PalmRId, Palm(bones.RightPalm));
                }
            }
            // (your own hands and sleeves stay one heat: they are a blur before the goggle's lens)
            cb.SetGlobalVector(PartId, own ? new Vector4(1f, 0f, 0f, 0f) : new Vector4(p.Warm, p.Own ? 1f : 0f, 0f, 0f));
            for (int sub = 0; sub < p.Subs; sub++)
                cb.DrawRenderer(p.Of, material, sub, 0);
            drawn++;
        }
        return drawn;
    }

    // into the mask given, averaged to its pixels like the other copies (the outline shader's pass 25)
    internal static void Draw(CommandBuffer cb, RenderTexture mask, Material copy)
    {
        cb.SetRenderTarget(mask);
        cb.ClearRenderTarget(false, true, Color.clear);
        cb.SetGlobalTexture(BodyId, mask);
        if (!Anyone())
            return;
        cb.GetTemporaryRT(FullId, -1, -1, 0, FilterMode.Bilinear, RenderTextureFormat.RG16);
        cb.SetRenderTarget(FullId, BuiltinRenderTextureType.CameraTarget);
        cb.ClearRenderTarget(false, true, Color.clear);
        People(cb);
        cb.Blit(FullId, mask, copy, 25);
        cb.ReleaseTemporaryRT(FullId);
    }

    private static bool Anyone() => Singleton<GameWorld>.Instance is { } world && world != null && world.AllAlivePlayersList is { Count: > 0 };

    // into the target set (over the frame's depth)
    internal static void People(CommandBuffer cb, bool yours = true)
    {
        GameWorld? world = Singleton<GameWorld>.Instance;
        Material? material = Effects.Of("Justachae/BodyMask");
        var living = world != null ? world.AllAlivePlayersList : null;
        if (material == null || world == null || living == null || living.Count == 0)
            return;
        if (world.Pointer != _world)
        {
            Forget();
            _world = world.Pointer;
        }
        cb.SetGlobalFloat(CoolId, 0f);
        int frame = Time.frameCount, drawn = 0, count = living.Count;
        for (int i = 0; i < count; i++)
        {
            Player player = living[i];
            if (player == null)
                continue;
            if (!Known.TryGetValue(player.Pointer, out Worn? worn) || worn.Of == null)
                Known[player.Pointer] = worn = new Worn { Of = player, Again = true };
            worn.Seen = frame;
            PlayerBody? body = player.PlayerBody;
            if (body == null)
                continue;
            bool own = player.IsYourPlayer;
            if (worn.Again || (frame + i) % 15 == 0 && worn.Stamp != StampOf(body))
                Dress(worn, body, own);
            if (yours || !own)
                drawn += Draw(cb, material, worn, player, own);
        }
        if (world.BtrController?.BtrView is { } btr && btr != null)
            Machine(cb, material, btr.gameObject, 0.7f, "BTR");
        var flying = world.SynchronizableObjectLogicProcessor?._activeSynchronizableObjects;
        for (int i = 0, n = flying?.Count ?? 0; i < n; i++)
        {
            SynchronizableObject thing = flying![i];
            if (thing == null || !thing.gameObject.activeInHierarchy)
                continue;
            if (thing.TryCast<AirplaneSynchronizableObject>() != null)
                Machine(cb, material, thing.gameObject, 0.8f, "airdrop's plane");
            else if (thing.TryCast<AirdropSynchronizableObject>()?.AirdropFlare is { } flare && flare != null && flare.activeInHierarchy)
                Machine(cb, material, flare, 1f, "airdrop's flare");
        }
        Dead(cb, material, frame);
        if (!_saidBodies && drawn > 0)
        {
            _saidBodies = true;
            Plugin.Log?.LogInfo($"Body heat: {drawn} renderers of {count} people drawn into the mask.");
        }
    }

    // the dead, cooling: their warmth falls toward the air after death (Newton's law), the mask holds how warm
    private static void Dead(CommandBuffer cb, Material material, int frame)
    {
        double now = -1.0;
        foreach (var (key, worn) in Known)
        {
            if (worn.Seen == frame)
                continue;
            Player? dead = worn.Of;
            PlayerBody? body = dead != null ? dead.PlayerBody : null;
            if (dead == null || body == null || dead.IsYourPlayer)
            {
                Gone.Add(key);
                continue;
            }
            if (now < 0.0)
                now = Now();
            if (worn.DiedAt < 0.0)
            {
                if (dead.HealthController is { IsAlive: true })
                {
                    Gone.Add(key);
                    continue;
                }
                worn.DiedAt = now;
            }
            float left = Mathf.Exp(-(float)Math.Max(now - worn.DiedAt, 0.0) / Cooling);
            if (left < 0.02f)
                continue;
            if (worn.Again || (frame + (int)(key.ToInt64() >> 5 & 15)) % 15 == 0 && worn.Stamp != StampOf(body))
                Dress(worn, body, false);
            cb.SetGlobalFloat(CoolId, 1f - left);
            if (Draw(cb, material, worn, dead, false) > 0 && !_saidCorpse)
            {
                _saidCorpse = true;
                Plugin.Log?.LogInfo($"Body heat: a body in the mask, {(now - worn.DiedAt) / 60.0:F0} game minutes after death, warmth {left:F2}.");
            }
        }
        cb.SetGlobalFloat(CoolId, 0f);
        foreach (IntPtr key in Gone)
            Known.Remove(key);
        Gone.Clear();
    }
}
