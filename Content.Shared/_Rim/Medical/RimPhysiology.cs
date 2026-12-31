// Непрерывная физиология. Никаких порогов "выше 15% - всё хорошо": каждая величина тянет следующую.
#nullable enable
using System;
using System.Collections.Generic;

namespace Content.Shared._Rim.Medical;

public enum RimRhythm : byte { Sinus, Fibrillation, Asystole }

public enum RimShock : byte { None, Hypovolemic, Cardiogenic, Obstructive, Septic, Neurogenic }

public sealed partial class RimBodyState
{
    private const float BloodMl = 5000;

    // круг кровообращения
    public float BloodLevel = 1;         // в сосудах, 0..1
    public float HeartRate = 75, Pressure = 93, SpO2 = 0.98f, Temperature = 36.8f;
    public RimRhythm Rhythm = RimRhythm.Sinus;
    public RimShock Shock;

    // скрытые накопители
    public float PoolSkull, PoolPericardium, PoolThoraxR, PoolThoraxL, PoolAbdomen;  // мл
    public float AirRight, AirLeft;      // пневмоторакс 0..1
    public bool OpenChestRight, OpenChestLeft;
    public float Swelling;               // отёк мозга 0..1
    public float BrainHypoxia, BrainDamage;
    public float AirDeficit;             // нечем дышать снаружи
    public float Toxin, Radiation, Cellular;
    public float Sepsis;                 // 0..1
    public float Painkiller, Antibiotic, Adrenaline, Anesthesia, CprTime;
    public float AdrenalineReserve = 1f, WillpowerGrace, DownedTime;
    public bool IsDowned;
    public float Nutrition = 1;          // задаёт игра по голоду
    public bool Dead;
    public string? DeathCause;

    private float _hypotensionTime, _desaturationTime;
    private float _cardiacArrestTime;

    /// <summary>Мл крови, ушедшей наружу с прошлого съёма: игра отнимает их у кровотока и льёт лужу.</summary>
    public float PendingLossMl;

    public float CollapseRight => AirRight + PoolThoraxR / 1500f;
    public float CollapseLeft => AirLeft + PoolThoraxL / 1500f;
    public float Tamponade => Math.Clamp(PoolPericardium / 250f, 0, 1);
    public float IntracranialPressure => 10 + PoolSkull * 0.35f + Swelling * 35;
    public float EffectiveBlood => Species.Blood ? BloodLevel : 1;
    /// <summary>Доля крови, скопившейся в полостях: в кровотоке её нет, но и лужи от неё не будет.</summary>
    public float InternalBlood => (PoolThoraxR + PoolThoraxL + PoolPericardium + PoolAbdomen + PoolSkull) / BloodMl;
    public bool Arrest => Species.Heart && Rhythm != RimRhythm.Sinus;

    private bool ApplySystemic(string type, float amount)
    {
        switch (type)
        {
            case "Asphyxiation": if (Species.Breathes) AirDeficit = Math.Min(1, AirDeficit + amount / 60f); return true;
            case "Poison": if (Species.Systemic) Toxin = Math.Min(1.2f, Toxin + amount / 100f); return true;
            case "Radiation": if (Species.Systemic) Radiation = Math.Min(1.2f, Radiation + amount / 120f); return true;
            case "Cellular": Cellular = Math.Min(1.2f, Cellular + amount / 150f); return true;
            case "Bloodloss": return true; // считается по настоящему объёму крови
            default: return false;
        }
    }

    public float Pain
    {
        get
        {
            if (Species.Pain <= 0)
                return 0;

            var pain = 0f;
            foreach (var i in Injuries)
            {
                var part = Parts[i.Part];
                var k = i.Type switch
                {
                    RimInjuryType.Burn or RimInjuryType.Chemical => 1.3f,
                    RimInjuryType.Fracture => i.Fixed ? 0.4f : i.Splinted ? 0.8f : 1.8f,
                    RimInjuryType.Bruise => 0.5f,
                    RimInjuryType.Scar => 0.15f,
                    RimInjuryType.Missing => i.Repaired ? 0.1f : Math.Max(0.3f, 1 - i.Age / 600f),
                    RimInjuryType.Incision => 0.8f,
                    _ => 1f,
                };
                var severity = i.Type == RimInjuryType.Missing ? Math.Min(i.Severity, 30) : i.Severity;
                // мозг сам боли не чувствует
                var nerves = part.Kind == RimKind.Nerve ? 1.6f : part.Cavity == RimCavity.Skull ? 0.2f : 1f;
                pain += severity * k * nerves * i.Weight * (i.Dressing > 0 ? 0.75f : 1f) + i.Bacteria * 8;
            }

            foreach (var time in Tourniquets.Values)
                pain += 8 + time / 20f;

            var relief = Math.Clamp(Painkiller + Anesthesia + Adrenaline * 0.28f + (WillpowerGrace > 0f ? 0.35f : 0f), 0, 0.95f);
            return Math.Clamp(pain / 120f * Species.Pain * (1 - relief), 0, 1);
        }
    }

