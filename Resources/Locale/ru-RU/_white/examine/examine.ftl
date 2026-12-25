# Poggers examine system

examine-name = Это [bold]{$name}[/bold]!
examine-name-selfaware = Это вы!
examine-can-see = Осматривая {OBJECT($ent)}, вы видите:
examine-can-see-nothing = {CAPITALIZE(SUBJECT($ent))} совсем без одежды!
examine-border-line = ═════════════════════
examine-present-tex = Это [enttex id={$id} size={ $size }/] [bold]{$name}[/bold]!
examine-present = Это [bold]{$name}[/bold]!
examine-present-line = ═══

# TODO: change this dogshit to just map from item slot to string and do the formatting separately
id-examine = • {CAPITALIZE(POSS-ADJ($ent))} { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на {POSS-ADJ($ent)} поясе.
head-examine = • {CAPITALIZE(POSS-ADJ($ent))} { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на {POSS-ADJ($ent)} голове.
eyes-examine = • {CAPITALIZE(POSS-ADJ($ent))} { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на {POSS-ADJ($ent)} глазах.
mask-examine = • {CAPITALIZE(POSS-ADJ($ent))} { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на {POSS-ADJ($ent)} лице.
neck-examine = • {CAPITALIZE(POSS-ADJ($ent))} { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на {POSS-ADJ($ent)} шее.
ears-examine = • {CAPITALIZE(POSS-ADJ($ent))} { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на {POSS-ADJ($ent)} ушах.
jumpsuit-examine = • {CAPITALIZE(POSS-ADJ($ent))} { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} носит {SUBJECT($ent)}.
outer-examine = • {CAPITALIZE(POSS-ADJ($ent))} { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на {POSS-ADJ($ent)} теле.
suitstorage-examine = • {CAPITALIZE(POSS-ADJ($ent))} { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на {POSS-ADJ($ent)} плече.
back-examine = • {CAPITALIZE(POSS-ADJ($ent))} { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на {POSS-ADJ($ent)} спине.
gloves-examine = • {CAPITALIZE(POSS-ADJ($ent))} { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на {POSS-ADJ($ent)} руках.
belt-examine = • {CAPITALIZE(POSS-ADJ($ent))} { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на {POSS-ADJ($ent)} поясе.
shoes-examine = • {CAPITALIZE(POSS-ADJ($ent))} { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на {POSS-ADJ($ent)} ногах.

id-card-examine-full = • ID {CAPITALIZE(POSS-ADJ($wearer))}: [bold]{$nameAndJob}[/bold].

# Selfaware version

examine-can-see-selfaware = Осматривая себя, вы видите:
examine-can-see-nothing-selfaware = Вы совсем без одежды!

id-examine-selfaware = • Ваш { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на поясе.
head-examine-selfaware = • Ваш { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на голове.
eyes-examine-selfaware = • Ваш { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на глазах.
mask-examine-selfaware = • Ваш { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на лице.
neck-examine-selfaware = • Ваш { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на шее.
ears-examine-selfaware = • Ваш { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на ушах.
jumpsuit-examine-selfaware = • Ваш { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} надет на вас.
outer-examine-selfaware = • Ваш { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на теле.
suitstorage-examine-selfaware = • Ваш { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на плече.
back-examine-selfaware = • Ваш { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на спине.
gloves-examine-selfaware = • Ваш { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на руках.
belt-examine-selfaware = • Ваш { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на поясе.
shoes-examine-selfaware = • Ваша { $id ->
     [empty] [bold]{$item}[/bold]
    *[other] [enttex id={$id} size={ $size }/][bold]{$item}[/bold]
} на ногах.

# Selfaware examine

comp-hands-examine-empty-selfaware = Вы ничего не держите в руках.
comp-hands-examine-selfaware = Вы держите { $items }.

humanoid-appearance-component-examine-selfaware = Вы — { INDEFINITE($age) } { $age } { $species }.
