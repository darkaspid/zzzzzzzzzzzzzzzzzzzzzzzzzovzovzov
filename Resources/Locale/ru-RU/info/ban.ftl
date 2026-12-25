# SPDX-FileCopyrightText: 2023 Chief-Engineer <119664036+Chief-Engineer@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 DrSmugleaf <DrSmugleaf@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 Leon Friedrich <60421075+ElectroJr@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 Pieter-Jan Briers <pieterjan.briers+git@gmail.com>
# SPDX-FileCopyrightText: 2023 Riggle <27156122+RigglePrime@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 Vasilis <vasilis@pikachu.systems>
# SPDX-FileCopyrightText: 2024 Julian Giebel <juliangiebel@live.de>
# SPDX-FileCopyrightText: 2024 metalgearsloth <31366439+metalgearsloth@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

# Бан
cmd-ban-desc = Заблокировать игрока
cmd-ban-help = Использование: ban <имя или ID пользователя> <причина> [длительность в минутах; не указывать или 0 для бессрочного бана]
cmd-ban-player = Игрок с таким именем не найден.
cmd-ban-invalid-minutes = {$minutes} — недопустимое количество минут!
cmd-ban-invalid-severity = {$severity} — недопустимый уровень!
cmd-ban-invalid-arguments = Неверное количество аргументов
cmd-ban-hint = <имя/ID пользователя>
cmd-ban-hint-reason = <причина>
cmd-ban-hint-duration = [длительность]
cmd-ban-hint-severity = [уровень]

cmd-ban-hint-duration-1 = Бессрочно
cmd-ban-hint-duration-2 = 1 день
cmd-ban-hint-duration-3 = 3 дня
cmd-ban-hint-duration-4 = 1 неделя
cmd-ban-hint-duration-5 = 2 недели
cmd-ban-hint-duration-6 = 1 месяц

# Панель банов
cmd-banpanel-desc = Открыть панель банов
cmd-banpanel-help = Использование: banpanel [имя или GUID пользователя]
cmd-banpanel-server = Эту команду нельзя использовать в консоли сервера
cmd-banpanel-player-err = Указанный игрок не найден

# Список банов
cmd-banlist-desc = Показать активные баны пользователя.
cmd-banlist-help = Использование: banlist <имя или ID пользователя>
cmd-banlist-empty = Активные баны для {$user} не найдены
cmd-banlist-hint = <имя/ID пользователя>

cmd-ban_exemption_update-desc = Назначить игроку исключение из типа бана.
cmd-ban_exemption_update-help = Использование: ban_exemption_update <игрок> <флаг> [<флаг> [...]]
    Укажите несколько флагов, чтобы назначить игроку несколько исключений из банов.
    Чтобы снять все исключения, запустите команду и укажите единственный флаг «None».

cmd-ban_exemption_update-nargs = Необходимо указать не менее 2 аргументов
cmd-ban_exemption_update-locate = Не удалось найти игрока «{$player}».
cmd-ban_exemption_update-invalid-flag = Недопустимый флаг «{$flag}».
cmd-ban_exemption_update-success = Флаги исключений из банов для «{$player}» ({$uid}) обновлены.
cmd-ban_exemption_update-arg-player = <игрок>
cmd-ban_exemption_update-arg-flag = <флаг>

cmd-ban_exemption_get-desc = Показать исключения из банов для указанного игрока.
cmd-ban_exemption_get-help = Использование: ban_exemption_get <игрок>

cmd-ban_exemption_get-nargs = Необходимо указать ровно 1 аргумент
cmd-ban_exemption_get-none = У пользователя нет исключений из банов.
cmd-ban_exemption_get-show = На пользователя не распространяются следующие флаги бана: {$flags}.
cmd-ban_exemption_get-arg-player = <игрок>

# Панель банов
ban-panel-title = Панель блокировки
ban-panel-player = Игрок
ban-panel-ip = IP
ban-panel-hwid = HWID
ban-panel-reason = Причина
ban-panel-last-conn = Использовать IP и HWID последнего подключения?
ban-panel-submit = Заблокировать
ban-panel-confirm = Вы уверены?
ban-panel-tabs-basic = Основная информация
ban-panel-tabs-reason = Причина
ban-panel-tabs-players = Список игроков
ban-panel-tabs-role = Информация о бане роли
ban-panel-no-data = Для блокировки укажите пользователя, IP или HWID
ban-panel-invalid-ip = Не удалось разобрать IP-адрес. Попробуйте ещё раз
ban-panel-select = Выберите тип
ban-panel-server = Бан на сервере
ban-panel-role = Бан роли
ban-panel-minutes = Минуты
ban-panel-hours = Часы
ban-panel-days = Дни
ban-panel-weeks = Недели
ban-panel-months = Месяцы
ban-panel-years = Годы
ban-panel-permanent = Бессрочно
ban-panel-ip-hwid-tooltip = Оставьте поле пустым и отметьте флажок ниже, чтобы использовать данные последнего подключения
ban-panel-severity = Уровень:
ban-panel-erase = Удалить сообщения чата и игрока из раунда
ban-panel-expiry-error = ошибка

# Текст банов
server-ban-string = {$admin} выдал серверный бан уровня {$severity} до {$expires} для [{$name}, {$ip}, {$hwid}]. Причина: {$reason}
server-ban-string-no-pii = {$admin} выдал серверный бан уровня {$severity} до {$expires} для {$name}. Причина: {$reason}
server-ban-string-never = бессрочно

# Исключение из игры после бана
ban-kick-reason = Вы заблокированы
