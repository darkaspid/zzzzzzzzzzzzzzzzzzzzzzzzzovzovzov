// Механика повреждений: пуля идёт по прямой, клинок режет по линии, удар передаётся вглубь.
#nullable enable
using System;
using System.Collections.Generic;

namespace Content.Shared._Rim.Medical;

public enum RimSide : byte { Front, Back, Right, Left }

public readonly record struct RimHit(int Part, RimInjuryType Type, float Severity, bool Destroyed);

public sealed partial class RimBodyState
{
    private readonly record struct Contact(int Part, float Enter, float Exit);

    private static RimVec Direction(RimSide side) => side switch
    {
        RimSide.Back => new(0, 0, 1),
        RimSide.Right => new(1, 0, 0),
        RimSide.Left => new(-1, 0, 0),
        _ => new(0, 0, -1),
    };

    private List<Contact> Cast(RimVec origin, RimVec dir)
    {
        var list = new List<Contact>();
        for (var p = 0; p < Parts.Length; p++)
        {
            var part = Parts[p];
            // тонкие сосуды и нервы цепляет ударной волной пули
            var pad = part.Kind is RimKind.Vessel or RimKind.Nerve ? 0.25f : 0f;
            if (!part.Intersect(origin, dir, pad, out var enter, out var exit) || IsMissing(p))
                continue;
            if (part.Porosity > 0 && Roll() < part.Porosity)
                continue;
            list.Add(new Contact(p, enter, exit));
            if (part.Shell)
                list.Add(new Contact(p, exit - 0.01f, exit)); // выходное отверстие
        }
        list.Sort((a, b) => a.Enter.CompareTo(b.Enter));
        return list;
    }

    /// <summary>Случайная точка прицеливания внутри зоны и луч в неё с выбранной стороны.</summary>
    private bool Aim(string? region, RimSide side, out RimVec origin, out RimVec dir)
    {
        var total = 0f;
        for (var p = 0; p < Parts.Length; p++)
            total += AimWeight(p, region);

        origin = dir = default;
        if (total <= 0)
            return false;

        var roll = Roll() * total;
        var index = 0;
        for (var p = 0; p < Parts.Length; p++)
        {
            var w = AimWeight(p, region);
            if (w <= 0)
                continue;
            index = p;
            roll -= w;
            if (roll <= 0)
                break;
        }

        var part = Parts[index];
        var point = new RimVec(
            part.X + (Roll() - 0.5f) * part.Ax * 1.4f,
            part.Y + (Roll() - 0.5f) * part.Ay * 1.4f,
            part.Z + (Roll() - 0.5f) * part.Az * 1.4f);
        dir = (Direction(side) + new RimVec((Roll() - 0.5f) * 0.3f, (Roll() - 0.5f) * 0.3f, (Roll() - 0.5f) * 0.3f)).Normalized();
        origin = point + dir * -100;
        return true;
    }

    // прицел распределяется по видимой площади структур, а не по их количеству
    private float AimWeight(int p, string? region)
    {
        var part = Parts[p];
        if (region != null && part.Region != region || IsMissing(p))
            return 0;
        return part.Ax * part.Ay * (part.Kind == RimKind.Skin ? 1f : 0.15f);
    }

    public List<RimHit> Apply(string type, float amount, IReadOnlyList<string>? regions = null,
        RimSide side = RimSide.Front, float dirt = 1)
    {
        var hits = new List<RimHit>();
        if (amount <= 0)
            return hits;

        if (ApplySystemic(type, amount))
            return hits;

        // взрыв и пожар накрывают несколько мест
        var chunks = Math.Clamp((int) MathF.Ceiling(amount / 35f), 1, 6);
        for (var n = 0; n < chunks; n++)
        {
            var region = regions is { Count: > 0 }
                ? regions[Math.Min(regions.Count - 1, (int) (Roll() * regions.Count))]
                : null;

            RimVec origin = default, dir = default;
            var contacts = new List<Contact>();
            for (var attempt = 0; attempt < 8 && contacts.Count == 0; attempt++)
            {
                if (!Aim(attempt < 6 ? region : null, side, out origin, out dir))
                    continue;
                contacts = Cast(origin, dir);
            }
            if (contacts.Count == 0)
                continue;

            Strike(hits, type, amount / chunks, origin, dir, contacts, dirt);
        }

        return hits;
    }

    /// <summary>Выстрел заданным лучом: для тестов и прицельных эффектов.</summary>
    public List<RimHit> Shoot(RimVec origin, RimVec dir, float amount)
    {
        var hits = new List<RimHit>();
        dir = dir.Normalized();
        Strike(hits, "Piercing", amount, origin, dir, Cast(origin, dir), 1);
        return hits;
    }

    private static float Resistance(RimKind kind) => kind switch
    {
        RimKind.Bone => 7f, RimKind.Muscle => 1.3f, RimKind.Organ => 1.1f, RimKind.Skin => 2.5f, _ => 0.6f,
    };

