# SPDX-FileCopyrightText: 2022 Moony <moonheart08@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 Pieter-Jan Briers <pieterjan.briers+git@gmail.com>
# SPDX-FileCopyrightText: 2022 Veritius <veritiusgaming@gmail.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

parse-minutes-fail = Не удалось распознать «{$minutes}» как количество минут.
parse-session-fail = Не найдена сессия пользователя «{$username}».

## Команды таймеров ролей

# - playtime_addoverall
cmd-playtime_addoverall-desc = Добавляет указанное количество минут к общему времени игры игрока.
cmd-playtime_addoverall-help = Использование: {$command} <имя пользователя> <минуты>
cmd-playtime_addoverall-succeed = Общее время игры {$username} увеличено до {TOSTRING($time, "dddd\\:hh\\:mm")}
cmd-playtime_addoverall-arg-user = <имя пользователя>
cmd-playtime_addoverall-arg-minutes = <минуты>
cmd-playtime_addoverall-error-args = Ожидалось ровно два аргумента.

# - playtime_addrole
cmd-playtime_addrole-desc = Добавляет указанное количество минут к времени игры игрока за роль.
cmd-playtime_addrole-help = Использование: {$command} <имя пользователя> <роль> <минуты>
cmd-playtime_addrole-succeed = Время игры {$username} за роль \'{$role}\' увеличено до {TOSTRING($time, "dddd\\:hh\\:mm")}
cmd-playtime_addrole-arg-user = <имя пользователя>
cmd-playtime_addrole-arg-role = <роль>
cmd-playtime_addrole-arg-minutes = <минуты>
cmd-playtime_addrole-error-args = Ожидалось ровно три аргумента.

# - playtime_getoverall
cmd-playtime_getoverall-desc = Показывает общее время игры игрока.
cmd-playtime_getoverall-help = Использование: {$command} <имя пользователя>
cmd-playtime_getoverall-success = Общее время игры {$username}: {TOSTRING($time, "dddd\\:hh\\:mm")}.
cmd-playtime_getoverall-arg-user = <имя пользователя>
cmd-playtime_getoverall-error-args = Ожидался ровно один аргумент.

# - GetRoleTimer
cmd-playtime_getrole-desc = Показывает все таймеры ролей игрока или таймер одной роли.
cmd-playtime_getrole-help = Использование: {$command} <имя пользователя> [роль]
cmd-playtime_getrole-no = Таймеры ролей не найдены.
cmd-playtime_getrole-role = Роль: {$role}, время игры: {$time}
cmd-playtime_getrole-overall = Общее время игры: {$time}
cmd-playtime_getrole-succeed = Время игры {$username}: {TOSTRING($time, "dddd\\:hh\\:mm")}.
cmd-playtime_getrole-arg-user = <имя пользователя>
cmd-playtime_getrole-arg-role = <роль|'Общее время'>
cmd-playtime_getrole-error-args = Ожидался один или два аргумента.

# - playtime_save
cmd-playtime_save-desc = Сохраняет время игры игрока в базу данных.
cmd-playtime_save-help = Использование: {$command} <имя пользователя>
cmd-playtime_save-succeed = Время игры {$username} сохранено.
cmd-playtime_save-arg-user = <имя пользователя>
cmd-playtime_save-error-args = Ожидался ровно один аргумент.

## Команда «playtime_flush»
cmd-playtime_flush-desc = Сохраняет активные таймеры в хранилище времени игры.
cmd-playtime_flush-help = Использование: {$command} [имя пользователя]
    При этом данные сохраняются только во внутреннем хранилище, а не в базе данных.
    Если указано имя пользователя, сохраняются данные только этого игрока.

cmd-playtime_flush-error-args = Ожидался ноль или один аргумент.
cmd-playtime_flush-arg-user = [имя пользователя]
