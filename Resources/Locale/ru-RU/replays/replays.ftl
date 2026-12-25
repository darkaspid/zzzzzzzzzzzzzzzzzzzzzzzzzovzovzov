# SPDX-FileCopyrightText: 2024 Leon Friedrich <60421075+ElectroJr@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 Pieter-Jan Briers <pieterjan.briers+git@gmail.com>
# SPDX-FileCopyrightText: 2024 Simon <63975668+Simyon264@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

# Экран загрузки

replay-loading = Загрузка ({$cur}/{$total})
replay-loading-reading = Чтение файлов
replay-loading-processing = Обработка файлов
replay-loading-spawning = Создание сущностей
replay-loading-initializing = Инициализация сущностей
replay-loading-starting = Запуск сущностей
replay-loading-failed = Не удалось загрузить повтор. Ошибка:
                        {$reason}
replay-loading-retry = Попробовать загрузить с большей устойчивостью к ошибкам — МОЖЕТ ВЫЗВАТЬ СБОИ!
replay-loading-cancel = Отмена

# Главное меню
replay-menu-subtext = Клиент повторов
replay-menu-load = Загрузить выбранный повтор
replay-menu-select = Выбрать повтор
replay-menu-open = Открыть папку повторов
replay-menu-none = Повторы не найдены.

# Информационный блок главного меню
replay-info-title = Информация о повторе
replay-info-none-selected = Повтор не выбран
replay-info-invalid = [color=red]Выбран недопустимый повтор[/color]
replay-info-info = {"["}color=gray]Выбран:[/color]  {$name} ({$file})
                   {"["}color=gray]Время:[/color]   {$time}
                   {"["}color=gray]ID раунда:[/color]   {$roundId}
                   {"["}color=gray]Длительность:[/color]   {$duration}
                   {"["}color=gray]ForkId:[/color]   {$forkId}
                   {"["}color=gray]Версия:[/color]   {$version}
                   {"["}color=gray]Движок:[/color]   {$engVersion}
                   {"["}color=gray]Хеш типа:[/color]   {$hash}
                   {"["}color=gray]Хеш компонентов:[/color]   {$compHash}

# Окно выбора повтора
replay-menu-select-title = Выбрать повтор

# Действия, связанные с повторами
replay-verb-spectate = Наблюдать

# Команда
cmd-replay-spectate-help = replay_spectate [сущность (необязательно)]
cmd-replay-spectate-desc = Переключает наблюдение локального игрока за указанной сущностью.
cmd-replay-spectate-hint = EntityUid (необязательно)