    public float Consciousness
    {
        get
        {
            if (Dead || Arrest)
                return 0;

            var c = Math.Max(0, Capacity(RimCap.Brain) - BrainDamage);
            if (Species.Blood)
                c *= Smooth(Pressure - (IntracranialPressure - 10), 30, 70);
            c *= 1 - BrainHypoxia;
            c *= 1 - Math.Max(0, Pain - 0.15f) * 0.75f;
            c *= Species.Machine
                ? (1 - Smooth(Temperature, 60, 80)) * Smooth(Capacity(RimCap.Pumping), 0, 0.3f) // перегрев и питание
                : Smooth(Temperature, 28, 35) * (1 - Smooth(Temperature, 40, 43) * 0.7f);
            c *= 1 - Math.Clamp(Toxin, 0, 1) * 0.75f;
            c *= 1 - Math.Clamp(Radiation, 0, 1) * 0.4f;
            c *= 1 - Math.Clamp(Sepsis - 0.3f, 0, 1) * 0.8f;
            c *= 1 - Anesthesia;
            return Math.Clamp(c, 0, 1);
        }
    }

    public float Moving
    {
        get
        {
            var legs = Capacity(RimCap.Moving);
            var effort = Math.Min(1, Consciousness + 0.2f) * (1 - Pain * 0.35f);
            // с дырявыми лёгкими и малокровием далеко не убежишь
            var oxygen = Smooth(SpO2, 0.6f, 0.95f) * Smooth(EffectiveBlood, 0.45f, 0.85f);
            return legs * effort * (0.35f + 0.65f * oxygen);
        }
    }

    public float Manipulation => Capacity(RimCap.Manipulation) * Math.Min(1, Consciousness + 0.25f) * (1 - Pain * 0.3f);
    public bool Downed => !Dead && (Arrest || IsDowned);
    public bool DownedByPain => !Dead && !Arrest && IsDowned && Consciousness >= 0.28f;

    /// <summary>Естественный выброс адреналина на резкую травму, не дающий нелепо падать от пары ударов.</summary>
    public bool TriggerAcuteAdrenaline(float damageAmount)
    {
        if (Dead || Arrest || IsDowned || !Species.Heart || Species.Pain <= 0.2f
            || AdrenalineReserve < 0.18f || damageAmount < 12f)
            return false;

        var burst = MathF.Min(AdrenalineReserve, Math.Clamp(damageAmount / 60f, 0.20f, 0.55f));
        AdrenalineReserve = MathF.Max(0f, AdrenalineReserve - burst);
        Adrenaline = MathF.Min(1f, Adrenaline + burst * 1.15f);
        return burst >= 0.24f;
    }

    /// <summary>Окно волевого рывка: не даёт тику _Rim немедленно уронить персонажа обратно в крит.</summary>
    public void GrantWillpowerSurge(float seconds = 8f)
    {
        if (Dead || Arrest || Capacity(RimCap.Brain) - BrainDamage <= 0.12f)
            return;

        WillpowerGrace = MathF.Max(WillpowerGrace, seconds);
        Adrenaline = MathF.Max(Adrenaline, 0.85f);
        IsDowned = false;
        DownedTime = 0f;
    }

