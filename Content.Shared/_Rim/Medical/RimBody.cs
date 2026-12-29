#nullable enable
using System;
using System.Collections.Generic;

namespace Content.Shared._Rim.Medical;

public enum RimInjuryType : byte { Cut, Stab, Bruise, Fracture, Burn, Frostbite, Electric, Chemical, Scar, Missing, Incision }

public sealed class RimInjury
{
    public int Id, Part;
    public RimInjuryType Type;
    public float Severity, Peak, Age;
    public float Bacteria;           // 0..1, растёт непрерывно
    public float Virulence = 1;      // штамм: у каждой раны свой
    public float Weight = 1;         // доля этой раны в общей боли от одной травмы
    public float Clot;               // 0..1
    public float Dressing;           // качество повязки, 0 - нет
    public float Soak;               // пропитка повязки кровью и грязью, 1 - менять
    public bool Packed, Repaired, Splinted, Fixed, Foreign;

    public bool Open => Type is RimInjuryType.Cut or RimInjuryType.Stab or RimInjuryType.Burn
        or RimInjuryType.Chemical or RimInjuryType.Missing or RimInjuryType.Incision;
    public bool Protected => Repaired || Dressing > 0 && Soak < 1;
}

public sealed partial class RimBodyState
{
    public readonly RimPart[] Parts;
    public readonly RimSpecies Species;
    public readonly List<RimInjury> Injuries = new();
    /// <summary>Конечности под жгутом и сколько секунд он стоит.</summary>
    public readonly Dictionary<string, float> Tourniquets = new();

    private int _nextId = 1;
    private uint _rng;

    public RimBodyState(RimPart[] parts, RimSpecies species, uint seed)
    {
        Parts = parts;
        Species = species;
        _rng = seed == 0 ? 0x9E3779B9u : seed;
    }

    // xorshift: System.Random запрещён песочницей клиента
    public float Roll()
    {
        _rng ^= _rng << 13;
        _rng ^= _rng >> 17;
        _rng ^= _rng << 5;
        return (_rng & 0xFFFFFF) / 16777216f;
    }

    public float MaxHp(int part) => Parts[part].Hp * Species.HpScale;

    public bool IsMissing(int part) => Injuries.Exists(i => i.Part == part && i.Type == RimInjuryType.Missing);

    public float Damage(int part)
    {
        var sum = 0f;
        foreach (var i in Injuries)
        {
            if (i.Part == part && i.Type != RimInjuryType.Incision)
                sum += i.Severity;
        }
        return sum;
    }

    public float Efficiency(int part)
    {
        var eff = 1f;
        var damage = 0f;
        foreach (var i in Injuries)
        {
            if (i.Part != part || i.Type == RimInjuryType.Incision)
                continue;
            if (i.Type == RimInjuryType.Missing)
                return 0;
            damage += i.Severity;
            if (i.Type == RimInjuryType.Fracture)
                eff *= i.Fixed ? 0.85f : i.Splinted ? 0.55f : 0.1f;
        }

        if (Tourniquets.ContainsKey(Parts[part].Region) && Parts[part].Kind is RimKind.Muscle or RimKind.Nerve)
            eff *= 0.2f;
        return eff * Math.Clamp(1 - damage / MaxHp(part), 0, 1);
    }

    private readonly Dictionary<(RimCap, string), float> _units = new();

    /// <summary>
    /// Функция считается по цепям: внутри unit эффективности перемножаются (роговица-хрусталик-сетчатка-нерв),
    /// unit'ы дублируют друг друга (два глаза), "*" режет всё (трахея, спинной мозг).
    /// </summary>
    public float Capacity(RimCap cap)
    {
        _units.Clear();
        for (var p = 0; p < Parts.Length; p++)
        {
            var functions = Parts[p].Functions;
            if (functions.Count == 0)
                continue;

            var eff = -1f;
            foreach (var f in functions)
            {
                if (f.Cap != cap)
                    continue;
                if (eff < 0)
                    eff = Efficiency(p);
                var key = (cap, f.Unit);
                _units[key] = _units.GetValueOrDefault(key, 1) * (1 - f.Crit * (1 - eff));
            }
        }

        float series = 1, sum = 0, best = 0;
        var count = 0;
        foreach (var ((_, unit), value) in _units)
        {
            if (unit == "*")
            {
                series = value;
                continue;
            }

            var v = value;
            // воздух или кровь в плевре поджимают лёгкое своей стороны
            if (cap == RimCap.Breathing)
                v *= 1 - Math.Clamp(unit == "R" ? CollapseRight : CollapseLeft, 0, 1);
            sum += v;
            best = Math.Max(best, v);
            count++;
        }

        if (count == 0)
            return series;

        // одного глаза или уха почти хватает, одной руки - нет
        var parallel = cap is RimCap.Sight or RimCap.Hearing ? best * 0.75f + sum / count * 0.25f : sum / count;
        return parallel * series;
    }

    private RimInjury AddInjury(int part, RimInjuryType type, float severity)
    {
        var injury = new RimInjury { Id = _nextId++, Part = part, Type = type, Severity = severity, Peak = severity, Virulence = 0.5f + Roll() * 1.1f };
        Injuries.Add(injury);
        return injury;
    }

    private static string? ChildRegion(string region) =>
        region switch { "LArm" => "LHand", "RArm" => "RHand", "LLeg" => "LFoot", "RLeg" => "RFoot", _ => null };

    public void Destroy(int part)
    {
        if (IsMissing(part))
            return;

        var p = Parts[part];
        Injuries.RemoveAll(i => i.Part == part);
        var stump = AddInjury(part, RimInjuryType.Missing, MaxHp(part));
        stump.Bacteria = 0.02f * Species.Infection;
        stump.Weight = p.Sever ? 1 : 0.25f; // оторванная нога болит не так, как выбитый хрусталик

        if (!p.Sever)
            return;

        var child = ChildRegion(p.Region);
        for (var i = 0; i < Parts.Length; i++)
        {
            if (i == part || !(Parts[i].Region == p.Region && Parts[i].Seg >= p.Seg || Parts[i].Region == child))
                continue;
            var gone = i;
            Injuries.RemoveAll(x => x.Part == gone);
            AddInjury(i, RimInjuryType.Missing, 0.1f).Repaired = true; // дистальные части уехали вместе с конечностью
        }
    }

    public void RestoreRegion(string region)
    {
        Injuries.RemoveAll(i => Parts[i.Part].Region == region);
        Tourniquets.Remove(region);
    }

    public void Reset()
    {
        Injuries.Clear();
        Tourniquets.Clear();
        Operation = null;
        ResetPhysiology();
    }
}
