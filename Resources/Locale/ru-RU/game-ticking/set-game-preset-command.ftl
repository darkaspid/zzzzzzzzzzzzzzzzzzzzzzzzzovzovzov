# SPDX-FileCopyrightText: 2023 Nemanja <98561806+EmoGarbage404@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 Errant <35878406+Errant-4@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 metalgearsloth <31366439+metalgearsloth@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

set-game-preset-command-description = Задать пресет игры на указанное количество будущих раундов. Также можно показать в лобби название и описание другого пресета, чтобы обмануть игроков.
set-game-preset-command-help-text = setgamepreset <id> [количество раундов, по умолчанию 1] [приманка-пресет]
set-game-preset-command-hint-1 = <id>
set-game-preset-command-hint-2 = [количество раундов]
set-game-preset-command-hint-3 = [приманка-пресет]

set-game-preset-optional-argument-not-integer = Если указан второй аргумент, он должен быть числом.
set-game-preset-preset-error = Не удалось найти пресет игры «{$preset}»
set-game-preset-decoy-error = Если указан третий аргумент, он должен быть допустимым пресетом. Не удалось найти пресет игры «{$preset}»

#set-game-preset-preset-set = Set game preset to "{$preset}"
set-game-preset-preset-set-finite = Пресет игры «{$preset}» установлен на следующие {$rounds} раундов.
set-game-preset-preset-set-finite-with-decoy = Пресет игры «{$preset}» установлен на следующие {$rounds} раундов; в лобби будет показан «{$decoy}».
