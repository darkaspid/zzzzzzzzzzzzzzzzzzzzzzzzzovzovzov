# templates
# service
ntr-document-service-starting-text1 = [color=#009100]█▄ █ ▀█▀    [head=3]Документ «НаноТрейзен»[/head]
    █ ▀█     █        Кому: отдел обслуживания
                           От: ЦентКом
                           Дата: {$date}
    ──────────────────────────────────────────[/color]

# security
ntr-document-security-starting-text1 = [head=3]Документ «НаноТрейзен»[/head]                               [color=#990909]█▄ █ ▀█▀
    Кому: отдел службы безопасности                            █ ▀█     █
    От: ЦентКом
    Дата: {$date}
    ──────────────────────────────────────────[/color]

# cargo
ntr-document-cargo-starting-text1 = [head=3]  НаноТрейзен[/head]        [color=#d48311]█▄ █ ▀█▀ [/color][bold]      Кому: отдел снабжения[/bold][head=3]
       Документ[/head]           [color=#d48311]█ ▀█     █       [/color] [bold]   От: ЦентКом[/bold]
    ──────────────────────────────────────────
                                        Дата: {$date}

# medical
ntr-document-medical-starting-text1 = [color=#118fd4]░             █▄ █ ▀█▀    [head=3]Документ «НаноТрейзен»[/head]                 ░
    █             █ ▀█     █        Кому: медицинский отдел                          █
    ░                                    От: ЦентКом                                          ░
                                         Дата: {$date}
    ──────────────────────────────────────────[/color]

# engineering
ntr-document-engineering-starting-text1 = [color=#a15000]█▄ █ ▀█▀    [head=3]Документ «НаноТрейзен»[/head]
    █ ▀█     █        Кому: инженерный отдел
                           От: ЦентКом
                           Дата: {$date}
    ──────────────────────────────────────────[/color]

# science
ntr-document-science-starting-text1 = [color=#94196f]░             █▄ █ ▀█▀    [head=3]Документ «НаноТрейзен»[/head]                 ░
    █             █ ▀█     █        Кому: научный отдел                              █
    ░                                    От: ЦентКом                                          ░
                                         Дата: {$date}
    ──────────────────────────────────────────[/color]
ntr-document-service-document-text =
    {$start}
    Корпорация уведомляет: вы — не {$text1} {$text2}
    Корпорация будет рада, если вы {$text3}
    Печати ниже подтверждают, что {$text4}

ntr-document-security-document-text =
    {$start}
    Перед тем как поставить печать, проверьте некоторые сведения: убедитесь, что {$text1} {$text2}
    {$text3}
    {$text4}

ntr-document-cargo-document-text =
    {$start}
    {$text1}
    {$text2}
    Поставив печать здесь, вы {$text3}

ntr-document-medical-document-text =
    {$start}
    {$text1} {$text2}
    {$text3}
    Поставив печать здесь, вы {$text4}

ntr-document-engineering-document-text =
    {$start}
    {$text1} {$text2}
    {$text3}
    Поставив печать здесь, вы {$text4}

ntr-document-science-document-text =
    {$start}
    Мы внимательно следим за научным отделом. {$text1} {$text2}
    Учитывая всё вышесказанное, мы просим вас обеспечить {$text3}
    Печати ниже подтверждают {$text4}