    /// <summary>Обновляет флаг крита с гистерезисом, исключая дёрганье туда-сюда на границе порога.</summary>
    public void EvaluateDowned(float dt = 0f)
    {
        if (Dead)
        {
            IsDowned = false;
            DownedTime = 0f;
            return;
        }

        if (Arrest)
        {
            IsDowned = true;
            DownedTime += dt;
            return;
        }

        var c = Consciousness;
        var p = Pain;

        if (WillpowerGrace > 0f)
        {
            if (c < 0.14f)
            {
                WillpowerGrace = 0f;
                IsDowned = true;
                DownedTime = 0f;
            }
            return;
        }

        if (!IsDowned)
        {
            if (c < 0.28f || p >= 0.88f)
            {
                IsDowned = true;
                DownedTime = 0f;
            }
        }
        else
        {
            DownedTime += dt;
            var adrenalineWake = Adrenaline >= 0.72f && c >= 0.30f && p <= 0.82f;
            var naturalWake = DownedTime >= 2.5f && c >= 0.36f && p <= 0.76f;
            if (adrenalineWake || naturalWake)
            {
                IsDowned = false;
                DownedTime = 0f;
            }
        }
    }

    private static float Smooth(float value, float zero, float one) => Math.Clamp((value - zero) / (one - zero), 0, 1);

    private static float Toward(float value, float target, float rate) =>
        value < target ? Math.Min(target, value + rate) : Math.Max(target, value - rate);

    private void Pool(RimCavity cavity, float ml)
    {
        switch (cavity)
        {
            case RimCavity.ThoraxRight: PoolThoraxR = Math.Min(2000, PoolThoraxR + ml); break;
            case RimCavity.ThoraxLeft: PoolThoraxL = Math.Min(2000, PoolThoraxL + ml); break;
            case RimCavity.Pericardium: PoolPericardium = Math.Min(400, PoolPericardium + ml); break;
            case RimCavity.Skull: PoolSkull = Math.Min(150, PoolSkull + ml * 0.15f); break;
            case RimCavity.Abdomen: PoolAbdomen += ml; break;
        }
    }

    private void InjureCirculation(int part, RimInjuryType type, float severity)
    {
        var p = Parts[part];
        if (p.Cavity == RimCavity.Skull && p.Kind == RimKind.Organ)
            Swelling = Math.Min(1, Swelling + severity / 120f);

        if (type is not (RimInjuryType.Stab or RimInjuryType.Cut) || !Species.Breathes)
            return;

        // дыра в грудной стенке или в самом лёгком впускает воздух в плевру
        var lung = p.Cavity is RimCavity.ThoraxRight or RimCavity.ThoraxLeft && p.Kind == RimKind.Organ;
        var wall = p.Region == "Chest" && p.Shell && p.Kind is RimKind.Skin or RimKind.Muscle && severity >= 6;
        if (!lung && !wall)
            return;

        var right = lung ? p.Cavity == RimCavity.ThoraxRight : p.X < 0 || p.X == 0 && Roll() < 0.5f;
        var air = severity / (lung ? 60f : 120f);
        if (right)
        {
            AirRight = Math.Min(1, AirRight + air);
            OpenChestRight |= severity >= 8;
        }
        else
        {
            AirLeft = Math.Min(1, AirLeft + air);
            OpenChestLeft |= severity >= 8;
        }
    }

    /// <summary>Сколько мл/с течёт из раны прямо сейчас.</summary>
    public float Bleeding(RimInjury i)
    {
        if (!Species.Blood || i.Repaired)
            return 0;

        var part = Parts[i.Part];
        var portion = Math.Clamp(i.Severity / MaxHp(i.Part), 0, 1);
        var flow = i.Type switch
        {
            RimInjuryType.Cut => part.Flow * portion + i.Severity * 0.04f,
            RimInjuryType.Stab => part.Flow * portion * 0.9f + i.Severity * 0.03f,
            RimInjuryType.Missing => part.Sever ? 25f : part.Flow * 0.6f + 0.5f,
            RimInjuryType.Bruise when part.Kind is RimKind.Organ or RimKind.Vessel => part.Flow * portion * 0.3f + i.Severity * 0.02f,
            RimInjuryType.Fracture when part.Sever => 0.4f,
            RimInjuryType.Incision => 0.3f,
            _ => 0f,
        };

        var artery = flow > 4;
        flow *= 1 - i.Clot;

        var internalBleed = part.Cavity != RimCavity.None;
        if (!internalBleed)
        {
            // бинт отлично держит капилляры и почти не держит артерию
            var hold = i.Dressing * (1 - Math.Clamp(i.Soak, 0, 1)) * (artery ? 0.35f : 0.95f);
            if (i.Packed)
                hold = Math.Max(hold, artery ? 0.75f : 0.95f);
            flow *= 1 - hold;
        }

        if (part.Limb && Tourniquets.ContainsKey(part.Region))
            flow *= 0.03f;

        return flow * Species.Bleed * Math.Clamp(Pressure / 93f, 0, 1.3f);
    }

