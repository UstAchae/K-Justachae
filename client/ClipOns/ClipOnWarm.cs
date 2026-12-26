using UnityEngine;
using UnityEngine.Rendering;

namespace UstAchae.Justachae;

// A graphics driver makes a shader ready as it is first drawn with, and the frame waits for it. Each pass of the clip-ons'
// pictures is drawn once into a few pixels, one a frame, as soon as a weapon carries one: not at the first aim through it.
internal static class ClipOnWarm
{
    private static readonly string[] Shaders = { "Justachae/ClipOnTube", "Justachae/ClipOnThermal", "Justachae/ClipOnBack" };
    private static readonly RenderTextureFormat[] Formats = { RenderTextureFormat.ARGBHalf, RenderTextureFormat.RHalf };
    private static int _shader, _pass;
    private static RenderTexture?[]? _into;
    private static CommandBuffer? _cb;

    internal static void Step()
    {
        if (_shader >= Shaders.Length)
            return;
        Material? material = Effects.Of(Shaders[_shader]);
        if (material == null || _pass >= material.passCount)
        {
            _pass = 0;
            if (++_shader >= Shaders.Length)
                Done();
            return;
        }
        if (_into == null)
        {
            _into = new RenderTexture?[Formats.Length];
            for (int i = 0; i < Formats.Length; i++)
            {
                _into[i] = new RenderTexture(8, 8, 0, Formats[i], RenderTextureReadWrite.Linear) { name = "Justachae clip-on warm-up", hideFlags = HideFlags.DontSave };
                _into[i]!.Create();
            }
            _cb = new CommandBuffer { name = "Justachae clip-on warm-up" };
        }
        _cb!.Clear();
        for (int i = 0; i < _into.Length; i++)
            _cb.Blit(Texture2D.blackTexture, _into[i], material, _pass);
        Graphics.ExecuteCommandBuffer(_cb);
        _pass++;
    }

    private static void Done()
    {
        if (_into != null)
            foreach (RenderTexture? one in _into)
                if (one != null)
                {
                    one.Release();
                    Object.Destroy(one);
                }
        _into = null;
        _cb?.Release();
        _cb = null;
        Plugin.Log?.LogInfo("Clip-on sights: their pictures' shaders are ready.");
    }
}
