ui-options-hear-self = Слышать себя в голосовом чате
ui-options-voice-chat-volume = Громкость голосового чата
ui-options-function-voice-push-to-talk = Голосовая связь: нажмите, чтобы говорить (локально)
ui-options-function-voice-push-to-talk-radio = Голосовая связь: нажмите, чтобы говорить (радио)

ui-escape-voice-chat = Голосовой чат

cmd-voicechat-desc = Показывает руководство по голосовому чату со ссылкой и кодом
cmd-voicechat-help = Использование: voicechat
cmd-voicechat-unavailable = Голосовой чат на этом сервере отключён.

voice-link-connected = Микрофон подключён.
voice-link-disconnected = Микрофон ещё не подключён.
voice-link-computer-title = На этом компьютере
voice-link-computer-text = Открывает страницу голосового чата в браузере.
voice-link-phone-title = На телефоне
voice-link-phone-text = Перейдите по этому адресу и введите код:
voice-link-expiry = Оставьте страницу открытой во время игры. Код действует, только пока вы на сервере.
voice-link-loading = Получение ссылки...
voice-link-open = Открыть в браузере
voice-link-copy = Скопировать ссылку

cmd-voicemute-desc = Включает или отключает голосовой чат игрока.
cmd-voicemute-help = Использование: voicemute <имя пользователя>
cmd-voicemute-hint = <имя пользователя>
cmd-voicemute-muted = Голосовой чат игрока {$player} отключён.
cmd-voicemute-unmuted = Голосовой чат игрока {$player} включён.

comms-console-menu-voice-broadcast-button = Голосовое объявление
comms-console-menu-voice-broadcast-button-tooltip = Обратитесь ко всей станции по голосовой связи на короткое время.
comms-console-menu-voice-broadcast-stop = Завершить объявление ({$seconds} с)
comms-console-menu-voice-broadcast-busy = Идёт голосовое объявление
comms-console-menu-voice-broadcast-cooldown = Голосовое объявление ({$seconds} с)

voice-broadcast-denied = Доступ запрещён.
voice-broadcast-not-connected = Сначала откройте голосовой чат: Esc → Голосовой чат.
voice-broadcast-started = Вы вещаете на всю станцию в течение {$seconds} с.
voice-broadcast-ended = Голосовое объявление завершено.

voice-radio-button-off = Локально
voice-radio-button-tooltip = Радио голосового чата: выберите канал для передачи, каналы для прослушивания и громкость радио.

voice-verb-category = Голосовой чат
voice-verb-mute = Отключить звук
voice-verb-unmute = Включить звук
voice-verb-volume = Громкость {$percent}%

voice-speaker-unknown = Неизвестно
voice-route-radio = Радио
voice-route-telephone = Телефон
voice-route-holopad = Голопад
voice-route-camera = Камера
voice-route-broadcast = Трансляция
voice-speaker-self = Вы
voice-self-blocked = Не можете говорить

voice-radio-popup-talk = Передавать
voice-radio-popup-hear = Слушать
voice-radio-popup-volume = Громкость
voice-radio-popup-volume-value = {$percent}%

voice-loudness-shout = Крик
voice-loudness-whisper = Шёпот
voice-loudness-megaphone = Мегафон

admin-player-actions-window-voice-logs = Журнал голосовых записей
cmd-voicelogs-desc = Открывает просмотр журнала голосовых записей.
cmd-voicelogs-help = Использование: voicelogs [имя пользователя]
cmd-voicelogs-hint = [имя пользователя]
voice-logs-verb = Журнал голосовых записей
voice-logs-title = Журнал голосовых записей
voice-logs-round = Раунд
voice-logs-round-entry = Раунд {$id} · {$length}
voice-logs-round-current = Раунд {$id} (текущий) · {$length}
voice-logs-player = Игрок
voice-logs-add = Добавить
voice-logs-refresh = Обновить
voice-logs-play = Воспроизвести
voice-logs-pause = Пауза
voice-logs-fit = По размеру
voice-logs-loading = Загрузка…
voice-logs-empty = Выберите игрока и нажмите «Добавить», чтобы поместить его голосовую дорожку сюда.
voice-logs-mute = Отключить звук дорожки
voice-logs-solo = Оставить только эту дорожку
voice-logs-remove = Удалить дорожку
voice-logs-lobby = Лобби
voice-logs-blocked = {$name} (заблокирован)

voice-god-verb = Голос бога
voice-god-verb-stop = Остановить голос бога
voice-god-started = Теперь вы обращаетесь к {$target} голосом бога. Никто другой вас не слышит.
voice-god-started-offline = Теперь вы обращаетесь к {$target} голосом бога, но страница голосовой связи не открыта. Откройте её через Esc → Голосовой чат.
voice-god-hear-self = Вы тоже будете слышать себя как голос, с таким же свечением и освещением экрана.
voice-god-stopped = Вы больше не говорите голосом бога.
voice-god-name = Голос
voice-god-log-name = Голос бога для {$target}
voice-route-god = Божественный
voice-self-god = Голос бога
cmd-voiceofgod-desc = Говорить голосом бога с одним игроком, всеми поблизости, отделом или всей станцией. Запустите без аргументов, чтобы остановить.
cmd-voiceofgod-help = Использование: voiceofgod <имя пользователя> [hearSelf] | voiceofgod radius <клетки> [hearSelf] | voiceofgod department <id> [hearSelf] | voiceofgod station [hearSelf]
cmd-voiceofgod-hint = <имя пользователя> | radius | department | station
cmd-voiceofgod-radius-hint = <клетки>
cmd-voiceofgod-department-hint = <отдел>
cmd-voiceofgod-hear-self-hint = [hearSelf]
cmd-voiceofgod-bad-hear-self = hearSelf должен быть true или false.
cmd-voiceofgod-bad-radius = Укажите радиус в клетках от 1 до {$max}.
cmd-voiceofgod-bad-department = Такого отдела не существует.
voice-god-target-radius = все в радиусе {$radius} клеток от вас
voice-god-target-department = отдел {$department}
voice-god-target-station = вся станция
voice-god-cue = Голос звучит у вас в голове...

voice-mic-offline = Голосовой чат не открыт. Нажмите, чтобы открыть его.
voice-mic-ready = Микрофон включён. Нажмите, чтобы отключить.
voice-mic-live = Вы в эфире. Нажмите, чтобы отключить.
voice-mic-blocked = Ваш персонаж сейчас не может говорить.
voice-mic-muted = Микрофон выключен. Нажмите, чтобы включить.
voice-mic-deafened = Звук отключён. Нажмите, чтобы включить звук и микрофон.
voice-deafen-off = Отключить звук: заглушить голосовой чат и выключить микрофон.
voice-deafen-on = Звук отключён. Нажмите, чтобы включить.
voice-radio-popup-mute-all = Отключить все
voice-radio-popup-unmute-all = Включить все
