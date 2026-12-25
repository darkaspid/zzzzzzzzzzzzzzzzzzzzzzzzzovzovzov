# SPDX-FileCopyrightText: 2024 deltanedas <39013340+deltanedas@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 deltanedas <@deltanedas:kde.org>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
# SPDX-FileCopyrightText: 2025 JohnOakman <sremy2012@hotmail.fr>
# SPDX-FileCopyrightText: 2025 Piras314 <p1r4s@proton.me>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

autodoc-program-step-surgery = провести операцию на {$part}: {$name}
autodoc-program-step-grab-item = взять предмет: «{$name}»
autodoc-program-step-grab-any = взять любой предмет: {$name}
autodoc-item-organ = Орган
autodoc-item-part = Часть тела
autodoc-program-step-store-item = убрать предмет
autodoc-program-step-set-label = задать название: «{$label}»
autodoc-program-step-wait = подождать {$length} с

autodoc-program-completed = ПРОГРАММА ВЫПОЛНЕНА
autodoc-error = ОШИБКА: {$error}
autodoc-fatal-error = КРИТИЧЕСКАЯ ОШИБКА: {$error}
autodoc-waiting = ПРОГРАММА ОЖИДАЕТ

autodoc-error-missing-patient = ПАЦИЕНТ ОТСУТСТВУЕТ
autodoc-error-body-part = ЧАСТЬ ТЕЛА НЕ ОБНАРУЖЕНА
autodoc-error-surgery-impossible = ВЫБРАННАЯ ОПЕРАЦИЯ НЕВОЗМОЖНА
autodoc-error-reality-breaking = НАРУШЕНИЕ РЕАЛЬНОСТИ
autodoc-error-step-invalid-None = ВЫБРАННЫЙ ЭТАП НЕВОЗМОЖЕН
autodoc-error-step-invalid-MissingSkills = УСТРОЙСТВУ НЕ ХВАТАЕТ НАВЫКОВ
autodoc-error-step-invalid-NeedsOperatingTable = НЕТ ОПЕРАЦИОННОГО СТОЛА
autodoc-error-step-invalid-Armor = КОНЕЧНОСТЬ СКРЫТА ОДЕЖДОЙ
autodoc-error-step-invalid-ToolInvalid = ВЫБРАННЫЙ ИНСТРУМЕНТ НЕПРИГОДЕН
autodoc-error-step-invalid-SurgeryInvalid = ОПЕРАЦИЯ НЕВОЗМОЖНА
autodoc-error-step-invalid-MissingPreviousSteps = ПРЕДЫДУЩИЕ ЭТАПЫ НЕ ЗАВЕРШЕНЫ
autodoc-error-step-invalid-StepCompleted = ЭТАП УЖЕ ЗАВЕРШЁН
autodoc-error-step-invalid-MissingTool = НЕТ НУЖНОГО ИНСТРУМЕНТА
autodoc-error-step-invalid-DoAfterFailed = ДЕЙСТВИЕ НЕЛЬЗЯ ВЫПОЛНИТЬ
autodoc-error-item-unavailable = ПРЕДМЕТ НЕДОСТУПЕН
autodoc-error-surgery-failed = ОПЕРАЦИЯ НЕ УДАЛАСЬ
autodoc-error-hand-full = МАНИПУЛЯТОР ЗАПОЛНЕН
autodoc-error-storage-full = ЛОТКИ ДЛЯ ПРЕДМЕТОВ ЗАПОЛНЕНЫ
autodoc-error-patient-unsedated = ПАЦИЕНТУ НУЖЕН НАРКОЗ

# These intentionally have chinese alongside them for aesthetic purposes.
# I barely speak chinese, but I double checked I wasn't saying a slur with google translate, so this should be ok. Especially since 99.9% of our players don't speak chinese anyway.

