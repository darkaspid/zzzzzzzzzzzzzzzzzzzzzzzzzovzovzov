# SPDX-FileCopyrightText: 2023 Nemanja <98561806+EmoGarbage404@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 deltanedas <39013340+deltanedas@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 deltanedas <@deltanedas:kde.org>
# SPDX-FileCopyrightText: 2024 Pieter-Jan Briers <pieterjan.briers+git@gmail.com>
# SPDX-FileCopyrightText: 2024 lzk <124214523+lzk228@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

generator-clogged = {CAPITALIZE(THE($generator))} внезапно отключается!

portable-generator-verb-start = Запустить генератор
portable-generator-verb-start-msg-unreliable = Запустить генератор. Может потребоваться несколько попыток.
portable-generator-verb-start-msg-reliable = Запустить генератор.
portable-generator-verb-start-msg-unanchored = Сначала необходимо закрепить генератор!
portable-generator-verb-stop = Остановить генератор
portable-generator-start-fail = Вы дёргаете шнур, но генератор не запускается.
portable-generator-start-success = Вы дёргаете шнур, и генератор оживает.

portable-generator-ui-title = Портативный генератор
portable-generator-ui-status-stopped = Остановлен:
portable-generator-ui-status-starting = Запускается:
portable-generator-ui-status-running = Работает:
portable-generator-ui-start = Запустить
portable-generator-ui-stop = Остановить
portable-generator-ui-target-power-label = Целевая мощность (кВт):
portable-generator-ui-efficiency-label = Эффективность:
portable-generator-ui-fuel-use-label = Расход топлива:
portable-generator-ui-fuel-left-label = Остаток топлива:
portable-generator-ui-clogged = Обнаружены загрязнения в топливном баке!
portable-generator-ui-eject = Извлечь
portable-generator-ui-eta = (~{ $minutes } мин.)
portable-generator-ui-unanchored = Не закреплён
portable-generator-ui-current-output = Текущая выходная мощность: {$voltage}
portable-generator-ui-network-stats = Сеть:
portable-generator-ui-network-stats-value = { POWERWATTS($supply) } / { POWERWATTS($load) }
portable-generator-ui-network-stats-not-connected = Не подключена

power-switchable-generator-examine = Выходное напряжение: {$voltage}.
power-switchable-generator-switched = Выходное напряжение переключено на {$voltage}!

power-switchable-voltage = { $voltage ->
    [HV] [color=orange]ВН[/color]
    [MV] [color=yellow]СН[/color]
    *[LV] [color=green]НН[/color]
}
power-switchable-switch-voltage = Переключить на {$voltage}

fuel-generator-verb-disable-on = Сначала выключите генератор!

generator-panel-start = СТАРТЕР ⟳
generator-panel-stop = СТОП
generator-panel-eject = Слить
generator-panel-clean = Колосник
generator-panel-setpoint = УСТАВКА
generator-panel-hours = МОТОЧАСЫ
generator-panel-voltage = НАПРЯЖЕНИЕ
generator-panel-load = НАГРУЗКА
generator-panel-frequency = ЧАСТОТА
generator-panel-engine = ОБОРОТЫ
generator-panel-gas-temp = ГАЗОГЕН
generator-panel-run = РАБОТА
generator-panel-anchor = АНКЕР
generator-panel-starter = ПУСК
generator-panel-fuel = ТОПЛИВО
generator-panel-overload = ПЕРЕГРУЗ
generator-panel-fault = АВАРИЯ
generator-panel-fuel-tank = Топливо
generator-panel-wood = Доски
generator-panel-rice = Рис
generator-panel-ash = Зола
generator-panel-ash-full = ЗОЛЬНИК ПОЛОН — ПОТРЯСИТЕ КОЛОСНИК!
rice-generator-hopper-full = Бункер для риса полон.
rice-generator-rice-added = Вы засыпаете рис в бункер.
rice-generator-verb-clean = Потрясти колосник
rice-generator-cleaned = Зольник очищен.
ent-PortableGeneratorRicePacman = портативный газогенератор Р.И.С.П.А.К.М.А.Н.
    .desc = Бочка, движок от газонокосилки и мешок риса, скреплённые оптимизмом. Жрёт доски и рис. До 5 кВт, если повезёт.
ent-PortableGeneratorRicePacmanMachineCircuitboard = машинная плата Р.И.С.П.А.К.М.А.Н.
    .desc = Плата для газогенератора на досках и рисе.
generator-panel-key-off = ВЫКЛ
generator-panel-emergency = АВАР.
generator-panel-reserve = РЕЗЕРВ
generator-panel-ignition = ЗАПУСК
generator-panel-key-run = РАБОТА
generator-panel-key-start = ПУСК
generator-panel-output = ВЫХОД
generator-panel-section-meters = ИЗМЕРИТЕЛЬНЫЕ ПРИБОРЫ
generator-panel-section-controller = КОНТРОЛЛЕР
generator-panel-section-signals = СИГНАЛИЗАЦИЯ
generator-panel-section-control = УПРАВЛЕНИЕ
generator-panel-efficiency = КПД
generator-panel-network = Сеть
generator-panel-rating = Номинал
