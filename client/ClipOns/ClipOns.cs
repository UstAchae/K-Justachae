using System;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP.Configuration;
using EFT;
using EFT.CameraControl;
using Il2CppInterop.Runtime;
using RenderStackStructure.Core;
using RenderStackStructure.ThermalVisionStructure;
using UnityEngine;
using UnityEngine.Rendering;
using GameEffects = RenderStackStructure.Core.ImageEffects;
using GameNightVision = RenderStackStructure.ImageEffects.NightVisionStructure.NightVision;

namespace UstAchae.Justachae;

// The clip-on sights (AN/PVS-27, AN/PVS-30, UTC XII) looked through, on the game's own scope camera:
// - A magnified scope behind one: that camera's picture becomes the clip-on's. Its near plane goes past the clip-on, so the
//   housing does not fill it. For an image tube the camera's night vision is switched on, which has the game light infrared
//   lamps and lasers for it (and K-3PS-C leave them to it), but the game's green filter is not drawn: ours is, over the scope's
//   finished picture. For the thermal, the camera's thermal is (ClipOnHeat).
// - A red dot, a holographic sight or nothing behind it: the game's scope camera is idle then, and draws what the clip-on's
//   eyepiece shows. The device is 1x and afocal: the eye's line through any point of its eyepiece sees the scene in that same
//   direction, so the picture is the scene seen from the eye, with a near plane past the objective, and the glass shows it in
//   the line's direction, dark beyond half the device's field from its axis. The camera goes back as soon as the game wants it.
// Everything is placed as each camera is about to cull, the gun and the head being in their places by then.
internal static class ClipOns
{
    // The rear boot slips over the objective, so it may start slightly behind the scope's camera.
    private const float RearBehindTolerance = 0.06f;
    private const float AxisTolerance = 0.045f;              // how far its axis may be off the scope's
    private const float MaxEyeDistance = 1f;                 // the shooter's own, not one on another weapon
    private const float ScopeCovers = 0.8f;                  // seconds a magnifier takes to swing in over the eyepiece
    private const float NightGlow = 0.02f, ThermalGlow = 0.01f;   // the screen's light scattered past the field stop
    private const float LetGoAfter = 0.3f;                   // seconds without the eyepiece in view

    private static readonly int OnId = Shader.PropertyToID("_PVS22On"), PictureId = Shader.PropertyToID("_PVS22Picture"), ViewProjectionId = Shader.PropertyToID("_PVS22VP"),
        AxisId = Shader.PropertyToID("_PVS22Axis"), GlowId = Shader.PropertyToID("_PVS22Glow");

    // ---- settings ----
    internal static float Gain = 30f, Noise = 1f;
    internal static bool BlackHot;
    private static ConfigEntry<bool>? _blackHot;
    private static KeyboardShortcut _gainUp, _gainDown, _turn, _turnOther;

    internal static void Bind(ConfigFile file)
    {
        // (K-3PS-C looks for this library once, at its first key: it is loaded by then)
        PVS22.TubeGain.Arrows = PVS22.TubeGain.ModeArrows = false;
        const string section = "夹式瞄具";
        T Setting<T>(int order, string key, T value, string about, Action<T> set, AcceptableValueBase? within = null)
        {
            ConfigEntry<T> entry = file.Bind(section, key, value, new ConfigDescription(about, within, new ConfigurationManagerAttributes
            {
                Order = order, DispName = Lang.T(key), Category = Lang.T(section), Description = Lang.T(about),
            }));
            entry.SettingChanged += (_, _) => set(entry.Value);
            set(entry.Value);
            if (entry is ConfigEntry<bool> hot)
                _blackHot = hot;
            return entry.Value;
        }
        Setting(10, "与瞄具的距离", 0, "夹式瞄具离它后面的瞄具多远（毫米）。0 是紧贴着；调大就沿导轨往前移，增高架跟着一起移，拖动时马上生效。后面没有瞄具时不起作用；前移太多会超出护木。", v => ClipOnFit.Apart(v * 0.001f), new AcceptableValueRange<int>(0, 150));
        Setting(9, "像管增益", 30f, "夜视夹式瞄具（PVS-27、PVS-30）的增益旋钮拧到头时有多亮；两款再按各自的参数放大。", v => Gain = v, new AcceptableValueRange<float>(1f, 200f));
        Setting(8, "像管噪点", 1f, "夜视夹式瞄具画面的噪点：颗粒、闪点和固定花纹。0 是没有。", v => Noise = v, new AcceptableValueRange<float>(0f, 3f));
        Setting(7, "增益旋钮 +", new KeyboardShortcut(KeyCode.UpArrow), "透过夜视夹式瞄具瞄准时调高增益：点一下微调，按住连续变化。", v => _gainUp = v);
        Setting(6, "增益旋钮 -", new KeyboardShortcut(KeyCode.DownArrow), "透过夜视夹式瞄具瞄准时调低增益。", v => _gainDown = v);
        Setting(5, "热像黑热", false, "UTC XII 的画面：热的东西黑、景物亮（黑热），或反过来（白热）。", v => BlackHot = v);
        Setting(4, "白热 / 黑热", new KeyboardShortcut(KeyCode.LeftArrow), "透过 UTC XII 瞄准时在白热和黑热之间切换。", v => _turn = v);
        Setting(3, "白热 / 黑热（第二个键）", new KeyboardShortcut(KeyCode.RightArrow), "同上。", v => _turnOther = v);
    }

