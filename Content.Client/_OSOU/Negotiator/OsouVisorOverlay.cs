#define OSOU_BLOODSTREAM
#define OSOU_PULLER
#define OSOU_HELD_SPEED
#define OSOU_CLOTHSPEED
#define OSOU_LISTEN
#define OSOU_RADIO_CHANNELS
#define OSOU_RADIO_RECEIVE
#define OSOU_RADIO_JAM
#define OSOU_PAPER_CONTENT
#define OSOU_SUITSENSOR
#define OSOU_CABLE
#define OSOU_FLASH
#define OSOU_FOOTSTEP_EVENT
#define OSOU_DOOR
#define OSOU_WELD
#define OSOU_SILENT_STEPS
#define OSOU_EXPLOSIVE
#define OSOU_KEYS
using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Content.Shared._OSOU.Negotiator;
using Robust.Client.GameObjects;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Roles.Jobs;
using OsouExplosive = Content.Shared.Explosion.Components.ExplosiveComponent;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Clothing;
using Content.Shared.Clothing.Components;
using Content.Shared.Clothing.EntitySystems;
using Content.Shared.Hands;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Verbs;
using Content.Shared.DoAfter;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Electrocution;
using Content.Shared.Item;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Tag;
using Content.Shared.Gravity;
using Content.Shared.Medical.SuitSensor;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Content.Shared.Radio.EntitySystems;
using Content.Shared.Speech;
using Content.Shared.Chat;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Throwing;
using Content.Shared.Stunnable;
using Content.Shared.Standing;
using Content.Shared.Examine;
using Content.Shared.Audio;
using Content.Shared.Paper;
using Content.Shared.Flash;
using Content.Shared.Flash.Components;
using Content.Shared.CombatMode;
using Content.Shared.Explosion.Components;
using Content.Shared.Power;
using Content.Shared.Wires;
using Content.Shared.Actions;
using Content.Shared.Administration;
using Content.Shared.Input;
using Content.Shared.Eye;

namespace Content.Client._OSOU.Negotiator;

public sealed partial class OsouVisorOverlay : Overlay
{
    [Dependency] IEntityManager _ent = default!;
    [Dependency] IPlayerManager _player = default!;
    [Dependency] IEyeManager _eye = default!;
    [Dependency] IInputManager _input = default!;
    [Dependency] IResourceCache _cache = default!;

    private readonly InventorySystem _inv;
    private readonly SharedTransformSystem _xform;
    private readonly SharedHandsSystem _hands;
    private readonly SpriteSystem _spriteSys;
    private readonly Font _font;
    public int MarkType;

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public OsouVisorOverlay()
    {
        IoCManager.InjectDependencies(this);
        _inv = _ent.System<InventorySystem>();
        _xform = _ent.System<SharedTransformSystem>();
        _hands = _ent.System<SharedHandsSystem>();
        _spriteSys = _ent.System<SpriteSystem>();
        _font = new VectorFont(_cache.GetResource<FontResource>("/Fonts/NotoSans/NotoSans-Regular.ttf"), 12);
    }

