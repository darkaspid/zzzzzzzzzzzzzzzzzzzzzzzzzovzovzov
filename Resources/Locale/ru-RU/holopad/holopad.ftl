# SPDX-FileCopyrightText: 2024 ScarKy0 <106310278+ScarKy0@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 Southbridge <7013162+southbridge-fur@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 chromiumboy <50505512+chromiumboy@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

# Заголовки окон
holopad-window-title = {CAPITALIZE($title)}
holopad-window-subtitle = [color=white][bold]Система голографической связи[/bold][/color]
holopad-window-options = [color=darkgray][font size=10][italic]Выберите пункт из списка ниже[/italic][/font][/color]

# Состояние звонка
holopad-window-no-calls-in-progress = Нет активных голографических вызовов
holopad-window-incoming-call = Входящий голографический вызов от:
holopad-window-relay-label = Место вызова:
holopad-window-outgoing-call = Попытка установить соединение...
holopad-window-call-in-progress = Идёт голографический вызов
holopad-window-call-ending = Отключение...
holopad-window-call-rejected = Не удалось установить соединение
holopad-window-ai-request = Вас вызывает:
holopad-window-emergency-broadcast-in-progress = [color=#cf2f2f][bold]Идёт экстренное оповещение[/bold][/color]
holopad-window-controls-locked-out = Управление устройством заблокировано для:
holopad-window-controls-unlock-countdown = Автоматическая разблокировка через: {$countdown}

# Кнопки
holopad-window-answer-call = Ответить
holopad-window-end-call = Завершить вызов
holopad-window-request-station-ai = Вызвать ИИ станции
holopad-window-activate-projector = Включить проектор
holopad-window-emergency-broadcast = Экстренное оповещение
holopad-window-emergency-broadcast-with-countdown = Экстренное оповещение ({$countdown})
holopad-window-access-denied = Доступ запрещён

# Список контактов
holopad-window-select-contact-from-list = Выберите контакт для голографического вызова
holopad-window-fetching-contacts-list = Сейчас нет доступных голопадов
holopad-window-contact-label = {CAPITALIZE($label)}
holopad-window-filter-line-placeholder = Поиск контакта

# Оформление
holopad-window-flavor-left = ⚠ Не входите, пока проектор активен
holopad-window-flavor-right = v3.0.9

# Голограммы
holopad-hologram-name = голограмма {THE($name)}

# Действия голопада
holopad-activate-projector-verb = Включить проектор голопада
holopad-ai-is-unable-to-reach-holopad = Вы не можете подключиться к источнику вызова: он слишком далеко от вашего ядра.
holopad-ai-is-unable-to-activate-projector = Вы не можете включить проектор голопада: он слишком далеко от вашего ядра.

# Прототипы карты
# Общие помещения
holopad-general-tools = Общее — инструменты
holopad-general-cryosleep = Общее — криосон
holopad-general-theater = Общее — театр
holopad-general-disposals = Общее — утилизация
holopad-general-eva = Общее — хранилище ВКД
holopad-general-lounge = Общее — лаунж
holopad-general-arcade = Общее — аркада
holopad-general-evac = Общее — эвакуация
holopad-general-arrivals = Общее — прибытие

# Командование
holopad-command-bridge = Командование — мостик
holopad-command-vault = Командование — хранилище
holopad-command-bridge-hallway = Командование — коридор мостика
holopad-command-meeting-room = Командование — переговорная
holopad-command-lounge = Командование — лаунж
holopad-command-captain = Командование — капитан
holopad-command-hop = Командование — ГП
holopad-command-cmo = Командование — ГВ
holopad-command-qm = Командование — КМ
holopad-command-ce = Командование — СИ
holopad-command-rd = Командование — НР
holopad-command-hos = Командование — ГСБ

# Наука
holopad-science-anomaly = Наука — аномалии
holopad-science-artifact = Наука — артефакты
holopad-science-artifact-north = Наука — северная зона артефактов
holopad-science-artifact-south = Наука — южная зона артефактов
holopad-science-robotics = Наука — робототехника
holopad-science-rnd = Наука — исследования и разработки
holopad-science-front = Наука — приёмная
holopad-science-breakroom = Наука — комната отдыха

# Медицина
holopad-medical-medbay = Медицина — медблок
holopad-medical-chemistry = Медицина — химическая лаборатория
holopad-medical-cryopods = Медицина — криокапсулы
holopad-medical-morgue = Медицина — морг
holopad-medical-surgery = Медицина — хирургия
holopad-medical-paramedic = Медицина — парамедики
holopad-medical-virology = Медицина — вирусология
holopad-medical-front = Медицина — приёмная
holopad-medical-breakroom = Медицина — комната отдыха
holopad-medical-clinic = Медицина — клиника

# Снабжение
holopad-cargo-front = Снабжение — приёмная
holopad-cargo-bay = Снабжение — грузовой отсек
holopad-cargo-salvage-bay = Снабжение — утилизационный отсек
holopad-cargo-breakroom  = Снабжение — комната отдыха
holopad-cargo-ats = Снабжение — АТС
holopad-cargo-shuttle = Снабжение — шаттл
holopad-cargo-mailroom = Снабжение — почта

# Инженерный отдел
holopad-engineering-atmos-front = Атмосфера — приёмная
holopad-engineering-atmos-main = Атмосфера — основное помещение
holopad-engineering-atmos-teg = Атмосфера — ТЭГ
holopad-engineering-storage = Инженерный отдел — склад
holopad-engineering-breakroom = Инженерный отдел — комната отдыха
holopad-engineering-front = Инженерный отдел — приёмная
holopad-engineering-telecoms = Инженерный отдел — телекоммуникации
holopad-engineering-tech-vault = Инженерный отдел — хранилище технологий
holopad-engineering-ame = Инженерный отдел — АМЕ
holopad-engineering-power = Инженерный отдел — энергоснабжение
holopad-engineering-main = Инженерный отдел — основное помещение

# Служба безопасности
holopad-security-front = Служба безопасности — приёмная
holopad-security-brig = Служба безопасности — бриг
holopad-security-warden = Служба безопасности — смотритель
holopad-security-interrogation = Служба безопасности — допросная
holopad-security-breakroom = Служба безопасности — комната отдыха
holopad-security-detective = Служба безопасности — детектив
holopad-security-perma = Служба безопасности — пермабриг
holopad-security-courtroom = Служба безопасности — зал суда
holopad-security-lawyer = Служба безопасности — адвокат
holopad-security-armory = Служба безопасности — оружейная
holopad-security-locker-room = Служба безопасности — раздевалка
holopad-security-brig-med = Служба безопасности — медблок брига
holopad-security-evac-checkpoint = Служба безопасности — КПП эвакуации
holopad-security-arrivals-checkpoint = Служба безопасности — КПП прибытия

# Сервисный отдел
holopad-service-janitor = Сервисный отдел — уборщик
holopad-service-bar = Сервисный отдел — бар
holopad-service-kitchen = Сервисный отдел — кухня
holopad-service-botany = Сервисный отдел — ботаника
holopad-service-chapel = Сервисный отдел — часовня
holopad-service-library = Сервисный отдел — библиотека
holopad-service-newsroom = Сервисный отдел — редакция
holopad-service-zookeeper = Сервисный отдел — смотритель зоопарка
holopad-service-boxer = Сервисный отдел — боксёр
holopad-service-clown = Сервисный отдел — клоун
holopad-service-musician = Сервисный отдел — музыкант
holopad-service-mime = Сервисный отдел — мим
holopad-service-clown-mime = Сервисный отдел — клоун/мим
holopad-service-gameroom = Сервисный отдел — игровая

# ИИ
holopad-ai-core = ИИ — ядро
holopad-ai-main = ИИ — основное помещение
holopad-ai-upload = ИИ — загрузка
holopad-ai-backup-power = ИИ — резервное питание
holopad-ai-entrance = ИИ — вход
holopad-ai-chute = ИИ — мусоропровод

# Дальняя связь
holopad-station-bridge = Станция — мостик
holopad-station-cargo-bay = Станция — грузовой отсек

# ЦентКом
holopad-centcomm-evac = ЦентКом — эвакуационный шаттл