    public float BleedRate
    {
        get
        {
            var sum = 0f;
            foreach (var i in Injuries)
                sum += Bleeding(i);
            return sum;
        }
    }

    private void TickBleeding(float dt)
    {
        foreach (var i in Injuries)
        {
            var flow = Bleeding(i);
            var part = Parts[i.Part];
            // сгусток образуется тем медленнее, чем сильнее поток; холод ломает свёртывание
            var clotting = 0.012f / (1 + flow * flow) * Smooth(Temperature, 30, 36.5f);
            if (i.Type == RimInjuryType.Missing && !Tourniquets.ContainsKey(part.Region))
                clotting *= 0.1f;
            i.Clot = Math.Min(1, i.Clot + clotting * dt);

            if (flow <= 0)
                continue;

            var ml = flow * dt;
            if (part.Cavity != RimCavity.None)
            {
                Pool(part.Cavity, ml);
                BloodLevel -= ml / BloodMl;
            }
            else
            {
                PendingLossMl += ml;
                BloodLevel -= ml / BloodMl; // игра перезапишет настоящим значением кровотока
                if (i.Dressing > 0)
                    i.Soak += ml / (i.Packed ? 500f : 200f);
            }
        }

        BloodLevel = Math.Clamp(BloodLevel, 0, 1);
    }

    private void TickInfection(float dt)
    {
        var immunity = (0.4f + 0.6f * Capacity(RimCap.Filtration)) * (0.5f + 0.5f * Nutrition)
                       * Smooth(Pressure, 40, 80) * (1 - Math.Clamp(Radiation, 0, 0.8f));
        var load = 0f;

        foreach (var i in Injuries.ToArray())
        {
            if (!Injuries.Contains(i) || Species.Infection <= 0)
                continue;

            var part = Parts[i.Part];
            if (i.Open && !i.Repaired)
            {
                // открытая рана может заразиться в любой момент, а не один раз
                if (!i.Protected)
                    i.Bacteria += 0.00004f * Species.Infection * dt;
                else if (i.Soak >= 1)
                    i.Bacteria += 0.0001f * Species.Infection * dt;
            }

            if (i.Bacteria <= 0)
                continue;

            var medium = 1 + (i.Foreign ? 1.2f : 0) + (i.Soak >= 1 ? 0.8f : 0) + (Tourniquets.ContainsKey(part.Region) ? 1 : 0);
            var growth = 0.0036f * i.Virulence * medium * i.Bacteria * (1 - i.Bacteria);
            var clearance = 0.0038f * immunity * (0.02f + i.Bacteria) + Antibiotic * 0.006f * (0.05f + i.Bacteria);
            i.Bacteria = Math.Clamp(i.Bacteria + (growth - clearance) * dt, 0, 1);
            load += Math.Max(0, i.Bacteria - 0.35f);

            // некроз
            if (i.Bacteria > 0.85f && i.Type != RimInjuryType.Missing)
            {
                i.Severity += 0.03f * dt;
                if (Damage(i.Part) >= MaxHp(i.Part) && part.Kind != RimKind.Skin)
                    Destroy(i.Part);
            }
        }

        Sepsis = Toward(Sepsis, Math.Clamp(load, 0, 1), 0.003f * dt);
    }