    // ---- what the frame finds ----
    private static OpticCameraManagerRs? _manager;
    private static Camera? _optic, _main;
    private static GameObject? _opticObject;
    private static Transform? _opticAt, _mainAt;
    private static IntPtr _opticEffects, _otherEffects;      // the scope camera's image effects that hold the night vision; others

    // looked through: with a scope behind it, or in its eyepiece
    private static ClipOn? _through;
    private static bool _eyepiece;                           // (the camera is ours)
    private static OpticSight? _sight;
    private static float _nearOwn;                           // the scope's own near plane
    private static float _field = 10f, _grain = 1f;
    private static bool _saidScope, _saidEyepiece;

    // which clip-on goes with the scope looked through: found again when a part went on or off, or the scope is another
    private static OpticSight? _searched;
    private static int _searchedAt = -1;
    private static ClipOn? _found;

    // the eyepiece in view
    private static ClipOn? _seen;
    private static float _seenAt = -10f, _scopeSince = -1f;
    private static int _drawnAt = -10;
    private static Matrix4x4 _viewProjection;
    private static MaterialPropertyBlock? _block;
    private static ClipOn? _lit;                             // whose glass is told to show a picture

    internal static bool TakesArrows { get; private set; }
    internal static bool TakesModeArrows { get; private set; }

    private static bool Aiming => LightKeys.MainPlayer?.ProceduralWeaponAnimation is { IsAiming: true };

    // ---- once a frame ----
    internal static void Update()
    {
        ClipOnNear.ShowAgain();   // (were a picture broken off half-way)
        if (ClipOn.All.Count == 0)
            return;
        ClipOnWarm.Step();
        TakesArrows = ClipOnTube.InUse && Aiming;
        TakesModeArrows = ClipOnHeat.InUse && Aiming;
        PVS22.TubeGain.Arrows = TakesArrows;
        PVS22.TubeGain.ModeArrows = TakesModeArrows;
        if (TakesArrows && !Cursor.visible)
            ClipOnTube.Keys(_gainUp, _gainDown);
        if (TakesModeArrows && !Cursor.visible && (KeyCheck.Down(_turn) || KeyCheck.Down(_turnOther)) && _blackHot != null)
        {
            _blackHot.Value = !BlackHot;
            Plugin.Log?.LogInfo($"Thermal clip-on: {(BlackHot ? "black hot" : "white hot")}.");
        }
        Cameras();
        if (_optic == null || _manager == null)
        {
            _through = null;
            _eyepiece = false;
            return;
        }
        OpticSight? sight = _manager.CurrentOpticSight;
        // (A magnifier swung aside: its half of the sight is put out. Were the game still to name it, its camera is let go of.)
        if (sight != null && !Il2.Same(sight, _sightNow))
        {
            _sightNow = sight;
            _sightObject = sight.gameObject;
        }
        if (sight != null && !_manager._isScreenMode && !_sightObject!.activeInHierarchy)
        {
            Il2.Once($"Clip-on sights: the game still had {sight.name} as the scope looked through, put out as it is; let go of.");
            _manager.SetOpticSight(null);
            sight = _manager.CurrentOpticSight;
        }
        bool scope = sight != null;
        if (!_eyepiece && _through != null && !scope)
            Left(null);
        if (_eyepiece && (scope || Time.unscaledTime - _seenAt > LetGoAfter || _seen == null || !Il2.Same(_seen.Root, _through?.Root)))
            GiveBack(scope);
        if (!_eyepiece && !scope && _seen != null && Time.unscaledTime - _seenAt < 0.1f)
            Borrow(_seen);
        else if (_eyepiece && _opticObject != null && !_opticObject.activeSelf)
        {
            Il2.Once("Clip-on sights: the scope camera taken for the eyepiece had been turned off; on again.");
            _opticObject.SetActive(true);
        }
        ClipOnReport.Update(scope);
    }

