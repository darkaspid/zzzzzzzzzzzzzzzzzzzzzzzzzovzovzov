using System.Numerics;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Physics;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._Upgrade;

/// <summary>Общие утилиты для пушек: выбор целей, стены на пути луча, наличие воздуха.</summary>
public sealed partial class CrewTargetingSystem : EntitySystem
{
    [Dependency] SharedMindSystem _mind = default!;
    [Dependency] SharedJobSystem _jobs = default!;
    [Dependency] IPrototypeManager _proto = default!;
    [Dependency] NpcFactionSystem _faction = default!;
    [Dependency] SharedPhysicsSystem _physics = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] AtmosphereSystem _atmos = default!;

    private Dictionary<string, HashSet<string>>? _deptJobs;

    private Dictionary<string, HashSet<string>> DeptJobs()
    {
        if (_deptJobs != null) return _deptJobs;
        _deptJobs = new();
        foreach (var dept in _proto.EnumeratePrototypes<DepartmentPrototype>())
        {
            var set = new HashSet<string>();
            foreach (var r in dept.Roles) set.Add(r.Id);
            _deptJobs[dept.ID] = set;
        }
        return _deptJobs;
    }

    public bool IsSpared(EntityUid uid, IReadOnlyCollection<string> departments)
    {
        if (departments.Count == 0) return false;
        if (!_mind.TryGetMind(uid, out var mindId, out _)) return false;
        if (!_jobs.MindTryGetJob(mindId, out var job)) return false;
        var map = DeptJobs();
        foreach (var d in departments)
            if (map.TryGetValue(d, out var set) && set.Contains(job.ID)) return true;
        return false;
    }

    public List<EntityUid> GetTargets(EntityUid source, IReadOnlyCollection<string> sparedDepartments, string? sparedFaction)
    {
        var list = new List<EntityUid>();
        // Цели — все живые мобы, как у турелей: люди, животные, NPC. ActorComponent не требуется.
        var q = EntityQueryEnumerator<MobStateComponent>();
        while (q.MoveNext(out var uid, out var state))
        {
            if (state.CurrentState == MobState.Dead) continue;
            if (IsSpared(uid, sparedDepartments)) continue;
            if (sparedFaction != null && _faction.IsMember(uid, sparedFaction)) continue;
            list.Add(uid);
        }
        return list;
    }

    /// <summary>Все живые мобы без фильтров — для частичного воздействия по «щадимым» целям.</summary>
    public List<EntityUid> GetAllTargets()
    {
        var list = new List<EntityUid>();
        var q = EntityQueryEnumerator<MobStateComponent>();
        while (q.MoveNext(out var uid, out var state))
        {
            if (state.CurrentState == MobState.Dead) continue;
            list.Add(uid);
        }
        return list;
    }

    /// <summary>Цель из «щадимого» списка: получает только ослабленный эффект, но не игнорируется полностью.</summary>
    public bool IsExempt(EntityUid uid, IReadOnlyCollection<string> sparedDepartments, string? sparedFaction, bool emagged)
        => emagged
            ? sparedFaction != null && _faction.IsMember(uid, sparedFaction)
            : IsSpared(uid, sparedDepartments);

    /// <summary>Сущности-преграды на луче от from к to (стены, окна, двери) — для структурного урона пушки.</summary>
    public List<EntityUid> GetObstacles(EntityUid from, EntityUid to)
    {
        var list = new List<EntityUid>();
        var a = _xform.GetMapCoordinates(from);
        var b = _xform.GetMapCoordinates(to);
        if (a.MapId != b.MapId || a.MapId == MapId.Nullspace) return list;

        var dir = b.Position - a.Position;
        var len = dir.Length();
        if (len < 0.5f) return list;

        var ray = new CollisionRay(a.Position, Vector2.Normalize(dir), (int) (CollisionGroup.Impassable | CollisionGroup.Opaque));
        var hits = new HashSet<EntityUid>();
        foreach (var hit in _physics.IntersectRay(a.MapId, ray, len, from, false))
        {
            if (hit.HitEntity != to) hits.Add(hit.HitEntity);
        }
        list.AddRange(hits);
        return list;
    }

    /// <summary>
    /// «Сплеш»-развёртка: три параллельных луча вперёд от сущности. Возвращает все сущности,
    /// которых касается волна на дистанции range (стены, окна, двери, техника).
    /// </summary>
    public List<EntityUid> SweepObstacles(EntityUid from, Vector2 dir, float range, float halfWidth = 0.8f)
    {
        var all = new List<EntityUid>();
        var seen = new HashSet<EntityUid>();
        var perp = new Vector2(-dir.Y, dir.X);
        var a = _xform.GetMapCoordinates(from);
        if (a.MapId == MapId.Nullspace) return all;

        for (var i = -1; i <= 1; i++)
        {
            var offset = dir * 0.6f + perp * (i * halfWidth);
            var ray = new CollisionRay(a.Position + offset, dir, (int) (CollisionGroup.Impassable | CollisionGroup.Opaque));
            foreach (var hit in _physics.IntersectRay(a.MapId, ray, range, from, false))
            {
                if (hit.HitEntity == from || !seen.Add(hit.HitEntity)) continue;
                all.Add(hit.HitEntity);
            }
        }
        return all;
    }

    /// <summary>Сколько твёрдых преград (стен, окон, шлюзов) лежит между двумя сущностями. int.MaxValue — разные карты.</summary>
    public int CountObstacles(EntityUid from, EntityUid to)
    {
        var a = _xform.GetMapCoordinates(from);
        var b = _xform.GetMapCoordinates(to);
        if (a.MapId != b.MapId || a.MapId == MapId.Nullspace) return int.MaxValue;

        var dir = b.Position - a.Position;
        var len = dir.Length();
        if (len < 0.5f) return 0;

        var ray = new CollisionRay(a.Position, Vector2.Normalize(dir), (int) (CollisionGroup.Impassable | CollisionGroup.Opaque));
        var hits = new HashSet<EntityUid>();
        foreach (var hit in _physics.IntersectRay(a.MapId, ray, len, from, false))
        {
            if (hit.HitEntity != to) hits.Add(hit.HitEntity);
        }
        return hits.Count;
    }

    /// <summary>Мировой угол (юг = 0, восток = +90°) для вектора направления.</summary>
    public static Angle AngleOf(Vector2 d) => new Angle(Math.Atan2(d.X, -d.Y));

    /// <summary>Вектор «куда смотрит ствол» в мировых координатах.</summary>
    public Vector2 ForwardOf(EntityUid uid)
    {
        var a = _xform.GetWorldRotation(uid).Theta;
        return new Vector2((float) Math.Sin(a), -(float) Math.Cos(a));
    }

    /// <summary>
    /// Ствол ступенью в 45° доворачивается к углу goal (спрайт имеет ровно 8 направлений, поэтому поворот виден как анимация).
    /// true — ствол уже смотрит в нужный сектор.
    /// </summary>
    public bool StepToward(EntityUid uid, Angle goal, TimeSpan now, ref TimeSpan next, float interval)
    {
        const double step = Math.PI / 4;
        var cur = _xform.GetWorldRotation(uid).Theta;
        var diff = (goal.Theta - cur) % (2 * Math.PI);
        if (diff > Math.PI) diff -= 2 * Math.PI;
        if (diff < -Math.PI) diff += 2 * Math.PI;
        if (Math.Abs(diff) <= step / 2 + 0.01) return true;
        if (now < next) return false;
        next = now + TimeSpan.FromSeconds(interval);
        var snapped = Math.Round(cur / step) * step;
        _xform.SetWorldRotation(uid, new Angle(snapped + (diff > 0 ? step : -step)));
        return false;
    }

    /// <summary>Шаг «радарного» обзора: поворот на 45° по часовой.</summary>
    public void SweepStep(EntityUid uid)
    {
        const double step = Math.PI / 4;
        var cur = _xform.GetWorldRotation(uid).Theta;
        _xform.SetWorldRotation(uid, new Angle(Math.Round(cur / step) * step - step));
    }

    /// <summary>Ближайшая цель в радиусе, до которой не больше maxObstacles преград.</summary>
    public EntityUid? Nearest(EntityUid from, List<EntityUid> targets, float range, int maxObstacles)
    {
        var a = _xform.GetMapCoordinates(from);
        EntityUid? best = null;
        var bestD = float.MaxValue;
        foreach (var t in targets)
        {
            var b = _xform.GetMapCoordinates(t);
            if (a.MapId != b.MapId) continue;
            var d = (b.Position - a.Position).Length();
            if (d > range || d >= bestD) continue;
            if (CountObstacles(from, t) > maxObstacles) continue;
            best = t;
            bestD = d;
        }
        return best;
    }

    public bool HasAir(EntityUid uid, float minPressureKpa)
    {
        var mix = _atmos.GetContainingMixture(uid);
        return mix != null && mix.Pressure >= minPressureKpa;
    }
}
