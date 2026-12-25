## Survivor

roles-antag-survivor-name = Выживший
# It's a Halo reference
roles-antag-survivor-objective = Текущая цель: выжить

survivor-role-greeting =
    Вы — выживший. Ваша главная задача — живым добраться до Центрального командования.
    Соберите столько оружия, сколько нужно для вашего выживания.
    Не доверяйте никому.

survivor-round-end-dead-count =
{
    $deadCount ->
        [one] [color=red]{$deadCount}[/color] выживший погиб.
        [few] [color=red]{$deadCount}[/color] выживших погибли.
        [many] [color=red]{$deadCount}[/color] выживших погибло.
        *[other] [color=red]{$deadCount}[/color] выживший погиб.
}

survivor-round-end-alive-count =
{
    $aliveCount ->
        [one] [color=yellow]{$aliveCount}[/color] выживший остался на станции.
        [few] [color=yellow]{$aliveCount}[/color] выживших остались на станции.
        [many] [color=yellow]{$aliveCount}[/color] выживших осталось на станции.
        *[other] [color=yellow]{$aliveCount}[/color] выживший остался на станции.
}

survivor-round-end-alive-on-shuttle-count =
{
    $aliveCount ->
        [one] [color=green]{$aliveCount}[/color] выживший спасся.
        [few] [color=green]{$aliveCount}[/color] выживших спаслись.
        [many] [color=green]{$aliveCount}[/color] выживших спаслось.
        *[other] [color=green]{$aliveCount}[/color] выживший спасся.
}

## Wizard
# Goob commented out.
#objective-issuer-swf = [color=turquoise]The Space Wizards Federation[/color]
#
#wizard-title = Wizard
#wizard-description = There's a Wizard on the station! You never know what they might do.
#
#roles-antag-wizard-name = Wizard
#roles-antag-wizard-objective = Teach them a lesson they'll never forget.
#
#wizard-role-greeting =
#    It's wizard time, fireball!
#    There's been tensions between the Space Wizards Federation and NanoTrasen. You've been selected by the Space Wizards Federation to pay a visit to the station and "remind them" why spellcasters are not to be trifled with.
#    Cause mayhem and destruction! What you do is up to you, but remember that the Space Wizards want you to make it out alive.
#
#wizard-round-end-name = wizard

## TODO: Wizard Apprentice (Coming sometime post-wizard release)
