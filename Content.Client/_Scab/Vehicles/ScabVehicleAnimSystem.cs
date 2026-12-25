using System.Numerics;
using Content.Shared._Scab.Vehicles;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Client.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Random;

namespace Content.Client._Scab.Vehicles;

/// <summary>
/// Анимации техники (всё локально, сеть не нагружает):
///  * передние колёса поворачиваются вслед за A/D, руль в кабине крутится;
///  * протектор колёс и траки гусениц «бегут» с реальной скоростью каждого борта (при развороте на месте - в разные стороны);
///  * кузов качается: клюёт при разгоне/торможении, кренится в поворотах, слегка ведёт нос в сторону руля, дрожит от мотора;
///  * отдача при выстреле (пружина), стоп-сигналы при торможении, лучи фар, мигание фар при убитом двигателе.
/// </summary>
public sealed partial class ScabVehicleAnimSystem : EntitySystem
{
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private IRobustRandom _random = default!;

    private static readonly string[] HeadKeys = { "light_glow_l", "light_glow_r", "light_beam_l", "light_beam_r" };
    private static readonly string[] TailKeys = { "tail_glow_l", "tail_glow_r" };
    private static readonly Color TailDim = new(1f, 0.125f, 0.125f, 0.67f);
    private static readonly Color TailBrake = new(1f, 0.2f, 0.12f, 1f);

    private readonly Dictionary<EntityUid, AnimState> _states = new();

    private sealed partial class AnimState
    {
        public bool Resolved;
        public bool Idle;
        public int[][] Idx = Array.Empty<int[]>();
        public float[] Dist = Array.Empty<float>();
        public int[] Head = Array.Empty<int>();
        public int[] Tail = Array.Empty<int>();
        public float PrevVF;
        public float Accel;
        public Vector2 Body;
        public Vector2 Recoil;
        public Vector2 RecoilVel;
        public float Vib;
        public bool? LastHead;
        public bool? LastTail;
        public bool? LastBrake;
        public float FlickT;
        public bool FlickOff;
    }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ScabVehicleComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnShutdown(Entity<ScabVehicleComponent> ent, ref ComponentShutdown args)
        => _states.Remove(ent.Owner);

    private AnimState GetState(EntityUid uid)
    {
        if (!_states.TryGetValue(uid, out var st))
            _states[uid] = st = new AnimState();
        return st;
    }

    /// <summary>Отдача: толкает кузов назад по направлению выстрела (worldDir - куда летит снаряд).</summary>
    public void Kick(EntityUid vehicle, Vector2 worldDir, float strength)
    {
        if (!vehicle.IsValid() || !HasComp<ScabVehicleComponent>(vehicle))
            return;

        var local = (-_transform.GetWorldRotation(Transform(vehicle))).RotateVec(worldDir);
        var st = GetState(vehicle);
        st.RecoilVel -= local * strength;
        st.Idle = false;
    }

    private void Resolve(EntityUid uid, SpriteComponent sprite, ScabVehicleComponent veh, AnimState st)
    {
        st.Resolved = true;
        st.Idx = new int[veh.AnimGroups.Count][];
        st.Dist = new float[veh.AnimGroups.Count];
        for (var g = 0; g < veh.AnimGroups.Count; g++)
        {
            var layers = veh.AnimGroups[g].Layers;
            st.Idx[g] = new int[layers.Count];
            for (var i = 0; i < layers.Count; i++)
                st.Idx[g][i] = _sprite.LayerMapTryGet((uid, sprite), layers[i].Key, out var ix, false) ? ix : -1;
        }

        st.Head = ResolveKeys(uid, sprite, HeadKeys);
        st.Tail = ResolveKeys(uid, sprite, TailKeys);
    }

    private int[] ResolveKeys(EntityUid uid, SpriteComponent sprite, string[] keys)
    {
        var res = new int[keys.Length];
        for (var i = 0; i < keys.Length; i++)
            res[i] = _sprite.LayerMapTryGet((uid, sprite), keys[i], out var ix, false) ? ix : -1;
        return res;
    }