    private void TickHeart(float dt)
    {
        var pump = Species.Heart ? Capacity(RimCap.Pumping) : 1;
        var preload = Species.Blood ? Smooth(BloodLevel - Math.Max(0, AirRight + AirLeft - 0.9f) * 0.4f, 0.3f, 0.9f) : 1;
        var stroke = pump * preload * (1 - Tamponade);
        var brain = Capacity(RimCap.Brain);
        var spine = Math.Min(1, Math.Max(0, brain * 1.2f));

        // компенсация: сердце частит, сосуды сжимаются
        var deficit = Math.Clamp((93 - Pressure) / 50f, 0, 1);
        var rateTarget = 75 + 85 * deficit * spine + Pain * 30 + Math.Max(0, Temperature - 37) * 12 + Adrenaline * 40;
        if (Temperature < 34)
            rateTarget -= (34 - Temperature) * 7;
        HeartRate = Toward(HeartRate, Math.Clamp(rateTarget, 30, 180), 8 * dt);

        if (!Species.Heart)
            return;

        if (Rhythm != RimRhythm.Sinus)
        {
            Pressure = CprTime > 0 ? 35 * preload * (1 - Tamponade) : 0;
            return;
        }

        var filling = HeartRate > 150 ? 150 / HeartRate : 1; // при сильной тахикардии желудочки не успевают наполниться
        var output = stroke * HeartRate / 75f * filling;
        var tone = 1 + 0.45f * deficit * spine - 0.55f * Sepsis - (1 - spine) * 0.4f + Adrenaline * 0.25f - Anesthesia * 0.1f;
        var target = Math.Clamp(93 * MathF.Pow(Math.Max(0, output), 0.8f) * Math.Max(0.2f, tone), 0, 180);
        Pressure = Toward(Pressure, target, 7 * dt);

        _hypotensionTime = Pressure < 32 ? _hypotensionTime + dt : 0;
        _desaturationTime = SpO2 < 0.55f ? _desaturationTime + dt : 0;

        if (pump <= 0.05f || BloodLevel < 0.38f || Tamponade >= 0.98f)
            Rhythm = RimRhythm.Asystole;
        else if (_hypotensionTime > 30 || _desaturationTime > 40 || Temperature < 28)
            Rhythm = RimRhythm.Fibrillation;

        if (Rhythm != RimRhythm.Sinus)
            HeartRate = 0;
    }

    private void DetectShock()
    {
        Shock = RimShock.None;
        if (!Species.Blood || Pressure >= 68 && !Arrest)
            return;

        if (Tamponade > 0.4f || AirRight > 0.7f || AirLeft > 0.7f) Shock = RimShock.Obstructive;
        else if (BloodLevel < 0.75f) Shock = RimShock.Hypovolemic;
        else if (Species.Heart && Capacity(RimCap.Pumping) < 0.5f) Shock = RimShock.Cardiogenic;
        else if (Sepsis > 0.3f) Shock = RimShock.Septic;
        else if (Capacity(RimCap.Brain) < 0.5f) Shock = RimShock.Neurogenic;
    }

