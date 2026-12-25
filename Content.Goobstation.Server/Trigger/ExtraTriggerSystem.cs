// SPDX-License-Identifier: AGPL-3.0-or-later
using Content.Server.Atmos.EntitySystems;
using Content.Server.Radio;
using Content.Shared._Goobstation.Trigger;
using Content.Shared.Inventory;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Radio.Components;
using Content.Shared.Trigger.Components.Triggers;
using Content.Shared.Trigger.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.Trigger;

public sealed partial class ExtraTriggerSystem : EntitySystem
{
    [Dependency] private TriggerSystem _trigger = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedTransformSystem _xform = default!;
    [Dependency] private AtmosphereSystem _atmos = default!;
    [Dependency] private InventorySystem _inventory = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<TriggerOnRadioVoiceComponent, ComponentStartup>(OnRadioStartup);
        SubscribeLocalEvent<TriggerOnRadioVoiceComponent, ComponentShutdown>(OnRadioShutdown);
        SubscribeLocalEvent<TriggerOnRadioVoiceComponent, RadioReceiveEvent>(OnRadioReceive);
        SubscribeLocalEvent<MobStateChangedEvent>(OnMobStateChanged);
    }

    // ---------- radio voice ----------
    private void OnRadioStartup(Entity<TriggerOnRadioVoiceComponent> ent, ref ComponentStartup args)
    {
        EnsureComp<ActiveRadioComponent>(ent).Channels.UnionWith(ent.Comp.Channels);
    }

    private void OnRadioShutdown(Entity<TriggerOnRadioVoiceComponent> ent, ref ComponentShutdown args)
    {
        RemCompDeferred<ActiveRadioComponent>(ent);
    }

    private void OnRadioReceive(Entity<TriggerOnRadioVoiceComponent> ent, ref RadioReceiveEvent args)
    {
        if (!TryComp<TriggerOnVoiceComponent>(ent, out var voice) || string.IsNullOrWhiteSpace(voice.KeyPhrase))
            return;

        var message = args.OriginalChatMsg.Message;
        if (message.IndexOf(voice.KeyPhrase, StringComparison.InvariantCultureIgnoreCase) < 0)
            return;

        _trigger.Trigger(ent, args.MessageSource, voice.KeyOut);
    }

    // ---------- pulse ----------
    private void OnMobStateChanged(MobStateChangedEvent args)
    {
        foreach (var item in _inventory.GetHandOrInventoryEntities(args.Target))
        {
            if (TryComp<TriggerOnPulseComponent>(item, out var pulse) && pulse.States.Contains(args.NewMobState))
                _trigger.Trigger(item, args.Target, pulse.KeyOut);
        }
    }

    // ---------- polling triggers ----------
    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;

        var lights = EntityQueryEnumerator<TriggerOnLightChangeComponent>();
        while (lights.MoveNext(out var uid, out var comp))
        {
            if (comp.NextUpdate > now)
                continue;

            comp.NextUpdate = now + TimeSpan.FromSeconds(comp.Interval);
            var level = SampleLight(uid, comp.Range);
            var last = comp.LastLevel;
            comp.LastLevel = level;

            if (last != null && MathF.Abs(level - last.Value) >= comp.Threshold)
                _trigger.Trigger(uid, null, comp.KeyOut);
        }

        var atmos = EntityQueryEnumerator<TriggerOnAtmosComponent>();
        while (atmos.MoveNext(out var uid, out var comp))
        {
            if (comp.NextUpdate > now)
                continue;

            comp.NextUpdate = now + TimeSpan.FromSeconds(comp.Interval);
            if (CheckAtmos(uid, comp))
                _trigger.Trigger(uid, null, comp.KeyOut);
        }
    }

    /// <summary>Approximate illumination: map ambient + falloff-weighted sum of enabled point lights. Ignores occlusion.</summary>
    private float SampleLight(EntityUid uid, float range)
    {
        var coords = _xform.GetMapCoordinates(uid);
        var pos = coords.Position;
        var level = 0f;

        if (Transform(uid).MapUid is { } map && TryComp<MapLightComponent>(map, out var mapLight))
            level += Lum(mapLight.AmbientLightColor);

        foreach (var light in _lookup.GetEntitiesInRange<SharedPointLightComponent>(coords, range))
        {
            if (!light.Comp.Enabled || light.Comp.Radius <= 0f)
                continue;

            var dist = (_xform.GetWorldPosition(light.Owner) - pos).Length();
            if (dist >= light.Comp.Radius)
                continue;

            var fall = 1f - dist / light.Comp.Radius;
            level += light.Comp.Energy * fall * fall * Lum(light.Comp.Color);
        }

        return MathF.Min(level, 4f);
    }

    private static float Lum(Color c) => 0.299f * c.R + 0.587f * c.G + 0.114f * c.B;

    private bool CheckAtmos(EntityUid uid, TriggerOnAtmosComponent comp)
    {
        var mix = _atmos.GetContainingMixture(uid);
        var pressure = mix?.Pressure ?? 0f; // no air (space) == vacuum
        var last = comp.LastPressure;
        comp.LastPressure = pressure;

        if (last != null && MathF.Abs(pressure - last.Value) >= comp.PressureDelta)
            return true;

        if (mix == null)
            return false;

        if (mix.TotalMoles > 0.5f && (mix.Temperature >= comp.MaxTemperature || mix.Temperature <= comp.MinTemperature))
            return true;

        foreach (var gas in comp.Gases)
        {
            if (mix.GetMoles(gas) >= comp.GasThreshold)
                return true;
        }

        return false;
    }
}
