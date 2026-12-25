# SPDX-FileCopyrightText: 2021 mirrorcult <lunarautomaton6@gmail.com>
# SPDX-FileCopyrightText: 2023 Kara <lunarautomaton6@gmail.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

### Локализация пневматической пушки

pneumatic-cannon-component-itemslot-name = Газовый баллон

## Появляется при попытке выстрелить без газа
pneumatic-cannon-component-fire-no-gas = { CAPITALIZE(THE($cannon)) } щёлкает, но газ не выходит.

## Появляется при изменении мощности
pneumatic-cannon-component-change-power = { $power ->
    [High] Вы установили максимальную мощность ограничителя. Кажется, это слишком мощно...
    [Medium] Вы установили среднюю мощность ограничителя.
    *[Low] Вы установили низкую мощность ограничителя.
}

## Появляется при оглушении из-за слишком высокой мощности
pneumatic-cannon-component-power-stun = Чистая сила { THE($cannon) } сбивает вас с ног!
