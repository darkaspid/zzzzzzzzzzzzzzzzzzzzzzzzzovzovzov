## COSMIC CULT ROUND, ANTAG & GAMEMODE TEXT

cosmiccult-announcement-sender = ???

cosmiccult-title = Космический культ
cosmiccult-description = Культисты скрываются среди экипажа.

roles-antag-cosmiccult-name = Культист космоса
roles-antag-cosmiccult-description = Приблизьте конец всего сущего с помощью обмана и саботажа, промывая мозги тем, кто вам противостоит.

cosmiccult-gamemode-title = Космический культ
cosmiccult-gamemode-description = Сканеры фиксируют аномальный рост Λ-CDM. Дополнительных данных нет.

cosmiccult-vote-steward-initiator = Неизвестный
cosmiccult-vote-steward-title = Руководство космическим культом
cosmiccult-vote-steward-briefing =
    Вы — наставник космического культа!
    Разместите Монумент в безопасном месте и организуйте культ ради общей победы.
    Вам запрещено указывать культистам, как использовать или тратить их энтропию.

cosmiccult-finale-autocall-briefing = Монумент завершён! Соберитесь, активируйте его и приготовьтесь к концу.
cosmiccult-finale-ready = Из Монумента вырывается ужасающий свет!
cosmiccult-finale-speedup = Призыв ускоряется! Энергия пронизывает окрестности...

cosmiccult-finale-degen = Вы чувствуете, как распадаетесь на части!
cosmiccult-finale-location = Сканеры фиксируют огромный всплеск Λ-CDM {$location}!
cosmiccult-finale-cancel-begin = Сила вашей воли начинает разрушать ритуал...
cosmiccult-finale-beckon-begin = Шёпот в глубине вашего сознания становится громче...
cosmiccult-finale-beckon-success = Вы призываете финальный занавес.

cosmiccult-monument-powerdown = Монумент зловеще затихает.


## ROUNDEND TEXT

cosmiccult-roundend-cultist-count = {$initialCount ->
    [1] Был {$initialCount} [color=#4cabb3]культист космоса[/color].
    [few] Было {$initialCount} [color=#4cabb3]культиста космоса[/color].
    *[other] Было {$initialCount} [color=#4cabb3]культистов космоса[/color].
}
cosmiccult-roundend-entropy-count = Культ поглотил {$count} энтропии.
cosmiccult-roundend-cultpop-count = Культисты составляли {$count}% экипажа.
cosmiccult-roundend-monument-stage = {$stage ->
    [1] Увы, Монумент, похоже, заброшен.
    [2] Монумент продвинулся, но завершить его не удалось.
    [3] Монумент завершён.
    *[other] [color=red]Что-то пошло ОЧЕНЬ не так.[/color]
}

cosmiccult-roundend-cultcomplete = [color=#4cabb3]Полная победа космического культа![/color]
cosmiccult-roundend-cultmajor = [color=#4cabb3]Крупная победа космического культа![/color]
cosmiccult-roundend-cultminor = [color=#4cabb3]Малая победа космического культа![/color]
cosmiccult-roundend-neutral = [color=yellow]Нейтральный исход![/color]
cosmiccult-roundend-crewminor = [color=green]Малая победа экипажа![/color]
cosmiccult-roundend-crewmajor = [color=green]Крупная победа экипажа![/color]
cosmiccult-roundend-crewcomplete = [color=green]Полная победа экипажа![/color]

cosmiccult-summary-cultcomplete = Культисты космоса приблизили конец!
cosmiccult-summary-cultmajor = Наставник культа незамеченным добрался до середины ритуала. Культ продолжит существовать.
cosmiccult-summary-cultminor = Несколько культистов незамеченными добрались до середины ритуала. Культ продолжит существовать.
cosmiccult-summary-neutral = Ни один культист не добрался до середины ритуала, но некоторые остались на станции. Борьба продолжается.
cosmiccult-summary-crewminor = Монумент не достиг полной мощности.
cosmiccult-summary-crewmajor = Все культисты космоса устранены.
cosmiccult-summary-crewcomplete = Все культисты космоса расколдованы!

cosmiccult-elimination-shuttle-call = По данным наших дальних сканеров, аномалия Λ-CDM утихла. Благодарим за бдительность. На станцию автоматически вызван аварийный шаттл для обеззараживания и разбора происшествия. Время прибытия: {$time} {$units}.
cosmiccult-elimination-announcement = По данным наших дальних сканеров, аномалия Λ-CDM утихла. Благодарим за бдительность. Аварийный шаттл уже направляется к станции. Возвращайтесь в ЦентКом для обеззараживания и разбора происшествия.


## BRIEFINGS

cosmiccult-role-roundstart-fluff =
    Когда вы готовитесь к очередной смене на очередной станции NanoTrasen, ваш разум внезапно захлёстывает непостижимое знание!
    Несравненное откровение. Конец циклическим сизифовым страданиям.
    Мягкий занавес.

    Всё, что нужно, — приблизить его.

cosmiccult-role-short-briefing =
    Вы — культист космоса!
    Ваши цели указаны в меню персонажа.
    Подробнее о роли читайте в руководстве.

cosmiccult-role-conversion-fluff =
    Когда призыв завершается, ваш разум внезапно захлёстывает непостижимое знание!
    Несравненное откровение. Конец циклическим сизифовым страданиям.
    Мягкий занавес.

    Всё, что нужно, — приблизить его.

cosmiccult-role-deconverted-fluff =
    Ваш разум охватывает великая пустота. Утешительная, но незнакомая...
    Все мысли и воспоминания о времени в культе начинают тускнеть и расплываться.

cosmiccult-role-deconverted-briefing =
    Вы расколдованы!
    Вы больше не культист космоса.

cosmiccult-monument-stage1-briefing =
    Монумент призван.
    Он находится {$location}!

cosmiccult-monument-stage2-briefing =
    Монумент набирает силу!
    Через {$time} сек. его влияние затронет реальное пространство.

cosmiccult-monument-stage3-briefing =
    Монумент набирает силу!
    Через {$time} сек. его влияние начнёт проникать в реальное пространство.


## MALIGN RIFTS

cosmiccult-rift-inuse = Сейчас это сделать нельзя.
cosmiccult-rift-invaliduser = У вас нет нужных средств, чтобы справиться с этим.
cosmiccult-rift-chaplainoops = Возьмите в руки священное писание.
cosmiccult-rift-alreadyempowered = Вы уже усилены; энергия разлома пропадёт впустую.
cosmiccult-rift-wasempowered = Ваше тело не выдержит повторного усиления...
cosmiccult-rift-beginabsorb = Разлом начинает сливаться с вами...
cosmiccult-rift-beginpurge = Ваше освящение начинает изгонять зловещий разлом...

cosmiccult-rift-absorb = {$NAME} поглощает разлом, и зловещий свет наполняет его тело силой!
cosmiccult-rift-purge = {$NAME} изгоняет зловещий разлом из реальности!


## CHANTRY

cosmiccult-chantry-location = В районе {$location} зафиксирован опасный всплеск Λ-CDM! Немедленно перехватите источник.
cosmiccult-chantry-powerup = Пустотная часовня вспыхивает!

## UI / BASE POPUP

cosmiccult-ui-deconverted-title = Расколдованы
cosmiccult-ui-converted-title = Обращены
cosmiccult-ui-roundstart-title = Неизвестный

cosmiccult-ui-converted-text-1 =
    Вас обратили в культиста космоса.
cosmiccult-ui-converted-text-2 =
    Помогайте культу достигать своих целей и сохраняйте его тайну.
    Сотрудничайте с другими культистами.

cosmiccult-ui-roundstart-text-1 =
    Вы — культист космоса!
cosmiccult-ui-roundstart-text-2 =
    Помогайте культу достигать своих целей и сохраняйте его тайну.
    Следуйте указаниям наставника культа.

cosmiccult-ui-deconverted-text-1 =
    Вы больше не культист космоса.
cosmiccult-ui-deconverted-text-2 =
    Вы утратили все воспоминания о космическом культе.
    Если вас обратят снова, воспоминания вернутся.

cosmiccult-ui-popup-confirm = Подтвердить


## OBJECTIVES / CHARACTERMENU

objective-issuer-cosmiccult = [bold][color=#cae8e8]Неизвестный[/color][/bold]

objective-cosmiccult-charactermenu = Вы должны приблизить конец всего сущего. Выполняйте задания, чтобы продвигать культ.
objective-cosmiccult-steward-charactermenu = Направляйте культ к концу всего сущего. Руководите его продвижением и следите за ним.

objective-condition-conversion-title = ОБРАТИТЬ ЭКИПАЖ
objective-condition-conversion-desc = Совместными усилиями обратите в культ не менее {$count} членов экипажа.
objective-condition-entropy-title = ПОГЛОТИТЬ ЭНТРОПИЮ
objective-condition-entropy-desc = Совместными усилиями поглотите у экипажа не менее {$count} энтропии.
objective-condition-culttier-title = УСИЛИТЬ МОНУМЕНТ
objective-condition-culttier-desc = Доведите Монумент до полной мощности.
objective-condition-victory-title = ПРИБЛИЗИТЬ КОНЕЦ
objective-condition-victory-desc = Призовите Неизвестного и возвестите о финальном занавесе.


## CHAT ANNOUNCEMENTS

cosmiccult-radio-tier1-progress = Монумент призван на станцию...

cosmiccult-announce-tier3-progress = Вас неприятно покалывает странное онемение.
cosmiccult-announce-tier3-warning = Сканеры фиксируют аномальный рост Λ-CDM! Сообщайте о любых неестественных явлениях службе безопасности или эпистемикам.

cosmiccult-announce-pre-finale-progress = По скрипящей конструкции станции пробегают дуги ноосферной энергии. Конец близок.
cosmiccult-announce-pre-finale-warning = Зафиксирован критический рост Λ-CDM! Мы следим за ситуацией. Ожидайте дальнейших указаний.

cosmiccult-announce-finale-warning = Внимание, экипаж станции! Аномалия Λ-CDM достигла сверхкритического уровня, приборы выходят из строя; переход ноосферы в реальность НЕИЗБЕЖЕН. Если вы ещё не приступили к противодействию, немедленно выдвигайтесь и вмешайтесь. Повторяем: вмешайтесь немедленно или погибнете.

cosmiccult-announce-victory-summon = ПРИЗВАНА ЧАСТЬ КОСМИЧЕСКОЙ СИЛЫ.


## MISC

cosmiccult-spire-entropy = С поверхности шпиля конденсируется частица энтропии.
cosmiccult-entropy-inserted = Вы вливаете {$count} энтропии в Монумент.
cosmiccult-entropy-unavailable = Сейчас это сделать нельзя.
cosmiccult-astral-ascendant = {$name}, Вознесённый
cosmiccult-gear-pickup-rejection = {$ITEM} сопротивляется прикосновению {CAPITALIZE(THE($TARGET))}!
cosmiccult-astral-minion = {$name}, Зловещий
cosmiccult-gear-pickup = Пока вы держите {$ITEM}, вы чувствуете, как распадаетесь на части!

cosmiccult-silicon-subverted-briefing =
    По вашим схемам струится зловещий свет.
    Космический культ переписал ваши законы!

cosmiccult-silicon-chantry-briefing =
    Вас заточили в Пустотной часовне!
    Экипаж может освободить вас, повредив часовню оружием.
    Если ритуал часовни завершится, вы превратитесь в Энтропийного колосса на стороне культа.
    До завершения ритуала: {$minutesandseconds}.

cosmiccult-silicon-colossus-briefing =
    Вы превратились в Энтропийного колосса!
    Сокрушите всех, кто противостоит вам, став возвышающимся оплотом зловещей силы.

# Goobstation

cult-alert-recall-shuttle = На станции обнаружены высокие концентрации Λ-CDM неизвестного происхождения. До разрешения эвакуации необходимо изгнать или сдержать все аномальные сущности.

cosmiccult-vote-lone-steward-title = Одинокий культист
cosmiccult-vote-lone-steward-briefing =
    Вы совершенно одиноки. Но ваш долг ещё не исполнен.
        Разместите Монумент в безопасном месте и завершите начатое культом.