    private static float Wrap(float v, float lo, float hi)
    {
        var r = hi - lo;
        v = (v - lo) % r;
        if (v < 0f)
            v += r;
        return v + lo;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var dt = MathF.Min(frameTime, 0.05f);
        if (dt <= 0f)
            return;

        var q = EntityQueryEnumerator<ScabVehicleComponent, ScabVehicleDriveComponent, SpriteComponent, TransformComponent>();
        while (q.MoveNext(out var uid, out var veh, out var drive, out var sprite, out var xform))
        {
            if (veh.Wrecked || !_map.MapExists(xform.MapID))
                continue;

            var st = GetState(uid);
            if (!st.Resolved)
                Resolve(uid, sprite, veh, st);

            var engine = 1f;
            var lights = false;
            if (TryComp<AppearanceComponent>(uid, out var app))
            {
                if (!_appearance.TryGetData<float>(uid, VehicleVisuals.EngineHealth, out engine, app))
                    engine = 1f;
                _appearance.TryGetData<bool>(uid, VehicleVisuals.Lights, out lights, app);
            }

            var rot = _transform.GetWorldRotation(xform);
            var fwd = rot.RotateVec(Vector2.UnitY);
            TryComp<PhysicsComponent>(uid, out var body);
            var vel = body?.LinearVelocity ?? Vector2.Zero;
            var omega = body?.AngularVelocity ?? 0f;
            var vF = Vector2.Dot(vel, fwd);
            var driven = drive.Driver != null;

            // --- торможение (для стоп-сигналов)
            var braking = false;
            if (drive.Driver is { } driver && TryComp<InputMoverComponent>(driver, out var input))
            {
                var b = input.HeldMoveButtons;
                var up = (b & MoveButtons.Up) != 0;
                var down = (b & MoveButtons.Down) != 0;
                braking = (down && !up && vF > 0.8f) || (up && !down && vF < -0.8f);
            }

            UpdateLights(uid, sprite, st, lights, braking, engine, dt);

            // --- руль: прямое значение, а если рулят не на этом клиенте - берём по угловой скорости корпуса
            var steer = MathF.Abs(drive.SmoothSteer) > 0.02f
                ? drive.SmoothSteer
                : Math.Clamp(omega / MathF.Max(drive.SteerRate * 0.6f, 0.3f), -1f, 1f);

            // --- ускорение (сглаженное) -> клевок кузова
            var raw = Math.Clamp((vF - st.PrevVF) / MathF.Max(frameTime, 0.001f), -30f, 30f);
            st.PrevVF = vF;
            st.Accel += (raw - st.Accel) * MathF.Min(1f, 6f * dt);

            var lat = Math.Clamp(omega * vF, -25f, 25f);
            var bodyTarget = new Vector2(lat * 0.0028f, -st.Accel * 0.0035f);
            st.Body += (bodyTarget - st.Body) * MathF.Min(1f, 10f * dt);

            // --- отдача (пружина)
            st.RecoilVel += (-180f * st.Recoil - 18f * st.RecoilVel) * dt;
            st.Recoil += st.RecoilVel * dt;
            if (st.Recoil.LengthSquared() > 0.04f)
                st.Recoil = Vector2.Normalize(st.Recoil) * 0.2f;

            var active = driven
                         || MathF.Abs(vF) > 0.03f || MathF.Abs(omega) > 0.01f || MathF.Abs(steer) > 0.01f
                         || st.Body.LengthSquared() > 1e-6f
                         || st.Recoil.LengthSquared() > 1e-6f || st.RecoilVel.LengthSquared() > 1e-6f;

            if (!active && st.Idle)
                continue;

            st.Idle = !active;

            // --- вибрация мотора (сильнее при повреждённом двигателе)
            var vib = Vector2.Zero;
            if (driven && engine > 0.02f)
            {
                st.Vib += dt * (38f + MathF.Abs(vF) * 3f);
                var amp = (0.008f + 0.01f * Math.Clamp(MathF.Abs(vF) / MathF.Max(drive.MaxSpeed, 1f), 0f, 1f))
                          * (1f + (1f - Math.Clamp(engine, 0f, 1f)) * 1.5f);
                vib = new Vector2(MathF.Sin(st.Vib * 1.3f), MathF.Sin(st.Vib * 1.9f + 1.1f)) * amp;
            }

            var bodyOff = st.Body + st.Recoil + vib;
            _sprite.SetOffset((uid, sprite), bodyOff);

            // корпус слегка «ведёт» носом в сторону руля
            var speedFactor = Math.Clamp(MathF.Abs(vF) / 6f, 0f, 1f);
            _sprite.SetRotation((uid, sprite), Angle.FromDegrees(steer * speedFactor * 2.5f));

            for (var g = 0; g < veh.AnimGroups.Count; g++)
                UpdateGroup(uid, sprite, veh.AnimGroups[g], st, g, steer, vF, omega, bodyOff, dt);
        }
    }

