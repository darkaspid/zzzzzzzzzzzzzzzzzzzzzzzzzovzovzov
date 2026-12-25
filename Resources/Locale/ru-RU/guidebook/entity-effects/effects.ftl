# SPDX-FileCopyrightText: 2023 LankLTE <135308300+LankLTE@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 Nemanja <98561806+EmoGarbage404@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 Sailor <109166122+Equivocateur@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 mhamster <81412348+mhamsterr@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 Aidenkrz <aiden@djkraz.com>
# SPDX-FileCopyrightText: 2024 Eris <eris@erisws.com>
# SPDX-FileCopyrightText: 2024 Flesh <62557990+PolterTzi@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 Gotimanga <127038462+Gotimanga@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 Steve <marlumpy@gmail.com>
# SPDX-FileCopyrightText: 2024 Zonespace <41448081+Zonespace27@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 alex-georgeff <54858069+taurie@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 marc-pelletier <113944176+marc-pelletier@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 metalgearsloth <31366439+metalgearsloth@users.noreply.github.com>
# SPDX-FileCopyrightText: 2024 slarticodefast <161409025+slarticodefast@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
# SPDX-FileCopyrightText: 2025 SX-7 <92227810+SX-7@users.noreply.github.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

-create-3rd-person =
    { $chance ->
        [1] Создаёт
        *[other] создать
    }

-cause-3rd-person =
    { $chance ->
        [1] Вызывает
        *[other] вызвать
    }

-satiate-3rd-person =
    { $chance ->
        [1] Утоляет
        *[other] утолить
    }

entity-effect-guidebook-spawn-entity =
    { $chance ->
        [1] Создаёт
        *[other] создать
    } { $amount ->
        [1] {$entname}
        *[other] {$amount} {MAKEPLURAL($entname)}
    }

entity-effect-guidebook-destroy =
    { $chance ->
        [1] Уничтожает
        *[other] уничтожить
    } объект

entity-effect-guidebook-break =
    { $chance ->
        [1] Ломает
        *[other] сломать
    } объект

entity-effect-guidebook-explosion =
    { $chance ->
        [1] Вызывает
        *[other] вызвать
    } взрыв

entity-effect-guidebook-emp =
    { $chance ->
        [1] Вызывает
        *[other] вызвать
    } электромагнитный импульс

entity-effect-guidebook-flash =
    { $chance ->
        [1] Вызывает
        *[other] вызвать
    } ослепительную вспышку

entity-effect-guidebook-foam-area =
    { $chance ->
        [1] Создаёт
        *[other] создать
    } большое количество пены

entity-effect-guidebook-smoke-area =
    { $chance ->
        [1] Создаёт
        *[other] создать
    } большое количество дыма

entity-effect-guidebook-satiate-thirst =
    { $chance ->
        [1] Утоляет
        *[other] утолить
    } { $relative ->
        [1] жажду со средней скоростью
        *[other] жажду со скоростью, превышающей среднюю в {NATURALFIXED($relative, 3)} раза
    }

entity-effect-guidebook-satiate-hunger =
    { $chance ->
        [1] Утоляет
        *[other] утолить
    } { $relative ->
        [1] голод со средней скоростью
        *[other] голод со скоростью, превышающей среднюю в {NATURALFIXED($relative, 3)} раза
    }

entity-effect-guidebook-health-change =
    { $chance ->
        [1] { $healsordeals ->
                [heals] Исцеляет
                [deals] Наносит
                *[both] Изменяет здоровье на
             }
        *[other] { $healsordeals ->
                    [heals] исцелить
                    [deals] нанести
                    *[both] изменить здоровье на
                 }
    } { $changes }

entity-effect-guidebook-even-health-change =
    { $chance ->
        [1] { $healsordeals ->
            [heals] Равномерно исцеляет
            [deals] Равномерно наносит
            *[both] Равномерно изменяет здоровье на
        }
        *[other] { $healsordeals ->
            [heals] равномерно исцелить
            [deals] равномерно нанести
            *[both] равномерно изменить здоровье на
        }
    } { $changes }

