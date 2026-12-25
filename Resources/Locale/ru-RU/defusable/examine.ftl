# SPDX-FileCopyrightText: 2023 Kara <lunarautomaton6@gmail.com>
# SPDX-FileCopyrightText: 2023 eclips_e <67359748+Just-a-Unity-Dev@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

defusable-examine-defused = {CAPITALIZE(THE($name))} [color=lime]обезврежена[/color].
defusable-examine-live = {CAPITALIZE(THE($name))} [color=red]отсчитывает время[/color], осталось [color=red]{$time}[/color] сек.
defusable-examine-live-display-off = {CAPITALIZE(THE($name))} [color=red]отсчитывает время[/color], но таймер, похоже, выключен.
defusable-examine-inactive = {CAPITALIZE(THE($name))} [color=lime]неактивна[/color], но её всё ещё можно активировать.
defusable-examine-bolts = Болты { $down ->
    [true] [color=red]опущены[/color]
    *[false] [color=green]подняты[/color]
}.