    // What stands in the way of the eyepiece's picture, for the log.
    internal static bool Drawn => _eyepiece && Time.frameCount - _drawnAt < 3;
    internal static string State => $"in view {(_seen != null ? $"{Time.unscaledTime - _seenAt:F2} s ago" : "never")}, taken {_eyepiece}, scope camera there {_optic != null}, on {(_opticObject != null && _opticObject.activeSelf)}, "
        + $"drawing {(_optic != null && _optic.isActiveAndEnabled)}, target {_manager?.RenderTarget != null}, main camera {_main != null}, at the eye {Time.frameCount - _atEye} frame(s) ago, drawn {Time.frameCount - _drawnAt} frame(s) ago";
    // The eye the gun is seen from: the camera's place, or, a goggle before the other eye leading (K-3PS-C with a PVS-14), the
    // bare eye's beside it. K-3PS-C draws the gun once more from there, and that is the eye that looks into the eyepiece.
    // (Up to 2.0.0-dev.24 the camera's alone: 74 mm off, the eyepiece was taken for not looked into.)
    internal static Vector3 Eye
    {
        get
        {
            Vector3 at = _mainAt!.position;
            return EyepieceLink.BareEye is { } bare ? at + bare(_mainAt.rotation) : at;
        }
    }
    internal static bool HasEye => _mainAt != null;
    private static int _atEye = -10;
    private static OpticSight? _sightNow;
    private static GameObject? _sightObject;

    // At the end of the frame, the game having set the scope camera's sight.
    internal static void LateUpdate() => ClipOnFit.Late();

    private static void Cameras()
    {
        ICameraManager? cameras = CameraManager.Exist ? CameraManager.Instance : null;
        Camera? main = cameras != null ? cameras.Camera : null;
        if (!Il2.Same(main, _main))
        {
            _main = main;
            _mainAt = main != null ? main.transform : null;
        }
        OpticCameraManagerRs? manager = cameras?.OpticCameraManager?.TryCast<OpticCameraManagerRs>();
        Camera? optic = manager?.Camera;
        if (optic == null)
            optic = null;
        if (!Il2.Same(optic, _optic) || !Il2.Same(manager, _manager))
        {
            _manager = manager;
            _optic = optic;
            _opticObject = optic != null ? optic.gameObject : null;
            _opticAt = optic != null ? optic.transform : null;
            _opticEffects = IntPtr.Zero;
            _through = null;
            _eyepiece = false;
            ClipOnHeat.Release();
        }
        _otherEffects = IntPtr.Zero;
    }

    // ---- as a camera is about to cull (RenderStack's own step, before it reckons with where the camera is) ----
    internal static void PreCull(Camera camera)
    {
        if (ClipOn.All.Count == 0 || camera == null)
            return;
        if (Il2.Same(camera, _optic))
        {
            if (_eyepiece)
                AtTheEye(camera);
            else
                InTheScope(camera);
        }
        else if (Il2.Same(camera, _main))
        {
            Eyepieces(camera);
        }
    }

    // ---- behind a magnified scope ----
    // The scope camera's picture is drawn: the gun is the other cameras' again.
    internal static void PostRender(Camera camera)
    {
        if (Il2.Same(camera, _optic))
            ClipOnNear.ShowAgain();
    }