entity-effect-guidebook-status-effect-old =
    { $type ->
        [update]{ $chance ->
                    [1] Вызывает
                     *[other] вызвать
                 } {LOC($key)} минимум на {NATURALFIXED($time, 3)} сек. без накопления
        [add]   { $chance ->
                    [1] Вызывает
                    *[other] вызвать
                } {LOC($key)} минимум на {NATURALFIXED($time, 3)} сек. с накоплением
        [set]  { $chance ->
                    [1] Вызывает
                    *[other] вызвать
                } {LOC($key)} на {NATURALFIXED($time, 3)} сек. без накопления
        *[remove]{ $chance ->
                    [1] Удаляет
                    *[other] удалить
                } эффект {LOC($key)} длительностью {NATURALFIXED($time, 3)} сек.
    }

entity-effect-guidebook-status-effect =
    { $type ->
    [update]{ $chance ->
    [1] Вызывает
    *[other] вызвать
                     } {$key} минимум на {NATURALFIXED($time, 3)} сек. без накопления
    [add]   { $chance ->
    [1] Вызывает
    *[other] вызвать
                    } {$key} минимум на {NATURALFIXED($time, 3)} сек. с накоплением
    [set]  { $chance ->
    [1] Вызывает
    *[other] вызвать
                    } {$key} минимум на {NATURALFIXED($time, 3)} сек. без накопления
    *[remove]{ $chance ->
    [1] Удаляет
    *[other] удалить
                    } {$key} длительностью {NATURALFIXED($time, 3)} сек.
        } { $delay ->
    [0] немедленно
    *[other] с задержкой {NATURALFIXED($delay, 3)} сек.
        }

reagent-effect-guidebook-status-effect-delay =
    { $type ->
        [add]   { $chance ->
                    [1] Вызывает
                    *[other] вызвать
                } {LOC($key)} минимум на {NATURALFIXED($time, 3)} сек. с накоплением
        *[set]  { $chance ->
                    [1] Вызывает
                    *[other] вызвать
                } {LOC($key)} минимум на {NATURALFIXED($time, 3)} сек. без накопления
        [remove]{ $chance ->
                    [1] Удаляет
                    *[other] удалить
                } эффект {LOC($key)} длительностью {NATURALFIXED($time, 3)} сек.
    } с задержкой {NATURALFIXED($delay, 3)} сек.

entity-effect-guidebook-status-effect-indef =
    { $type ->
    [update]{ $chance ->
    [1] Вызывает
    *[other] вызвать
                     } постоянный эффект {$key}
    [add]   { $chance ->
    [1] Вызывает
    *[other] вызвать
                    } постоянный эффект {$key}
    [set]  { $chance ->
    [1] Вызывает
    *[other] вызвать
                    } постоянный эффект {$key}
    *[remove]{ $chance ->
    [1] Удаляет
    *[other] удалить
                    } эффект {$key}
        } { $delay ->
    [0] немедленно
    *[other] с задержкой {NATURALFIXED($delay, 3)} сек.
        }

entity-effect-guidebook-knockdown =
    { $type ->
        [update]{ $chance ->
                    [1] Сбивает
                    *[other] сбить
                } с ног минимум на {NATURALFIXED($time, 3)} сек. без накопления
        [add]   { $chance ->
                    [1] Сбивает
                    *[other] сбить
                } с ног минимум на {NATURALFIXED($time, 3)} сек. с накоплением
        *[set]  { $chance ->
                    [1] Сбивает
                    *[other] сбить
                } с ног минимум на {NATURALFIXED($time, 3)} сек. без накопления
        [remove]{ $chance ->
                    [1] Удаляет
                    *[other] удалить
                } эффект сбивания с ног длительностью {NATURALFIXED($time, 3)} сек.
    }

entity-effect-guidebook-set-solution-temperature-effect =
    { $chance ->
        [1] Устанавливает
        *[other] установить
    } температуру раствора ровно на {NATURALFIXED($temperature, 2)} K

entity-effect-guidebook-adjust-solution-temperature-effect =
    { $chance ->
        [1] { $deltasign ->
                [1] Добавляет
                *[-1] Удаляет
            }
        *[other]
            { $deltasign ->
                [1] добавить
                *[-1] удалить
            }
    } тепло { $deltasign ->
        [1] в раствор, пока его температура не превысит {NATURALFIXED($maxtemp, 2)} K
        *[-1] из раствора, пока его температура не опустится ниже {NATURALFIXED($mintemp, 2)} K
    }

