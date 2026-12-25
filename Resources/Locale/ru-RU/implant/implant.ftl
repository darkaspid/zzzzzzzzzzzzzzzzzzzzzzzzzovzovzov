# SPDX-FileCopyrightText: 2022 keronshb <54602815+keronshb@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 metalgearsloth <31366439+metalgearsloth@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 Arendian <137322659+Arendian@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 DrSmugleaf <DrSmugleaf@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 Vordenburg <114301317+Vordenburg@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 deltanedas <39013340+deltanedas@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 deltanedas <@deltanedas:kde.org>
# SPDX-FileCopyrightText: 2023 deltanedas <user@zenith>
# SPDX-FileCopyrightText: 2023 metalgearsloth <comedian_vs_clown@hotmail.com>
# SPDX-FileCopyrightText: 2024 Nemanja <98561806+EmoGarbage404@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 Pieter-Jan Briers <pieterjan.briers+git@gmail.com>
# SPDX-FileCopyrightText: 2024 Simon <63975668+Simyon264@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
# SPDX-FileCopyrightText: 2025 SlamBamActionman <83650252+SlamBamActionman@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Zachary Higgs <compgeek223@gmail.com>
# SPDX-FileCopyrightText: 2025 lzk <124214523+lzk228@users.noreply.github.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

## Сообщения о попытке имплантации

implanter-component-implanting-target = {$user} пытается вживить вам что-то!
implanter-component-implant-failed = Нельзя вживить имплант {$implant} в {$target}!
implanter-draw-failed-permanent = Имплант {$implant} в {$target} сросся с { OBJECT($target) } и не может быть извлечён!
implanter-draw-failed = Вы попытались извлечь имплант, но ничего не нашли.
implanter-draw-failed-catastrophically = Имплантатор ничего не нашёл и катастрофически вышел из строя, переместив генетический материал в руку {$user}!
implanter-component-implant-already = У {$target} уже есть имплант {$implant}!

## Интерфейс
implanter-set-draw-verb = Настроить извлечение импланта
implanter-set-draw-window = Настройка извлечения импланта
implanter-set-draw-info = Выберите тип импланта, который будет извлекать этот имплантатор:
implanter-set-draw-type = Тип импланта:

implanter-draw-text = Извлечь
implanter-inject-text = Вживить

implanter-empty-text = Пусто

implanter-label-inject = [color=green]{$implantName}[/color]
    Режим: [color=white]{$modeString}[/color]

implanter-label-draw = [color=red]{$implantName}[/color]
    Режим: [color=white]{$modeString}[/color]

implanter-contained-implant-text = [color=green]{$desc}[/color]