    private void Strike(List<RimHit> hits, string type, float amount, RimVec origin, RimVec dir,
        List<Contact> contacts, float dirt)
    {
        switch (type)
        {
            case "Piercing":
                Penetrate(hits, amount, contacts, dirt);
                break;
            case "Slash":
                Slash(hits, amount, origin, dir, dirt);
                break;
            case "Heat":
                Surface(hits, RimInjuryType.Burn, amount, contacts, dirt);
                break;
            case "Cold":
                Surface(hits, RimInjuryType.Frostbite, amount, contacts, dirt);
                break;
            case "Caustic":
                Surface(hits, RimInjuryType.Chemical, amount, contacts, dirt);
                break;
            case "Shock" or "Ion":
                Surface(hits, RimInjuryType.Electric, amount, contacts, dirt);
                Electrocute(amount);
                break;
            default:
                Impact(hits, amount, origin, dir, contacts);
                break;
        }
    }

    private readonly record struct Pending(int Part, RimInjuryType Type, float Severity);

    /// <summary>
    /// Структуры получают полный урон (пуля в глаз уничтожает глаз), а боль делится на всю травму:
    /// иначе она росла бы просто от подробности анатомии.
    /// </summary>
    private RimInjury? Commit(List<RimHit> hits, List<Pending> wounds, float amount, float dirt)
    {
        var total = 0f;
        foreach (var w in wounds)
            total += w.Severity;
        var weight = total > amount * 1.5f ? amount * 1.5f / total : 1;

        RimInjury? last = null;
        foreach (var w in wounds)
            last = Wound(hits, w.Part, w.Type, w.Severity, w.Type == RimInjuryType.Fracture ? 0 : dirt, weight) ?? last;
        return last;
    }

    /// <summary>Пуля теряет энергию в каждой ткани на пути и либо застревает, либо выходит насквозь.</summary>
    private void Penetrate(List<RimHit> hits, float amount, List<Contact> contacts, float dirt)
    {
        var start = amount * 2f;
        var energy = start;
        var wounds = new List<Pending>();
        var lodged = false;
        foreach (var contact in contacts)
        {
            var part = Parts[contact.Part];
            var path = part.Shell ? 0.3f : Math.Clamp(contact.Exit - contact.Enter, 0.2f, 8f);
            var share = 0.3f + 0.7f * energy / start;
            var severity = amount * share * Math.Clamp(0.25f + path / 6f, 0.25f, 1f);
            if (part.Kind is RimKind.Organ or RimKind.Vessel or RimKind.Nerve)
                severity *= 1.25f;

            wounds.Add(new Pending(contact.Part, RimInjuryType.Stab, severity));
            if (part.Kind == RimKind.Bone && energy > 8)
                wounds.Add(new Pending(contact.Part, RimInjuryType.Fracture, severity * 0.6f));

            energy -= Resistance(part.Kind) * path;
            if (energy <= 0)
            {
                lodged = amount >= 10;
                break;
            }
        }

        var last = Commit(hits, wounds, amount, dirt);
        if (lodged && last != null)
        {
            last.Foreign = true; // пуля или осколок остались внутри
            last.Bacteria += 0.03f * dirt * Species.Infection;
        }
    }

    /// <summary>Клинок идёт по отрезку: несколько неглубоких лучей, кость останавливает лезвие.</summary>
    private void Slash(List<RimHit> hits, float amount, RimVec origin, RimVec dir, float dirt)
    {
        var length = Math.Min(14, amount * 0.35f);
        var depth = 0.5f + amount * 0.14f;
        var angle = Roll() * MathF.PI;
        var along = MathF.Abs(dir.X) > 0.7f
            ? new RimVec(0, MathF.Sin(angle), MathF.Cos(angle))
            : new RimVec(MathF.Cos(angle), MathF.Sin(angle), 0);

        var found = new Dictionary<int, float>();
        const int samples = 5;
        for (var s = 0; s < samples; s++)
        {
            var from = origin + along * (length * (s / (samples - 1f) - 0.5f));
            var contacts = Cast(from, dir);
            if (contacts.Count == 0)
                continue;
            var surface = contacts[0].Enter;
            foreach (var contact in contacts)
            {
                var reach = contact.Enter - surface;
                if (reach > depth)
                    break;
                found[contact.Part] = found.GetValueOrDefault(contact.Part) + 1f / samples * (1 - 0.5f * reach / depth);
                if (Parts[contact.Part].Kind == RimKind.Bone)
                    break;
            }
        }

        var wounds = new List<Pending>();
        foreach (var (part, coverage) in found)
        {
            var thin = Parts[part].Kind is RimKind.Vessel or RimKind.Nerve ? 2f : 1f;
            wounds.Add(new Pending(part, RimInjuryType.Cut, amount * Math.Min(1, coverage * thin + 0.15f)));
        }
        Commit(hits, wounds, amount, dirt);
    }

