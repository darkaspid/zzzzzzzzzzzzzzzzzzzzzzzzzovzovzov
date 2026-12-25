# SPDX-FileCopyrightText: 2021 DrSmugleaf <DrSmugleaf@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 Galactic Chimp <63882831+GalacticChimp@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 Morbo <exstrominer@gmail.com>
# SPDX-FileCopyrightText: 2021 Paul Ritter <ritter.paul1@googlemail.com>
# SPDX-FileCopyrightText: 2021 ShadowCommander <10494922+ShadowCommander@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 Vera Aguilera Puerto <6766154+Zumorica@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 Interrobang01 <113810873+Interrobang01@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 ZeroDayDaemon <60460608+ZeroDayDaemon@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 AJCM-git <60196617+AJCM-git@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 OctoRocket <88291550+OctoRocket@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 deltanedas <39013340+deltanedas@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 deltanedas <@deltanedas:kde.org>
# SPDX-FileCopyrightText: 2023 keronshb <54602815+keronshb@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 Arkanic <50847107+Arkanic@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 Errant <35878406+Errant-4@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 Mr. 27 <45323883+Dutch-VanDerLinde@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 username <113782077+whateverusername0@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

## Traitor

traitor-round-end-codewords = Кодовые слова: [color=White]{$codewords}[/color]
traitor-round-end-agent-name = предатель

objective-issuer-syndicate = [color=crimson]Синдикат[/color]
objective-issuer-unknown = Неизвестно

# Shown at the end of a round of Traitor

traitor-title = Предатель
traitor-description = Среди нас есть предатели...
traitor-not-enough-ready-players = Недостаточно готовых игроков! Готово {$readyPlayersCount} из необходимых {$minimumPlayers}. Запустить режим предателя нельзя.
traitor-no-one-ready = Нет готовых игроков! Запустить режим предателя нельзя.

## TraitorDeathMatch
traitor-death-match-title = Бой предателей насмерть
traitor-death-match-description = Все — предатели. Каждый хочет убить остальных.
traitor-death-match-station-is-too-unsafe-announcement = Станция слишком опасна для продолжения. У вас одна минута.
traitor-death-match-end-round-description-first-line = Позже нашли КПК:
traitor-death-match-end-round-description-entry = КПК {$originalName}, на счету {$tcBalance} ТК

## TraitorRole

# TraitorRole
traitor-role-greeting =
    Вы — агент [color = darkred]Синдиката[/color], действующий от имени корпорации {$corporation}.
    Ваши цели и кодовые слова указаны в меню персонажа.
    Купите необходимое для задания снаряжение через аплинк.
    Смерть Нанотрейзену!
traitor-role-codewords =
    Кодовые слова: [color = lightgray]
    {$codewords}.[/color]
    Используйте их в обычном разговоре, чтобы незаметно представиться другим предателям.
traitor-role-uplink-code =
    Чтобы заблокировать или разблокировать аплинк, установите на звонок ноты [color = lightgray]{$code}[/color].
    Не забудьте снова его заблокировать, иначе экипаж станции легко получит к нему доступ!
traitor-role-uplink-implant =
    Имплант с аплинком активирован — откройте его на панели действий.
    Аплинк защищён, пока его не извлекли из вашего тела.

# don't need all the flavour text for character menu
traitor-role-codewords-short =
    Кодовые слова:
    {$codewords}.

traitor-role-uplink-code-short = Код аплинка: {$code}. Установите его как звонок КПК, чтобы открыть чёрный рынок.
traitor-role-uplink-pen-code-short = Код аплинка в ручке: {$code}. Поверните ручку для разблокировки. Она блокируется при закрытии.
traitor-role-uplink-implant-short = Аплинк имплантирован. Откройте его в меню действий.

traitor-role-moreinfo =
    Подробнее о роли можно узнать в меню персонажа.

traitor-role-nouplink =
    К сожалению, у вас нет доступа к чёрному рынку.

traitor-role-allegiances =
    Ваши союзники:

traitor-role-notes =
    Дополнительные заметки:
