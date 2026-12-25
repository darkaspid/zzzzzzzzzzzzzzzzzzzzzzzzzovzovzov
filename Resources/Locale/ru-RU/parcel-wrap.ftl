parcel-wrap-verb-wrap = Завернуть
parcel-wrap-verb-unwrap = Развернуть

parcel-wrap-popup-parcel-destroyed = Упаковка с содержимым { THE($contents) } уничтожена!
parcel-wrap-popup-being-wrapped = {CAPITALIZE(THE($user))} пытается завернуть вас в упаковку!
parcel-wrap-popup-being-wrapped-self = Вы начинаете заворачивать себя.

# Shown when parcel wrap is examined in details range
parcel-wrap-examine-detail-uses = { $uses ->
    [one] Осталось [color={$markupUsesColor}]{$uses}[/color] использование
    [few] Осталось [color={$markupUsesColor}]{$uses}[/color] использования
    [many] Осталось [color={$markupUsesColor}]{$uses}[/color] использований
    *[other] Осталось [color={$markupUsesColor}]{$uses}[/color] использований
}.
