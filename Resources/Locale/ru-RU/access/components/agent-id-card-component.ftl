# SPDX-FileCopyrightText: 2022 Rane <60792108+Elijahrane@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 PrPleGoo <PrPleGoo@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

agent-id-new = { $number ->
    [0] Не получено новых доступов с {THE($card)}.
    [one] Получен один новый доступ с {THE($card)}.
   *[other] Получено новых доступов: {$number} с {THE($card)}.
}

agent-id-card-current-name = Имя:
agent-id-card-current-job = Должность:
agent-id-card-job-icon-label = Значок должности:
agent-id-menu-title = Карта агента

agent-id-open-ui-verb = Изменить настройки