    private void UpdateGroup(EntityUid uid, SpriteComponent sprite, VehicleAnimGroup grp, AnimState st, int g,
        float steer, float vF, float omega, Vector2 bodyOff, float dt)
    {
        var idx = st.Idx[g];
        var layers = grp.Layers;

        switch (grp.Kind)
        {
            case VehicleAnimKind.Ground:
                for (var i = 0; i < layers.Count; i++)
                {
                    if (idx[i] < 0)
                        continue;
                    // «земля» остаётся на месте, пока кузов качается над ней
                    _sprite.LayerSetOffset((uid, sprite), idx[i], layers[i].Offset - bodyOff);
                }
                break;

            case VehicleAnimKind.SteerHandle:
            {
                var angle = Angle.FromDegrees(steer * grp.MaxAngle);
                for (var i = 0; i < layers.Count; i++)
                {
                    if (idx[i] < 0)
                        continue;
                    var l = layers[i];
                    _sprite.LayerSetOffset((uid, sprite), idx[i], grp.Center + angle.RotateVec(l.Offset - grp.Center));
                    _sprite.LayerSetRotation((uid, sprite), idx[i], Angle.FromDegrees(l.Rotation) + angle);
                }
                break;
            }

            case VehicleAnimKind.Wheel:
            case VehicleAnimKind.Track:
            {
                var isTrack = grp.Kind == VehicleAnimKind.Track;
                var angle = grp.Steer ? Angle.FromDegrees(steer * grp.MaxAngle) : Angle.Zero;

                // скорость точки борта: при развороте на месте левый и правый борт едут в разные стороны
                var v = vF + omega * grp.Center.X;
                var cap = isTrack ? 2.0f : 3.2f;
                st.Dist[g] += cap * MathF.Tanh(v / cap) * dt;   // насыщение: на скорости протектор не «стробит»

                var len = MathF.Max(grp.Length, 0.1f);
                var half = len * 0.5f;

                for (var i = 0; i < layers.Count; i++)
                {
                    if (idx[i] < 0)
                        continue;
                    var l = layers[i];
                    var rel = l.Offset - grp.Center;

                    if (l.Stripe)
                    {
                        var y = Wrap(rel.Y - st.Dist[g], -half, half);
                        rel = new Vector2(rel.X, y);
                        var fade = MathF.Sin(MathF.PI * Math.Clamp((y + half) / len, 0f, 1f));
                        _sprite.LayerSetColor((uid, sprite), idx[i], new Color(l.Color.R, l.Color.G, l.Color.B, l.Color.A * fade));
                    }

                    _sprite.LayerSetOffset((uid, sprite), idx[i], grp.Center + angle.RotateVec(rel) - (isTrack ? Vector2.Zero : bodyOff));
                    _sprite.LayerSetRotation((uid, sprite), idx[i], Angle.FromDegrees(l.Rotation) + angle);
                }
                break;
            }
        }
    }

    private void UpdateLights(EntityUid uid, SpriteComponent sprite, AnimState st, bool lights, bool braking, float engine, float dt)
    {
        // мигание фар при почти убитом двигателе
        if (lights && engine < 0.4f && engine > 0.01f)
        {
            st.FlickT -= dt;
            if (st.FlickT <= 0f)
            {
                st.FlickOff = _random.Prob(0.4f);
                st.FlickT = _random.NextFloat(0.05f, 0.3f);
            }
        }
        else
        {
            st.FlickOff = false;
        }

        var head = lights && !st.FlickOff;
        if (st.LastHead != head)
        {
            st.LastHead = head;
            foreach (var ix in st.Head)
            {
                if (ix >= 0)
                    _sprite.LayerSetVisible((uid, sprite), ix, head);
            }
        }

        var tail = lights || braking;
        if (st.LastTail != tail)
        {
            st.LastTail = tail;
            foreach (var ix in st.Tail)
            {
                if (ix >= 0)
                    _sprite.LayerSetVisible((uid, sprite), ix, tail);
            }
        }

        if (st.LastBrake != braking)
        {
            st.LastBrake = braking;
            foreach (var ix in st.Tail)
            {
                if (ix >= 0)
                    _sprite.LayerSetColor((uid, sprite), ix, braking ? TailBrake : TailDim);
            }
        }
    }
}