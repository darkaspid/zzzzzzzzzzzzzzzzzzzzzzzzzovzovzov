// Лечение: каждое средство делает одно дело, операции идут по шагам.
#nullable enable
using System;
using System.Collections.Generic;

namespace Content.Shared._Rim.Medical;

public enum RimAction : byte
{
    Dressing, Pack, Tourniquet, Splint, ChestSeal, Decompress, Antiseptic, Antibiotic,
    Painkiller, Anesthetic, Adrenaline, Transfuse, Defibrillate, Cpr, Surgical, Diagnose,
}

public enum RimTool : byte { None, Incise, Clamp, Retract, Suture, Cauterize, Saw, Drill, SetBone, BoneGel, Drain }

public enum RimProcedure : byte
{
    Vessel, Organ, ForeignBody, Fixation, Debridement, Amputation, Craniotomy, Pericardiocentesis, ChestDrain, Closure,
}

public sealed class RimOperation
{
    public RimProcedure Procedure;
    public int Injury;    // 0 - операция на полости, а не на ране
    public int Step;
}

public sealed partial class RimBodyState
{
    public RimOperation? Operation;

    private static readonly Dictionary<RimProcedure, RimTool[]> Steps = new()
    {
        [RimProcedure.Vessel] = new[] { RimTool.Incise, RimTool.Retract, RimTool.Clamp, RimTool.Suture, RimTool.Cauterize },
        [RimProcedure.Organ] = new[] { RimTool.Incise, RimTool.Retract, RimTool.Clamp, RimTool.Suture, RimTool.Cauterize },
        [RimProcedure.ForeignBody] = new[] { RimTool.Incise, RimTool.Retract, RimTool.Clamp, RimTool.Cauterize },
        [RimProcedure.Fixation] = new[] { RimTool.Incise, RimTool.Retract, RimTool.SetBone, RimTool.BoneGel, RimTool.Cauterize },
        [RimProcedure.Debridement] = new[] { RimTool.Incise, RimTool.Retract, RimTool.Incise, RimTool.Cauterize },
        [RimProcedure.Amputation] = new[] { RimTool.Incise, RimTool.Clamp, RimTool.Saw, RimTool.Cauterize },
        [RimProcedure.Craniotomy] = new[] { RimTool.Incise, RimTool.Drill, RimTool.Retract, RimTool.Clamp, RimTool.Cauterize },
        [RimProcedure.Pericardiocentesis] = new[] { RimTool.Drain },
        [RimProcedure.ChestDrain] = new[] { RimTool.Incise, RimTool.Drain, RimTool.Suture },
        [RimProcedure.Closure] = new[] { RimTool.Suture },
    };

    public static int StepCount(RimProcedure procedure) => Steps[procedure].Length;

    public RimTool NextTool => Operation is { } op ? Steps[op.Procedure][op.Step] : RimTool.None;

    public bool Available(RimProcedure procedure, RimInjury? injury)
    {
        if (procedure == RimProcedure.Craniotomy) return PoolSkull > 10 || Swelling > 0.3f;
        if (procedure == RimProcedure.Pericardiocentesis) return PoolPericardium > 30;
        if (procedure == RimProcedure.ChestDrain) return PoolThoraxR + PoolThoraxL > 100 || AirRight + AirLeft > 0.3f;
        if (injury == null || injury.Type == RimInjuryType.Missing)
            return false;

        var part = Parts[injury.Part];
        return procedure switch
        {
            RimProcedure.Vessel => part.Flow >= 2 && !injury.Repaired && injury.Type is not RimInjuryType.Fracture,
            RimProcedure.Organ => part.Kind is RimKind.Organ or RimKind.Nerve && !injury.Repaired,
            RimProcedure.ForeignBody => injury.Foreign,
            RimProcedure.Fixation => injury.Type == RimInjuryType.Fracture && !injury.Fixed,
            RimProcedure.Debridement => injury.Bacteria > 0.2f || injury.Type == RimInjuryType.Scar,
            RimProcedure.Amputation => part.Limb,
            RimProcedure.Closure => injury.Type is RimInjuryType.Cut or RimInjuryType.Stab or RimInjuryType.Incision
                                    && !injury.Repaired && !injury.Foreign,
            _ => false,
        };
    }