entity-effect-guidebook-adjust-reagent-reagent =
    { $chance ->
        [1] { $deltasign ->
                [1] Добавляет
                *[-1] Удаляет
            }
        *[other]
            { $deltasign ->
                [1] добавить
                *[-1] удалить
            }
    } {NATURALFIXED($amount, 2)} ед. {$reagent} { $deltasign ->
        [1] в раствор
        *[-1] из раствора
    }

entity-effect-guidebook-adjust-reagent-group =
    { $chance ->
        [1] { $deltasign ->
                [1] Добавляет
                *[-1] Удаляет
            }
        *[other]
            { $deltasign ->
                [1] добавить
                *[-1] удалить
            }
    } {NATURALFIXED($amount, 2)} ед. реагентов группы {$group} { $deltasign ->
            [1] в раствор
            *[-1] из раствора
        }

entity-effect-guidebook-adjust-temperature =
    { $chance ->
        [1] { $deltasign ->
                [1] Добавляет
                *[-1] Удаляет
            }
        *[other]
            { $deltasign ->
                [1] добавить
                *[-1] удалить
            }
    } {POWERJOULES($amount)} тепла { $deltasign ->
            [1] в тело
            *[-1] из тела
        }

entity-effect-guidebook-chem-cause-disease =
    { $chance ->
        [1] Вызывает
        *[other] вызвать
    } заболевание {$disease}

entity-effect-guidebook-chem-cause-random-disease =
    { $chance ->
        [1] Вызывает
        *[other] вызвать
    } заболевания {$diseases}

entity-effect-guidebook-jittering =
    { $chance ->
        [1] Вызывает
        *[other] вызвать
    } дрожь

entity-effect-guidebook-clean-bloodstream =
    { $chance ->
        [1] Очищает
        *[other] очистить
    } кровоток от других химикатов

entity-effect-guidebook-cure-disease =
    { $chance ->
        [1] Излечивает
        *[other] излечить
    } заболевания

entity-effect-guidebook-eye-damage =
    { $chance ->
        [1] { $deltasign ->
                [1] Наносит
                *[-1] Лечит
            }
        *[other]
            { $deltasign ->
                [1] нанести
                *[-1] вылечить
            }
    } урон глазам

entity-effect-guidebook-vomit =
    { $chance ->
        [1] Вызывает
        *[other] вызвать
    } рвоту

entity-effect-guidebook-create-gas =
    { $chance ->
        [1] Создаёт
        *[other] создать
    } { $moles ->
        [one] {$moles} моль газа
        [few] {$moles} моля газа
        *[other] {$moles} моль газа
    } {$gas}

entity-effect-guidebook-drunk =
    { $chance ->
        [1] Вызывает
        *[other] вызвать
    } опьянение

entity-effect-guidebook-electrocute =
    { $chance ->
        [1] Бьёт током
        *[other] ударить током
    } метаболизатор в течение {NATURALFIXED($time, 3)} сек.

entity-effect-guidebook-emote =
    { $chance ->
        [1] Заставляет
        *[other] заставить
    } метаболизатор выполнить действие [bold][color=white]{$emote}[/color][/bold]

entity-effect-guidebook-extinguish-reaction =
    { $chance ->
        [1] Тушит
        *[other] потушить
    } огонь

entity-effect-guidebook-flammable-reaction =
    { $chance ->
        [1] Повышает
        *[other] повысить
    } воспламеняемость

entity-effect-guidebook-ignite =
    { $chance ->
        [1] Поджигает
        *[other] поджечь
    } метаболизатор

entity-effect-guidebook-make-sentient =
    { $chance ->
        [1] Делает
        *[other] сделать
    } метаболизатор разумным

entity-effect-guidebook-make-polymorph =
    { $chance ->
        [1] Превращает
        *[other] превратить
    } метаболизатор в {$entityname}

entity-effect-guidebook-modify-bleed-amount =
    { $chance ->
        [1] { $deltasign ->
                [1] Вызывает
                *[-1] Уменьшает
            }
        *[other] { $deltasign ->
                    [1] вызвать
                    *[-1] уменьшить
                 }
    } кровотечение

entity-effect-guidebook-modify-blood-level =
    { $chance ->
        [1] { $deltasign ->
                [1] Повышает
                *[-1] Снижает
            }
        *[other] { $deltasign ->
                    [1] повысить
                    *[-1] снизить
                 }
    } уровень крови

