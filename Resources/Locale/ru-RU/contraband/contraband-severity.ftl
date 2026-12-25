# SPDX-FileCopyrightText: 2024 Kara <lunarautomaton6@gmail.com>
# SPDX-FileCopyrightText: 2024 Plykiya <58439124+Plykiya@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 ThatGuyUSA <thatguyusa123@gmail.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
# SPDX-FileCopyrightText: 2025 Ignaz "Ian" Kraft <ignaz.k@live.de>
# SPDX-FileCopyrightText: 2025 Killerqu00 <47712032+Killerqu00@users.noreply.github.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

# Goobstation? Клоун?
contraband-examine-text-Clown = [color=yellow]Этот предмет принадлежит клоуну. Верните его, пока тот не загрустил.[/color]
contraband-examine-text-Minor =
    { $type ->
        *[item] [color=yellow]Этот предмет считается мелкой контрабандой.[/color]
        [reagent] [color=yellow]Этот реагент считается мелкой контрабандой.[/color]
    }

contraband-examine-text-Restricted =
    { $type ->
        *[item] [color=yellow]Этот предмет ограничен для отдела.[/color]
        [reagent] [color=yellow]Этот реагент ограничен для отдела.[/color]
    }

contraband-examine-text-Restricted-department =
    { $type ->
        *[item] [color=yellow]Этот предмет предназначен для {$departments} и может считаться контрабандой.[/color]
        [reagent] [color=yellow]Этот реагент предназначен для {$departments} и может считаться контрабандой.[/color]
    }

contraband-examine-text-Major =
    { $type ->
        *[item] [color=red]Этот предмет считается крупной контрабандой.[/color]
        [reagent] [color=red]Этот реагент считается крупной контрабандой.[/color]
    }

contraband-examine-text-GrandTheft =
    { $type ->
        *[item] [color=red]Этот предмет — крайне ценная цель для агентов Синдиката![/color]
        [reagent] [color=red]Этот реагент — крайне ценная цель для агентов Синдиката![/color]
    }

contraband-examine-text-Highly-Illegal =
    { $type ->
        *[item] [color=crimson]Этот предмет — особо незаконная контрабанда![/color]
        [reagent] [color=crimson]Этот реагент — особо незаконная контрабанда![/color]
    }

contraband-examine-text-Syndicate =
    { $type ->
        *[item] [color=crimson]Этот предмет — особо незаконная контрабанда Синдиката![/color]
        [reagent] [color=crimson]Этот реагент — особо незаконная контрабанда Синдиката![/color]
    }

contraband-examine-text-Magical =
    { $type ->
        *[item] [color=#b337b3]Этот предмет — особо незаконная магическая контрабанда![/color]
        [reagent] [color=#b337b3]Этот реагент — особо незаконная магическая контрабанда![/color]
    }

contraband-examine-text-avoid-carrying-around = [color=red][italic]Лучше не носить это на виду без веской причины.[/italic][/color]
contraband-examine-text-in-the-clear = [color=green][italic]Это можно спокойно носить на виду.[/italic][/color]

contraband-examinable-verb-text = Законность
contraband-examinable-verb-message = Проверить законность этого предмета.

contraband-department-plural = {$department}
contraband-job-plural = {MAKEPLURAL($job)}
