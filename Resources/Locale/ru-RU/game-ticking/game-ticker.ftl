# SPDX-FileCopyrightText: 2021 DrSmugleaf <DrSmugleaf@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 Galactic Chimp <63882831+GalacticChimp@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 Moony <moonheart08@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 moonheart08 <moonheart08@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 pointer-to-null <91910481+pointer-to-null@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 Myctai <108953437+Myctai@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 Radosvik <65792927+Radosvik@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 ShadowCommander <10494922+ShadowCommander@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 ZeroDayDaemon <60460608+ZeroDayDaemon@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 theashtronaut <112137107+theashtronaut@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 Chief-Engineer <119664036+Chief-Engineer@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 Nemanja <98561806+EmoGarbage404@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 Tom Leys <tom@crump-leys.com>
# SPDX-FileCopyrightText: 2023 metalgearsloth <31366439+metalgearsloth@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 Mervill <mervills.email@gmail.com>
# SPDX-FileCopyrightText: 2024 Pieter-Jan Briers <pieterjan.briers+git@gmail.com>
# SPDX-FileCopyrightText: 2024 Rainfey <rainfey0+github@gmail.com>
# SPDX-FileCopyrightText: 2024 lzk <124214523+lzk228@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

game-ticker-restart-round = Перезапуск раунда...
game-ticker-start-round = Раунд начинается...
game-ticker-start-round-cannot-start-game-mode-fallback = Не удалось запустить режим {$failedGameMode}! Запускается режим {$fallbackMode}...
game-ticker-start-round-cannot-start-game-mode-restart = Не удалось запустить режим {$failedGameMode}! Раунд перезапускается...
game-ticker-start-round-invalid-map = Выбранная карта {$map} не подходит для режима {$mode}. Режим может работать неправильно...
game-ticker-unknown-role = Неизвестно
game-ticker-delay-start = Начало раунда отложено на {$seconds} сек.
game-ticker-pause-start = Обратный отсчёт до начала раунда приостановлен.
game-ticker-pause-start-resumed = Обратный отсчёт до начала раунда возобновлён.
game-ticker-player-join-game-message = Добро пожаловать в Space Station 14! Если вы играете впервые, ознакомьтесь с правилами и не стесняйтесь просить о помощи в LOOC (локальном внеигровом чате) или OOC (обычно доступен только между раундами).
game-ticker-get-info-text = Приветствуем в [color=white]Space Station 14![/color]
                            Текущий раунд: [color=white]#{$roundId}[/color]
                            Игроков: [color=white]{$playerCount}[/color]
                            Текущая карта: [color=white]{$mapName}[/color]
                            Текущий режим: [color=white]{$gmTitle}[/color]
                            >[color=yellow]{$desc}[/color]
game-ticker-get-info-preround-text = Приветствуем в [color=white]Space Station 14![/color]
                            Текущий раунд: [color=white]#{$roundId}[/color]
                            Игроков: [color=white]{$playerCount}[/color] ([color=white]{$readyCount}[/color] {$readyCount ->
                                [one] готов
                                [few] готовы
                                [many] готовы
                                *[other] готово
                            })
                            Текущая карта: [color=white]{$mapName}[/color]
                            Текущий режим: [color=white]{$gmTitle}[/color]
                            >[color=yellow]{$desc}[/color]
game-ticker-no-map-selected = [color=yellow]Карта ещё не выбрана![/color]
game-ticker-player-no-jobs-available-when-joining = При попытке присоединиться к игре не нашлось доступных должностей.

# Displayed in chat to admins when a player joins
player-join-message = Игрок {$name} присоединился.
player-first-join-message = Игрок {$name} присоединился впервые.

# Displayed in chat to admins when a player leaves
player-leave-message = Игрок {$name} покинул игру.

latejoin-arrival-announcement = {$character} ({$job}) прибыл на станцию!
latejoin-arrival-announcement-special = {$job} {$character} на палубе!
latejoin-arrival-sender = Станция
latejoin-arrivals-direction = Скоро прибудет шаттл, который доставит вас на станцию.
latejoin-arrivals-direction-time = Шаттл, который доставит вас на станцию, прибудет через {$time}.
latejoin-arrivals-dumped-from-shuttle = Таинственная сила не даёт вам покинуть шаттл прибытия.
latejoin-arrivals-teleport-to-spawn = Таинственная сила телепортирует вас с шаттла прибытия. Хорошей смены!

preset-not-enough-ready-players = Нельзя запустить {$presetName}. Требуется игроков: {$minimumPlayers}; готово: {$readyPlayersCount}.
preset-no-one-ready = Нельзя запустить {$presetName}. Нет готовых игроков.

game-run-level-PreRoundLobby = Лобби перед раундом
game-run-level-InRound = Раунд
game-run-level-PostRound = После раунда
