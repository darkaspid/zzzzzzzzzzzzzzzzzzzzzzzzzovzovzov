command-list-langs-desc = Показать языки, на которых ваше существо сейчас может говорить.
command-list-langs-help = Использование: {$command}

command-saylang-desc = Отправить сообщение на определённом языке. Чтобы выбрать язык, укажите его название или номер в списке.
command-saylang-help = Использование: {$command} <идентификатор языка> <сообщение>. Пример: {$command} TauCetiBasic "Привет, мир!". Пример: {$command} 1 "Привет, мир!"

command-language-select-desc = Выбрать язык, на котором говорит ваше существо. Укажите название языка или его номер в списке.
command-language-select-help = Использование: {$command} <идентификатор языка>. Пример: {$command} 1. Пример: {$command} TauCetiBasic

command-language-spoken = Языки общения:
command-language-understood = Понимаемые языки:
command-language-current-entry = {$id}. {$language} — {$name} (текущий)
command-language-entry = {$id}. {$language} — {$name}

command-language-invalid-number = Номер языка должен быть от 0 до {$total}. Также можно указать название языка.
command-language-invalid-language = Языка {$id} не существует или вы не можете на нём говорить.

# Toolshed

command-description-language-add = Добавить новый язык указанному существу. Два последних аргумента определяют, сможет ли оно говорить на языке и понимать его. Пример: 'self language:add "Canilunzt" true true'
command-description-language-rm = Удалить язык у указанного существа. Работает так же, как language:add. Пример: 'self language:rm "TauCetiBasic" true true'.
command-description-language-lsspoken = Показать все языки, на которых может говорить существо. Пример: 'self language:lsspoken'
command-description-language-lsunderstood = Показать все языки, которые понимает существо. Пример: 'self language:lssunderstood'

command-description-translator-addlang = Добавить новый язык перевода указанному транслятору. Подробнее см. language:add.
command-description-translator-rmlang = Удалить язык перевода у указанного транслятора. Подробнее см. language:rm.
command-description-translator-addrequired = Добавить обязательный язык указанному транслятору. Пример: 'ent 1234 translator:addrequired "TauCetiBasic"'
command-description-translator-rmrequired = Удалить обязательный язык у указанного транслятора. Пример: 'ent 1234 translator:rmrequired "TauCetiBasic"'
command-description-translator-lsspoken = Показать все языки общения указанного транслятора. Пример: 'ent 1234 translator:lsspoken'
command-description-translator-lsunderstood = Показать все языки, понимаемые указанным транслятором. Пример: 'ent 1234 translator:lssunderstood'
command-description-translator-lsrequired = Показать все обязательные языки указанного транслятора. Пример: 'ent 1234 translator:lsrequired'

command-language-error-this-will-not-work = Это не сработает.
command-language-error-not-a-translator = Существо {$entity} не является транслятором.
