# SPDX-FileCopyrightText: 2022 Kara <lunarautomaton6@gmail.com>
# SPDX-FileCopyrightText: 2023 Nemanja <98561806+EmoGarbage404@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 Tom Leys <tom@crump-leys.com>
# SPDX-FileCopyrightText: 2024 Aidenkrz <aiden@djkraz.com>
# SPDX-FileCopyrightText: 2024 IProduceWidgets <107586145+IProduceWidgets@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 username <113782077+whateverusername0@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

zombie-title = Зомби
zombie-description = На станцию вырвались мертвецы! Объединитесь с экипажем, чтобы пережить вспышку и защитить станцию.

zombieteors-title = Зомбиметеоры
zombieteors-description = Во время катастрофического метеоритного дождя на станцию вырвались мертвецы! Объединитесь с экипажем и постарайтесь выжить!

zombie-not-enough-ready-players = Недостаточно готовых игроков! Готово {$readyPlayersCount} из необходимых {$minimumPlayers}. Нельзя запустить режим зомби.
zombie-no-one-ready = Нет готовых игроков! Нельзя запустить режим зомби.

zombie-patientzero-role-greeting = Вы — первый заражённый. Найдите припасы и приготовьтесь к неизбежному превращению. Захватите станцию, заразив как можно больше людей.
zombie-healing = Вы чувствуете, как в вашей плоти что-то шевелится.
zombie-infection-warning = Вы чувствуете, как зомби-вирус овладевает вами.
zombie-infection-underway = Ваша кровь начинает густеть.

## goob edit
zombie-start-announcement = На борту станции подтверждена биологическая угроза седьмого уровня. Служба безопасности больше не сможет вас защитить. Направляйтесь в укреплённые зоны и укройтесь до эвакуации.
### Over
zombie-alone = Вы чувствуете себя совершенно одиноким.

zombie-shuttle-call = Мы обнаружили, что мертвецы захватили станцию. Отправляем аварийный шаттл для эвакуации оставшегося персонала.

zombie-round-end-initial-count = {$initialCount ->
    [one] Первым заражённым был:
    [few] Первыми заражёнными были:
    [many] Первыми заражёнными были:
    *[other] Первым заражённым был:
}
zombie-round-end-user-was-initial = - [color=plum]{$name}[/color] ([color=gray]{$username}[/color]) был одним из первых заражённых.

zombie-round-end-amount-none = [color=green]Всех зомби уничтожили![/color]
zombie-round-end-amount-low = [color=green]Почти всех зомби истребили.[/color]
zombie-round-end-amount-medium = [color=yellow]{$percent}% экипажа превратились в зомби.[/color]
zombie-round-end-amount-high = [color=crimson]{$percent}% экипажа превратились в зомби.[/color]
zombie-round-end-amount-all = [color=darkred]Весь экипаж стал зомби![/color]

zombie-round-end-survivor-count = {$count ->
    [one] Остался всего один выживший:
    [few] Осталось всего {$count} выживших:
    [many] Осталось всего {$count} выживших:
    *[other] Остался всего один выживший:
}
zombie-round-end-user-was-survivor = - [color=White]{$name}[/color] ([color=gray]{$username}[/color]) пережил вспышку.