    public bool VisorActive(EntityUid player)
    {
        foreach (var slot in OsouConfig.VisorSlots)
            if (_inv.TryGetSlotEntity(player, slot, out var e) && _ent.HasComponent<OsouVisorComponent>(e)) return true;
        return false;
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
        => _player.LocalEntity is { } p && VisorActive(p);

    private const float VisorRange = 22f;

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (_player.LocalEntity is not { } me) return;
        var h = args.ScreenHandle;
        var myPos = _xform.GetWorldPosition(me);
        var myMapId = _xform.GetMapCoordinates(_ent.GetComponent<TransformComponent>(me)).MapId;

        var jobSys = _ent.System<SharedJobSystem>();
        var mobStateSys = _ent.System<MobStateSystem>();
        var thresholdsSys = _ent.System<MobThresholdSystem>();

        // дропнутое/лежачее оружие и взрывчатка — красным/оранжевым, только в радиусе визора
        var qg = _ent.EntityQueryEnumerator<GunComponent, TransformComponent, SpriteComponent>();
        while (qg.MoveNext(out var g, out _, out var gxf, out var gspr))
            if (InVisorRange(g, gxf, myPos, myMapId, me))
                Outline(h, g, gspr, _xform.GetWorldPosition(gxf), Color.FromHex("#ff3030"));
#if OSOU_EXPLOSIVE
        var qe = _ent.EntityQueryEnumerator<OsouExplosive, TransformComponent, SpriteComponent>();
        while (qe.MoveNext(out var ex, out _, out var exf, out var exspr))
            if (InVisorRange(ex, exf, myPos, myMapId, me))
                Outline(h, ex, exspr, _xform.GetWorldPosition(exf), Color.FromHex("#ff7a00"));
#endif

        // боевые контакты и союзники — только живые разумные сущности в радиусе визора
        var qm = _ent.EntityQueryEnumerator<MindContainerComponent, MobStateComponent, TransformComponent, SpriteComponent>();
        while (qm.MoveNext(out var e, out var mindCont, out var mob, out var xf, out var spr))
        {
            if (e == me || !InVisorRange(e, xf, myPos, myMapId, me)) continue;

            var wp = _xform.GetWorldPosition(xf);
            var dist = (wp - myPos).Length();

            var isMember = _ent.HasComponent<OsouMemberComponent>(e);
            var armed = !isMember && IsArmed(e);
            var dead = mobStateSys.IsDead(e, mob);

            // мирных безоружных не показываем — визор для боя, не для туристов
            if (!isMember && !armed && !dead) continue;

            var color = isMember ? Color.FromHex("#3aa0ff")
                       : dead ? Color.FromHex("#5a5a5a")
                       : armed ? Color.FromHex("#ff3030")
                       : Color.FromHex("#ffd24a");

            var sp = _eye.WorldToScreen(wp);
            var anchor = sp + new Vector2(0, -8);

            // обводка по спрайту сущности
            Outline(h, e, spr, wp, color);

            // имя + должность + дистанция
            var name = GetName(e, mindCont);
            var job = GetJob(jobSys, mindCont);
            var label = job is null ? $"{name} · {dist:F0}м" : $"{name} · {job} · {dist:F0}м";
            h.DrawString(_font, anchor + new Vector2(-label.Length * 3.5f, -34), label, color);

            // полоса здоровья под ромбом
            if (!dead && _ent.TryGetComponent<DamageableComponent>(e, out var dmg)
                && _ent.TryGetComponent<MobThresholdsComponent>(e, out var th))
            {
                var frac = HealthFraction(e, mob, dmg, th, mobStateSys, thresholdsSys);
                if (frac is { } f)
                {
                    const float w = 30f;
                    var y = anchor.Y + 16;
                    h.DrawRect(new UIBox2(anchor + new Vector2(-w / 2, y), anchor + new Vector2(w / 2, y + 4)), new Color(0.1f, 0.1f, 0.12f, 0.8f));
                    var hc = f > 0.5f ? Color.FromHex("#3cff7a") : f > 0.25f ? Color.FromHex("#ffe14a") : Color.FromHex("#ff3030");
                    if (f > 0.01f)
                        h.DrawRect(new UIBox2(anchor + new Vector2(-w / 2, y), anchor + new Vector2(-w / 2 + w * f, y + 4)), hc);
                }
            }
        }

        // метки
        var qk = _ent.EntityQueryEnumerator<OsouMarkComponent, TransformComponent>();
        while (qk.MoveNext(out _, out var mark, out var xf))
        {
            var wp = _xform.GetWorldPosition(xf);
            var c = MarkColor(mark.Type);
            var sp = _eye.WorldToScreen(wp);
            var anchor = sp + new Vector2(0, -10);
            Diamond(h, anchor, 15f, c);
            var text = $"{MarkName(mark.Type)} · {(wp - myPos).Length():F0} м";
            h.DrawString(_font, anchor + new Vector2(-text.Length * 3.5f, 18), text, c);
        }

        DrawSmartLink(h, me);
    }

