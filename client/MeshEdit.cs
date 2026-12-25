using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;

namespace UstAchae.Justachae;

// A copy of one of the game's meshes with some triangles left out or its points moved. The game's own are not readable on
// the CPU, so they are read back through the GPU (Justachae/MeshRead, as K-3PS-C reads the goggles'): every triangle comes
// with its own three vertices, in the mesh's own order, submesh after submesh. Position, normal, tangent and UV are all
// these meshes have.
internal static class MeshEdit
{
    private const int Width = 256;

    internal static int Triangles(Mesh mesh)
    {
        int n = 0;
        for (int s = 0; s < mesh.subMeshCount; s++)
            n += (int)mesh.GetIndexCount(s) / 3;
        return n;
    }

    // `drop`: triangles, numbered over the submeshes in turn. Null when the mesh could not be read.
    internal static Mesh? Copy(Mesh from, string name, HashSet<int>? drop, Func<Vector3, Vector3>? move)
    {
        var points = new List<Vector3>();
        var normals = new List<Vector3>();
        var tangents = new List<Vector4>();
        var uvs = new List<Vector2>();
        var indices = new List<int[]>();
        int at = 0;
        for (int s = 0; s < from.subMeshCount; s++)
        {
            if (!Read(from, s, out Vector3[] p, out Vector3[] n, out Vector4[] t, out Vector2[] u))
                return null;
            int first = points.Count;
            for (int i = 0; i + 2 < p.Length; i += 3, at++)
            {
                if (drop != null && drop.Contains(at))
                    continue;
                for (int k = i; k < i + 3; k++)
                {
                    points.Add(move != null ? move(p[k]) : p[k]);
                    normals.Add(n[k]);
                    tangents.Add(t[k]);
                    uvs.Add(u[k]);
                }
            }
            int[] own = new int[points.Count - first];
            for (int i = 0; i < own.Length; i++)
                own[i] = first + i;
            indices.Add(own);
        }
        Mesh copy = new() { name = name, hideFlags = HideFlags.HideAndDontSave };
        if (points.Count > ushort.MaxValue)
            copy.indexFormat = IndexFormat.UInt32;
        copy.vertices = new Il2CppStructArray<Vector3>(points.ToArray());
        copy.normals = new Il2CppStructArray<Vector3>(normals.ToArray());
        copy.tangents = new Il2CppStructArray<Vector4>(tangents.ToArray());
        copy.uv = new Il2CppStructArray<Vector2>(uvs.ToArray());
        copy.subMeshCount = indices.Count;
        for (int s = 0; s < indices.Count; s++)
            copy.SetTriangles(new Il2CppStructArray<int>(indices[s]), s);
        copy.RecalculateBounds();
        copy.UploadMeshData(true);
        return copy;
    }

    private static bool Read(Mesh mesh, int submesh, out Vector3[] pos, out Vector3[] normal, out Vector4[] tangent, out Vector2[] uv)
    {
        pos = normal = Array.Empty<Vector3>();
        tangent = Array.Empty<Vector4>();
        uv = Array.Empty<Vector2>();
        int vertices = (int)mesh.GetIndexCount(submesh);
        if (vertices == 0)
            return true;
        if (Effects.Of("Justachae/MeshRead") is not { } material || mesh.GetTopology(submesh) != MeshTopology.Triangles)
            return false;
        int height = (vertices + Width - 1) / Width;
        material.SetFloat("_Width", Width);
        material.SetFloat("_Height", height);
        var targets = new RenderTexture[4];
        var ids = new Il2CppStructArray<RenderTargetIdentifier>(4);
        for (int i = 0; i < 4; i++)
        {
            targets[i] = new RenderTexture(Width, height, 0, RenderTextureFormat.ARGBFloat) { filterMode = FilterMode.Point };
            targets[i].Create();
            ids[i] = new RenderTargetIdentifier(targets[i]);
        }
        var command = new CommandBuffer { name = "Justachae mesh read" };
        command.SetRenderTarget(ids, ids[0]);
        command.ClearRenderTarget(false, true, Color.clear);
        command.DrawMesh(mesh, Matrix4x4.identity, material, submesh, 0);
        Graphics.ExecuteCommandBuffer(command);
        command.Release();

        var data = new Color[4][];
        RenderTexture? previous = RenderTexture.active;
        var read = new Texture2D(Width, height, TextureFormat.RGBAFloat, false);
        for (int i = 0; i < 4; i++)
        {
            RenderTexture.active = targets[i];
            read.ReadPixels(new Rect(0, 0, Width, height), 0, 0, false);
            data[i] = read.GetPixels();
        }
        RenderTexture.active = previous;
        UnityEngine.Object.Destroy(read);
        foreach (RenderTexture target in targets)
        {
            target.Release();
            UnityEngine.Object.Destroy(target);
        }

        pos = new Vector3[vertices];
        normal = new Vector3[vertices];
        tangent = new Vector4[vertices];
        uv = new Vector2[vertices];
        int got = 0;
        for (int px = 0; px < data[0].Length; px++)
        {
            int k = Mathf.RoundToInt(data[0][px].a) - 1;
            if (k < 0 || k >= vertices)
                continue;
            Color p = data[0][px], n = data[1][px], t = data[2][px], u = data[3][px];
            pos[k] = new Vector3(p.r, p.g, p.b);
            normal[k] = new Vector3(n.r, n.g, n.b);
            tangent[k] = new Vector4(t.r, t.g, t.b, t.a);
            uv[k] = new Vector2(u.r, u.g);
            got++;
        }
        return got == vertices;
    }
}

// Our copies of the game's meshes, made once for each; destroyed once the game has let go of the mesh they came from.
internal sealed class Copies
{
    private readonly Dictionary<(IntPtr, string), (Mesh From, Mesh? Made)> _all = new();

    // Null too when it could not be made: not tried again.
    internal bool TryGet(Mesh from, string key, out Mesh? made)
    {
        bool has = _all.TryGetValue((from.Pointer, key), out var kept);
        made = kept.Made;
        return has && (made is null || made != null);
    }

    internal void Add(Mesh from, string key, Mesh? made)
    {
        var gone = new List<(IntPtr, string)>();
        foreach (var one in _all)
            if (one.Value.From == null)
                gone.Add(one.Key);
        foreach (var old in gone)
        {
            if (_all[old].Made is { } copy && copy != null)
                UnityEngine.Object.Destroy(copy);
            _all.Remove(old);
        }
        _all[(from.Pointer, key)] = (from, made);
    }
}
