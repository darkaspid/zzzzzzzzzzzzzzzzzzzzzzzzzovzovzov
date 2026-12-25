# SPDX-FileCopyrightText: 2024 DrSmugleaf <10968691+DrSmugleaf@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 Tunguso4ka <71643624+Tunguso4ka@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

cmd-jobwhitelist-job-does-not-exist = Должности {$job} не существует.
cmd-jobwhitelist-player-not-found = Игрок {$player} не найден.
cmd-jobwhitelist-hint-player = [игрок]
cmd-jobwhitelist-hint-job = [должность]

cmd-jobwhitelistadd-desc = Разрешает игроку занимать должность из белого списка.
cmd-jobwhitelistadd-help = Использование: jobwhitelistadd <имя пользователя> <должность>
cmd-jobwhitelistadd-already-whitelisted = {$player} уже может играть за {$jobId} ({$jobName}).
cmd-jobwhitelistadd-added = {$player} добавлен в белый список должности {$jobId} ({$jobName}).

cmd-jobwhitelistget-desc = Показывает список должностей, на которые допущен игрок.
cmd-jobwhitelistget-help = Использование: jobwhitelistget <имя пользователя>
cmd-jobwhitelistget-whitelisted-none = Игрок {$player} не допущен ни к одной должности.
cmd-jobwhitelistget-whitelisted-for = "Игрок {$player} допущен к следующим должностям:
{$jobs}"

cmd-jobwhitelistremove-desc = Запрещает игроку занимать должность из белого списка.
cmd-jobwhitelistremove-help = Использование: jobwhitelistremove <имя пользователя> <должность>
cmd-jobwhitelistremove-was-not-whitelisted = {$player} не был допущен к должности {$jobId} ({$jobName}).
cmd-jobwhitelistremove-removed = {$player} удалён из белого списка должности {$jobId} ({$jobName}).
