# SPDX-FileCopyrightText: 2021 mirrorcult <lunarautomaton6@gmail.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

### Localization used for the invoke verb command.
# Mostly help + error messages.

invoke-verb-command-description = Вызывает глагол с указанным именем у сущности от лица игрока
invoke-verb-command-help = invokeverb <playerUid | "self"> <targetUid> <verbName | "interaction" | "activation" | "alternative">

invoke-verb-command-invalid-args = invokeverb принимает 2 аргумента.

invoke-verb-command-invalid-player-uid = Не удалось разобрать UID игрока или не указано «self».
invoke-verb-command-invalid-target-uid = Не удалось разобрать UID цели.

invoke-verb-command-invalid-player-entity = Указанный UID игрока не соответствует существующей сущности.
invoke-verb-command-invalid-target-entity = Указанный UID цели не соответствует существующей сущности.

invoke-verb-command-success = Глагол «{ $verb }» вызван для { $target } от лица { $player }.

invoke-verb-command-verb-not-found = Не удалось найти глагол { $verb } у { $target }.