    private static ClipOn? InFrontOf(OpticSight sight)
    {
        if (!Il2.Same(sight, _searched) || _searchedAt != ClipOn.Changes)
        {
            _searched = sight;
            _searchedAt = ClipOn.Changes;
            _found = null;
            WeaponPrefab? weapon = sight.GetComponentInParent<WeaponPrefab>();
            Transform root = weapon != null ? weapon.transform : sight.transform.root;
            foreach (ClipOn one in ClipOn.All)
                if (one.Root != null && one.Root.IsChildOf(root))
                    _found = one;
        }
        return _found is { Shown: true } ? _found : null;
    }

    private static bool InLine(ClipOn one, Vector3 at, Vector3 along, out float clear)
    {
        Vector3 front = one.Front.position - at, rear = one.Rear.position - at;
        float a = Vector3.Dot(front, along), b = Vector3.Dot(rear, along);
        clear = Mathf.Max(a, b) + 0.01f;
        if (Mathf.Min(a, b) < -RearBehindTolerance || Mathf.Max(a, b) <= 0f)
            return false;
        return (front - along * a).sqrMagnitude < AxisTolerance * AxisTolerance && (rear - along * b).sqrMagnitude < AxisTolerance * AxisTolerance;
    }

    private static void InTheScope(Camera camera)
    {
        OpticSight? sight = _manager!.CurrentOpticSight;
        ClipOn? one = sight != null ? InFrontOf(sight) : null;
        float clear = 0f;
        if (one != null && !InLine(one, _opticAt!.position, _opticAt.forward, out clear))
            one = null;
        if (one != null && !(one.Heat != null ? ClipOnHeat.Ready : ClipOnTube.Ready))
            one = null;
        ClipOnNear.Sees sees = one != null ? ClipOnNear.Look(one, _opticAt!, camera.fieldOfView) : ClipOnNear.Sees.Nothing;
        if (one == null || sees == ClipOnNear.Sees.Nothing)
        {
            if (_through != null)
                Left(sight);
            return;
        }
        if (_through != one || !Il2.Same(sight, _sight))
        {
            if (_through != null)
                Left(sight);
            _through = one;
            _sight = sight;
            _nearOwn = sight!._opticSettings?._camera?._nearClipPlane ?? 0.01f;
        }
        float near = Mathf.Max(_nearOwn, clear);
        camera.nearClipPlane = near;
        _field = camera.fieldOfView;
        _grain = 1f;
        ClipOnNear.Hide(one, sight!.transform, _opticAt!.position, _opticAt.forward, near);
        if (sees == ClipOnNear.Sees.Part)
            ClipOnNear.Draw(one, camera, _opticAt, _nearOwn);
        else
            ClipOnNear.Leave();
        Switch(one, camera);
        if (!_saidScope)
        {
            _saidScope = true;
            Plugin.Log?.LogInfo($"{one.Profile.Name} before {sight!.name}: the scope's picture is the clip-on's, {ClipOnProfile.Power(_field):F1}x, {camera.pixelWidth} x {camera.pixelHeight}, drawn from {near:F2} m on.");
        }
    }

    // The scope camera's night vision or thermal on, as the clip-on needs it (the game switches both off for a scope without).
    private static void Switch(ClipOn one, Camera camera)
    {
        GameNightVision? night = _manager!._nightVisionController?._nightVisionEffect;
        var heat = _manager._thermalVisionController;
        if (one.Heat == null)
        {
            if (heat is { On: true })
                heat.SetImmediate(false);
            ClipOnHeat.LeaveHeat();
            // (with some of the eyepiece seen, the light it brings is the tube's alone: ClipOnNear)
            Night(night, !ClipOnNear.Partly);
            return;
        }
        Night(night, false);
        if (ClipOnNear.Partly)
        {
            // (the game's thermal has every shader draw darker and redder: it stays off, the scope's view its own)
            if (heat is { On: true })
                heat.SetImmediate(false);
            ClipOnHeat.Attach(camera);
            ClipOnNear.Heat(camera);
            return;
        }
        if (heat == null)
            return;
        if (!heat.On)
        {
            ClipOnHeat.Plain(one.Heat);
            heat.ApplySettings(one.Heat.Cast<EFT.InventoryLogic.IThermalVisionComponentTemplate>());
            heat.SetImmediate(true);
        }
        ClipOnHeat.Attach(camera);
    }

