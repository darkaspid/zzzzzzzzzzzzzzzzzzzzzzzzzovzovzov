# SPDX-FileCopyrightText: 2021 Alex Evgrashin <aevgrashin@yandex.ru>
# SPDX-FileCopyrightText: 2021 DrSmugleaf <DrSmugleaf@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 Galactic Chimp <63882831+GalacticChimp@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 mirrorcult <notzombiedude@gmail.com>
# SPDX-FileCopyrightText: 2024 Tayrtahn <tayrtahn@gmail.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

### Интерфейс

# Название действия для перелезания
comp-climbable-verb-climb = Перелезть

### Сообщения о взаимодействии

# Отображается вам, когда персонаж забирается на $climbable
comp-climbable-user-climbs = Вы запрыгиваете на { THE($climbable) }!

# Отображается окружающим, когда $user забирается на $climbable
comp-climbable-user-climbs-other  = { CAPITALIZE(THE($user)) } запрыгивает на { THE($climbable) }!

# Отображается вам, когда персонаж заставляет кого-либо забраться на $climbable
comp-climbable-user-climbs-force = Вы заталкиваете { THE($moved-user) } на { THE($climbable) }!

# Отображается окружающим, когда кто-либо заставляет $moved-user забраться на $climbable
comp-climbable-user-climbs-force-other = { CAPITALIZE(THE($user)) } заталкивает { THE($moved-user) } на { THE($climbable) }!

# Отображается вам, когда объект для перелезания находится слишком далеко
comp-climbable-cant-reach = Вы не можете дотянуться!

# Отображается вам, когда по какой-либо причине нельзя взаимодействовать с объектом
comp-climbable-cant-interact = Вы не можете этого сделать!

# Отображается вам, когда вы не можете забраться самостоятельно
comp-climbable-cant-climb = Вы не способны забираться!

# Отображается вам, когда вы пытаетесь затащить на объект того, кто не может забираться
comp-climbable-target-cant-climb = { CAPITALIZE(THE($moved-user)) } не может туда забраться!
