# SPDX-FileCopyrightText: 2022 Moony <moonheart08@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 Morb <14136326+Morb0@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 moonheart08 <moonheart08@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 Nim <128169402+Nimfar11@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 Psychpsyo <60073468+Psychpsyo@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 deathride58 <deathride58@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

## Phrases used for where central command got this information.
random-sentience-event-data-1 = сканирование дальних датчиков
random-sentience-event-data-2 = наши сложные вероятностные модели
random-sentience-event-data-3 = наше всеведение
random-sentience-event-data-4 = переговоры на вашей станции
random-sentience-event-data-5 = обнаруженные нами энергетические выбросы
random-sentience-event-data-6 = [УДАЛЕНО]

## Phrases used to describe the level of intelligence, though it doesn't actually affect anything.
random-sentience-event-strength-1 = человеческий
random-sentience-event-strength-2 = примитивный
random-sentience-event-strength-3 = умеренный
random-sentience-event-strength-4 = служба безопасности
random-sentience-event-strength-5 = командование
random-sentience-event-strength-6 = клоунский
random-sentience-event-strength-7 = низкий
random-sentience-event-strength-8 = ИИ

## Announcement text

station-event-random-sentience-announcement = Согласно данным: { $data }, некоторые существа на станции ({ $amount ->
    [1] { $kind1 }
    [2] { $kind1 } и { $kind2 }
    [3] { $kind1 }, { $kind2 } и { $kind3 }
    *[other] { $kind1 }, { $kind2 }, { $kind3 } и другие
}) обрели интеллект { $strength } уровня и способность общаться.

## Ghost role description

station-event-random-sentience-role-description = Вы — разумный {$name}, оживлённый космической магией.

# Flavors
station-event-random-sentience-flavor-mechanical = механический
station-event-random-sentience-flavor-organic = органический
station-event-random-sentience-flavor-primate = примат
station-event-random-sentience-flavor-kobold = кобольд
station-event-random-sentience-flavor-inanimate = неодушевлённый
# Goob fix
station-event-random-sentience-flavor-corgi = корги
