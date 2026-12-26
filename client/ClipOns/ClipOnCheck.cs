using System.Globalization;
using System.Text;
using UnityEngine;

namespace UstAchae.Justachae;

// FOR MEASURING, to be taken out again: three times a session (4, 20 and 60 s of looking through a clip-on) the levels behind
// its picture are read back and written into the log.
internal static class ClipOnCheck
{
    private static readonly float[] At = { 4f, 20f, 60f };
    private static int _next;
    private static float _looked;

    internal static void Step(RenderTexture? card, RenderTexture? graded, RenderTexture? ungrade, RenderTexture? back)
    {
        _looked += Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        if (_next >= At.Length || _looked < At[_next])
            return;
        _next++;
        RenderTexture? was = RenderTexture.active;
        var said = new StringBuilder("Measuring the clip-on's levels. ");
        Row(said, "greys, card or graded", card, 0, 16);
        Row(said, "graded, the other", graded, 0, 16);
        Row(said, "turned round", ungrade, 0, 16);
        Row(said, "turned round, over black", ungrade, 1, 16);
        Row(said, "gain", ClipOnHeat.Gain, 0, 1);
        if (ClipOnHeat.Light is { } light)
        {
            RenderTexture small = RenderTexture.GetTemporary(8, 8, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            Graphics.Blit(light, small);   // (64 of its points)
            Row(said, "light around, its middle row", small, 4, 8);
            RenderTexture.ReleaseTemporary(small);
        }
        Row(said, "housing, its middle row", back, back != null ? back.height / 2 : 0, 16);
        RenderTexture.active = was;
        Plugin.Log?.LogInfo(said.ToString());
    }

    private static void Row(StringBuilder said, string name, RenderTexture? of, int row, int points)
    {
        if (of == null || points == 0)
            return;
        var read = new Texture2D(of.width, 1, TextureFormat.RGBAFloat, false, true);
        RenderTexture.active = of;
        read.ReadPixels(new Rect(0, row, of.width, 1), 0, 0, false);
        Color[] all = read.GetPixels();
        said.Append(name).Append(": ");
        for (int i = 0; i < points; i++)
        {
            Color c = all[Mathf.Min((i * 2 + 1) * of.width / (points * 2), of.width - 1)];
            said.Append(string.Format(CultureInfo.InvariantCulture, "{0:F3}/{1:F3}/{2:F3} ", c.r, c.g, c.b));
        }
        said.Append("| ");
        Object.Destroy(read);
    }
}
