using System;
using System.Linq;
using Content.Goobstation.Common.TTS;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Body.Components;
using Content.Server.VoiceMask;
using Content.Shared.Atmos.Components;
using Content.Shared.Bed.Sleep;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Clothing.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Drunk;
using Content.Shared.Implants.Components;
using Content.Shared.Inventory;
using Content.Shared.Jittering;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Silicons.Laws.Components;
using Content.Shared.StatusEffectNew;
using Content.Shared.Storage.Components;
using Content.Shared.Stunnable;
using Content.Shared.Temperature.Components;
using Content.Shared.Zombies;

namespace Content.Goobstation.Server.TTS;

/// <summary>
/// Reads the speaker's state and picks the voice and effects.
/// </summary>
public sealed partial class TTSSystem
{
    [Dependency] private AtmosphereSystem _atmos = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private MobThresholdSystem _thresholds = default!;
    [Dependency] private SharedBloodstreamSystem _bloodstream = default!;
    [Dependency] private StatusEffectsSystem _statusEffects = default!;

    private TTSEffects ResolveEffects(EntityUid uid, string message)
    {
        var fx = TTSEffects.None;

        var isSilicon = HasComp<SiliconLawBoundComponent>(uid);
        var isZombie = HasComp<ZombieComponent>(uid);
        var isAsleep = HasComp<SleepingComponent>(uid);
        var isCritical = TryComp<MobStateComponent>(uid, out var mob) && mob.CurrentState == MobState.Critical;

        if (isSilicon)
            fx |= TTSEffects.Silicon;
        if (isZombie)
            fx |= TTSEffects.Zombie;
        if (isAsleep)
            fx |= TTSEffects.Asleep;

        // Спящий или находящийся в крите персонаж не может громко кричать.
        if (!isAsleep && !isCritical && IsShouting(message))
            fx |= TTSEffects.Shouting;

        if (isCritical)
        {
            fx |= TTSEffects.Critical;
        }
        else if (TryComp<DamageableComponent>(uid, out var damage)
                 && _thresholds.TryGetIncapThreshold(uid, out var incap)
                 && incap.Value > 0
                 && damage.TotalDamage >= incap.Value * 0.45f)
        {
            fx |= TTSEffects.Wounded;
        }

        if (HasComp<JitteringComponent>(uid))
            fx |= TTSEffects.Jittering;
        if (HasComp<StunnedComponent>(uid))
            fx |= TTSEffects.Stunned;
        if (HasComp<InsideEntityStorageComponent>(uid))
            fx |= TTSEffects.InContainer;

        var onFire = TryComp<FlammableComponent>(uid, out var flammable) && flammable.OnFire;
        if (onFire)
            fx |= TTSEffects.OnFire;

        // Биологические эффекты не применяются к синтетикам (и частично к зомби).
        if (!isSilicon)
        {
            if (TryComp<StaminaComponent>(uid, out var stamina) && stamina.CritThreshold > 0)
            {
                if (stamina.Critical)
                    fx |= TTSEffects.StaminaCrit;
                else if (stamina.StaminaDamage >= stamina.CritThreshold * 0.5f)
                    fx |= TTSEffects.Exhausted;
            }

            if (!isZombie)
            {
                if (TryComp<RespiratorComponent>(uid, out var respirator)
                    && respirator.Saturation < respirator.SuffocationThreshold)
                {
                    fx |= TTSEffects.Suffocating;
                }

                if (TryComp<BloodstreamComponent>(uid, out var blood)
                    && _bloodstream.GetBloodLevel((uid, blood)) < 0.7f)
                {
                    fx |= TTSEffects.BloodLoss;
                }

                if (_statusEffects.HasStatusEffect(uid, SharedDrunkSystem.Drunk))
                    fx |= TTSEffects.Drunk;

                if (TryComp<HungerComponent>(uid, out var hunger)
                    && hunger.CurrentThreshold <= HungerThreshold.Starving)
                {
                    fx |= TTSEffects.Starving;
                }

                if (TryComp<ThirstComponent>(uid, out var thirst)
                    && thirst.CurrentThirstThreshold <= ThirstThreshold.Parched)
                {
                    fx |= TTSEffects.Parched;
                }

                // Нормальная температура тела в SS14 ~310.15K (37°C).
                // При <295K (22°C) уже начинается сильное переохлаждение, при >316K (43°C) — тепловой удар.
                if (!onFire && TryComp<TemperatureComponent>(uid, out var temperature))
                {
                    if (temperature.CurrentTemperature < 295f)
                        fx |= TTSEffects.Cold;
                    else if (temperature.CurrentTemperature > 316f)
                        fx |= TTSEffects.Hot;
                }
            }
        }

        // Экипировка и атмосфера обрабатываются вместе, чтобы шлем с интерналсами отсекал эффект вакуума.
        var clothingFx = GetClothingEffects(uid, out var maskToggledDown);
        fx |= clothingFx;

        var hasInternals = TryComp<InternalsComponent>(uid, out var internals)
                           && internals.GasTankEntity != null
                           && !maskToggledDown;

        if (hasInternals)
            fx |= TTSEffects.Internals;

        var hasSealedHelmet = (clothingFx & TTSEffects.Helmet) != 0;

        if (!isSilicon
            && !isZombie
            && HasComp<RespiratorComponent>(uid)
            && !(hasSealedHelmet && hasInternals)
            && _atmos.GetContainingMixture(uid) is var air
            && (air == null || air.Pressure < 15f))
        {
            fx |= TTSEffects.Vacuum;
        }

        return fx;
    }

