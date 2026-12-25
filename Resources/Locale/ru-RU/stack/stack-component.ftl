# SPDX-FileCopyrightText: 2021 AJCM-git <60196617+AJCM-git@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 DrSmugleaf <DrSmugleaf@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 Galactic Chimp <63882831+GalacticChimp@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 Pieter-Jan Briers <pieterjan.briers+git@gmail.com>
# SPDX-FileCopyrightText: 2021 Remie Richards <remierichards@gmail.com>
# SPDX-FileCopyrightText: 2021 ike709 <ike709@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 Ilya246 <57039557+Ilya246@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

### Интерфейс

# Отображается при осмотре стопки вблизи
comp-stack-examine-detail-count = {$count ->
    [one] В стопке [color={$markupCountColor}]{$count}[/color] предмет
    *[other] В стопке [color={$markupCountColor}]{$count}[/color] предметов
}.

# Управление состоянием стопки
comp-stack-status = Количество: [color=white]{$count}[/color]

### Сообщения о взаимодействии

# Отображается при попытке добавить предмет в полную стопку
comp-stack-already-full = Стопка уже заполнена.

# Отображается, когда стопка заполняется
comp-stack-becomes-full = Стопка заполнена.

# Текст о разделении стопки
comp-stack-split = Вы разделили стопку.
# Goobstation — диалог произвольного разделения стопки
comp-stack-split-custom = Указать количество...
comp-stack-split-halve = Разделить пополам
comp-stack-split-too-small = Стопка слишком мала для разделения.

# Goobstation — диалог произвольного разделения стопки
comp-stack-split-size = Максимум: {$size}

ui-custom-stack-split-title = Количество предметов
ui-custom-stack-split-line-edit-placeholder = Количество
ui-custom-stack-split-apply = Разделить