    private static void Night(GameNightVision? night, bool on)
    {
        if (night == null || night._isEnabled == on)
            return;
        night._isEnabled = on;
        night.RebuildSetupCommandBuffer();
    }

    // No clip-on in it any more: the scope's own settings back. (With no scope looked through the game has switched the night
    // vision and the thermal off itself.)
    private static void Left(OpticSight? sight)
    {
        bool same = sight != null && Il2.Same(sight, _sight);
        _through = null;
        _sight = null;
        ClipOnHeat.LeaveHeat();
        ClipOnNear.Leave();
        if (_optic == null || _manager == null)
            return;
        if (same)
        {
            _manager._opticUpdater.InvalidateConfiguration();
            _manager._opticUpdater.CopyComponentFromOptic(sight);
        }
        else if (sight == null)
            _optic.nearClipPlane = _nearOwn;
    }

    // ---- the eyepiece, with no magnified scope behind it ----
    // Before the main camera culls: which eyepiece the eye looks into, and what its glass is told.
    private static void Eyepieces(Camera main)
    {
        ClipOn? best = null;
        bool visible = false;
        float nearest = float.MaxValue;
        Vector3 eye = Eye, axis = default;
        foreach (ClipOn one in ClipOn.All)
        {
            if (!one.Shown || one.GlassAt == null || one.Glass == null)
                continue;
            Vector3 to = one.GlassAt.position - eye;
            if (to.sqrMagnitude > MaxEyeDistance * MaxEyeDistance)
                continue;
            Vector3 along = -one.GlassAt.up;   // the glass faces the shooter along its own +Y
            if (Vector3.Dot(to, along) <= 0f)
                continue;
            // (of several, as with another gun on the back, the one most nearly looked into)
            float angle = Vector3.Angle(to, along);
            if (angle >= nearest)
                continue;
            nearest = angle;
            best = one;
            axis = along;
            visible = angle < one.Reach(to.magnitude);
        }
        // A magnifier flipped out of the way bares the eyepiece at once; swinging in, it does not hide it at once.
        if (best != null)
        {
            if (!best.ScopeBehind())
                _scopeSince = -1f;
            else if (_scopeSince < 0f)
                _scopeSince = Time.unscaledTime;
            if (_scopeSince >= 0f && Time.unscaledTime - _scopeSince >= ScopeCovers)
                best = null;
        }
        if (best != null && !(best.Heat != null ? ClipOnHeat.Ready : ClipOnTube.Ready))
            best = null;
        if (_lit != null && _lit != best)
            Tell(_lit, false, false, axis);
        if (best == null)
            return;
        if (visible)
        {
            _seen = best;
            _seenAt = Time.unscaledTime;
        }
        Tell(best, true, visible && _eyepiece && _through == best && Time.frameCount - _drawnAt < 2, axis);
    }

    // Without a picture the screen's glow still shows.
    private static void Tell(ClipOn one, bool on, bool picture, Vector3 axis)
    {
        _lit = on ? one : null;
        if (one.Glass == null)
            return;
        MaterialPropertyBlock block = _block ??= new MaterialPropertyBlock();
        one.Glass.GetPropertyBlock(block);
        block.SetFloat(OnId, on ? 1f : 0f);
        if (on)
        {
            float glow = one.Heat != null ? ThermalGlow : NightGlow;
            Color screen = one.Heat != null ? Color.white : one.Profile.Phosphor;
            block.SetVector(AxisId, new Vector4(axis.x, axis.y, axis.z, one.Profile.Field * 0.5f));
            block.SetVector(GlowId, new Vector4(screen.r * glow, screen.g * glow, screen.b * glow, glow));
            RenderTexture? drawn = picture ? _manager?.RenderTarget : null;
            block.SetTexture(PictureId, drawn != null ? drawn : Texture2D.blackTexture);
            block.SetMatrix(ViewProjectionId, _viewProjection);
        }
        one.Glass.SetPropertyBlock(block);
    }

