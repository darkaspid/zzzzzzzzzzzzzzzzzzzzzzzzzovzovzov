# SPDX-FileCopyrightText: 2023 DrSmugleaf <DrSmugleaf@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 Vasilis <vasilis@pikachu.systems>
# SPDX-FileCopyrightText: 2023 coolmankid12345 <55817627+coolmankid12345@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 coolmankid12345 <coolmankid12345@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 deltanedas <@deltanedas:kde.org>
# SPDX-FileCopyrightText: 2024 BombasterDS <115770678+BombasterDS@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 Killerqu00 <47712032+Killerqu00@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 Mr. 27 <45323883+Dutch-VanDerLinde@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 deltanedas <39013340+deltanedas@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

## Rev Head

roles-antag-rev-head-name = Глава революционеров
roles-antag-rev-head-objective = Захватите станцию, переманив людей на свою сторону и устранив всех членов командования.

head-rev-role-greeting =
    Вы — глава революционеров.
    Ваша задача — устранить всё командование станции: убить, изгнать или заключить в тюрьму.
    Синдикат снабдил вас манифестом, который убедит экипаж примкнуть к вам.
    Остерегайтесь службы безопасности и командования: их преданность непоколебима.
    Да здравствует революция!

head-rev-briefing =
    Используйте манифест, чтобы переманить людей на свою сторону.
    Устраните всех глав, чтобы захватить станцию.

head-rev-break-mindshield = Имплант защиты разума нейтрализовал гипнотические способности, но его работа нарушена!

## Rev

roles-antag-rev-name = Революционер
roles-antag-rev-objective = Защищайте глав революционеров, выполняйте их приказы и помогите им захватить станцию, устранив всё командование.

rev-break-control = {$name} вспомнил о своей настоящей преданности!

rev-role-greeting =
    Вы — революционер. Защищайте глав революционеров и помогите им захватить станцию.
    Вместе убейте, обездвижьте или переманите на свою сторону всё командование.
    Да здравствует революция!

rev-briefing = Помогите главам революционеров переманить или устранить всех руководителей, чтобы захватить станцию.

## General

rev-title = Революционеры
rev-description = Среди экипажа скрываются революционеры, готовые обратить других в свою веру и свергнуть командование.

rev-not-enough-ready-players = Недостаточно готовых игроков. Готово {$readyPlayersCount} из необходимых {$minimumPlayers}. Запустить революцию нельзя.
rev-no-one-ready = Нет готовых игроков! Запустить революцию нельзя.
rev-no-heads = Не удалось выбрать глав революционеров. Запустить революцию нельзя.

rev-won = Главы революционеров выжили и успешно захватили станцию.

rev-lost = Командование выжило и устранило всех глав революционеров.

rev-stalemate = Командование и главы революционеров погибли. Ничья.

rev-reverse-stalemate = Командование и главы революционеров выжили.

rev-headrev-count = {$initialCount ->
    [one] Глава революционеров:
    [few] Главы революционеров:
    [many] Глав революционеров:
    *[other] Главы революционеров:
}

rev-headrev-name-user = [color=#5e9cff]{$name}[/color] ([color=gray]{$username}[/color]) переманил {$count} {$count ->
    [one] человека
    [few] человек
    [many] человек
    *[other] человека
}

rev-headrev-name = [color=#5e9cff]{$name}[/color] переманил {$count} {$count ->
    [one] человека
    [few] человек
    [many] человек
    *[other] человека
}

## Deconverted window

rev-deconverted-title = Вы больше не революционер!
rev-deconverted-text =
    После нейтрализации последнего главы революционеров восстание завершилось.

    Вы больше не революционер — ведите себя прилично.
rev-deconverted-confirm = Подтвердить
