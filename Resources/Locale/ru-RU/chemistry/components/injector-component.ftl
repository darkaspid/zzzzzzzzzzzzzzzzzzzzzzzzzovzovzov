# SPDX-FileCopyrightText: 2021 20kdc <asdd2808@gmail.com>
# SPDX-FileCopyrightText: 2021 DrSmugleaf <DrSmugleaf@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 Galactic Chimp <63882831+GalacticChimp@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 Leon Friedrich <60421075+ElectroJr@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 Kara <lunarautomaton6@gmail.com>
# SPDX-FileCopyrightText: 2024 Pieter-Jan Briers <pieterjan.briers+git@gmail.com>
# SPDX-FileCopyrightText: 2024 Plykiya <58439124+Plykiya@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 Plykiya <plykiya@protonmail.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

## Интерфейс

injector-volume-transfer-label = Объём: [color=white]{$currentVolume}/{$totalVolume} ед.[/color]
    Режим: [color=white]{$modeString}[/color] ([color=white]{$transferVolume} ед.[/color])
injector-volume-label = Объём: [color=white]{$currentVolume}/{$totalVolume} ед.[/color]
    Режим: [color=white]{$modeString}[/color]
injector-toggle-verb-text = Переключить режим инъектора

## Сущность

injector-component-inject-mode-name = введение
injector-component-draw-mode-name = забор
injector-component-dynamic-mode-name = динамический
injector-component-mode-changed-text = Режим: {$mode}
injector-component-transfer-success-message = Вы переносите {$amount} ед. в {THE($target)}.
injector-component-transfer-success-message-self = Вы переносите {$amount} ед. в себя.
injector-component-inject-success-message = Вы вводите {$amount} ед. в {THE($target)}!
injector-component-inject-success-message-self = Вы вводите {$amount} ед. в себя!
injector-component-draw-success-message = Вы забираете {$amount} ед. из {THE($target)}.
injector-component-draw-success-message-self = Вы забираете {$amount} ед. из себя.

## Сообщения об ошибках

injector-component-target-already-full-message = {CAPITALIZE(THE($target))} уже заполнен!
injector-component-target-already-full-message-self = Вы уже заполнены!
injector-component-target-is-empty-message = {CAPITALIZE(THE($target))} пуст!
injector-component-target-is-empty-message-self = Вы пусты!
injector-component-cannot-toggle-draw-message = Вы слишком полны, чтобы набирать раствор!
injector-component-cannot-toggle-inject-message = Нечего вводить!
injector-component-cannot-toggle-dynamic-message = Нельзя переключить динамический режим!
injector-component-empty-message = {CAPITALIZE(THE($injector))} пуст!
injector-component-blocked-user = Защитная экипировка не дала сделать инъекцию!
injector-component-blocked-other = Броня {CAPITALIZE(THE(POSS-ADJ($target)))} блокирует инъекцию {THE($user)}!
injector-component-cannot-transfer-message = Невозможно перенести раствор в {THE($target)}!
injector-component-cannot-transfer-message-self = Невозможно перенести раствор в себя!
injector-component-cannot-inject-message = Невозможно ввести раствор в {THE($target)}!
injector-component-cannot-inject-message-self = Невозможно ввести раствор в себя!
injector-component-cannot-draw-message = Невозможно набрать раствор из {THE($target)}!
injector-component-cannot-draw-message-self = Невозможно набрать раствор из себя!
injector-component-ignore-mobs = Этот инъектор взаимодействует только с контейнерами!

## Сообщения отложенного действия при инъекции в существ

injector-component-needle-injecting-user = Вы начинаете делать укол.
injector-component-needle-injecting-target = {CAPITALIZE(THE($user))} пытается ввести в вас иглу!
injector-component-needle-drawing-user = Вы начинаете набирать раствор иглой.
injector-component-needle-drawing-target = {CAPITALIZE(THE($user))} пытается набрать у вас раствор иглой!
injector-component-spray-injecting-user = Вы начинаете готовить распылитель.
injector-component-spray-injecting-target = {CAPITALIZE(THE($user))} пытается установить на вас распылитель!

## Уведомления об успешном воздействии на цель
injector-component-feel-prick-message = Вы чувствуете лёгкий укол!

# Goob
injector-component-deny-user = Слишком толстый экзоскелет!
