# SPDX-FileCopyrightText: 2024 PrPleGoo <PrPleGoo@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

cmd-atvrange-desc = Задаёт диапазон отладки атмосферы (два числа с плавающей точкой: начало [красный] и конец [синий])
cmd-atvrange-help = Использование: {$command} <начало> <конец>
cmd-atvrange-error-start = Некорректное число с плавающей точкой START
cmd-atvrange-error-end = Некорректное число с плавающей точкой END
cmd-atvrange-error-zero = Масштаб не может быть равен нулю: это приведёт к делению на ноль в AtmosDebugOverlay.

cmd-atvmode-desc = Задаёт режим отладки атмосферы. Масштаб будет сброшен автоматически.
cmd-atvmode-help = Использование: {$command} <TotalMoles/GasMoles/Temperature> [<ID газа (для GasMoles)>]
cmd-atvmode-error-invalid = Недопустимый режим
cmd-atvmode-error-target-gas = Для этого режима нужно указать целевой газ.
cmd-atvmode-error-out-of-range = ID газа не удалось разобрать или он вне допустимого диапазона.
cmd-atvmode-error-info = Для этого режима дополнительная информация не требуется.

cmd-atvcbm-desc = Переключает цветовой режим с красного/зелёного/синего на оттенки серого
cmd-atvcbm-help = Использование: {$command} <true/false>
cmd-atvcbm-error = Недопустимый флаг
