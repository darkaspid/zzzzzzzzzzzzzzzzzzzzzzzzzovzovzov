// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;

namespace Content.Server._Upgrade;

/// <summary>
/// Помечает предмет подавления СБ (вспышка, стунбатон, дизаблер, бола, баррикада…).
/// Взломанный емагом предмет получает усиленные эффекты, описанные в этом компоненте.
/// </summary>
[RegisterComponent]
public sealed partial class EmagSuppressionComponent : Component
{
    /// <summary>Бонус к оглушению в секундах (для площадных эффектов масштабируется дистанцией).</summary>
    [DataField]
    public float StunBonus;

    /// <summary>Бонус к параличу (paralyze) в секундах — сильнее обычного стана.</summary>
    [DataField]
    public float ParalyzeBonus;

    /// <summary>Бонус к нокдауну в секундах.</summary>
    [DataField]
    public float KnockdownBonus;

    /// <summary>Бонусный урон каждой жертве.</summary>
    [DataField]
    public float DamageBonus;

    /// <summary>Тип урона <see cref="DamageBonus"/>.</summary>
    [DataField]
    public string DamageType = "Blunt";

    /// <summary>Дополнительный множитель скорости (-1 = без замедления).</summary>
    [DataField]
    public float SlowTo = -1f;

    /// <summary>Длительность дополнительного замедления в секундах.</summary>
    [DataField]
    public float SlowDuration = 5f;

    /// <summary>Радиус цепной молнии на ближайших жертв (0 = выкл).</summary>
    [DataField]
    public float ChainRange;

    /// <summary>Урон цепной молнии каждой дополнительной жертве.</summary>
    [DataField]
    public float ChainDamage = 15f;

    /// <summary>
    /// Если true — при взломе емагом сооружение «электризуется»:
    /// получает StunOnCollide (стан + замедление всех, кто в него врезается).
    /// </summary>
    [DataField]
    public bool ElectrifyOnEmag;
}

/// <summary>
/// Метка на стрелке: его следующий выстрел из взломанного емагом оружия
/// подавления получит бонусные эффекты. Ставится системой на короткое время после выстрела.
/// </summary>
[RegisterComponent]
public sealed partial class EmagSuppressedShotComponent : Component
{
    /// <summary>Оружие, из которого был произведён выстрел.</summary>
    public EntityUid Gun;

    /// <summary>До какого времени метка действительна.</summary>
    public TimeSpan Until;
}
