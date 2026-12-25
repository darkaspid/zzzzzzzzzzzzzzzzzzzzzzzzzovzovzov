# Смертельные системы GoobFork2 — технический обзор

Документ собран по исходникам репозитория. Охватывает: Inferno, группы крови, ZLevels (падения/проломы/лифты/газ) и прочие факторы, способные убить игрока.

---

## 1. INFERNO — усиленный огонь и взрывы

**Файлы:** `Content.Server/_Inferno/InfernoSystem.cs` (332 строки, вся логика), `Resources/Prototypes/_Inferno/{effects,tiles}.yml`, `Resources/Textures/_Inferno/`, установщик `work/Install-Inferno.ps1`.

Система **пассивная**: не имеет команд/предметов активации. Реагирует на горящие сущности (`FlammableComponent.OnFire`) и на детонации (`ExplosiveComponent.Exploded`). Тик **0.75 с**, бюджет визуальных эффектов 140/тик (+200 за каждый взрыв).

### Крутилки

| Параметр | Значение |
|---|---|
| `FireDamageMul` | 2.0 — множитель урона горения |
| `HotGasTemp` | 380 K — порог калечения структур горячим газом |
| `OverPressure` | 350 кПа — порог разрушения от давления |
| `StructureDamageMul` | 0.6 — доля доп. Structural-урона по anchored-объектам |
| `SweepPerSecond` | 200 сущностей за проход в Sweep |

### Горение (Burn)

- Визуал: угли (55%), дым, пламя у не-мобов. Сажа — до 4 уровней на anchored-сущностях (шансы 0.9/0.7/0.5/0.3).
- Сам горящий: при stacks>2 — Heat-урон `min(14, stacks × (mob?0.4:1.25) × 2.0)` за тик. Моб при полном стеке ≈ 4 урона/0.75с; предмет/конструкция до ~18.7 Heat/с.
- Соседи в радиусе **1.15**: Heat до ~28/с; при stacks>2.5 — **цепной поджог** с шансом `0.12 + stacks×0.025` (до ~50% при stacks=15).
- Пол поджигается с шансом `0.08 + stacks×0.025` за тик; heavy-обугливание при stacks>9.

### Sweep — атмосфера внутри герметичных объектов

Перебирает по 200 сущностей/тик, читает газовую смесь ВНУТРИ сущности (камеры, контейнеры). Мобы пропускаются.

- **T > 380 K**: Heat `min(35, (T−380)/20)` за тик, `ignoreResistances` (≈46 Heat/с на капе). При T>560 K — поджог (35%), T>620 K — прожиг плиток (20%), T>1100 K — heavy.
- **P > 350 кПа**: Blunt `min(40, ((P−350)/100)² × 2)` за тик; при 550 кПа ≈ 8/тик, кап ~53 Blunt/с.

### Взрывы (OnExplosiveGone)

`power = max(TotalIntensity, 10)`; `radius = clamp(√power/4.5, 2, 16)`.

- Поджог всего `Flammable` в `r×1.3`: стеки `clamp(3 + power/700, 3, 14)`.
- **Добивание**: все `Damageable` в `r×0.8` получают Heat `clamp(power/45, 5, 160)` разово — граната/бомба в упор = мгновенная смерть; мобы с бронёй получают resist-чек, не-мобы — нет.
- Прожиг `r²` точек пола (4–160): цепочка `любой тайл → Scorched → Charred → Plating` (только heavy) — деградация необратима, `Plating` тоже выгорает в Scorched.
- **Тление**: зона `5 + r×0.8` секунд, 2–10 частиц/тик, с шансом 45%/тик поджигает первого негорящего в радиусе R — взрыв тлеет и поджигает всё новое.

### Патч урона взрывов в yml

Скрипт умножил все `damagePerIntensity` на **×1.6** (файлы помечены `# INFERNO-PATCHED`, `.bak` отсутствуют — откат значений невозможен). Затронуты `explosion.yml`, `_Goobstation/explosions.yml` (Supermatter, Methsplosion, Electrical, Molotov, Thermobaric, FireBombWeak, Holy), `_Funkystation/explosion.yml` (Transparent-бомбы, `temperature: 800` → синергия с Sweep).

### Прототипы

