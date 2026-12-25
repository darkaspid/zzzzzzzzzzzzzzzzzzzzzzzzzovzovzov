# SPDX-FileCopyrightText: 2021 DrSmugleaf <DrSmugleaf@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 Galactic Chimp <63882831+GalacticChimp@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 Swept <sweptwastaken@protonmail.com>
# SPDX-FileCopyrightText: 2023 Kara <lunarautomaton6@gmail.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

shared-solution-container-component-on-examine-main-text = Содержит {INDEFINITE($desc)} [color={$color}]{$desc}[/color] { $chemCount ->
    [1] вещество.
   *[other] смесь химических веществ.
    }

examinable-solution-has-recognizable-chemicals = В растворе можно распознать {$recognizedString}.
examinable-solution-recognized = [color={$color}]{$chemical}[/color]

examinable-solution-on-examine-volume = В контейнере { $fillLevel ->
    [exact] находится [color=white]{$current}/{$max} ед.[/color] раствора.
   *[other] [bold]{ -solution-vague-fill-level(fillLevel: $fillLevel) }[/bold] раствора.
}

examinable-solution-on-examine-volume-no-max = В контейнере { $fillLevel ->
    [exact] находится [color=white]{$current} ед.[/color] раствора.
   *[other] [bold]{ -solution-vague-fill-level(fillLevel: $fillLevel) }[/bold] раствора.
}

examinable-solution-on-examine-volume-puddle = Лужа { $fillLevel ->
    [exact] содержит [color=white]{$current} ед.[/color] раствора.
    [full] огромная и переливается через край!
    [mostlyfull] огромная и переливается через край!
    [halffull] глубокая и растекается.
    [halfempty] очень глубокая.
   *[mostlyempty] собирается в небольшую лужицу.
    [empty] образует несколько маленьких луж.
}

-solution-vague-fill-level =
    { $fillLevel ->
        [full] [color=white]Полный[/color]
        [mostlyfull] [color=#DFDFDF]Почти полный[/color]
        [halffull] [color=#C8C8C8]Наполовину полный[/color]
        [halfempty] [color=#C8C8C8]Наполовину пустой[/color]
        [mostlyempty] [color=#A4A4A4]Почти пустой[/color]
       *[empty] [color=gray]Пустой[/color]
    }
