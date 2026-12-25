# SPDX-FileCopyrightText: 2022 LittleBuilderJane <63973502+LittleBuilderJane@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 Myctai <108953437+Myctai@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 metalgearsloth <31366439+metalgearsloth@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 metalgearsloth <metalgearsloth@gmail.com>
# SPDX-FileCopyrightText: 2024 Aidenkrz <aiden@djkraz.com>
# SPDX-FileCopyrightText: 2024 IProduceWidgets <107586145+IProduceWidgets@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 MilenVolf <63782763+MilenVolf@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 Nemanja <98561806+EmoGarbage404@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 Pieter-Jan Briers <pieterjan.briers+git@gmail.com>
# SPDX-FileCopyrightText: 2024 Piras314 <p1r4s@proton.me>
# SPDX-FileCopyrightText: 2024 strO0pwafel <153459934+strO0pwafel@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

# Команды
## Отложить конец раунда
cmd-delayroundend-desc = Останавливает таймер завершения раунда, который срабатывает, когда экстренный шаттл выходит из гиперпространства.
cmd-delayroundend-help = Использование: delayroundend
emergency-shuttle-command-round-yes = Конец раунда отложен.
emergency-shuttle-command-round-no = Не удалось отложить конец раунда.

## Стыковка экстренного шаттла
cmd-dockemergencyshuttle-desc = Вызывает экстренный шаттл и стыкует его со станцией, если это возможно.
cmd-dockemergencyshuttle-help = Использование: dockemergencyshuttle

## Запуск экстренного шаттла
cmd-launchemergencyshuttle-desc = По возможности отправляет экстренный шаттл раньше времени.
cmd-launchemergencyshuttle-help = Использование: launchemergencyshuttle

# Экстренный шаттл
emergency-shuttle-left = Экстренный шаттл покинул станцию. До прибытия в ЦентКом: {$transitTime} сек.
emergency-shuttle-launch-time = Экстренный шаттл отправится через {$consoleAccumulator} сек.
emergency-shuttle-docked = Экстренный шаттл пристыковался {$direction} от станции, {$location}. Отправление через {$time} сек.{$extended}
emergency-shuttle-good-luck = Экстренный шаттл не смог найти станцию. Удачи.
emergency-shuttle-nearby = Экстренный шаттл не смог найти подходящий стыковочный узел. Он переместился {$direction} от станции, {$location}. Отправление через {$time} сек.{$extended}
emergency-shuttle-extended = {" "}Время отправления продлено из-за непредвиденных обстоятельств.

# Всплывающие сообщения / объявления консоли экстренного шаттла
emergency-shuttle-console-no-early-launches = Досрочный запуск отключён
emergency-shuttle-console-auth-left = Для досрочного запуска шаттла нужно ещё {$remaining} разрешений.
emergency-shuttle-console-auth-revoked = Разрешение на досрочный запуск отозвано. Необходимо ещё разрешений: {$remaining}.
emergency-shuttle-console-denied = Доступ запрещён

# Интерфейс
emergency-shuttle-console-window-title = Консоль экстренного шаттла
emergency-shuttle-ui-engines = ДВИГАТЕЛИ:
emergency-shuttle-ui-idle = Ожидание
emergency-shuttle-ui-repeal-all = Отозвать все
emergency-shuttle-ui-early-authorize = Разрешение на досрочный запуск
emergency-shuttle-ui-authorize = РАЗРЕШИТЬ
emergency-shuttle-ui-repeal = ОТОЗВАТЬ
emergency-shuttle-ui-authorizations = Разрешения
emergency-shuttle-ui-remaining = Осталось: {$remaining}

# Прочее на карте
map-name-centcomm = Центральное командование
map-name-terminal = Терминал прибытия
