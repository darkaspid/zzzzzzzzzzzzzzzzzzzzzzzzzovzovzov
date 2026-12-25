# UI
admin-notes-title = Заметки об игроке {$player}
admin-notes-new-note = Новая заметка
admin-notes-show-more = Показать ещё
admin-notes-for = Заметка для: {$player}
admin-notes-id = ID: {$id}
admin-notes-type = Тип: {$type}
admin-notes-severity = Важность: {$severity}
admin-notes-secret = Скрытая
admin-notes-notsecret = Не скрытая
admin-notes-expires = Истекает: {$expires}
admin-notes-expires-never = Не истекает
admin-notes-edited-never = Никогда
admin-notes-round-id = ID раунда: {$id}
admin-notes-round-id-unknown = ID раунда: неизвестен
admin-notes-created-by = Создал: {$author}
admin-notes-created-at = Дата создания: {$date}
admin-notes-last-edited-by = Последний раз изменил: {$author}
admin-notes-last-edited-at = Дата последнего изменения: {$date}
admin-notes-edit = Изменить
admin-notes-delete = Удалить
admin-notes-hide = Скрыть
admin-notes-delete-confirm = Подтвердить удаление
admin-notes-edited = Последнее изменение: {$author}, {$date}
admin-notes-unbanned = Бан снял {$admin}, {$date}
admin-notes-message-desc = [color=white]С момента вашей последней игры на этом сервере вы получили административных сообщений: { $count ->
    [one] одно административное сообщение
    [few] {$count} административных сообщения
    [many] {$count} административных сообщений
    *[other] {$count} административных сообщений
}.[/color]
admin-notes-message-admin = От [bold]{ $admin }[/bold], написано { TOSTRING($date, "f") }:
admin-notes-message-wait = Кнопка принятия станет активна через {$time} сек.
admin-notes-message-accept = Отклонить навсегда
admin-notes-message-dismiss = Отклонить пока
admin-notes-message-seen = Просмотрено
admin-notes-banned-from = Заблокирован на
admin-notes-the-server = сервере
admin-notes-permanently = навсегда
admin-notes-days = {$days} дн.
admin-notes-hours = {$hours} ч.
admin-notes-minutes = {$minutes} мин.

# Интерфейс редактора заметок
admin-note-editor-title-new = Создание заметки об игроке {$player}
admin-note-editor-title-existing = Изменение заметки {$id} об игроке {$player}, автор: {$author}
admin-note-editor-pop-out = Открепить
admin-note-editor-secret = Скрытая?
admin-note-editor-secret-tooltip = Если включено, игрок не увидит эту заметку
admin-note-editor-type-note = Заметка
admin-note-editor-type-message = Сообщение
admin-note-editor-type-watchlist = Список наблюдения
admin-note-editor-type-server-ban = Бан на сервере
admin-note-editor-type-role-ban = Бан роли
admin-note-editor-severity-select = Выбрать
admin-note-editor-severity-none = Нет
admin-note-editor-severity-low = Низкая
admin-note-editor-severity-medium = Средняя
admin-note-editor-severity-high = Высокая
admin-note-editor-expiry-checkbox = Навсегда?
admin-note-editor-expiry-checkbox-tooltip = Установите срок действия
admin-note-editor-expiry-label = Истекает:
admin-note-editor-expiry-label-params = Истекает: {$date} (через {$expiresIn})
admin-note-editor-expiry-label-expired = Истекла
admin-note-editor-expiry-placeholder = Введите дату истечения (yyyy-MM-dd HH:mm:ss)
admin-note-editor-submit = Отправить
admin-note-editor-submit-confirm = Вы уверены?

# Контекстная команда
admin-notes-verb-text = Открыть заметки администрации

# Список наблюдения и сообщения при входе
admin-notes-watchlist = Список наблюдения для {$player}: {$message}
admin-notes-new-message = Вы получили сообщение от администратора {$admin}: {$message}
admin-notes-fallback-admin-name = [Система]

# Замечания администрации
admin-remarks-command-description = Открывает страницу замечаний администрации.
admin-remarks-command-error = Замечания администрации отключены.
admin-remarks-title = Замечания администрации

# Разное
system-user = [Система]