    private static bool IsShouting(string message)
    {
        var trimmed = message.TrimEnd();
        if (trimmed.Length == 0)
            return false;

        if (trimmed.EndsWith("!!") || trimmed.EndsWith("!?") || trimmed.EndsWith("?!"))
            return true;

        var letters = 0;
        var upper = 0;
        foreach (var ch in trimmed)
        {
            if (!char.IsLetter(ch))
                continue;

            letters++;
            if (char.IsUpper(ch))
                upper++;
        }

        // КАПС от 4 букв (чтобы короткие аббревиатуры вроде "ИИ" или "СБ" не считались криком).
        return letters >= 4 && (float) upper / letters >= 0.75f;
    }

    private TTSEffects GetClothingEffects(EntityUid uid, out bool maskToggledDown)
    {
        var fx = TTSEffects.None;
        maskToggledDown = false;

        if (_inventory.TryGetSlotEntity(uid, "mask", out var mask))
        {
            if (TryComp<MaskComponent>(mask, out var maskComp) && maskComp.IsToggled)
            {
                maskToggledDown = true;
            }
            else if (TryComp<TTSVoiceModifierComponent>(mask, out var modifier))
            {
                fx |= ToEffect(modifier.Muffle);
            }
            else if (HasComp<BreathToolComponent>(mask))
            {
                fx |= TTSEffects.Mask;
            }
        }

        if (_inventory.TryGetSlotEntity(uid, "head", out var head))
        {
            if (TryComp<TTSVoiceModifierComponent>(head, out var modifier))
                fx |= ToEffect(modifier.Muffle);
            else if (HasComp<PressureProtectionComponent>(head))
                fx |= TTSEffects.Helmet;
        }

        return fx;
    }

    private static TTSEffects ToEffect(TTSMuffle muffle)
    {
        return muffle switch
        {
            TTSMuffle.Mask => TTSEffects.Mask,
            TTSMuffle.GasMask => TTSEffects.GasMask,
            TTSMuffle.Helmet => TTSEffects.Helmet,
            _ => TTSEffects.None,
        };
    }

    /// <summary>
    /// A voice changer must not leave the wearer recognizable by their TTS voice.
    /// </summary>
    private string ResolveVoiceId(EntityUid uid, string original)
    {
        if (!TryGetVoiceMask(uid, out var mask))
            return original;

        var voices = ProtoMan.EnumeratePrototypes<TTSVoicePrototype>()
            .Where(v => v.ID != original)
            .OrderBy(v => v.ID, StringComparer.Ordinal)
            .ToList();

        if (voices.Count == 0)
            return original;

        var key = string.IsNullOrWhiteSpace(mask.VoiceMaskName) ? "unknown" : mask.VoiceMaskName;

        // Stable per disguise name, so one alias keeps one voice.
        var hash = 2166136261u;
        foreach (var c in key)
            hash = (hash ^ c) * 16777619u;

        return voices[(int) (hash % (uint) voices.Count)].ID;
    }

    private bool TryGetVoiceMask(EntityUid uid, out VoiceMaskComponent mask)
    {
        var slots = _inventory.GetSlotEnumerator(uid);
        while (slots.NextItem(out var item))
        {
            if (TryComp<VoiceMaskComponent>(item, out var worn) && worn.Active)
            {
                mask = worn;
                return true;
            }
        }

        if (TryComp<ImplantedComponent>(uid, out var implanted))
        {
            foreach (var implant in implanted.ImplantContainer.ContainedEntities)
            {
                if (TryComp<VoiceMaskComponent>(implant, out var implantMask) && implantMask.Active)
                {
                    mask = implantMask;
                    return true;
                }
            }
        }

        mask = default!;
        return false;
    }
}