    public bool Plan(RimProcedure procedure, int injuryId)
    {
        var injury = Injuries.Find(i => i.Id == injuryId);
        if (Operation is { Step: > 0 } || !Available(procedure, injury))
            return false;

        Operation = new RimOperation { Procedure = procedure, Injury = injury?.Id ?? 0 };
        return true;
    }

    /// <summary>
    /// Один шаг операции. Sterility 0..1: стол, перчатки, маска. Chance - шанс не напортачить.
    /// </summary>
    public bool Operate(RimTool tool, float chance, float sterility)
    {
        if (Operation is not { } op || Steps[op.Procedure][op.Step] != tool)
            return false;

        var injury = Injuries.Find(i => i.Id == op.Injury);
        var part = injury?.Part ?? -1;

        if (Roll() > chance)
        {
            // ошибка: инструмент повреждает то, над чем работали; шаг повторяется
            if (part >= 0 && !IsMissing(part))
                Wound(new List<RimHit>(), part, RimInjuryType.Cut, 4, 1 - sterility);
            else
                PendingLossMl += 100;
            return true;
        }

        // первый разрез открывает операционную рану
        if (op.Step == 0 && tool == RimTool.Incise && part >= 0)
            AddInjury(part, RimInjuryType.Incision, 6).Bacteria = 0.05f * (1 - sterility) * Species.Infection;
        else if (part >= 0 && sterility < 1 && injury!.Open)
            injury.Bacteria += 0.008f * (1 - sterility) * Species.Infection;

        if (++op.Step < Steps[op.Procedure].Length)
            return true;

        Finish(op.Procedure, injury);
        Operation = null;
        return true;
    }

    private void Finish(RimProcedure procedure, RimInjury? injury)
    {
        // прижигание или шов в конце закрывают разрез
        if (procedure is not RimProcedure.Pericardiocentesis)
            Injuries.RemoveAll(i => i.Type == RimInjuryType.Incision);

        switch (procedure)
        {
            case RimProcedure.Craniotomy:
                PoolSkull = 0;
                Swelling *= 0.3f;
                foreach (var i in Injuries)
                    if (Parts[i.Part].Cavity == RimCavity.Skull)
                        i.Repaired = true;
                return;
            case RimProcedure.Pericardiocentesis:
                PoolPericardium = 0;
                return;
            case RimProcedure.ChestDrain:
                PoolThoraxR = PoolThoraxL = 0;
                AirRight = AirLeft = 0;
                OpenChestRight = OpenChestLeft = false;
                return;
        }

        if (injury == null)
            return;

        switch (procedure)
        {
            case RimProcedure.Vessel:
            case RimProcedure.Closure:
                injury.Repaired = true;
                break;
            case RimProcedure.Organ:
                if (Parts[injury.Part].Cavity == RimCavity.Abdomen)
                    PoolAbdomen = 0;
                injury.Repaired = true;
                injury.Severity *= 0.45f;
                break;
            case RimProcedure.ForeignBody:
                injury.Foreign = false;
                injury.Repaired = true;
                break;
            case RimProcedure.Fixation:
                injury.Fixed = true;
                break;
            case RimProcedure.Debridement:
                if (injury.Type == RimInjuryType.Scar)
                    Injuries.Remove(injury);
                else
                {
                    injury.Bacteria *= 0.2f;
                    injury.Severity += 3; // вырезали вместе с частью здоровой ткани
                }
                break;
            case RimProcedure.Amputation:
                // отнимается весь сегмент: по несущей структуре не ниже раны
                var at = Parts[injury.Part];
                var target = injury.Part;
                var seg = -1;
                for (var p = 0; p < Parts.Length; p++)
                {
                    if (Parts[p].Region != at.Region || !Parts[p].Sever || Parts[p].Seg > at.Seg || Parts[p].Seg <= seg)
                        continue;
                    (target, seg) = (p, Parts[p].Seg);
                }
                Destroy(target);
                foreach (var i in Injuries)
                    if (i.Part == target)
                        (i.Repaired, i.Bacteria) = (true, 0);
                break;
        }
    }

