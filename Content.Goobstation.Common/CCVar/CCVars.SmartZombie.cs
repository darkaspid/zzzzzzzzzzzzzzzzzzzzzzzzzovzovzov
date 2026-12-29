// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Configuration;

namespace Content.Goobstation.Common.CCVar;

public sealed partial class GoobCVars
{
    /// <summary>Включает умный ИИ зомби. При выключении зомби возвращаются к SimpleHostileCompound.</summary>
    public static readonly CVarDef<bool> SmartZombieEnabled =
        CVarDef.Create("goob.smart_zombie.enabled", true, CVar.SERVERONLY);

    /// <summary>Сколько "мозгов" максимум обдумывается за один тик. Защита от просадок на больших ордах.</summary>
    public static readonly CVarDef<int> SmartZombieThinksPerTick =
        CVarDef.Create("goob.smart_zombie.thinks_per_tick", 24, CVar.SERVERONLY);

    /// <summary>Дальность зрения в тайлах.</summary>
    public static readonly CVarDef<float> SmartZombieVisionRange =
        CVarDef.Create("goob.smart_zombie.vision_range", 14f, CVar.SERVERONLY);

    /// <summary>Множитель слуха. 0 отключает реакцию на звуки.</summary>
    public static readonly CVarDef<float> SmartZombieHearing =
        CVarDef.Create("goob.smart_zombie.hearing_multiplier", 1f, CVar.SERVERONLY);

    /// <summary>Доп. структурный урон по преграде за каждого соседа, долбящего ту же преграду.</summary>
    public static readonly CVarDef<float> SmartZombiePressureDamage =
        CVarDef.Create("goob.smart_zombie.pressure_damage", 4f, CVar.SERVERONLY);

    /// <summary>Множитель скорости в ярости (ранен или большая орда).</summary>
    public static readonly CVarDef<float> SmartZombieFrenzySpeed =
        CVarDef.Create("goob.smart_zombie.frenzy_speed", 1.15f, CVar.SERVERONLY);
}