entity-effect-guidebook-paralyze =
    { $chance ->
        [1] Парализует
        *[other] парализовать
    } метаболизатор минимум на {NATURALFIXED($time, 3)} сек.

entity-effect-guidebook-movespeed-modifier =
    { $chance ->
        [1] Изменяет
        *[other] изменить
    } скорость передвижения в {NATURALFIXED($sprintspeed, 3)} раза минимум на {NATURALFIXED($time, 3)} сек.

entity-effect-guidebook-reset-narcolepsy =
    { $chance ->
        [1] Временно отгоняет
        *[other] временно отогнать
    } нарколепсию

entity-effect-guidebook-wash-cream-pie-reaction =
    { $chance ->
        [1] Смывает
        *[other] смыть
    } кремовый пирог с лица

entity-effect-guidebook-cure-zombie-infection =
    { $chance ->
        [1] Излечивает
        *[other] излечить
    } текущую зомби-инфекцию

entity-effect-guidebook-cause-zombie-infection =
    { $chance ->
        [1] Заражает
        *[other] заразить
    } человека зомби-вирусом

entity-effect-guidebook-innoculate-zombie-infection =
    { $chance ->
        [1] Излечивает
        *[other] излечить
    } зомби-инфекцию и даёт иммунитет к будущим заражениям

entity-effect-guidebook-reduce-rotting =
    { $chance ->
        [1] Восстанавливает
        *[other] восстановить
    } {NATURALFIXED($time, 3)} сек. разложения

entity-effect-guidebook-area-reaction =
    { $chance ->
        [1] Вызывает
        *[other] вызвать
    } реакцию дыма или пены на {NATURALFIXED($duration, 3)} сек.

entity-effect-guidebook-add-to-solution-reaction =
    { $chance ->
        [1] Добавляет
        *[other] добавить
    } {$reagent} во внутренний контейнер раствора

entity-effect-guidebook-artifact-unlock =
    { $chance ->
        [1] Помогает
        *[other] помочь
        } открыть инопланетный артефакт.

entity-effect-guidebook-artifact-durability-restore =
    Восстанавливает {$restored} прочности активных узлов инопланетного артефакта.

entity-effect-guidebook-plant-attribute =
    { $chance ->
        [1] Изменяет
        *[other] изменить
    } параметр {$attribute} на {$positive ->
    [true] [color=red]{$amount}[/color]
    *[false] [color=green]{$amount}[/color]
    }

entity-effect-guidebook-plant-cryoxadone =
    { $chance ->
        [1] Омолаживает
        *[other] омолодить
    } растение в зависимости от его возраста и времени роста

entity-effect-guidebook-plant-phalanximine =
    { $chance ->
        [1] Восстанавливает
        *[other] восстановить
    } жизнеспособность растения, утраченную из-за мутации

entity-effect-guidebook-plant-diethylamine =
    { $chance ->
        [1] Увеличивает
        *[other] увеличить
    } продолжительность жизни и/или базовое здоровье растения с вероятностью 10% для каждого эффекта

entity-effect-guidebook-plant-robust-harvest =
    { $chance ->
        [1] Увеличивает
        *[other] увеличить
    } потентность растения на {$increase}, но не выше {$limit}. При достижении {$seedlesstreshold} растение теряет семена. Попытка превысить {$limit} может снизить урожайность с вероятностью 10%.

entity-effect-guidebook-plant-seeds-add =
    { $chance ->
        [1] Восстанавливает
        *[other] восстановить
    } семена растения

entity-effect-guidebook-plant-seeds-remove =
    { $chance ->
        [1] Удаляет
        *[other] удалить
    } семена растения

entity-effect-guidebook-plant-mutate-chemicals =
    { $chance ->
        [1] Изменяет
        *[other] изменить
    } растение, чтобы оно производило {$name}

# Goobstation?
reagent-effect-guidebook-add-to-chemicals =
    { $chance ->
        [1] { $deltasign ->
                [1] Добавляет
                *[-1] Удаляет
            }
        *[other]
            { $deltasign ->
                [1] добавить
                *[-1] удалить
            }
    } {NATURALFIXED($amount, 2)} ед. {$reagent} { $deltasign ->
        [1] в
        *[-1] из
    } раствора