# Chinese text translates approximately to "People's Glorious Automatic Surgery Machine"
autodoc-title = АВТОДОК 人民辉煌自动手术机 MK.XIV
# Chinese text translates approximately to "New Plan"
autodoc-create-program = НОВАЯ ПРОГРАММА 新计划
# Chinese text translates approximately to "Plan Title"
autodoc-program-title = НАЗВАНИЕ ПРОГРАММЫ 计划标题
autodoc-program-title-placeholder = Программа {$number}
# Chinese text translates approximately to "Quit"
autodoc-abort-program = ПРЕРВАТЬ ПРОГРАММУ 退出

# Chinese text translates approximately to "View Plan"
autodoc-view-program-title = ПРОСМОТР ПРОГРАММЫ 查看计划
# Chinese text translates approximately to "Ensure Safety"
autodoc-safety-enabled = ЗАЩИТА ВКЛЮЧЕНА 确保安全
# Chinese text translates literally to "No Ensure Safety" (it probably makes sense in Chinese grammar, I think. I hope.)
autodoc-safety-disabled = ЗАЩИТА ОТКЛЮЧЕНА 不确保安全
# Chinese text translates approximately to "Delete Plan"
autodoc-remove-program = УДАЛИТЬ ПРОГРАММУ 删除计划
# Chinese text translates approximately to "Add a Step"
autodoc-add-step = ДОБАВИТЬ ЭТАП 添加一步
# Chinese text translates approximately to "Remove a Step"
autodoc-remove-step = УДАЛИТЬ ЭТАП 删除一步
# Chinese text translates approximately to "Launch the Glorious People's Project"
autodoc-start-program = ЗАПУСТИТЬ ПРОГРАММУ 发起光荣人民计划
# Chinese text translates approximately to "import program")
autodoc-import-program = ИМПОРТИРОВАТЬ ПРОГРАММУ 进口计划
# Chinese text translates approximately to "import program")
autodoc-export-program = ЭКСПОРТИРОВАТЬ ПРОГРАММУ 出口计划

# Chinese text translates approximately to "Start Surgical Operation"
autodoc-add-step-surgery = ПРОВЕСТИ ОПЕРАЦИЮ 开始手术
# Chinese text translates approximately to "Take Item"
autodoc-add-step-grab-item = ВЗЯТЬ ПРЕДМЕТ 拿走物品
autodoc-add-step-grab-item-prompt = Название предмета
autodoc-add-step-grab-item-placeholder = сердце дворфа
# Chinese text translates approximately to "Take Organ"
autodoc-add-step-grab-organ = ВЗЯТЬ ОРГАН 拿管风琴
# Chinese text translates approximately to "Pick up body part"
autodoc-add-step-grab-part = ВЗЯТЬ ЧАСТЬ ТЕЛА 拾起身体部位
# Chinese text translates approximately to "Place item in storage space"
autodoc-add-step-store-item = УБРАТЬ ПРЕДМЕТ В ХРАНИЛИЩЕ 将物品放入存储空间
# Chinese text translates approximately to "Set Label"
autodoc-add-step-set-label = ЗАДАТЬ НАЗВАНИЕ 设置标签
autodoc-add-step-set-label-prompt = Название
# Chinese text translates approximately to "Wait"
autodoc-add-step-wait = ОЖИДАТЬ 等
autodoc-add-step-wait-prompt = Сколько секунд ждать

autodoc-body-part-Other = Другое
autodoc-body-part-Torso = Торс
autodoc-body-part-Chest = Грудь
autodoc-body-part-Groin = Пах
autodoc-body-part-Head = Голова
autodoc-body-part-Arm = Рука
autodoc-body-part-Hand = Кисть
autodoc-body-part-Leg = Нога
autodoc-body-part-Foot = Стопа
autodoc-body-part-Tail = Хвост

autodoc-body-symmetry-ignored = Любая
autodoc-body-symmetry-None = Нет
autodoc-body-symmetry-Left = Левая
autodoc-body-symmetry-Right = Правая

autodoc-submit = Подтвердить