    private bool InVisorRange(EntityUid e, TransformComponent xf, Vector2 myPos, MapId myMapId, EntityUid me)
    {
        if (e == me || _xform.GetMapCoordinates(xf).MapId != myMapId) return false;
        var wp = _xform.GetWorldPosition(xf);
        if ((wp - myPos).Length() > VisorRange) return false;
        // снаряжение своих не подсвечиваем как угрозу
        if (xf.ParentUid != e && _ent.HasComponent<OsouMemberComponent>(xf.ParentUid)) return false;
        return true;
    }

    // обводка по реальным границам спрайта сущности
    private void Outline(DrawingHandleScreen h, EntityUid e, SpriteComponent spr, Vector2 worldPos, Color col)
    {
        var b = _spriteSys.GetLocalBounds((e, spr));
        if (b.Width <= 0.01f || b.Height <= 0.01f) return;
        var wMin = new Vector2(worldPos.X + b.Left - 0.05f, worldPos.Y + b.Bottom - 0.05f);
        var wMax = new Vector2(worldPos.X + b.Right + 0.05f, worldPos.Y + b.Top + 0.05f);
        var s1 = _eye.WorldToScreen(wMin);
        var s2 = _eye.WorldToScreen(wMax);
        var box = new UIBox2(
            new Vector2(MathF.Min(s1.X, s2.X), MathF.Min(s1.Y, s2.Y)),
            new Vector2(MathF.Max(s1.X, s2.X), MathF.Max(s1.Y, s2.Y)));
        h.DrawRect(box, col.WithAlpha(0.9f), false);
    }

    private bool IsArmed(EntityUid e)
    {
        if (!_ent.TryGetComponent<HandsComponent>(e, out var hands)) return false;
        foreach (var item in _hands.EnumerateHeld(e))
            if (_ent.HasComponent<GunComponent>(item)
                || _ent.HasComponent<Content.Shared.Weapons.Melee.MeleeWeaponComponent>(item)
                || _ent.HasComponent<OsouExplosive>(item))
                return true;
        return false;
    }

    private string GetName(EntityUid e, MindContainerComponent mindCont)
    {
        if (mindCont.Mind is { } mind && _ent.TryGetComponent<MindComponent>(mind, out var mc) && !string.IsNullOrEmpty(mc.CharacterName))
            return mc.CharacterName;
        if (_ent.TryGetComponent<MetaDataComponent>(e, out var md))
            return md.EntityName;
        return "?";
    }

    private string? GetJob(SharedJobSystem jobSys, MindContainerComponent mindCont)
    {
        if (mindCont.Mind is not { } mind) return null;
        return jobSys.MindTryGetJobName(mind, out var name) ? name : null;
    }

    private float HealthFraction(EntityUid e, MobStateComponent mob, DamageableComponent dmg, MobThresholdsComponent th,
        MobStateSystem mobStateSys, MobThresholdSystem thresholdsSys)
    {
        var vital = thresholdsSys.CheckVitalDamage(e, dmg);
        if (mobStateSys.IsAlive(e, mob))
        {
            if (dmg.HealthBarThreshold != null && vital < dmg.HealthBarThreshold)
                return 1f;
            if (thresholdsSys.TryGetPercentageForState(e, MobState.Dead, vital, out var pct, th))
                return Math.Clamp(1f - pct.Value.Float(), 0f, 1f);
            return 1f;
        }
        if (mobStateSys.IsCritical(e, mob)
            && thresholdsSys.TryGetPercentageForState(e, MobState.Dead, vital, out var pct2, th))
            return Math.Clamp(1f - pct2.Value.Float(), 0f, 1f) * 0.3f;
        return 0f;
    }

