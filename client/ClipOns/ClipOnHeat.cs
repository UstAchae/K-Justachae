using RenderStackStructure.ThermalVisionStructure;
using UnityEngine;
using UnityEngine.Rendering;

namespace UstAchae.Justachae;

// The Trijicon UTC XII's own picture: 640 x 480 pixels over 6 x 4.5 degrees (its data sheet), white hot or black hot, spread
// over the display by the unit's gain control. The heat is made from the shapes the scope's camera draws and the people's
// body heat. The game's thermal stays switched on for that camera for what it does to the scene (heat instead of colours);
// its own finish is taken out and ours put over everything in the end.
internal static class ClipOnHeat
{
    private const float PixelsPerDegree = 480f / 4.5f, FieldWidth = 6f, FieldHeight = 4.5f;
    private static readonly float HalfWide = Mathf.Tan(FieldWidth * 0.5f * Mathf.Deg2Rad), HalfHigh = Mathf.Tan(FieldHeight * 0.5f * Mathf.Deg2Rad);
    private const float LagSeconds = 0.010f;                 // an uncooled sensor's own
    private const float NoiseDegrees = 0.04f;
    private const float Follow = 0.35f, Period = 0.1f;       // seconds: the gain control's own, and between its readings (in the shader)
    private const int Samples = 64, AroundSize = 256;

    private static int Id(string name) => Shader.PropertyToID(name);
    private static readonly int BodyId = Id("_ClipOnBody"), BeforeId = Id("_ClipOnBefore"), SensorId = Id("_ClipOnSensor"), LevelId = Id("_ClipOnLevel"), FieldId = Id("_ClipOnField"), MeterId = Id("_ClipOnMeter"),
        NormalsId = Id("_ClipOnNormals"), SpecularId = Id("_ClipOnSpecular"), ToWorldId = Id("_ClipOnToWorld"), EyeId = Id("_ClipOnEye"), AcrossId = Id("_ClipOnAcross"), UprightId = Id("_ClipOnUpright"), AlongId = Id("_ClipOnAlong"), NowId = Id("_JustachaeClipNow"),
        GainId = Id("_ClipOnGain"), GainById = Id("_ClipOnGainBy"), CountsId = Id("_ClipOnCounts"), RowsId = Id("_JustachaeClipRows"), NextId = Id("_JustachaeClipGain");

    internal static readonly int AroundId = Id("_ClipOnAround");
    internal static RenderTexture? Light => _around;
    private static float _readAt = -10f, _usedAt = -10f;
    private static int _takenAt = -10;
    private static RenderTexture? _heat, _sensor, _gain, _around;
    private static CommandBuffer? _surfaces, _light;
    private static Camera? _on, _lightOn;

    internal static bool Ready => Effects.Of("Justachae/ClipOnThermal") != null && Effects.Of("Justachae/BodyMask") != null;
    internal static bool InUse => Time.unscaledTime - _usedAt < 0.25f;

    // Its settings given to the game's thermal, without any of its extras (they would be laid into what we take).
    internal static void Plain(ScopeThermalVisionData data)
    {
        data.ThermalVisionIsGlitch = data.ThermalVisionIsPixelated = data.ThermalVisionIsNoisy = data.ThermalVisionIsMotionBlurred = data.ThermalVisionIsFpsStuck = false;
    }