- Эффекты (`effects.yml`): `InfernoEmber/Smoke/Flame/Fireball/Shockwave/ShockwaveBig/Scorch1-3/Soot1-2` — `save:false`, PointLight, без звука вообще.
- Плитки (`tiles.yml`): `FloorInfernoScorched`, `FloorInfernoCharred` (friction 0.3, heatCapacity 10000). **Баг:** locale-ключей `tiles-inferno-*` нет — при осмотре показывается сырая строка.

---

## 2. ГРУППЫ КРОВИ (BloodGroups)

**Файлы:** `Content.Shared/_Goobstation/BloodGroups/BloodGroupShared.cs`, `Content.Server/_Goobstation/BloodGroups/{BloodGroupSystem,BloodBagSystem,BloodGroupComponent,BloodGroupCommand}.cs`, `Resources/Prototypes/_Goobstation/BloodGroups/{systems,groups,antigens,reagents,bags,items}.yml` (~4238 строк в bags.yml), локали `blood-groups.ftl`, RSI `bloodbag.rsi`.

### Модель

- **19 систем крови** (bloodSystem: Human, Dwarf, Felinid, Vulpkanin, Reptilian, Vox, Moth, Arachnid, Tajaran и др.) — между системами совместимости НЕТ вообще.
- **342 группы / 342 реагента** (все parent `Blood`), ~85 антигенов. У Human: A/B — natural, RhD/Kell/Duffy/Kidd — приобретённые (severity 0.7–1.0; у Dwarf добавлен Durin 1.2).
- Кровь хранится как **реагент в bloodstream** (`BloodReferenceSolution`, объём 300); `BloodGroupComponent.Group` указывает «свой» реагент. Компонент **server-only** (не Networked).
- Группа назначается роллом с весами `Weight` всем гуманоидам с `HumanoidAppearanceComponent` раз в 0.5 с. Особые крови (зомби, слизь) не перетираются.

### Механики

**Забор/переливание** (`BloodBagSystem`): пакет `BloodBag` dual-purpose — ЛКМ в руке = режим, по цели с кровотоком = DoAfter 2с. Забор до `Chunk=10` ед., донору нельзя упасть ниже уровня 0.8, трупам нельзя. Переливание льёт по 10 ед. за итерацию, maxVol пакета 100.

**Реакция** (`BloodGroupSystem`, тик 0.5 с):

- Чужая кровь **гемолизируется** со скоростью 2 ед/с; совместимая приживается 10 ед/с.
- `Reaction` кап 12, затухание 0.08/с (~2.5 мин до нуля).
- Урон каждый тик: `Poison = r×0.08×dt`, `Asphyxiation = r×0.03×dt` на все части тела, `ignoreResistances: true`. При r=12 это ~1.3 Poison+0.4 Asphyx/с — **смертельно за ~минуту без лечения**, попапы mild/severe.
- **Гемостабилизатор** снимает 0.5 ед./с (реакция `Dylovene+Dexalin+Iron → ×3`, 30 ед. во флаконе).
- **Сенсибилизация**: первый контакт с «не-natural» антигеном — ослабленная реакция ×0.25 и `Pending` на 90 с → антитела → последующие переливания полной силы.
- `LegacyReagents` (безымянная кровь) = универсальный донор severity 0.
- События: метаболизм крови исключён, `Rejuvenate` сбрасывает реакцию, клон наследует группу без антител.

### Предметы

- `BloodBag` (drawing по умолчанию) + **260 типизированных пакетов** (только «основные» группы — 342 группы, 260 пакетов), этикетка через `GenericVisualizer` (`label-*` состояния), «Mixed» при смешанных группах.
- **19 ящиков** `CrateBlood<Species>` + 19 `cargoProduct` `BloodSupply` (цена 2500, категория medical) — только через cargo market.
- `BloodTestKit` — DoAfter 3с → попап с системой/группой/антителами/реакцией.
- **`Bloodpack` переопределён** → parent `BloodBag` (пустой многоразовый пакет БЕЗ лечения). Лечащий — `SynthBloodpack`. Bloodpack раздаётся в NanoMed, медлокерах, first aid kit.
- Health Analyzer показывает группу (`"Human: O+ K- Fy- Jk-"`), химреакции считают все кровяные реагенты суммарно (BloodBreakdown в центрифуге работает с любой группой).
- Админ-команда `bloodgroup` (list/get/set).

