# SPDX-FileCopyrightText: 2022 Kara <lunarautomaton6@gmail.com>
# SPDX-FileCopyrightText: 2022 metalgearsloth <31366439+metalgearsloth@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 Chief-Engineer <119664036+Chief-Engineer@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 Riggle <27156122+RigglePrime@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

### Локализация команды запрета на должность
cmd-roleban-desc = Запретить игроку играть на должности
cmd-roleban-help = Использование: roleban <имя или ID пользователя> <должность> <причина> [длительность в минутах; пропустить или указать 0 для бессрочного запрета]

## Подсказки автодополнения
cmd-roleban-hint-1 = <имя или ID пользователя>
cmd-roleban-hint-2 = <должность>
cmd-roleban-hint-3 = <причина>
cmd-roleban-hint-4 = [длительность в минутах; пропустить или указать 0 для бессрочного запрета]
cmd-roleban-hint-5 = [серьёзность]

cmd-roleban-hint-duration-1 = Бессрочно
cmd-roleban-hint-duration-2 = 1 день
cmd-roleban-hint-duration-3 = 3 дня
cmd-roleban-hint-duration-4 = 1 неделя
cmd-roleban-hint-duration-5 = 2 недели
cmd-roleban-hint-duration-6 = 1 месяц

### Локализация команды снятия запрета на должность
cmd-roleunban-desc = Снять запрет на должность с игрока
cmd-roleunban-help = Использование: roleunban <ID запрета на должность>
cmd-roleunban-unable-to-parse-id = Не удалось преобразовать {$id} в целочисленный ID запрета.
                                   {$help}

## Подсказки автодополнения
cmd-roleunban-hint-1 = <ID запрета на должность>

### Локализация команды просмотра запретов на должности
cmd-rolebanlist-desc = Показать запреты пользователя на должности
cmd-rolebanlist-help = Использование: <имя или ID пользователя> [включая снятые запреты]

## Подсказки автодополнения
cmd-rolebanlist-hint-1 = <имя или ID пользователя>
cmd-rolebanlist-hint-2 = [включая снятые запреты]

cmd-roleban-minutes-parse = {$time} — недопустимое количество минут.\n{$help}
cmd-roleban-severity-parse = ${severity} — недопустимый уровень серьёзности\n{$help}.
cmd-roleban-arg-count = Неверное количество аргументов.
cmd-roleban-job-parse = Должности {$job} не существует.
cmd-roleban-name-parse = Игрок с таким именем не найден.
cmd-roleban-success = Игроку {$target} запрещено играть на должности {$role} по причине {$reason} {$length}.

cmd-roleban-inf = бессрочно
cmd-roleban-until =  до {$expires}

# Запрет на отдел
cmd-departmentban-desc = Запретить игроку играть на должностях отдела
cmd-departmentban-help = Использование: departmentban <имя или ID пользователя> <отдел> <причина> [длительность в минутах; пропустить или указать 0 для бессрочного запрета]