    public void Tick(float dt)
    {
        if (Dead)
            return;

        Painkiller = Math.Max(0, Painkiller - dt / 240f);
        Antibiotic = Math.Max(0, Antibiotic - dt / 300f);
        Adrenaline = Math.Max(0, Adrenaline - dt / 60f);
        Anesthesia = Math.Max(0, Anesthesia - dt / 420f);
        CprTime = Math.Max(0, CprTime - dt);
        WillpowerGrace = Math.Max(0, WillpowerGrace - dt);
        if (!IsDowned && Pain < 0.25f && Adrenaline < 0.12f)
            AdrenalineReserve = Math.Min(1f, AdrenalineReserve + dt / 90f);
        foreach (var region in new List<string>(Tourniquets.Keys))
        {
            Tourniquets[region] += dt;
            // семь минут без крови - ткани начинают умирать
            if (Tourniquets[region] > 420)
                Ischemia(region, dt);
        }

        TickBleeding(dt);

        // без свежего кровотечения кровь из полостей понемногу всасывается
        var inside = false;
        foreach (var i in Injuries)
            inside |= Parts[i.Part].Cavity != RimCavity.None && Bleeding(i) > 0.05f;
        if (!inside)
        {
            PoolThoraxR = Math.Max(0, PoolThoraxR - 0.3f * dt);
            PoolThoraxL = Math.Max(0, PoolThoraxL - 0.3f * dt);
            PoolAbdomen = Math.Max(0, PoolAbdomen - 0.4f * dt);
        }

        // открытый пневмоторакс нарастает, закрытый понемногу рассасывается
        AirRight = Math.Clamp(AirRight + (OpenChestRight ? 0.008f : -0.0008f) * dt, 0, 1);
        AirLeft = Math.Clamp(AirLeft + (OpenChestLeft ? 0.008f : -0.0008f) * dt, 0, 1);

        var ventilation = Species.Breathes ? Capacity(RimCap.Breathing) * (1 - AirDeficit) * (1 - Anesthesia * 0.2f) : 1;
        // кривая насыщения: половина вентиляции ещё терпима, пятая часть - уже нет
        var saturation = 0.98f * (1 - MathF.Exp(-4.5f * ventilation)) / (1 - MathF.Exp(-4.5f));
        SpO2 = Toward(SpO2, Math.Clamp(saturation, 0, 0.99f), 0.025f * dt);
        AirDeficit = Math.Max(0, AirDeficit - 0.01f * dt);

        TickHeart(dt);
        // Once the heart stops, CPR can keep perfusing the brain. Without CPR, however,
        // the patient must not remain indefinitely in a reversible arrest state.
        if (Arrest && CprTime <= 0)
            _cardiacArrestTime += dt;
        else if (!Arrest)
            _cardiacArrestTime = 0;
        TickInfection(dt);

        // доставка кислорода мозгу = давление против ВЧД × насыщение × объём крови
        var perfusion = Species.Heart ? Smooth(Pressure - (IntracranialPressure - 10), 5, 62) : 1;
        if (Arrest && CprTime > 0)
            perfusion = 0.4f;
        var oxygen = perfusion * Smooth(SpO2, 0.2f, 0.85f) * (Species.Blood ? Smooth(BloodLevel, 0.2f, 0.65f) : 1);
        if (!Species.Breathes && !Species.Blood)
            oxygen = 1;

        if (oxygen < 0.72f)
            BrainHypoxia = Math.Min(1, BrainHypoxia + (0.72f - oxygen) * 0.035f * dt);
        else
            BrainHypoxia = Math.Max(0, BrainHypoxia - 0.003f * dt);
        // долгое голодание оставляет необратимый след
        BrainDamage = Math.Max(BrainDamage, (BrainHypoxia - 0.45f) * 0.6f);

        Swelling = Math.Max(0, Swelling - 0.0006f * dt);

        var filtration = Capacity(RimCap.Filtration);
        Toxin = Math.Max(0, Toxin - 0.0035f * filtration * Toxin * dt - 0.0004f * filtration * dt);
        Toxin += (1 - filtration) * 0.0008f * dt * (Species.Systemic ? 1 : 0);
        Radiation = Math.Max(0, Radiation - 0.0004f * dt);

        var burns = 0f;
        foreach (var i in Injuries)
        {
            if (i.Type == RimInjuryType.Burn)
                burns += i.Severity;
        }
        burns = Math.Clamp(burns / 150f, 0, 1);
        if (burns > 0.25f && Species.Blood)
        {
            var plasma = burns * 1.5f * dt; // ожоговая болезнь: плазма уходит в ткани
            PendingLossMl += plasma;
            BloodLevel = Math.Max(0, BloodLevel - plasma / BloodMl);
        }

        var temperature = 36.8f + Sepsis * 3.5f - (1 - Smooth(BloodLevel, 0.4f, 0.9f)) * 3 - burns * 2;
        if (Species.Machine)
            temperature = 36.8f + (1 - Capacity(RimCap.Breathing)) * 55; // у машины "дыхание" - это охлаждение
        Temperature = Toward(Temperature, temperature, (Species.Machine ? 0.2f : 0.01f) * dt);

        TickWounds(dt);
        DetectShock();
        CheckDeath();
    }

    private void Ischemia(string region, float dt)
    {
        for (var p = 0; p < Parts.Length; p++)
        {
            if (Parts[p].Region != region || Parts[p].Kind != RimKind.Muscle || IsMissing(p))
                continue;
            var injury = Injuries.Find(i => i.Part == p && i.Type == RimInjuryType.Bruise)
                         ?? AddInjury(p, RimInjuryType.Bruise, 0.1f);
            injury.Severity += 0.02f * dt;
        }
    }

    /// <summary>Только для принудительного воскрешения извне (админ, ритуалы). Раны остаются.</summary>
    public void Revive()
    {
        Dead = false;
        DeathCause = null;
        Rhythm = RimRhythm.Sinus;
        BrainHypoxia = 0.3f;
        BrainDamage = Math.Min(BrainDamage, 0.6f);
        Toxin = Math.Min(Toxin, 0.8f);
        Radiation = Math.Min(Radiation, 0.8f);
        Cellular = Math.Min(Cellular, 0.8f);
        Pressure = 60;
        IsDowned = false; DownedTime = 0; WillpowerGrace = 4f;
    }

    public void CheckDeath()
    {
        if (Dead)
            return;

        if (InstantDeathCause() is { } instantCause) Die(instantCause);
        else if (_cardiacArrestTime >= 20) Die("остановка сердца");
        else if (Capacity(RimCap.Brain) - BrainDamage <= 0.02f) Die("разрушение мозга");
        else if (BrainHypoxia >= 1) Die(DescribeHypoxia());
        else if (Toxin >= 1.1f) Die("отравление");
        else if (Radiation >= 1) Die("лучевая болезнь");
        else if (Cellular >= 1) Die("клеточное разрушение");
    }