---

## 3. ZLEVELS — этажи, падения, проломы

**Файлы:** `Content.Shared/_Goobstation/ZLevels/{ZLevelSystem,ZLevelComponents}.cs`, `Content.Server/_Goobstation/ZLevels/{ZStackCommands,ZPvsSystem,ZFallSystem,ZFloorSystem,ZStairsSystem,ZElevatorSystem,ZAtmosSystem,ZLinkSystem,ZRangedSystem}.cs`, `Content.Client/_Goobstation/ZLevels/{ZLowerViewOverlay,ZViewSystem}.cs`, `Resources/Prototypes/_Goobstation/ZLevels/zlevels.yml`, шейдер `zlowerview.swsl`.

**Архитектура v2:** все этажи — отдельные `MapGrid` на **одной карте**, сдвинуты на `ZConfig.LevelStride = (0,512)` мировых единиц. Связь — `ZLevelGridComponent` (Below/Above/Level). У каждого этажа свои `GravityComponent`, `GridAtmosphereComponent`, `GasTileOverlayComponent`. Переход между этажами — смена родителя с тем же локальным XY, без телепортов между картами.

### ZConfig — все константы

| Константа | Значение | Назначение |
|---|---|---|
| `LevelStride` | (0,512) | вертикальный сдвиг этажа |
| `FallDelayMob/Thing` | 0.3с / 0.12с | задержка перед падением |
| `FallDamagePerLevel` | 12 | урон за этаж падения |
| `CrushDamage` | 8 | урон раздавливания стоящих внизу |
| `MaxFallLevels` | 4 | макс. пролёт падения |
| `FallFxTime` | 0.45с | анимация «упал сверху» |
| `GasPeriod/GasBudget/GasConductance` | 0.5с / 16 / 0.6 | газообмен |
| `ShootDownSpreadDeg/Reach` | 4° / 12 тайлов | стрельба сквозь проёмы |
| `FloorBudget` | 24 события/тик | проломы |
| `ViewRange` | 14 | дальность нижнего вида |

### ZFallSystem — падение

**Триггер:** моб/предмет на `ZOpening` с `OpenAir=true` (дыра или разбитое стекло) при наличии этажа ниже. Проверка раз в 0.1с.

**Исключения:** `ZNoFallComponent`, призраки, снаряды, контейнеры, weightless (космос/джетпак), пристёгнутые, анкорнутые.

**Падение:** проекция через цепочку этажей, пока под точкой проём; максимум 4 этажа.

**Урон при приземлении** (`Land`):
- Мобы: `12 × levels × rand(0.8–1.25)` Blunt → в среднем ~12/этаж, до ~60 за 4 этажа.
- Не-мобы: ×0.4.
- **Паралич**: `1.5 + levels` сек (до 5.5с на 4 этажах).
- **Замедление**: `TaserSlowdown` `5×levels` сек, множитель 0.55.
- **Отброс камеры** до 0.4×levels рад.
- **Раздавливание внизу**: все мобы в радиусе **0.8** от точки падения — `8×levels` урона + стан 1.5с («упал на голову»).
- **Хрупкое**: `ZFragileComponent` (BreakChance 0.6) — шанс `min(1, BreakChance×levels)` удалить объект, спавн `SpawnOnBreak`.
- Звук: громко внизу (vol 3 при levels>1), глухо наверху. Событие `ZLandedEvent` для интеграций.

### ZFloorSystem — проломы и стекло

- `TileChangedEvent`: тайл стал пустым на этаже с нижним соседом → очередь (24/тик).
- `Breach`: спавн `ZHoleAuto` + **Unanchor всех заякоренных** в радиусе 0.45 — оборудование «свободно падает», добивает ZFallSystem. Застройка тайла → авто-дыра удаляется.
- Стекло `ZGlassFloor`: `GlassHealth = 60` суммарного урона → `Broken`, `OpenAir=true` → падение/газ/пули.

### ZRangedSystem — стрельба вниз

