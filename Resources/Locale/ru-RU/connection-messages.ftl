# SPDX-FileCopyrightText: 2022 Dylan Corrales <DeathCamel58@gmail.com>
# SPDX-FileCopyrightText: 2022 Moony <moonheart08@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 Morb <14136326+Morb0@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 Nemanja <98561806+EmoGarbage404@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 Visne <39844191+Visne@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 metalgearsloth <31366439+metalgearsloth@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 mirrorcult <lunarautomaton6@gmail.com>
# SPDX-FileCopyrightText: 2023 DrSmugleaf <DrSmugleaf@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 Kara <lunarautomaton6@gmail.com>
# SPDX-FileCopyrightText: 2023 Pieter-Jan Briers <pieterjan.briers+git@gmail.com>
# SPDX-FileCopyrightText: 2024 Aidenkrz <aiden@djkraz.com>
# SPDX-FileCopyrightText: 2024 Chief-Engineer <119664036+Chief-Engineer@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 Hannah Giovanna Dawson <karakkaraz@gmail.com>
# SPDX-FileCopyrightText: 2024 Piras314 <p1r4s@proton.me>
# SPDX-FileCopyrightText: 2024 Simon <63975668+Simyon264@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 Vasilis <vasilis@pikachu.systems>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
# SPDX-FileCopyrightText: 2025 Myra <vasilis@pikachu.systems>
# SPDX-FileCopyrightText: 2025 PJB3005 <pieterjan.briers+git@gmail.com>
# SPDX-FileCopyrightText: 2025 nikthechampiongr <32041239+nikthechampiongr@users.noreply.github.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

cmd-whitelistadd-desc = Добавляет игрока с указанным именем в белый список сервера.
cmd-whitelistadd-help = Использование: whitelistadd <имя игрока или ID пользователя>
cmd-whitelistadd-existing = {$username} уже в белом списке!
cmd-whitelistadd-added = {$username} добавлен в белый список
cmd-whitelistadd-not-found = Не удалось найти '{$username}'
cmd-whitelistadd-arg-player = [игрок]

cmd-whitelistremove-desc = Удаляет игрока с указанным именем из белого списка сервера.
cmd-whitelistremove-help = Использование: whitelistremove <имя игрока или ID пользователя>
cmd-whitelistremove-existing = {$username} нет в белом списке!
cmd-whitelistremove-removed = {$username} удалён из белого списка
cmd-whitelistremove-not-found = Не удалось найти '{$username}'
cmd-whitelistremove-arg-player = [игрок]

cmd-kicknonwhitelisted-desc = Выгоняет с сервера всех игроков, не включённых в белый список.
cmd-kicknonwhitelisted-help = Использование: kicknonwhitelisted

ban-banned-permanent = Эта блокировка будет снята только после подачи апелляции.
ban-banned-permanent-appeal = Эта блокировка будет снята только после подачи апелляции. Подать апелляцию можно здесь: {$link}
ban-expires = Блокировка выдана на {$duration} мин. и истечёт в {$time} UTC.
ban-banned-1 = Вам или другому пользователю этого компьютера либо подключения запрещено играть на этом сервере.
ban-banned-2 = Вас заблокировал: "{$adminName}"
ban-banned-3 = Причина блокировки: "{$reason}"
ban-banned-4 = Попытки обойти блокировку, например создание новой учётной записи, будут зарегистрированы.

soft-player-cap-full = Сервер заполнен!
panic-bunker-account-denied = На сервере включён режим «Паническое убежище», обычно используемый для защиты от рейдов. Новые подключения с учётных записей, не соответствующих определённым требованиям, временно запрещены. Попробуйте позже.
panic-bunker-account-denied-reason = На сервере включён режим «Паническое убежище», обычно используемый для защиты от рейдов. Новые подключения с учётных записей, не соответствующих определённым требованиям, временно запрещены. Попробуйте позже. Причина: "{$reason}"
panic-bunker-account-reason-account = Ваша учётная запись Space Station 14 слишком новая. Ей должно быть не менее {$minutes} мин.
panic-bunker-account-reason-overall = Общее время вашей игры на сервере должно превышать {$minutes} $minutes

whitelist-playtime = У вас недостаточно игрового времени, чтобы присоединиться к серверу. Для входа нужно не менее {$minutes} мин. игры.
whitelist-player-count = Сервер временно не принимает игроков. Попробуйте позже.
whitelist-notes = У вас слишком много заметок администрации, чтобы присоединиться к серверу. Просмотреть их можно командой /adminremarks в чате.
whitelist-manual = Вас нет в белом списке этого сервера.
whitelist-blacklisted = Вы внесены в чёрный список этого сервера.
whitelist-always-deny = Вам запрещено присоединяться к серверу.
whitelist-fail-prefix = Нет в белом списке: {$msg}

cmd-blacklistadd-desc = Добавляет игрока с указанным именем в чёрный список сервера.
cmd-blacklistadd-help = Использование: blacklistadd <имя игрока>
cmd-blacklistadd-existing = {$username} уже в чёрном списке!
cmd-blacklistadd-added = {$username} добавлен в чёрный список
cmd-blacklistadd-not-found = Не удалось найти '{$username}'
cmd-blacklistadd-arg-player = [игрок]

cmd-blacklistremove-desc = Удаляет игрока с указанным именем из чёрного списка сервера.
cmd-blacklistremove-help = Использование: blacklistremove <имя игрока>
cmd-blacklistremove-existing = {$username} нет в чёрном списке!
cmd-blacklistremove-removed = {$username} удалён из чёрного списка
cmd-blacklistremove-not-found = Не удалось найти '{$username}'
cmd-blacklistremove-arg-player = [игрок]

baby-jail-account-denied = Это сервер для новичков, предназначенный для новых игроков и тех, кто хочет им помочь. Подключение с учётных записей, которые слишком старые или не включены в белый список, запрещено. Попробуйте другие серверы и узнайте, что ещё может предложить Space Station 14. Удачи!
baby-jail-account-denied-reason = Это сервер для новичков, предназначенный для новых игроков и тех, кто хочет им помочь. Подключение с учётных записей, которые слишком старые или не включены в белый список, запрещено. Попробуйте другие серверы и узнайте, что ещё может предложить Space Station 14. Удачи! Причина: "{$reason}"
baby-jail-account-reason-account = Ваша учётная запись Space Station 14 слишком старая. Ей должно быть не более {$minutes} мин.
baby-jail-account-reason-overall = Общее время вашей игры на сервере должно быть менее {$minutes} $minutes

generic-misconfigured = Сервер настроен неправильно и не принимает игроков. Свяжитесь с владельцем сервера и попробуйте позже.

ipintel-server-ratelimited = На сервере используется система проверки с внешним сервисом, но достигнут лимит проверок этого сервиса. Свяжитесь с администрацией сервера для помощи или попробуйте позже.
ipintel-unknown = На сервере используется система проверки с внешним сервисом, но при проверке вашего подключения произошла ошибка. Свяжитесь с администрацией сервера для помощи или попробуйте позже.
ipintel-suspicious = Похоже, вы подключаетесь через дата-центр, прокси, VPN или другое подозрительное соединение. По соображениям безопасности такие подключения не допускаются. Если у вас включён VPN или подобный сервис, отключите его и попробуйте подключиться снова. Если вы считаете, что это ошибка, или вам необходимо использовать эти сервисы для игры, обратитесь к администрации сервера.

hwid-required = Ваш клиент отказался отправлять аппаратный идентификатор. Обратитесь к администрации за помощью.
