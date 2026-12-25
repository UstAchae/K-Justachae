using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using EFT.InventoryLogic;
using Il2CppInterop.Runtime.InteropTypes;
using UnityEngine;

namespace UstAchae.Justachae;

// Small helpers for the game's IL2CPP objects as BepInEx 6 shows them.
internal static class Il2
{
    // The same game object: the wrapper around it may be another one each time it is read.
    internal static bool Same(Il2CppObjectBase? a, Il2CppObjectBase? b) =>
        a is not null && b is not null && a.Pointer == b.Pointer;

    private static readonly HashSet<string> Said = new();

    // Logged once, by its own text.
    internal static void Once(string text)
    {
        if (Said.Add(text))
            Plugin.Log?.LogInfo(text);
    }

    // Whatever goes wrong in a hook stays there, and is said once.
    internal static void Safely(string what, Action act)
    {
        try
        {
            act();
        }
        catch (Exception e)
        {
            if (Said.Add("!" + what))
                Plugin.Log?.LogError($"{what} failed (said once): {e}");
        }
    }

    internal static JsonElement? Table(string name)
    {
        using Stream? stream = typeof(Il2).Assembly.GetManifestResourceStream(name);
        if (stream == null)
        {
            Plugin.Log?.LogError($"{name} is missing from the DLL.");
            return null;
        }
        return JsonDocument.Parse(stream).RootElement;
    }

    internal static Vector3 Vector(JsonElement of, string name) =>
        of.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Array ? Vector(v) : Vector3.zero;

    internal static Vector3 Vector(JsonElement v) => new(v[0].GetSingle(), v[1].GetSingle(), v[2].GetSingle());

    internal static Quaternion Turn(JsonElement of, string name)
    {
        JsonElement v = of.GetProperty(name);
        return new Quaternion(v[0].GetSingle(), v[1].GetSingle(), v[2].GetSingle(), v[3].GetSingle());
    }

    internal static float Number(JsonElement of, string name, float otherwise) =>
        of.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : otherwise;

    internal static string Text(JsonElement of, string name) =>
        of.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    // ---- items ----
    internal static string Kind(Item? item) => item != null ? item.StringTemplateId ?? "" : "";

    internal static Slot? SlotOf(Item? item) => item?.CurrentAddress?.Container?.TryCast<Slot>();

    internal static Slot? SlotNamed(Item? item, string id)
    {
        if (item?.TryCast<CompoundItem>() is not { } compound || compound.Slots == null)
            return null;
        foreach (Slot slot in compound.Slots)
            if (slot != null && slot.ID == id)
                return slot;
        return null;
    }

    // ---- transforms ----
    private static readonly List<Transform> Queue = new();

    // The first node under root (not root itself) the test takes, breadth first, not inside `skip`.
    internal static Transform? Deep(Transform root, Func<string, bool> named, Transform? skip = null)
    {
        Queue.Clear();
        Queue.Add(root);
        Transform? found = null;
        for (int i = 0; i < Queue.Count; i++)
        {
            Transform t = Queue[i];
            if (skip is not null && Same(t, skip))
                continue;
            if (i > 0 && named(t.name))
            {
                found = t;
                break;
            }
            for (int c = 0, n = t.childCount; c < n; c++)
                Queue.Add(t.GetChild(c));
        }
        Queue.Clear();
        return found;
    }

    internal static Transform? Deep(Transform root, string name, Transform? skip = null) =>
        Deep(root, n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase), skip);
}

// Something of ours kept for a Unity object, by the object itself: it is held here, so that no other comes to its place
// in memory meanwhile, and let go of once Unity has destroyed it.
internal sealed class Kept<T>
{
    private readonly Dictionary<IntPtr, (UnityEngine.Object Of, T Value)> _all = new();
    private int _pruneAt = 256;

    internal int Count => _all.Count;

    internal bool TryGet(UnityEngine.Object of, out T value)
    {
        bool has = _all.TryGetValue(of.Pointer, out var kept);
        value = kept.Value;
        return has;
    }

    internal void Set(UnityEngine.Object of, T value)
    {
        _all[of.Pointer] = (of, value);
        if (_all.Count < _pruneAt)
            return;
        var gone = new List<IntPtr>();
        foreach (var one in _all)
            if (one.Value.Of == null)
                gone.Add(one.Key);
        foreach (IntPtr key in gone)
            _all.Remove(key);
        _pruneAt = Math.Max(256, _all.Count * 2);
    }

    internal void Remove(UnityEngine.Object of) => _all.Remove(of.Pointer);

    // The objects, as they are now (they may be removed while going over them).
    internal UnityEngine.Object[] All()
    {
        if (_all.Count == 0)
            return Array.Empty<UnityEngine.Object>();
        var all = new List<UnityEngine.Object>(_all.Count);
        foreach (var one in _all.Values)
            all.Add(one.Of);
        return all.ToArray();
    }
}