- `GunShotEvent`: если точка прицела на проёме в пределах 12 тайлов и есть нижний этаж — каждый физический снаряд телепортируется на нижний этаж с разбросом ±4° и скоростью ≥15. Хитскан не затрагивается; целое стекло держит 60 HP.

### ZStairsSystem

- `ZStairs` anchored-фикстура; коллизия с мобом → телепорт на соседний этаж с сохранением скорости, cooldown 1с, тащимое едет следом. Случайно наступил → мгновенный переход (дыра/вакуум под ногами).

### ZElevatorSystem

- Шахта = стопка гридов + `shaftId`. Состояния Idle/ClosingDoors/Moving/OpeningDoors.
- На каждом этаже в одном XY: `ZElevatorCar` (APC 3000), `ZElevatorShaftTile` (ZOpening Hole), `ZElevatorShaftDoor`, панели.
- **`Moving` = 2.5с на этаж**; во время движения тайлы шахты на всех этажах, кроме исходного, открыты — кто стоит у проёма, упадёт.
- Нет питания >12с в движении → аварийный возврат. Двери блокируются при движении, но тайл-дыра открыта.
- `Transfer` переносит всё незаанкоренное в радиусе 1.4 — NPC, предметы, мобы.

### ZAtmosSystem + ZLinkSystem — газ и кабели

- `OpenAir`-проёмы: перенос газа по давлению `clamp((pH−pL)/(pH+pL) × 0.6×step, 0, 0.45)` с сохранением молей/тепла; «тяга» при тепловом градиенте; утечка в вакуум до 0.4/шаг; дым/пена 30% за обработку.
- `ZVerticalPipe` (пары Up/Down): выравнивание реальных PipeNode, conductance 0.8, разница >0.5 кПа, до 50% за раз.
- `ZCableLink` (пара SMES): переброс заряда по разнице %, MaxTransfer 150 кДж/тик, КПД 0.95.
- **Итог:** пролом над газовым отсеком/плазмой/огнём = газовый обмен между этажами; можно перекачать ядовитый газ наверх.

### ZPvsSystem + ZLowerViewOverlay + ZViewSystem

- PVS нижнего этажа без `AddSessionOverride`: невидимый якорь на нижнем этаже + ViewSubscriber.
- Клиент рендерит нижний этаж **вторым viewport'ом** тем же глазом, шейдер `zlowerver` маскирует по проёмам (дыра — тёмный+blur, стекло — сильный blur, перила — светлее). `FlipY` при перевёрнутой картинке.

### Прототипы (`zlevels.yml`)

`ZHole`/`ZHoleAuto` (Hole, autoGenerated), `ZGlassFloor` (Damageable 60HP), `ZRailingEdge` (OpenAir=false — не падаешь и газ не идёт, но видно и можно стрелять), `ZStairsUp/Down`, `ZVerticalPipeUp/Down` (от GasPipeStraight), `ZCableLinkUp/Down` (от BaseSMES), `ZElevator*` (shaftId `main`, powerLoad 3000).

### Команды

```
zstack_add <gridNetId> [up|down] [copyfloor]   # новый этаж (copyfloor копирует тайлы)
zstack_link <lower> <upper> / zstack_info <grid>
zstack_go <up|down>                            # телепорт на этаж
zfloor_breach <grid> <x> <y> [radius]          # вырезать тайлы кругом (Fun)
```

---

## 4. ПРОЧИЕ СМЕРТЕЛЬНЫЕ ФАКТОРЫ

### Атмосфера

- **Удушье** (`RespiratorSystem`): вдох/выдох 2с; без O2/яд/вакуум `Asphyxiation` каждый цикл, восстановление Saturation −1.0. ~10–15с без воздуха → смерть. Дебрейнед ×4.5 урона.
- **Температура** (`TemperatureSystem.Damage`): жара от 325K, холод от 260K (органики) / 0K. Космос ~2.7K → cold-урон огромный, мгновенная смерть. Тик 1с, `ignoreResistances`. Тело 310K.
- **Баротравма** (`BarotraumaSystem`): <30 кПа → постоянный Blunt+Heat (~5.5/с у органиков); >320 кПа → до 12× базы. Защита только PressureProtection-экипировкой.
- **Радиация** (`RadiationSystem`): `rads = Intensity/dist − 0.07×(dist−15)`; урон = сырые рад как Damage/с — 100 рад/с = 100 урона/с у сингулярности.