    public bool CanTreat(RimAction action, RimInjury? i) => action switch
    {
        RimAction.Dressing => i is { Open: true, Repaired: false } && (i.Dressing <= 0 || i.Soak >= 0.5f),
        RimAction.Pack => i is { Open: true, Repaired: false, Packed: false } && Parts[i.Part].Cavity == RimCavity.None,
        RimAction.Splint => i is { Type: RimInjuryType.Fracture, Splinted: false, Fixed: false },
        RimAction.Antiseptic => i is { Open: true, Repaired: false } && i.Bacteria > 0.005f,
        RimAction.Tourniquet => i != null && Parts[i.Part].Limb && !Tourniquets.ContainsKey(Parts[i.Part].Region),
        RimAction.ChestSeal => OpenChestRight || OpenChestLeft,
        RimAction.Decompress => AirRight > 0.25f || AirLeft > 0.25f,
        RimAction.Antibiotic => Antibiotic < 0.6f,
        RimAction.Painkiller => Pain > 0.05f,
        RimAction.Anesthetic => Anesthesia < 0.5f,
        RimAction.Adrenaline => true,
        RimAction.Transfuse => Species.Blood && BloodLevel < 0.97f,
        RimAction.Defibrillate or RimAction.Cpr => Arrest,
        _ => false,
    };

    /// <summary>Рана под средство: выбранная врачом, иначе самая срочная. Одно средство - одна рана.</summary>
    public RimInjury? Select(RimAction action, int priority)
    {
        RimInjury? best = null;
        var score = float.MinValue;
        foreach (var i in Injuries)
        {
            if (!CanTreat(action, i))
                continue;
            if (i.Id == priority)
                return i;
            var urgency = Bleeding(i) * 100 + i.Bacteria * 200 + i.Severity;
            if (urgency <= score)
                continue;
            best = i;
            score = urgency;
        }
        return best;
    }

    public void Treat(RimAction action, RimInjury? injury, float quality)
    {
        switch (action)
        {
            case RimAction.Dressing:
                injury!.Dressing = quality;
                injury.Soak = 0;
                break;
            case RimAction.Pack:
                injury!.Packed = true;
                injury.Dressing = Math.Max(injury.Dressing, quality);
                injury.Soak = 0;
                break;
            case RimAction.Splint: injury!.Splinted = true; break;
            case RimAction.Antiseptic: injury!.Bacteria *= 1 - quality * 0.8f; break;
            case RimAction.Tourniquet: Tourniquets[Parts[injury!.Part].Region] = 0; break;
            case RimAction.ChestSeal: OpenChestRight = OpenChestLeft = false; break;
            case RimAction.Decompress: AirRight *= 0.15f; AirLeft *= 0.15f; break;
            case RimAction.Antibiotic: Antibiotic = Math.Min(1, Antibiotic + quality); break;
            case RimAction.Painkiller: Painkiller = Math.Min(1, Painkiller + quality); break;
            case RimAction.Anesthetic: Anesthesia = Math.Min(1, Anesthesia + quality); break;
            case RimAction.Adrenaline:
                Adrenaline = 1;
                if (Rhythm == RimRhythm.Asystole && !Dead && Roll() < (CprTime > 0 ? 0.6f : 0.15f) && CanBeat())
                    Rhythm = RimRhythm.Fibrillation;
                break;
            case RimAction.Cpr:
                CprTime = 8;
                if (Rhythm == RimRhythm.Asystole && Roll() < 0.08f && CanBeat())
                    Rhythm = RimRhythm.Fibrillation;
                break;
            case RimAction.Defibrillate: Defibrillate(); break;
        }
    }

    private bool CanBeat() => Capacity(RimCap.Pumping) > 0.15f && BloodLevel > 0.42f && Tamponade < 0.7f;

    /// <summary>Разряд. Асистолию не бьёт, без сердца и крови не заводит, мёртвый мозг не воскрешает.</summary>
    public bool Defibrillate()
    {
        if (Dead || Rhythm != RimRhythm.Fibrillation || !CanBeat() || Roll() > (CprTime > 0 ? 0.85f : 0.55f))
            return false;

        Rhythm = RimRhythm.Sinus;
        HeartRate = 90;
        Pressure = 60;
        _hypotensionTime = _desaturationTime = 0;
        return true;
    }

