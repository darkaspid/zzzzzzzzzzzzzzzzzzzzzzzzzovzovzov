# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
# SPDX-FileCopyrightText: 2025 Leon Friedrich <60421075+ElectroJr@users.noreply.github.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

cmd-mapping-desc = Создать или загрузить карту и телепортировать вас на неё.
cmd-mapping-help = Использование: mapping [ID карты] [Путь] [Сетка]
cmd-mapping-server = Эту команду могут использовать только игроки.
cmd-mapping-error = При создании карты произошла ошибка.
cmd-mapping-try-grid = Не удалось загрузить файл как карту. Попытка загрузить файл как сетку...
cmd-mapping-success-load = Создана неинициализированная карта из файла {$path} с ID {$mapId}.
cmd-mapping-success-load-grid = Неинициализированная сетка загружена из файла {$path} на новую карту с ID {$mapId}.
cmd-mapping-success = Создана неинициализированная карта с ID {$mapId}.
cmd-mapping-warning = ПРЕДУПРЕЖДЕНИЕ: сервер использует отладочную сборку. Вы рискуете потерять изменения.

# Повтор текста из команд загрузки и сохранения карт движка.
# Не хотелось делать этот PR зависимым от того.
cmd-mapping-failure-integer = {$arg} не является допустимым целым числом.
cmd-mapping-failure-float = {$arg} не является допустимым числом с плавающей точкой.
cmd-mapping-failure-bool = {$arg} не является допустимым логическим значением.
cmd-mapping-nullspace = Нельзя загрузить карту в карту 0.
cmd-hint-mapping-id = [ID карты]
cmd-mapping-hint-grid = [Сетка]
cmd-hint-mapping-path = [Путь]
cmd-mapping-exists = Карта {$mapId} уже существует.
