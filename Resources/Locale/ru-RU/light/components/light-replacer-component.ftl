# SPDX-FileCopyrightText: 2021 Alex Evgrashin <aevgrashin@yandex.ru>
# SPDX-FileCopyrightText: 2021 DrSmugleaf <DrSmugleaf@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 Galactic Chimp <63882831+GalacticChimp@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 Nemanja <98561806+EmoGarbage404@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

### Сообщения взаимодействия

# Сообщение, если в устройстве не осталось лампочек.
comp-light-replacer-missing-light = В {THE($light-replacer)} больше нет ламп.

# Сообщение при установке лампочки в устройство.
comp-light-replacer-insert-light = Вы помещаете {$bulb} в {THE($light-replacer)}.

# Сообщение при попытке вставить перегоревшую лампочку.
comp-light-replacer-insert-broken-light = Нельзя вставить перегоревшие лампы!

# Сообщение при пополнении устройства из коробки с лампами.
comp-light-replacer-refill-from-storage = Вы пополняете запас {THE($light-replacer)}.

### Осмотр

comp-light-replacer-no-lights = Он пуст.
comp-light-replacer-has-lights = Внутри находится:
comp-light-replacer-light-listing = {$amount ->
    [one] [color=yellow]{$amount}[/color] [color=gray]{$name}[/color]
    *[other] [color=yellow]{$amount}[/color] [color=gray]{$name}[/color]
}