    private void Electrocute(float amount)
    {
        // машину ток бьёт по начинке, а не по обшивке
        if (Species.Machine)
        {
            for (var n = 0; n < 2; n++)
            {
                var inside = new List<int>();
                for (var p = 0; p < Parts.Length; p++)
                {
                    if (Parts[p].Kind is RimKind.Organ or RimKind.Vessel && !IsMissing(p))
                        inside.Add(p);
                }
                if (inside.Count > 0)
                    Wound(new List<RimHit>(), inside[(int) (Roll() * inside.Count)], RimInjuryType.Electric, amount * 0.6f, 0);
            }
            return;
        }

        if (Species.Heart && Rhythm == RimRhythm.Sinus && Roll() < (amount - 15) / 80f)
            Rhythm = RimRhythm.Fibrillation;
    }

    /// <summary>Химия: мягкие ткани лечит, кости не сращивает, пули не достаёт, сосуды почти не чинит.</summary>
    public void Heal(string type, float amount)
    {
        switch (type)
        {
            case "Asphyxiation": AirDeficit = Math.Max(0, AirDeficit - amount / 30f); return;
            case "Poison": Toxin = Math.Max(0, Toxin - amount / 100f); return;
            case "Radiation": Radiation = Math.Max(0, Radiation - amount / 120f); return;
            case "Cellular": Cellular = Math.Max(0, Cellular - amount / 150f); return;
        }

        var list = Injuries.FindAll(i => type switch
        {
            "Blunt" => i.Type == RimInjuryType.Bruise,
            "Slash" => i.Type == RimInjuryType.Cut,
            "Piercing" => i.Type == RimInjuryType.Stab && !i.Foreign,
            "Heat" => i.Type == RimInjuryType.Burn,
            "Cold" => i.Type == RimInjuryType.Frostbite,
            "Shock" => i.Type == RimInjuryType.Electric,
            "Caustic" => i.Type == RimInjuryType.Chemical,
            _ => false,
        });
        list.Sort((a, b) => b.Severity.CompareTo(a.Severity));

        foreach (var i in list)
        {
            if (amount <= 0)
                break;
            var factor = Parts[i.Part].Kind switch
            {
                RimKind.Bone => 0f, RimKind.Vessel or RimKind.Nerve => 0.2f, RimKind.Organ => 0.45f, _ => 1f,
            };
            if (factor <= 0)
                continue;
            var healed = Math.Min(i.Severity, amount * factor);
            i.Severity -= healed;
            amount -= healed / factor;
        }
        Injuries.RemoveAll(i => i.Severity <= 0.05f && i.Type != RimInjuryType.Missing);
    }

    private void TickWounds(float dt)
    {
        var condition = (0.35f + 0.65f * Nutrition) * (SpO2 > 0.85f ? 1 : 0.3f);
        foreach (var i in Injuries.ToArray())
        {
            i.Age += dt;
            var part = Parts[i.Part];

            if (i.Type == RimInjuryType.Missing)
            {
                if (Species.Regrow > 0 && (i.Severity -= Species.Regrow * dt) <= 0)
                    Injuries.Remove(i);
                continue;
            }

            if (i.Type is RimInjuryType.Scar or RimInjuryType.Incision || i.Foreign || i.Bacteria > 0.3f)
                continue;

            // без шины кость не срастается, без шва органы и крупные сосуды сами не заживают
            var held = i.Repaired || i.Fixed || i.Splinted;
            if (i.Type == RimInjuryType.Fracture && !held && Species.Regrow <= 0)
                continue;
            if (!held && (part.Kind is RimKind.Organ or RimKind.Nerve || part.Flow >= 4 || !Species.Natural))
                continue;

            var rate = 0.008f + (i.Dressing > 0 && i.Soak < 1 ? 0.03f * i.Dressing : 0) + (i.Repaired ? 0.05f : 0);
            if (i.Type == RimInjuryType.Bruise)
                rate = 0.03f;
            if (i.Type == RimInjuryType.Fracture)
                rate = i.Fixed ? 0.04f : 0.012f;

            i.Severity -= rate * Species.Heal * condition * dt;
            if (i.Severity > 0.05f)
                continue;

            var mayScar = i.Type is RimInjuryType.Burn or RimInjuryType.Stab or RimInjuryType.Cut;
            if (mayScar && i.Peak >= 12 && !i.Repaired && Species.Regrow <= 0 && Roll() < 0.4f)
                (i.Type, i.Severity, i.Bacteria, i.Dressing) = (RimInjuryType.Scar, 2, 0, 0);
            else
                Injuries.Remove(i);
        }
    }
}
