# SPDX-FileCopyrightText: 2021 DrSmugleaf <DrSmugleaf@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 FoLoKe <36813380+FoLoKe@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 Galactic Chimp <63882831+GalacticChimp@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 ShadowCommander <10494922+ShadowCommander@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 mirrorcult <notzombiedude@gmail.com>
# SPDX-FileCopyrightText: 2022 Leon Friedrich <60421075+ElectroJr@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 metalgearsloth <31366439+metalgearsloth@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 mirrorcult <lunarautomaton6@gmail.com>
# SPDX-FileCopyrightText: 2024 lzk <124214523+lzk228@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 yglop <95057024+yglop@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

comp-kitchen-spike-deny-collect = На { CAPITALIZE(THE($this)) } уже кто-то висит. Сначала соберите мясо!
comp-kitchen-spike-deny-butcher = { CAPITALIZE(THE($victim)) } нельзя разделать на { THE($this) }.
comp-kitchen-spike-deny-changeling = { CAPITALIZE(THE($victim)) } сопротивляется попытке насадить его на { THE($this) }.
comp-kitchen-spike-deny-absorbed = На { CAPITALIZE(THE($victim)) } больше нечего разделывать.
comp-kitchen-spike-deny-butcher-knife = { CAPITALIZE(THE($victim)) } нельзя разделать на { THE($this) }; воспользуйтесь ножом.
comp-kitchen-spike-deny-not-dead = { CAPITALIZE(THE($victim)) } нельзя разделать. { CAPITALIZE(SUBJECT($victim)) } { CONJUGATE-BE($victim) } ещё жив!
comp-kitchen-spike-begin-hook-self = Вы начинаете насаживать себя на { THE($hook) }!
comp-kitchen-spike-begin-hook-self-other = { CAPITALIZE(THE($victim)) } начинает насаживать себя на { THE($hook) }!

comp-kitchen-spike-begin-hook-other-self = Вы начинаете насаживать { CAPITALIZE(THE($victim)) } на { THE($hook) }!
comp-kitchen-spike-begin-hook-other = { CAPITALIZE(THE($user)) } начинает насаживать { CAPITALIZE(THE($victim)) } на { THE($hook) }!

comp-kitchen-spike-hook-self = Вы насадили себя на { THE($hook) }!
comp-kitchen-spike-hook-self-other = { CAPITALIZE(THE($victim)) } насадил себя на { THE($hook) }!

comp-kitchen-spike-hook-other-self = Вы насадили { CAPITALIZE(THE($victim)) } на { THE($hook) }!
comp-kitchen-spike-hook-other = { CAPITALIZE(THE($user)) } насадил { CAPITALIZE(THE($victim)) } на { THE($hook) }!

comp-kitchen-spike-begin-unhook-self = Вы начинаете снимать себя с { THE($hook) }!
comp-kitchen-spike-begin-unhook-self-other = { CAPITALIZE(THE($victim)) } начинает снимать себя с { THE($hook) }!

comp-kitchen-spike-begin-unhook-other-self = Вы начинаете снимать { CAPITALIZE(THE($victim)) } с { THE($hook) }!
comp-kitchen-spike-begin-unhook-other = { CAPITALIZE(THE($user)) } начинает снимать { CAPITALIZE(THE($victim)) } с { THE($hook) }!

comp-kitchen-spike-unhook-self = Вы сняли себя с { THE($hook) }!
comp-kitchen-spike-unhook-self-other = { CAPITALIZE(THE($victim)) } снял себя с { THE($hook) }!

comp-kitchen-spike-unhook-other-self = Вы сняли { CAPITALIZE(THE($victim)) } с { THE($hook) }!
comp-kitchen-spike-unhook-other = { CAPITALIZE(THE($user)) } снял { CAPITALIZE(THE($victim)) } с { THE($hook) }!

comp-kitchen-spike-begin-butcher-self = Вы начинаете разделывать { THE($victim) }!
comp-kitchen-spike-begin-butcher = { CAPITALIZE(THE($user)) } начинает разделывать { THE($victim) }!

comp-kitchen-spike-butcher-self = Вы разделали { THE($victim) }!
comp-kitchen-spike-butcher = { CAPITALIZE(THE($user)) } разделал { THE($victim) }!

comp-kitchen-spike-unhook-verb = Снять с крюка

comp-kitchen-spike-hooked = [color=red]{ CAPITALIZE(THE($victim)) } насажен на этот вертел![/color]

comp-kitchen-spike-meat-name = { $name } ({ $victim })

comp-kitchen-spike-victim-examine = [color=orange]{ CAPITALIZE(SUBJECT($target)) } выглядит довольно тощим.[/color]