    private static RenderTexture Ensure(ref RenderTexture? texture, int width, int height, string name)
    {
        if (texture != null && texture.width == width && texture.height == height)
            return texture;
        Free(ref texture);
        texture = new RenderTexture(width, height, 0, RenderTextureFormat.RHalf, RenderTextureReadWrite.Linear) { name = "Justachae " + name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        texture.Create();
        return texture;
    }

    private static void Free(ref RenderTexture? texture)
    {
        if (texture == null)
            return;
        texture.Release();
        UnityEngine.Object.Destroy(texture);
        texture = null;
    }

    // ---- the heat ----
    // As the scope camera culls: what is kept of its surfaces right after they are drawn (before the game's own decals).
    internal static void Attach(Camera camera)
    {
        _surfaces ??= new CommandBuffer { name = "Justachae clip-on surfaces" };
        if (!Il2.Same(_on, camera))
        {
            LeaveHeat();
            camera.AddCommandBuffer(CameraEvent.AfterGBuffer, _surfaces);
            _on = camera;
        }
        _surfaces.Clear();
        _surfaces.GetTemporaryRT(NormalsId, -1, -1, 0, FilterMode.Point, RenderTextureFormat.ARGB2101010, RenderTextureReadWrite.Linear);
        _surfaces.GetTemporaryRT(SpecularId, -1, -1, 0, FilterMode.Point, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        _surfaces.Blit(BuiltinRenderTextureType.GBuffer2, NormalsId);
        _surfaces.Blit(BuiltinRenderTextureType.GBuffer1, SpecularId);
    }

    // The scope camera is a tube's.
    internal static void LeaveHeat()
    {
        if (_on != null && _surfaces != null)
            _on.RemoveCommandBuffer(CameraEvent.AfterGBuffer, _surfaces);
        _on = null;
        _takenAt = -10;
    }

    internal static void Leave()
    {
        LeaveHeat();
        if (_lightOn != null && _light != null)
            _lightOn.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, _light);
        _lightOn = null;
    }

    internal static void Release()
    {
        Leave();
        Free(ref _heat);
        Free(ref _sensor);
    }

    // In place of the game's own thermal picture, all being drawn: the degrees over the air of every point the camera sees.
    internal static void Take(ThermalVisionRenderer renderer, Camera camera)
    {
        Material? material = Effects.Of("Justachae/ClipOnThermal");
        if (material == null || !Il2.Same(_on, camera) || renderer._thermalVisionCb is not { } cb)
            return;
        renderer._noiseCb?.Clear();
        Ensure(ref _heat, camera.pixelWidth, camera.pixelHeight, "clip-on heat");
        cb.Clear();
        cb.SetGlobalMatrix(ToWorldId, (GL.GetGPUProjectionMatrix(camera.projectionMatrix, true) * camera.worldToCameraMatrix).inverse);
        cb.SetGlobalVector(EyeId, camera.transform.position);
        cb.GetTemporaryRT(BodyId, -1, -1, 0, FilterMode.Bilinear, RenderTextureFormat.RG16, RenderTextureReadWrite.Linear);
        cb.SetRenderTarget(BodyId, BuiltinRenderTextureType.CameraTarget);
        cb.ClearRenderTarget(false, true, Color.clear);
        ThermalBodies.People(cb);
        cb.Blit(BuiltinRenderTextureType.CameraTarget, _heat, material, 0);
        ClipOnBack.Keep(cb, BuiltinRenderTextureType.CameraTarget, camera.pixelWidth, camera.pixelHeight);
        cb.ReleaseTemporaryRT(BodyId);
        cb.ReleaseTemporaryRT(NormalsId);
        cb.ReleaseTemporaryRT(SpecularId);
        cb.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
        _takenAt = Time.frameCount;
    }

    // How light it is around the shooter: the mean of the lit scene the main camera draws, read on the graphics card.
    internal static void Around(Camera main)
    {
        Material? material = Effects.Of("Justachae/ClipOnThermal");
        if (material == null || Il2.Same(_lightOn, main))
            return;
        if (_around == null)
        {
            _around = new RenderTexture(AroundSize, AroundSize, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                name = "Justachae clip-on surroundings", useMipMap = true, autoGenerateMips = false, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave,
            };
            _around.Create();
        }
        if (_light == null)
        {
            _light = new CommandBuffer { name = "Justachae clip-on surroundings" };
            _light.Blit(BuiltinRenderTextureType.CameraTarget, _around, material, 3);
            _light.GenerateMips((RenderTargetIdentifier)_around);
            _light.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
        }
        if (_lightOn != null)
            _lightOn.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, _light);
        main.AddCommandBuffer(CameraEvent.BeforeForwardAlpha, _light);
        _lightOn = main;
    }

