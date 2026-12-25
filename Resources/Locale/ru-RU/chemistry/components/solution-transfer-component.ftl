# SPDX-FileCopyrightText: 2021 DrSmugleaf <DrSmugleaf@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 Galactic Chimp <63882831+GalacticChimp@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 Leon Friedrich <60421075+ElectroJr@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 mirrorcult <lunarautomaton6@gmail.com>
# SPDX-FileCopyrightText: 2024 Brandon Hu <103440971+Brandon-Huu@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 beck-thompson <107373427+beck-thompson@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 veprolet <68151557+veprolet@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

### Компонент переноса раствора

comp-solution-transfer-fill-normal = Вы наполняете {THE($target)} раствором ({$amount} ед.) из {THE($owner)}.
comp-solution-transfer-fill-fully = Вы наполняете {THE($target)} до краёв раствором ({$amount} ед.) из {THE($owner)}.
comp-solution-transfer-transfer-solution = Вы переносите {$amount} ед. раствора в {THE($target)}.

## Появляется при попытке перенести раствор, если исходный контейнер пуст или целевой полон
comp-solution-transfer-is-empty = {CAPITALIZE(THE($target))} пуст!
comp-solution-transfer-is-full = {CAPITALIZE(THE($target))} полон!

## Отображается в названии действия для изменения объёма переноса
comp-solution-transfer-verb-custom-amount = Свой объём
comp-solution-transfer-verb-amount = {$amount} ед.
comp-solution-transfer-verb-toggle = Переключить на {$amount} ед.

## Отображается после успешного изменения объёма раствора через интерфейс
comp-solution-transfer-set-amount = Объём переноса установлен: {$amount} ед.
comp-solution-transfer-set-amount-max = Макс.: {$amount} ед.
comp-solution-transfer-set-amount-min = Мин.: {$amount} ед.
