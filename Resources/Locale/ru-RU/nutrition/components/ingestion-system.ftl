### Сообщения взаимодействия

# Система

## Когда для еды нужен прибор, который необходимо держать в руке
ingestion-you-need-to-hold-utensil = Чтобы съесть это, нужно держать в руке {INDEFINITE($utensil)} {$utensil}!

ingestion-try-use-is-empty = {CAPITALIZE(THE($entity))} пуст!
ingestion-try-use-wrong-utensil = Нельзя {$verb} {THE($food)} с помощью {INDEFINITE($utensil)} {$utensil}.

ingestion-remove-mask = Сначала снимите {$entity}.

## Неудачная попытка проглотить
ingestion-you-cannot-ingest-any-more = Вы больше не можете {$verb}!
ingestion-other-cannot-ingest-any-more = {CAPITALIZE(SUBJECT($target))} больше не может {$verb}!

ingestion-cant-digest = Вы не можете переварить {THE($entity)}!
ingestion-cant-digest-other = {CAPITALIZE(SUBJECT($target))} не может переварить {THE($entity)}!

## Глаголы действий
ingestion-verb-food = Есть
ingestion-verb-drink = Пить

# Компонент съедобного
edible-nom = Ням. {$flavors}
edible-nom-other = Ням.
edible-slurp = Хлюп. {$flavors}
edible-slurp-other = Хлюп.
edible-swallow = Вы проглатываете { THE($food) }
edible-gulp = Глоть. {$flavors}
edible-gulp-other = Глоть.

edible-has-used-storage = Нельзя {$verb} { THE($food) }, пока внутри хранится предмет.

## Существительные
edible-noun-edible = съедобное
edible-noun-food = еду
edible-noun-drink = напиток
edible-noun-pill = таблетку

## Глаголы
edible-verb-edible = употребить
edible-verb-food = съесть
edible-verb-drink = выпить
edible-verb-pill = проглотить

## Принудительное кормление
edible-force-feed = {CAPITALIZE(THE($user))} пытается заставить вас {$verb} что-то!
edible-force-feed-success = {CAPITALIZE(THE($user))} заставил вас {$verb} что-то! {$flavors}
edible-force-feed-success-user = Вы успешно кормите {THE($target)}
