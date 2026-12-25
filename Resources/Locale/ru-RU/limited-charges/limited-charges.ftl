# SPDX-FileCopyrightText: 2022 Rane <60792108+Elijahrane@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 Nemanja <98561806+EmoGarbage404@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 deltanedas <39013340+deltanedas@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

limited-charges-charges-remaining = {$charges ->
    [one] Остался [color=fuchsia]{$charges}[/color] заряд.
    *[other] Осталось зарядов: [color=fuchsia]{$charges}[/color].
}

limited-charges-max-charges = Заряды [color=green]полностью восполнены[/color].
limited-charges-recharging = {$seconds ->
    [one] До следующего заряда осталась [color=yellow]{$seconds}[/color] секунда.
    *[other] До следующего заряда осталось [color=yellow]{$seconds}[/color] секунд.
}