    // The idle scope camera taken for the eyepiece.
    private static void Borrow(ClipOn one)
    {
        if (_opticObject == null || _manager!.RenderTarget == null)
            return;
        // (Whatever scope comes next is set up by the game from the beginning.)
        OpticCameraUpdaterRs updater = _manager._opticUpdater;
        updater.InvalidateConfiguration();
        // (its round mask is cut for the scope before)
        if (updater._opticCullingMask != null)
            updater._opticCullingMask.enabled = false;
        _eyepiece = true;
        _through = one;
        _sight = null;
        _opticObject.SetActive(true);
    }

    private static void GiveBack(bool taken)
    {
        _eyepiece = false;
        _through = null;
        ClipOnHeat.LeaveHeat();
        // (A scope looked through now has been set up by the game already, on the camera as it stands.)
        if (taken || _opticObject == null)
            return;
        _manager!.ResetVision();
        _opticObject.SetActive(false);
    }

    private static void AtTheEye(Camera camera)
    {
        if (_through is not { Shown: true } one || one.GlassAt == null || _main == null || _manager!.CurrentOpticSight != null)
            return;
        _atEye = Time.frameCount;
        ClipOnNear.Leave();
        Vector3 eye = Eye, up = _mainAt!.up, to = one.GlassAt.position - eye, axis = -one.GlassAt.up;
        // As narrow as shows all there is to see: the eyepiece as the eye sees it, or the device's field about its axis.
        float glass = Mathf.Atan(one.GlassRadius / Mathf.Max(to.magnitude, 0.01f)) * Mathf.Rad2Deg * 1.05f + 0.2f, stop = one.Profile.Field * 0.5f + 0.3f;
        Vector3 along = glass < stop ? to.normalized : axis;
        float field = Mathf.Clamp(2f * Mathf.Min(glass, stop), 1f, 60f);
        // Past the objective's front face: the clip-on, the sight behind it and the head are cut away.
        float near = Mathf.Max(one.FarEnd(eye, along) + 0.002f, _main.nearClipPlane), far = Mathf.Max(_main.farClipPlane, near + 1f);
        _opticAt!.SetPositionAndRotation(eye, Quaternion.LookRotation(along, up));
        camera.fieldOfView = field;
        camera.nearClipPlane = near;
        camera.farClipPlane = far;
        ClipOnNear.Hide(one, null, eye, along, near);
        _field = field;
        float aspect = camera.pixelWidth / (float)Mathf.Max(camera.pixelHeight, 1);
        _viewProjection = Matrix4x4.Perspective(field, aspect, near, far) * camera.worldToCameraMatrix;
        // the noise's grains as large on the screen as in a picture with the screen's own pixels
        _grain = camera.pixelHeight / field * _main.fieldOfView / Mathf.Max(_main.pixelHeight, 1);
        // (told now: K-3PS-C notes down the bare eye's gun, its glass too, before the main camera's turn comes to us)
        Tell(one, true, Time.frameCount - _drawnAt < 2, axis);
        Switch(one, camera);
        if (!_saidEyepiece)
        {
            _saidEyepiece = true;
            Plugin.Log?.LogInfo($"{one.Profile.Name}: its eyepiece's picture is drawn by the idle scope camera, {camera.pixelWidth} x {camera.pixelHeight} over {field:F1} degrees, from {near:F2} m on.");
        }
    }

    // ---- as the game writes the scope camera's picture ----
    // Whether these are the scope camera's image effects with one of ours to go over them.
    private static bool Ours(GameEffects effects)
    {
        if (_through == null || _optic == null || effects.Pointer == _otherEffects)
            return false;
        if (effects.Pointer == _opticEffects)
            return true;
        if (!Il2.Same(effects._featureContext.Camera, _optic) || !effects._effectsByType.ContainsKey(Il2CppType.Of<GameNightVision>()))
        {
            _otherEffects = effects.Pointer;
            return false;
        }
        _opticEffects = effects.Pointer;
        return true;
    }