    /// <summary>
    /// Returns a cause for injuries that are immediately unsurvivable in the Rim anatomy model.
    /// Fractions are HP-weighted so a tiny vessel does not count as much as a whole organ.
    /// </summary>
    private string? InstantDeathCause()
    {
        static bool Has(string name, params string[] tokens)
        {
            foreach (var token in tokens)
            {
                if (name.Contains(token, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        var brain = DestroyedFraction(part => part.Kind == RimKind.Organ && part.Region == "Head"
                                               && (part.Functions.Exists(f => f.Cap == RimCap.Brain)
                                                   || Has(part.Name, "мозг", "brain", "мозжеч"))
                                               && !Has(part.Name, "оболон", "artery", "артер"));
        if (brain > 0.35f)
            return "разрушение более половины мозга";

        var brainstem = DestroyedFraction(part => part.Kind == RimKind.Organ
                                                  && Has(part.Name, "продолговат", "варолиев мост", "brainstem", "medulla", "pons"));
        if (brainstem > 0.10f)
            return "разрушение ствола мозга";

        var heart = DestroyedFraction(part => part.Kind == RimKind.Organ
                                              && (part.Cavity == RimCavity.Pericardium
                                                  || Has(part.Name, "сердц", "heart", "миокард", "myocard")));
        if (heart > 0.35f)
            return "разрушение более половины сердца";

        var myocardium = DestroyedFraction(part => Has(part.Name, "миокард", "myocard", "сердечная мышца", "cardiac muscle"));
        if (myocardium > 0.25f)
            return "разрушение миокарда";

        var liver = DestroyedFraction(part => part.Kind == RimKind.Organ
                                              && Has(part.Name, "печен", "liver", "hepatic"));
        if (liver > 0.60f)
            return "разрушение печени";

        var lungs = DestroyedFraction(part => part.Kind == RimKind.Organ
                                              && Has(part.Name, "лёгк", "легк", "lung", "air sac", "воздушный мешок"));
        if (lungs > 0.55f)
            return "разрушение более трёх четвертей лёгких";

        // A fracture or penetrating injury to C1-C4 can interrupt the medulla or high spinal cord.
        for (var i = 0; i < Parts.Length; i++)
        {
            var part = Parts[i];
            var upperCervical = part.Region == "Neck"
                                && Has(part.Name, "атлант", "эпистрофей", "axis", "c1", "c2", "c3", "c4");
            if (upperCervical && Damage(i) > 0)
                return "повреждение C1–C4";
        }

        var cervicalCord = DestroyedFraction(part => part.Region == "Neck" && part.Kind == RimKind.Nerve
                                                     && Has(part.Name, "спинной мозг", "cervical spinal cord"));
        if (cervicalCord > 0.25f)
            return "разрушение шейного отдела спинного мозга";

        // Complete rupture of a major vessel is treated as immediately fatal in this game model.
        if (AnyPartDestroyed(part => part.Kind == RimKind.Vessel
                                     && Has(part.Name, "аорт", "aorta", "полая вена", "vena cava"), 0.40f))
            return "разрыв аорты или полой вены";

        if (PairedVesselDestroyed("сонная артер", "carotid artery", 0.50f))
            return "разрыв обеих сонных артерий";
        if (PairedVesselDestroyed("позвоночная артер", "vertebral artery", 0.50f))
            return "разрыв обеих позвоночных артерий";
        if (PairedVesselDestroyed("лёгочн", "легочн", "pulmonary vein", 0.50f))
            return "разрыв лёгочных вен";

        if (DestroyedFraction(part => part.Kind == RimKind.Organ
                                      && Has(part.Name, "трахея", "trachea")) > 0.50f)
            return "разрушение трахеи";

        if (DestroyedFraction(part => part.Kind == RimKind.Vessel
                                      && Has(part.Name, "лёгочный ствол", "легочный ствол", "pulmonary trunk")) > 0.50f)
            return "разрушение лёгочного ствола";

        if (DestroyedFraction(part => part.Kind == RimKind.Organ
                                      && Has(part.Name, "селезён", "селезен", "spleen")) > 0.70f)
            return "разрушение селезёнки";

        if (BloodLevel <= 0.15f)
            return "критическая кровопотеря";
        if (IntracranialPressure >= 32)
            return "вклинение мозга";
        if (Tamponade >= 0.70f)
            return "тампонада сердца";
        if (CollapseRight >= 0.80f && CollapseLeft >= 0.80f)
            return "двустороннее спадение лёгких";

        return null;
    }

    private float DestroyedFraction(Func<RimPart, bool> matches)
    {
        var total = 0f;
        var destroyed = 0f;
        for (var i = 0; i < Parts.Length; i++)
        {
            var part = Parts[i];
            if (!matches(part))
                continue;

            var hp = MaxHp(i);
            total += hp;
            destroyed += Math.Clamp(Damage(i), 0, hp);
        }

        return total <= 0 ? 0 : destroyed / total;
    }

    private bool AnyPartDestroyed(Func<RimPart, bool> matches, float threshold)
    {
        for (var i = 0; i < Parts.Length; i++)
        {
            if (!matches(Parts[i]))
                continue;

            var hp = MaxHp(i);
            if (hp > 0 && Damage(i) / hp > threshold)
                return true;
        }

        return false;
    }

    private bool PairedVesselDestroyed(string firstToken, string secondToken, float threshold)
    {
        return PairedVesselDestroyed(firstToken, secondToken, string.Empty, threshold);
    }

    private bool PairedVesselDestroyed(string firstToken, string secondToken, string thirdToken, float threshold)
    {
        var leftTotal = 0f;
        var leftDamage = 0f;
        var rightTotal = 0f;
        var rightDamage = 0f;
        for (var i = 0; i < Parts.Length; i++)
        {
            var part = Parts[i];
            var name = part.Name;
            if (part.Kind != RimKind.Vessel || !(name.Contains(firstToken, StringComparison.OrdinalIgnoreCase)
                                                 || name.Contains(secondToken, StringComparison.OrdinalIgnoreCase)
                                                 || thirdToken.Length > 0 && name.Contains(thirdToken, StringComparison.OrdinalIgnoreCase)))
                continue;

            var hp = MaxHp(i);
            if (name.Contains("прав", StringComparison.OrdinalIgnoreCase)
                || name.Contains("right", StringComparison.OrdinalIgnoreCase))
            {
                rightTotal += hp;
                rightDamage += Math.Clamp(Damage(i), 0, hp);
            }
            else if (name.Contains("лев", StringComparison.OrdinalIgnoreCase)
                     || name.Contains("left", StringComparison.OrdinalIgnoreCase))
            {
                leftTotal += hp;
                leftDamage += Math.Clamp(Damage(i), 0, hp);
            }
        }

        return leftTotal > 0 && rightTotal > 0
               && leftDamage / leftTotal > threshold
               && rightDamage / rightTotal > threshold;
    }

    private string DescribeHypoxia()
    {
        if (Species.Heart && Capacity(RimCap.Pumping) < 0.2f) return "разрушение сердца";
        if (BloodLevel < 0.55f) return "кровопотеря";
        if (Tamponade > 0.6f) return "тампонада сердца";
        if (CollapseRight + CollapseLeft > 0.9f) return "напряжённый пневмоторакс";
        if (IntracranialPressure > 45) return "вклинение мозга";
        if (Sepsis > 0.5f) return "септический шок";
        return "гипоксия мозга";
    }

    private void Die(string cause)
    {
        Dead = true;
        DeathCause = cause;
        HeartRate = Pressure = 0;
        if (Species.Heart)
            Rhythm = RimRhythm.Asystole;
    }

    private void ResetPhysiology()
    {
        BloodLevel = 1; HeartRate = 75; Pressure = 93; SpO2 = 0.98f; Temperature = 36.8f;
        Rhythm = RimRhythm.Sinus; Shock = RimShock.None;
        PoolSkull = PoolPericardium = PoolThoraxR = PoolThoraxL = PoolAbdomen = PendingLossMl = 0;
        AirRight = AirLeft = Swelling = BrainHypoxia = BrainDamage = AirDeficit = 0;
        Toxin = Radiation = Cellular = Sepsis = Painkiller = Antibiotic = Adrenaline = Anesthesia = CprTime = 0;
        OpenChestRight = OpenChestLeft = false;
        _hypotensionTime = _desaturationTime = _cardiacArrestTime = 0;
        Dead = false;
        DeathCause = null;
    }
}