### Падение и столкновения

- Обычные гуманоиды **НЕ получают урон от падения по гравитации** — `DamageOnHighSpeedImpact` есть только у структур/предметов/боргов/guardian/chitinid/tajaran (мин. 20 м/с).
- **ChasmSystem**: падение в пропасть → `ChasmFallingComponent` → сущность **удаляется** через DeletionTime (Lavaland может отменить).
- ZLevels-падения — единственный способ «настоящего» урона от высоты для игроков.

### Взрывы (ваниль + патч)

- `damagePerIntensity` ×1.6 (Inferno-патч). `tileBreakChance` линейно до 0.5 на intensity 10–30, reroll до 20 — пробивает несколько слоёв.
- Тяжёлые: **HardBomb** 30/30/12 + Structural 64; **PowerSink** 24/24/24 + Structural 48; **MaxCapBomb** 14/14/7 + Structural 140; FireBomb 1500K + 2 fireStacks.

### HardcoreMedical (`_Goobstation/HardcoreMedical`, cvar `HardMedCVars.Enabled`)

- **Пневмоторакс**: колющий ≥8 в грудь (или blast ≥35) → стамина 0, Asphyxiation растёт, по таймеру **Asphyxiation 400 = смерть**. Лечение: надрез (5с, +кровотечение) + дренаж (4с, −40).
- **Сепсис**: Slash+Piercing ≥3 от инфекционных атакеров (50%) или грязная тряпка (70%). Стадии ~300с: лихорадка → некроз → **септический шок**: отваливается конечность, delirium, Poison 0.5/с → **Asphyxiation 400**. Лечение: Spaceacillin ≥5 (до стадии 2) или ампутация+cautery.
- **Декомпрессионная болезнь**: <20 кПа → накопление; повторное давление ≥60 кПа → болезнь: замедление, стагнация, слепота, паралич. **Stroke**: с 150с шанс растёт, с 300с гарантирован — паралич 45с + Asphyxiation 70/300 (фатально по cvar) + Cellular 40. Лечение только гипербарической камерой ≥180 кПа 10с.

### Ultrakill (`_Ultrakill`)

NPC: Filth (Piercing 30), Stray/Schism/Soldier (пентагон-залп 6 снарядов), **Ferryman** — самый опасный: 8 типов атак, урон 15–40, lightning-страйк 40 Heat по площади 1.5, сплэш 23, отбросы до 8. Soldier полностью иммунен к взрывам.

### Прочее

- `_DV/Weather` Ashfall: Heat 4 за тик всем под открытым небом без `WeatherImmune`.
- `_Goobstation/Ussp`, `_OSOU/Negotiator` — не смертельны сами по себе.

---

## 5. СВОДКА: что убивает быстрее всего

| Фактор | Время до смерти | Механика |
|---|---|---|
| Взрыв в упор (Inferno-патч ×1.6) | мгновенно | Heat до 160 + ванильный урон |
| ZLevels падение с 4 этажей | ~5с паралич + ~60 Blunt | 12/этаж + crush 32 внизу |
| Космос (без скафетра) | ~10–15с | удушье + холод + баротравма |
| Радиация у сингулярности | секунды | 1 рад = 1 урон/с |
| Переливание чужой крови (r=12) | ~1–2 мин | Poison+Asphyx ~1.7/с суммарно |
| Пневмоторакс/сепсис/DCS stroke | минуты | Asphyxiation 300–400 фатально |
| Inferno-горение | ~10–30с | до ~50 Heat/с с соседями |
| Баротравма >320 кПа | ~10–20с | до 12× базового Blunt |

### Комбо-смерти

1. **Пролом над лифтовой шахтой** → падение на этаж ниже → crush по стоящим там.
2. **Пролом над газовым отсеком** → газообмен → удушье/плазма/огонь наверху.
3. **ZGlassFloor (60 HP) под ногами** → пуля/крошение → падение.
4. **Взрыв на нижнем этаже** → Inferno-тление поджигает проломленную зону → падение + горение.
5. **Переливание без тест-кита** → гемолитическая реакция → Asphyxiation-урон → добивание любым факторы выше.