    // In the eyepiece there is no scope: none of the effects the last one left set. A tube sees the scene itself, not the
    // picture the game has graded from it for the screen: its own picture is graded once, with the frame, as in SPT 4.1.x. True when ours is all there is.
    internal static bool Alone(GameEffects effects)
    {
        if (!Ours(effects) || (!_eyepiece && (_through!.Heat != null || ClipOnNear.Partly)))
            return false;
        CommandBuffer cb = effects._commandBuffer;
        cb.Clear();
        FeatureContext context = effects._featureContext;
        InjectionPoint point = effects._injectionPoint;
        RenderTargetIdentifier drawn = context.GetCurrentActive(point);
        Lay(cb, drawn, effects.HasEnabledEffects ? context.GetCameraTarget(point) : drawn, context.GetActiveTargetDescriptor(point));
        if (_eyepiece)
            _drawnAt = Time.frameCount;
        return true;
    }

    private static IntPtr _mainEffects;

    // The main camera's image effects, which grade the frame a clip-on's picture is in.
    private static void Graded(GameEffects effects)
    {
        if (_through == null || _main == null)
            return;
        if (effects.Pointer != _mainEffects)
        {
            if (effects.Pointer == _opticEffects || !Il2.Same(effects._featureContext.Camera, _main) || !effects._effectsByType.ContainsKey(Il2CppType.Of<GameNightVision>()))
                return;
            _mainEffects = effects.Pointer;
        }
        ClipOnGrading.Ungrade(effects);
    }

    internal static void Over(GameEffects effects)
    {
        Graded(effects);
        if (_eyepiece || !Ours(effects) || (_through!.Heat == null && !ClipOnNear.Partly))
            return;
        FeatureContext context = effects._featureContext;
        InjectionPoint point = effects._injectionPoint;
        RenderTargetIdentifier frame = effects.HasEnabledEffects ? context.GetCameraTarget(point) : context.GetCurrentActive(point);
        RenderTextureDescriptor size = context.GetActiveTargetDescriptor(point);
        CommandBuffer cb = effects._commandBuffer;
        if (!ClipOnNear.Partly)
        {
            Lay(cb, frame, frame, size);
            return;
        }
        // (a tube has the scene from before the scope camera's effects)
        ClipOnNear.Aside(cb, frame, size);
        Lay(cb, ClipOnNear.Raw!, frame, size);
        ClipOnNear.Back(cb, frame);
    }

    private static void Lay(CommandBuffer cb, RenderTargetIdentifier from, RenderTargetIdentifier to, RenderTextureDescriptor size)
    {
        ClipOn one = _through!;
        if (one.Heat != null)
            ClipOnHeat.Draw(cb, to, _field, size.width / (float)Mathf.Max(size.height, 1), !_eyepiece, one, _opticAt!);
        else
            ClipOnTube.Draw(cb, from, to, size, one.Profile, _eyepiece ? 1f : ClipOnProfile.Power(_field), _grain);
    }

    // The game's own green filter: not drawn on the scope camera while a tube of ours is.
    internal static bool SkipsFilter(GameNightVision effect) => _through is { Heat: null } && Il2.Same(effect._camera, _optic);

    // This game draws the level's fog over its scope camera's scene, which 4.1.x did not: a grey veil a tube brightens with the
    // rest (measured in the hideout's range in both, 2026-12-25: without it the two scenes are the same). The weather's own
    // haze is another step, and stays.
    internal static bool SkipsFog(RenderStackStructure.GlobalFogStructure.GlobalFogRenderer renderer) =>
        (_eyepiece || (_through != null && !ClipOnNear.Partly)) && Il2.Same(renderer._context?.Camera, _optic);

    internal static void FogWritten(RenderStackStructure.GlobalFogStructure.GlobalFogRenderer renderer)
    {
        if (ClipOnNear.Partly && _through != null && Il2.Same(renderer._context?.Camera, _optic))
            ClipOnNear.FogWritten(renderer._commandBuffer);
    }

    internal static void HeatWritten(ThermalVisionRenderer renderer)
    {
        if (_through is { Heat: not null } && Il2.Same(renderer._featureContext?.Camera, _optic))
            ClipOnHeat.Take(renderer, _optic!);
    }
}
