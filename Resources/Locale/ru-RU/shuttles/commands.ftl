# SPDX-FileCopyrightText: 2024 IProduceWidgets <107586145+IProduceWidgets@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

# FTLdiskburner
cmd-ftldisk-desc = Создаёт диск с координатами для сверхсветового перемещения к карте, на которой находится указанная EntityID.
cmd-ftldisk-help = ftldisk [EntityID]

cmd-ftldisk-no-transform = У сущности {$destination} отсутствует компонент Transform!
cmd-ftldisk-no-map = У сущности {$destination} отсутствует карта!
cmd-ftldisk-no-map-comp = Сущность {$destination} каким-то образом находится на карте {$map}, у которой нет компонента карты.
cmd-ftldisk-map-not-init = Сущность {$destination} находится на карте {$map}, которая не инициализирована! Убедитесь, что её безопасно инициализировать, и сначала инициализируйте карту, иначе игроки застрянут на месте!
cmd-ftldisk-map-paused = Сущность {$desintation} находится на приостановленной карте {$map}! Сначала снимите карту с паузы, иначе игроки застрянут на месте.
cmd-ftldisk-planet = Сущность {$desintation} находится на планете-карте {$map}, и для неё нужна точка сверхсветового перемещения. Возможно, она уже есть.
cmd-ftldisk-already-dest-not-enabled = Сущность {$destination} находится на карте {$map}, у которой уже есть компонент FTLDestinationComponent, но он не включён! В целях безопасности включите его вручную.
cmd-ftldisk-requires-ftl-point = Сущность {$destination} находится на карте {$map}, для путешествия к которой нужна точка сверхсветового перемещения. Возможно, она уже есть.

cmd-ftldisk-hint = Сетевой ID карты
