# SPDX-FileCopyrightText: 2021 mirrorcult <lunarautomaton6@gmail.com>
# SPDX-FileCopyrightText: 2022 Nemanja <98561806+EmoGarbage404@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 AJCM-git <60196617+AJCM-git@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 metalgearsloth <31366439+metalgearsloth@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 Brandon Hu <103440971+Brandon-Huu@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 RiceMar1244 <138547931+RiceMar1244@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 lzk <124214523+lzk228@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

### Locale for wielding items; i.e. two-handing them

wieldable-verb-text-wield = Взять двумя руками
wieldable-verb-text-unwield = Убрать одну руку

wieldable-component-successful-wield = Вы берёте { THE($item) } двумя руками.
wieldable-component-failed-wield = Вы убираете одну руку с { THE($item) }.
wieldable-component-successful-wield-other = { CAPITALIZE(THE($user)) } берёт { THE($item) } двумя руками.
wieldable-component-failed-wield-other = { CAPITALIZE(THE($user)) } убирает одну руку с { THE($item) }.
wieldable-component-blocked-wield = { CAPITALIZE(THE($blocker)) } мешает вам взять { THE($item) } двумя руками.

wieldable-component-no-hands = У вас недостаточно рук!
wieldable-component-not-enough-free-hands = {$number ->
    [one] Вам нужна свободная рука, чтобы взять { THE($item) } двумя руками.
    *[other] Вам нужно свободных рук: {$number}, чтобы взять { THE($item) } двумя руками.
}
wieldable-component-not-in-hands = { CAPITALIZE(THE($item)) } нет у вас в руках!

wieldable-component-requires = { CAPITALIZE(THE($item))} необходимо держать двумя руками!

gunwieldbonus-component-examine = Это оружие точнее при стрельбе двумя руками.

gunrequireswield-component-examine = Из этого оружия можно стрелять, только держа его двумя руками.
