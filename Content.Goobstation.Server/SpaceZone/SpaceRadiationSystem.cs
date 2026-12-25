// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.SpaceZone;
using Content.Server.Chat.Systems;
using Content.Server.Medical;
using Content.Shared.Inventory;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Radio;
using Content.Shared.Medical;
using Content.Server.Radio;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Goobstation.Server.SpaceZone;

/// <summary>
/// Фоновая доза в открытом космосе, свинцовый лимит, солнечные вспышки (CME) и глушение радио.
/// </summary>
public sealed partial class SpaceRadiationSystem : EntitySystem
{
    [Dependency] private SpaceZoneSystem _zone = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private VomitSystem _vomit = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IGameTiming _timing = default!;

    /// <summary>мЗв/с на открытом тайле космоса без защиты.</summary>
    public const float BackgroundMsvPerSec = 0.8f;
    public const float StormMultiplier = 50f;
    public const float NauseaMsv = 500f;
    public const float SicknessMsv = 1500f;
    public const float LethalMsv = 6000f;

    /// <summary>Если у предмета нет компонента, считаем защитой прототипы с этими подстроками (жёсткий скафандр).</summary>
    private static readonly string[] ShieldKeywords = { "Hardsuit", "Rad", "Syndicate", "Ert", "Deathsquad" };

    [ViewVariables] public bool StormActive;
    [ViewVariables] private TimeSpan _stormEnd;
    [ViewVariables] private TimeSpan _nextStorm;
    [ViewVariables] private TimeSpan _warnAt;
    [ViewVariables] private bool _warned;

    public override void Initialize()
    {
        _nextStorm = _timing.CurTime + TimeSpan.FromMinutes(_random.NextFloat(25f, 55f));
        // Если ивенты у вас рейзятся только направленно — подпишитесь на HeadsetComponent / RadioMicrophoneComponent.
        SubscribeLocalEvent<RadioReceiveAttemptEvent>(OnRadioReceive);
        SubscribeLocalEvent<RadioSendAttemptEvent>(OnRadioSend);
    }

    public void StartStorm(float seconds = 120f)
    {
        StormActive = true;
        _stormEnd = _timing.CurTime + TimeSpan.FromSeconds(seconds);
        _chat.DispatchGlobalAnnouncement("Зафиксирован выброс плазмы на Солнце. Через несколько секунд фон в открытом космосе вырастет в 50 раз. Всем вернуться внутрь! Радиосвязь вне станции будет потеряна.", "Метеоцентр");
    }

    private void OnRadioReceive(ref RadioReceiveAttemptEvent args)
    {
        if (StormActive && IsExposed(args.RadioReceiver))
            args.Cancelled = true;
    }

    private void OnRadioSend(ref RadioSendAttemptEvent args)
    {
        if (!StormActive || !IsExposed(args.RadioSource))
            return;
        args.Cancelled = true;
        var wearer = Transform(args.RadioSource).ParentUid;
        if (TryComp<SpaceDoseComponent>(wearer, out var dose) && _timing.CurTime.TotalSeconds >= dose.NextNoisePopupAt)
        {
            dose.NextNoisePopupAt = (float) _timing.CurTime.TotalSeconds + 5f;
            _popup.PopupEntity("В наушнике только белый шум: ш-ш-ш-ш-ш...", wearer, wearer);
        }
    }

    private bool IsExposed(EntityUid uid) => _zone.IsOnOpenSpace(uid);

    private float ShieldFactor(EntityUid uid)
    {
        var factor = 1f;
        foreach (var slot in new[] { "head", "outerClothing" })
        {
            if (!_inventory.TryGetSlotEntity(uid, slot, out var item))
                continue;
            if (TryComp<SpaceRadiationShieldComponent>(item, out var shield))
            {
                factor *= shield.Multiplier;
                continue;
            }
            var id = MetaData(item.Value).EntityPrototype?.ID ?? string.Empty;
            foreach (var kw in ShieldKeywords)
            {
                if (id.Contains(kw))
                {
                    factor *= 0.3f;
                    break;
                }
            }
        }
        return factor;
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        if (!StormActive && !_warned && now >= _nextStorm - TimeSpan.FromSeconds(45))
        {
            _warned = true;
            _chat.DispatchGlobalAnnouncement("Приближается корональный выброс массы. Экипажу, работающему снаружи: немедленно вернитесь на станцию.", "Метеоцентр");
        }
        if (!StormActive && now >= _nextStorm)
            StartStorm(_random.NextFloat(90f, 150f));
        if (StormActive && now >= _stormEnd)
        {
            StormActive = false;
            _warned = false;
            _nextStorm = now + TimeSpan.FromMinutes(_random.NextFloat(30f, 70f));
            _chat.DispatchGlobalAnnouncement("Солнечная буря закончилась. Фон возвращается к норме.", "Метеоцентр");
        }

        var rate = BackgroundMsvPerSec * (StormActive ? StormMultiplier : 1f);
        var t = (float) now.TotalSeconds;
        var query = EntityQueryEnumerator<SpaceDoseComponent, MobStateComponent>();
        while (query.MoveNext(out var uid, out var dose, out var mob))
        {
            if (_mobState.IsDead(uid, mob))
                continue;

            if (IsExposed(uid))
                dose.DoseMsv += rate * ShieldFactor(uid) * frameTime;
            else
                dose.DoseMsv = MathF.Max(0f, dose.DoseMsv - 0.05f * frameTime); // медленное выведение

            if (dose.DoseMsv < NauseaMsv || t < dose.NextEffectAt)
                continue;
            dose.NextEffectAt = t + 10f;

            if (dose.DoseMsv >= LethalMsv)
                _zone.Hurt(uid, "Radiation", 8f);
            else if (dose.DoseMsv >= SicknessMsv)
                _zone.Hurt(uid, "Radiation", 2f);

            if (_random.Prob(0.35f))
            {
                _popup.PopupEntity("Вас мутит и жжёт изнутри — лучевая болезнь.", uid, uid, PopupType.MediumCaution);
                _vomit.Vomit(uid);
            }
        }
    }
}