    private void Diamond(DrawingHandleScreen h, Vector2 c, float r, Color col)
    {
        h.DrawLine(c + new Vector2(0, -r), c + new Vector2(r, 0), col);
        h.DrawLine(c + new Vector2(r, 0), c + new Vector2(0, r), col);
        h.DrawLine(c + new Vector2(0, r), c + new Vector2(-r, 0), col);
        h.DrawLine(c + new Vector2(-r, 0), c + new Vector2(0, -r), col);
        h.DrawLine(c + new Vector2(0, -r * 0.4f), c + new Vector2(0, r * 0.4f), col.WithAlpha(0.5f));
        h.DrawLine(c + new Vector2(-r * 0.4f, 0), c + new Vector2(r * 0.4f, 0), col.WithAlpha(0.5f));
    }

    private void DrawSmartLink(DrawingHandleScreen h, EntityUid me)
    {
        EntityUid? gun = null;
        foreach (var item in _hands.EnumerateHeld(me))
        {
            if (!_ent.TryGetComponent<GunComponent>(item, out _)) continue;
            var issued = _ent.HasComponent<OsouIssueWeaponComponent>(item)
                || (_ent.TryGetComponent<MetaDataComponent>(item, out var md) && md.EntityPrototype != null
                    && Array.IndexOf(OsouConfig.IssueWeaponProtoIds, md.EntityPrototype.ID) >= 0);
            if (issued || OsouConfig.IssueWeaponProtoIds.Length == 0) { gun = item; break; }
        }
        if (gun is not { } g) return;

        var ev = new GetAmmoCountEvent();
        _ent.EventBus.RaiseLocalEvent(g, ref ev);
        var cur = ev.Count; var cap = Math.Max(ev.Capacity, 1);
        var frac = Math.Clamp(cur / (float) cap, 0f, 1f);

        var center = _input.MouseScreenPosition.Position;
        const float radius = 30f;
        const float start = -2.3562f;   // -135°
        const float span = 4.7124f;     // 270°
        const int segs = 36;
        for (var i = 0; i < segs; i++)
        {
            var a0 = start + span * i / segs; var a1 = start + span * (i + 1) / segs;
            var filled = (i + 0.5f) / segs <= frac;
            var col = filled ? (frac < 0.25f ? Color.FromHex("#ff3030") : Color.FromHex("#36e0ff")) : Color.FromHex("#40505a");
            h.DrawLine(center + new Vector2(MathF.Sin(a0), -MathF.Cos(a0)) * radius, center + new Vector2(MathF.Sin(a1), -MathF.Cos(a1)) * radius, col);
        }
        var mode = _ent.GetComponent<GunComponent>(g).SelectedMode.ToString();
        h.DrawString(_font, center + new Vector2(-14, radius + 6), $"{cur}/{cap}", Color.White);
        h.DrawString(_font, center + new Vector2(-18, radius + 20), mode, Color.FromHex("#9fd9ff"));
    }

    private static Color MarkColor(OsouMarkType t) => t switch
    {
        OsouMarkType.Explosive => Color.FromHex("#ff7a00"),
        OsouMarkType.Disk => Color.FromHex("#ffe14a"),
        OsouMarkType.Enemy => Color.FromHex("#ff3030"),
        OsouMarkType.Objective => Color.FromHex("#3cff7a"),
        OsouMarkType.Beacon => Color.FromHex("#ff4ad8"),
        _ => Color.FromHex("#ffffff"),
    };

    public static string MarkName(OsouMarkType t) => t switch
    {
        OsouMarkType.Explosive => "ВЗРЫВЧАТКА", OsouMarkType.Disk => "ДИСК", OsouMarkType.Enemy => "ПРОТИВНИК",
        OsouMarkType.Objective => "ЦЕЛЬ", OsouMarkType.Beacon => "МАЯК", _ => "ОПАСНОСТЬ",
    };
}
