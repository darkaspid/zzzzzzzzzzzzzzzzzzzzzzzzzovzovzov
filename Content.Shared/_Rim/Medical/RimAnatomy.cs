// Анатомия: каждая структура - эллипсоид в координатах тела (см).
// x: правая сторона пациента отрицательна, y: от пола вверх, z: вперёд положительна.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Content.Shared._Rim.Medical;

public enum RimCap : byte { Brain, Sight, Hearing, Speech, Eating, Moving, Manipulation, Breathing, Pumping, Filtration, Digestion }

public enum RimKind : byte { Skin, Muscle, Bone, Vessel, Nerve, Organ }

/// <summary>Куда кровит рана: наружу или в полость, где бинт бесполезен.</summary>
public enum RimCavity : byte { None, ThoraxRight, ThoraxLeft, Pericardium, Skull, Abdomen }

/// <summary>Роль структуры в функции. Части одного unit соединены последовательно, unit'ы параллельно; "*" - общее звено.</summary>
public readonly record struct RimFunction(RimCap Cap, string Unit, float Crit);

public sealed class RimPart
{
    public string Name = "", Region = "Chest";
    public int Seg;
    public RimKind Kind;
    public float X, Y, Z, Ax = 1, Ay = 1, Az = 1;
    public float Hp = 20;
    public float Flow;           // мл/с при полном разрыве
    public float Porosity;       // доля промахов сквозь решётчатую структуру (рёбра)
    public bool Shell;           // тонкая оболочка: задевается только на входе и выходе
    public bool Sever;           // потеря отрывает всё дистальнее
    public RimCavity Cavity;
    public readonly List<RimFunction> Functions = new();

    public bool Limb => Region is "LArm" or "RArm" or "LHand" or "RHand" or "LLeg" or "RLeg" or "LFoot" or "RFoot" or "Tail";

    /// <summary>"Имя|регион|seg|вид|x,y,z|ax,ay,az|hp|теги"</summary>
    public static RimPart Parse(string line)
    {
        var f = line.Split('|');
        if (f.Length != 8)
            throw new ArgumentException($"Bad body part: {line}");

        var c = CultureInfo.InvariantCulture;
        var pos = f[4].Split(',');
        var size = f[5].Split(',');
        var p = new RimPart
        {
            Name = f[0], Region = f[1], Seg = int.Parse(f[2], c), Kind = Enum.Parse<RimKind>(f[3]),
            X = float.Parse(pos[0], c), Y = float.Parse(pos[1], c), Z = float.Parse(pos[2], c),
            Ax = float.Parse(size[0], c), Ay = float.Parse(size[1], c), Az = float.Parse(size[2], c),
            Hp = float.Parse(f[6], c),
        };

        foreach (var tag in f[7].Split(','))
        {
            var t = tag.Split(':');
            switch (t[0])
            {
                case "shell": p.Shell = true; break;
                case "sever": p.Sever = true; break;
                case "flow": p.Flow = float.Parse(t[1], c); break;
                case "porous": p.Porosity = float.Parse(t[1], c); break;
                case "cavity": p.Cavity = Enum.Parse<RimCavity>(t[1]); break;
                case "fn": p.Functions.Add(new RimFunction(Enum.Parse<RimCap>(t[1]), t[2], float.Parse(t[3], c))); break;
            }
        }

        return p;
    }

    /// <summary>Пересечение луча с эллипсоидом: расстояния входа и выхода.</summary>
    public bool Intersect(RimVec origin, RimVec dir, float pad, out float enter, out float exit)
    {
        enter = exit = 0;
        float ax = Ax + pad, ay = Ay + pad, az = Az + pad;
        float ox = (origin.X - X) / ax, oy = (origin.Y - Y) / ay, oz = (origin.Z - Z) / az;
        float dx = dir.X / ax, dy = dir.Y / ay, dz = dir.Z / az;
        var a = dx * dx + dy * dy + dz * dz;
        var b = 2 * (ox * dx + oy * dy + oz * dz);
        var disc = b * b - 4 * a * (ox * ox + oy * oy + oz * oz - 1);
        if (disc <= 0 || a <= 0)
            return false;
        var root = MathF.Sqrt(disc);
        enter = (-b - root) / (2 * a);
        exit = (-b + root) / (2 * a);
        return exit > 0;
    }
}

public readonly record struct RimVec(float X, float Y, float Z)
{
    public static RimVec operator +(RimVec a, RimVec b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static RimVec operator *(RimVec a, float k) => new(a.X * k, a.Y * k, a.Z * k);
    public RimVec Normalized()
    {
        var len = MathF.Sqrt(X * X + Y * Y + Z * Z);
        return len <= 0 ? new RimVec(0, 0, -1) : this * (1 / len);
    }
}

public sealed class RimSpecies
{
    public float HpScale = 1, Pain = 1, Bleed = 1, Infection = 1, Heal = 1, Regrow;
    public bool Blood = true, Breathes = true, Systemic = true, Natural = true, Heart = true, Machine;
}
