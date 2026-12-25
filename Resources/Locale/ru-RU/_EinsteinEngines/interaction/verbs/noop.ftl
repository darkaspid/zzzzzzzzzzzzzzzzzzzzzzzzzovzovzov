interaction-LookAt-name = Пристально смотреть
interaction-LookAt-description = Неотрывно смотреть в пустоту и чувствовать её ответный взгляд.
interaction-LookAt-success-self-popup = Вы пристально смотрите на {THE($target)}.
interaction-LookAt-success-target-popup = Вы чувствуете на себе взгляд {THE($user)}...
interaction-LookAt-success-others-popup = {THE($user)} пристально смотрит на {THE($target)}.

interaction-Hug-name = Обнять
interaction-Hug-description = Обнимайтесь почаще — так проще держаться подальше от невообразимых ужасов.
interaction-Hug-success-self-popup = Вы обнимаете {THE($target)}.
interaction-Hug-success-target-popup = {THE($user)} обнимает вас.
interaction-Hug-success-others-popup = {THE($user)} обнимает {THE($target)}.

interaction-KnockOn-name = Постучать
interaction-KnockOn-description = Постучите по цели, чтобы привлечь внимание.
interaction-KnockOn-success-self-popup = Вы стучите по {THE($target)}.
interaction-KnockOn-success-target-popup = {THE($user)} стучит по вам.
interaction-KnockOn-success-others-popup = {THE($user)} стучит по {THE($target)}.

# The below includes conditionals for if the user is holding an item
interaction-WaveAt-name = Помахать
interaction-WaveAt-description = Помашите цели рукой. Если вы держите предмет, помашите им.
interaction-WaveAt-success-self-popup = Вы машете {$hasUsed ->
    [false] {THE($target)}.
    *[true] предметом {$used} перед {THE($target)}.
}
interaction-WaveAt-success-target-popup = {THE($user)} машет вам {$hasUsed ->
    [false] рукой.
    *[true] предметом {$used}.
}
interaction-WaveAt-success-others-popup = {THE($user)} машет {$hasUsed ->
    [false] {THE($target)}.
    *[true] предметом {$used} перед {THE($target)}.
}