    /// <summary>Тупой удар: энергия затухает с глубиной, кости ломаются по порогу, мозг бьётся о противоположную стенку.</summary>
    private void Impact(List<RimHit> hits, float amount, RimVec origin, RimVec dir, List<Contact> contacts)
    {
        var at = origin + dir * contacts[0].Enter;
        // продавленная броня и размозжённые ткани пропускают удар всё глубже
        var radius = 2.5f + amount * 0.16f + Math.Min(12, Damage(contacts[0].Part) * 0.1f);
        var head = Parts[contacts[0].Part].Region == "Head";

        var wounds = new List<Pending>();
        for (var p = 0; p < Parts.Length; p++)
        {
            var part = Parts[p];
            if (IsMissing(p))
                continue;

            // расстояние от точки удара до ближайшего края структуры
            float dx = Math.Max(0, MathF.Abs(at.X - part.X) - part.Ax);
            float dy = Math.Max(0, MathF.Abs(at.Y - part.Y) - part.Ay);
            float dz = Math.Max(0, MathF.Abs(at.Z - part.Z) - part.Az);
            var distance = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
            var coup = head && part.Region == "Head" && part.Cavity == RimCavity.Skull && part.Kind == RimKind.Organ;

            if (distance > radius && !(coup && amount >= 14))
                continue;

            var force = distance <= radius ? amount * (1 - 0.6f * distance / (radius + 1)) : amount * 0.2f;
            switch (part.Kind)
            {
                case RimKind.Bone:
                    if (force > part.Hp * 0.4f * (0.8f + Roll() * 0.4f))
                        wounds.Add(new Pending(p, RimInjuryType.Fracture, force * 0.8f));
                    else
                        wounds.Add(new Pending(p, RimInjuryType.Bruise, force * 0.25f));
                    break;
                case RimKind.Skin:
                case RimKind.Muscle:
                    wounds.Add(new Pending(p, RimInjuryType.Bruise, force * 0.4f));
                    break;
                case RimKind.Organ:
                    if (force >= 7)
                        wounds.Add(new Pending(p, RimInjuryType.Bruise, (force - 6) * (coup ? 0.6f : 0.4f)));
                    break;
                default:
                    if (force >= 18)
                        wounds.Add(new Pending(p, RimInjuryType.Bruise, (force - 17) * 0.4f));
                    break;
            }
        }

        Commit(hits, wounds, amount, 0);
    }

    private void Surface(List<RimHit> hits, RimInjuryType type, float amount, List<Contact> contacts, float dirt)
    {
        var first = contacts[0];
        var region = Parts[first.Part].Region;
        var point = Parts[first.Part];
        Wound(hits, first.Part, type, amount * 0.7f, dirt);

        // ожог расползается по соседней поверхности
        var spread = 0;
        for (var p = 0; p < Parts.Length && spread < 3; p++)
        {
            var part = Parts[p];
            if (p == first.Part || part.Region != region || part.Kind is not (RimKind.Skin or RimKind.Muscle)
                || IsMissing(p) || MathF.Abs(part.Y - point.Y) > 6 || part.Z * point.Z < 0)
                continue;
            Wound(hits, p, type, amount * 0.1f, dirt);
            spread++;
        }
    }

    private RimInjury? Wound(List<RimHit> hits, int part, RimInjuryType type, float severity, float dirt, float weight = 1)
    {
        if (severity < 0.5f || IsMissing(part))
            return null;

        // свежая травма той же структуры сливается, старая леченая остаётся отдельно
        var injury = Injuries.Find(i => i.Part == part && i.Type == type && i.Age < 5);
        if (injury != null)
        {
            injury.Severity += severity;
            injury.Peak = Math.Max(injury.Peak, injury.Severity);
        }
        else
        {
            injury = AddInjury(part, type, severity);
        }

        injury.Weight = weight;
        // повторная травма срывает повязку и шину
        injury.Clot = 0;
        injury.Dressing = 0;
        injury.Repaired = injury.Splinted = injury.Fixed = false;

        if (injury.Open && dirt > 0)
        {
            var seed = type switch { RimInjuryType.Stab => 0.03f, RimInjuryType.Burn => 0.015f, _ => 0.02f };
            injury.Bacteria = Math.Min(1, injury.Bacteria + seed * dirt * Species.Infection * (0.5f + Roll()));
        }

        InjureCirculation(part, type, severity);

        // кость и крупные сегменты держатся дольше мягких тканей, кожу "уничтожить" нельзя
        var tough = Parts[part].Sever || Parts[part].Kind == RimKind.Bone ? 1.8f : 1f;
        var destroyed = Parts[part].Kind != RimKind.Skin && Damage(part) >= MaxHp(part) * tough;
        if (destroyed)
        {
            Destroy(part);
            injury = null;
        }

        hits.Add(new RimHit(part, type, severity, destroyed));
        return injury;
    }
}
