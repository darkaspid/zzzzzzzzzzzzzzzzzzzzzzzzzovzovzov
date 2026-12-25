# SPDX-FileCopyrightText: 2021 DrSmugleaf <DrSmugleaf@users.noreply.github.com>
# SPDX-FileCopyrightText: 2021 Galactic Chimp <63882831+GalacticChimp@users.noreply.github.com>
# SPDX-FileCopyrightText: 2022 Pieter-Jan Briers <pieterjan.briers+git@gmail.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

### Voting system related console commands

## 'createvote' command

cmd-createvote-desc = Создаёт голосование
cmd-createvote-help = Использование: createvote <'restart'|'preset'|'map'>
cmd-createvote-cannot-call-vote-now = Сейчас нельзя запустить голосование!
cmd-createvote-invalid-vote-type = Неверный тип голосования
cmd-createvote-arg-vote-type = <тип голосования>

## 'customvote' command

cmd-customvote-desc = Создаёт пользовательское голосование
cmd-customvote-help = Использование: customvote <название> <вариант1> <вариант2> [вариант3...]
cmd-customvote-on-finished-tie = Голосование «{$title}» завершено вничью: {$ties}!
cmd-customvote-on-finished-win = Голосование «{$title}» завершено: победил вариант {$winner}!
cmd-customvote-arg-title = <название>
cmd-customvote-arg-option-n = <вариант{ $n }>

## 'vote' command

cmd-vote-desc = Голосует в активном голосовании
cmd-vote-help = vote <идентификатор голосования> <вариант>
cmd-vote-cannot-call-vote-now = Сейчас нельзя запустить голосование!
cmd-vote-on-execute-error-must-be-player = Требуется быть игроком
cmd-vote-on-execute-error-invalid-vote-id = Неверный идентификатор голосования
cmd-vote-on-execute-error-invalid-vote-options = Неверные варианты голосования
cmd-vote-on-execute-error-invalid-vote = Неверное голосование
cmd-vote-on-execute-error-invalid-option = Неверный вариант

## 'listvotes' command

cmd-listvotes-desc = Выводит список активных голосований
cmd-listvotes-help = Использование: listvotes

## 'cancelvote' command

cmd-cancelvote-desc = Отменяет активное голосование
cmd-cancelvote-help = Использование: cancelvote <id>
                      Идентификатор можно узнать командой listvotes.
cmd-cancelvote-error-invalid-vote-id = Неверный идентификатор голосования
cmd-cancelvote-error-missing-vote-id = Не указан идентификатор
cmd-cancelvote-arg-id = <идентификатор>