    // ---- the sensor and its display, over the scope camera's finished picture ----
    // scope: seen through a day scope; else in the eyepiece, by an eye that may look in aslant (one: the device, eye: the camera).
    internal static void Draw(CommandBuffer cb, RenderTargetIdentifier to, float field, float aspect, bool scope, ClipOn one, Transform eye)
    {
        Material? material = Effects.Of("Justachae/ClipOnThermal");
        if (material == null || _heat == null || _takenAt != Time.frameCount)
            return;
        // The sensor's own pixels, however far the day scope enlarges them (in steps, for a zoom being turned).
        int rows = Mathf.Clamp(Mathf.RoundToInt(PixelsPerDegree * field / 4f) * 4, 16, 1024);
        int columns = Mathf.Clamp(rows * _heat.width / Mathf.Max(_heat.height, 1), 16, 2048);
        bool anew = _sensor == null || _sensor.width != columns || _sensor.height != rows;
        RenderTexture sensor = Ensure(ref _sensor, columns, rows, "clip-on sensor");
        var half = scope ? new Vector2(FieldWidth / (field * aspect), FieldHeight / field) * 0.5f : Vector2.one;
        cb.GetTemporaryRT(NowId, columns, rows, 0, FilterMode.Bilinear, RenderTextureFormat.RHalf, RenderTextureReadWrite.Linear);
        cb.SetGlobalTexture(BeforeId, sensor);
        // (in the eyepiece no lag: its picture is cut anew each frame to where the eyepiece is)
        cb.SetGlobalVector(SensorId, new Vector4(0f, anew || !scope ? 0f : Mathf.Exp(-Time.unscaledDeltaTime / LagSeconds), 1f / columns, 1f / rows));
        cb.Blit(_heat, NowId, material, 1);
        cb.CopyTexture(NowId, sensor);
        cb.ReleaseTemporaryRT(NowId);
        Meter(cb, material, sensor, half);
        cb.SetGlobalVector(LevelId, new Vector4(0f, 0f, Time.time % 1000f, NoiseDegrees));
        cb.SetGlobalVector(FieldId, new Vector4(HalfWide, HalfHigh, ClipOns.BlackHot ? 1f : 0f, ClipOnBack.KnownNow));
        ClipOnBack.Give(cb);
        // the device's own axes, for the picture's points
        float tan = Mathf.Tan(field * 0.5f * Mathf.Deg2Rad);
        Vector3 along = Vector3.forward, across = Vector3.right, upright = Vector3.up;
        if (!scope && one.GlassAt != null)
        {
            Quaternion back = Quaternion.Inverse(eye.rotation);
            Vector3 axis = -one.GlassAt.up, up = Vector3.ProjectOnPlane(one.Root.up, axis).normalized;
            along = back * axis;
            upright = back * up;
            across = back * Vector3.Cross(up, axis);
        }
        cb.SetGlobalVector(AcrossId, new Vector4(across.x * tan * aspect, across.y * tan, across.z, 0f));
        cb.SetGlobalVector(UprightId, new Vector4(upright.x * tan * aspect, upright.y * tan, upright.z, 0f));
        cb.SetGlobalVector(AlongId, new Vector4(along.x * tan * aspect, along.y * tan, along.z, 0f));
        cb.Blit(sensor, to, material, 2);
    }

    // ---- the gain control ----
    // Worked out on the graphics card, and kept there in one pixel.
    private static void Meter(CommandBuffer cb, Material material, RenderTexture sensor, Vector2 half)
    {
        float time = Time.unscaledTime;
        bool fresh = time - _usedAt > 0.5f;
        _usedAt = time;
        if (_gain == null)
        {
            _gain = new RenderTexture(1, 1, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { name = "Justachae clip-on gain", filterMode = FilterMode.Point, hideFlags = HideFlags.DontSave };
            _gain.Create();
            cb.SetRenderTarget(_gain);
            cb.ClearRenderTarget(false, true, Color.clear);
            fresh = true;
        }
        bool read = fresh || time - _readAt >= Period;
        if (read)
        {
            _readAt = time;
            cb.SetGlobalVector(MeterId, new Vector4(Mathf.Min(half.x * 2f, 1f), Mathf.Min(half.y * 2f, 1f), 0f, 0f));
            cb.GetTemporaryRT(RowsId, Samples, Samples, 0, FilterMode.Point, RenderTextureFormat.RHalf, RenderTextureReadWrite.Linear);
            cb.GetTemporaryRT(CountsId, Samples, 1, 0, FilterMode.Point, RenderTextureFormat.RHalf, RenderTextureReadWrite.Linear);
            cb.Blit(sensor, RowsId, material, 4);
            cb.Blit(RowsId, CountsId, material, 5);
        }
        cb.SetGlobalVector(GainById, new Vector4(read ? 1f : 0f, fresh ? 1f : 1f - Mathf.Exp(-Time.unscaledDeltaTime / Follow), 0f, 0f));
        cb.GetTemporaryRT(NextId, 1, 1, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        cb.Blit(_gain, NextId, material, 6);
        cb.CopyTexture(NextId, _gain);
        cb.ReleaseTemporaryRT(NextId);
        if (read)
        {
            cb.ReleaseTemporaryRT(CountsId);
            cb.ReleaseTemporaryRT(RowsId);
        }
        cb.SetGlobalTexture(GainId, _gain);
    }
}
