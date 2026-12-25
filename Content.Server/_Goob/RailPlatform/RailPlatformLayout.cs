namespace Content.Server._Goob.RailPlatform;

public sealed record GoobRailPlacement(string Proto, float X, float Y, float Rot = 0f, bool Anchor = true, string? Tag = null);

/// <summary>
/// Платформа 27x9. Координаты "x;y": x 1..27 (перёд = +X), y 1..9 (южный борт y=1, северный y=9).
/// Корма x1..8 - рубка, 9 - переборка, 10..17 - грузовой отсек, 18 - переборка, 19..22 - машинное отделение,
/// 23 - носовая стенка со шлюзом, 24..27 - открытая огневая палуба.
/// Диагональная плита: масса стоит со стороны салона, гипотенуза - внешняя обшивка.
/// Базовый спрайт - масса в юго-западном углу; East = юго-восточный, North = северо-восточный, West = северо-западный.
/// </summary>
public static class GoobRailPlatformLayout
{
    public const int Length = 27;
    public const int Width = 9;
    private const float East = MathF.PI / 2;
    private const float West = -MathF.PI / 2;
    private const float North = MathF.PI;

    public static bool Present(int x, int y)
    {
        if (x < 1 || y < 1 || y > Width)
            return false;
        if (x <= 22)
            return x + y >= 4 && x - y >= -6 && x - y <= 19 && x + y <= 29;
        if (x == 23)
            return y >= 4 && y <= 6;
        if (x == Length)
            return y >= 4 && y <= 6;
        return y >= 3 && y <= 7;
    }

    // вид конструкции -> (kind, поворот)
    private static readonly Dictionary<(int X, int Y), (string Kind, float Rot)> Hull = BuildHull();
    public static readonly Dictionary<(int X, int Y), string> Tiles = BuildTiles();
    public static readonly List<GoobRailPlacement> Entities = BuildEntities();
    public static readonly Dictionary<string, string[]> Decals = BuildDecals();

    public static (int X, int Y) P(string c)
    {
        var a = c.Split(';');
        return (int.Parse(a[0]), int.Parse(a[1]));
    }

    private static bool Inside(int x, int y) => x <= 22 && Present(x, y) && !Hull.ContainsKey((x, y));

    private static Dictionary<(int, int), (string, float)> BuildHull()
    {
        var h = new Dictionary<(int, int), (string, float)>();
        void S(string k, int x, int y, float rot = 0f) => h[(x, y)] = (k, rot);

        // корма
        S("wall", 1, 4); S("window", 1, 5); S("wall", 1, 6);
        // борта
        var sw = new[] { 5, 7, 10, 14, 19 };
        var sd = new[] { 6, 12, 16 };
        var nw = new[] { 5, 7, 10, 16 };
        var nb = new[] { 12, 13, 14 };
        for (var x = 4; x <= 19; x++)
        {
            S(Array.IndexOf(sw, x) >= 0 ? "window" : Array.IndexOf(sd, x) >= 0 ? "airlock" : "wall", x, 1);
            S(Array.IndexOf(nw, x) >= 0 ? "window" : Array.IndexOf(nb, x) >= 0 ? "blast" : "wall", x, 9);
        }
        // переборки
        foreach (var bx in new[] { 9, 18 })
            for (var y = 2; y <= 8; y++)
                S(y == 5 ? "airlock" : (y == 3 || y == 7) ? "window" : "wall", bx, y, y == 5 ? East : 0f);
        // носовая стенка со шлюзом
        S("wall", 23, 4); S("airlock", 23, 5, East); S("wall", 23, 6);
        // диагонали: корма
        foreach (var (x, y) in new[] { (3, 1), (1, 3) }) S("wallD", x, y, North);
        S("windowD", 2, 2, North);
        foreach (var (x, y) in new[] { (3, 9), (1, 7) }) S("wallD", x, y, East);
        S("windowD", 2, 8, East);
        // диагонали: нос
        foreach (var (x, y) in new[] { (20, 1), (22, 3) }) S("wallD", x, y, West);
        S("windowD", 21, 2, West);
        foreach (var (x, y) in new[] { (20, 9), (22, 7) }) S("wallD", x, y, 0f);
        S("windowD", 21, 8, 0f);
        return h;
    }

    private static Dictionary<(int, int), string> BuildTiles()
    {
        var t = new Dictionary<(int, int), string>();
        for (var x = 1; x <= Length; x++)
        {
            for (var y = 1; y <= Width; y++)
            {
                if (!Present(x, y))
                    continue;

                string f;
                if (x <= 8) f = "FloorDarkMono";
                else if (x >= 10 && x <= 17) f = x >= 12 && x <= 16 && y >= 3 && y <= 7 ? "FloorDarkMini" : "FloorDarkHerringbone";
                else if (x >= 19 && x <= 22) f = "FloorTechMaint";
                else if (x >= 24) f = "Lattice";
                else f = "Plating"; // колонки переборок 9, 18, 23

                // рубка: пост управления, кают-компания, медпункт
                if (x <= 3 && y >= 3 && y <= 6) f = "FloorBlueCircuit";
                else if (x >= 7 && x <= 8 && y >= 2 && y <= 4) f = "FloorWhiteMono";
                else if (x >= 4 && x <= 8 && y >= 6 && y <= 8) f = "FloorDark";
                // огневая палуба: стальная площадка под турелью
                if (x >= 24 && x <= 25 && y >= 4 && y <= 6) f = "FloorSteel";
                // под диагональной обшивкой - решётка
                if (Hull.TryGetValue((x, y), out var hh) && (hh.Kind == "wallD" || hh.Kind == "windowD"))
                    f = "Lattice";
                t[(x, y)] = f;
            }
        }

        return t;
    }

    private static Dictionary<string, string[]> BuildDecals()
    {
        var d = new Dictionary<string, List<string>>();
        void D(string id, int x, int y)
        {
            if (!d.TryGetValue(id, out var l))
                d[id] = l = new List<string>();
            l.Add($"{x};{y}");
        }

        // --- рубка: линия безопасности перед пилотскими креслами, номер отсека
        for (var y = 3; y <= 6; y++) D("WarnLineW", 4, y);
        D("StencilNumber1", 4, 3);
        D("Bot", 3, 2);
        D("med", 8, 2);

        // --- проходы: метки перед всеми шлюзами и дверями
        foreach (var c in new[] { (6, 2), (12, 2), (16, 2), (8, 5), (10, 5), (17, 5), (19, 5), (22, 5) })
            D("StandClear", c.Item1, c.Item2);
        for (var x = 12; x <= 14; x++) D("StandClear", x, 8);

        // --- грузовой отсек: рамка зоны погрузки, центральная площадка, тарные места
        for (var x = 12; x <= 16; x++) { D("WarnLineS", x, 3); D("WarnLineN", x, 7); }
        for (var y = 3; y <= 7; y++) { D("WarnLineW", 12, y); D("WarnLineE", 16, y); }
        foreach (var x in new[] { 14, 15 })
            foreach (var y in new[] { 4, 5 })
                D("Delivery", x, y);
        D("StencilNumber2", 12, 7);
        foreach (var c in new[] { (10, 3), (10, 4), (11, 8), (14, 3), (14, 7), (15, 7), (15, 8), (17, 3), (17, 4) })
            D("Box", c.Item1, c.Item2);
        D("toolbox", 14, 2);
        D("med", 17, 7);

        // --- машинное отделение: опасные зоны и номер
        D("danger", 19, 6);
        D("electricdanger", 19, 8);
        D("electricdanger", 20, 7);
        D("Caution", 21, 5);
        D("StencilNumber3", 21, 4);
        D("Bot", 22, 6);

        // --- огневая палуба: площадка турели, полоса перед бампером
        D("Bot", 24, 5);
        for (var y = 4; y <= 6; y++) { D("WarnLineE", 26, y); D("WarnLineW", 24, y); }
        D("StencilNumber4", 26, 5);

        var r = new Dictionary<string, string[]>();
        foreach (var kv in d) r[kv.Key] = kv.Value.ToArray();
        return r;
    }

    private static List<GoobRailPlacement> BuildEntities()
    {
        var l = new List<GoobRailPlacement>();
        void A(string proto, float x, float y, float rot = 0f, bool anchor = true, string? tag = null)
            => l.Add(new GoobRailPlacement(proto, x, y, rot, anchor, tag));

        // --- корпус
        foreach (var ((x, y), (kind, rot)) in Hull)
        {
            switch (kind)
            {
                case "wall": A("WallPlastitanium", x, y); break;
                case "wallD": A("WallPlastitaniumDiagonal", x, y, rot - MathF.PI / 2f); break;
                case "window": A("UraniumWindow", x, y); A("Grille", x, y); break;
                case "windowD": A("UraniumWindowDiagonal", x, y, rot - MathF.PI / 2f); A("GrilleDiagonal", x, y, rot - MathF.PI / 2f); break;
                case "airlock": A("AirlockShuttle", x, y, rot); break;
                case "blast": A("BlastDoor", x, y, rot, tag: "door"); break;
            }
        }

        A("SignalButton", 11, 9, tag: "button");
        A("SignalButton", 1, 6, East, tag: "button");

        // =============== РУБКА (x 2..8): пост у кормы, кают-компания на севере, медпункт на юго-востоке
        A("GoobMassScannerConsole", 2, 3, East);
        A("GoobResourceScannerConsole", 2, 4, East);
        A("GoobRailControlConsole", 2, 5, East);
        A("GoobRailWeaponConsole", 2, 6, East);
        foreach (var y in new[] { 3, 4, 5, 6 }) A("ChairPilotSeat", 3, y, West);
        A("ClosetToolFilled", 2, 7);
        A("PottedPlantRandom", 3, 8);
        // юг: хранение
        A("ClosetEmergencyFilledRandom", 4, 2);
        A("SuitStorageEVA", 5, 2);
        // юго-восток: медпункт
        A("VendingMachineMedical", 7, 2);
        A("LockerMedical", 8, 2);
        A("Bed", 8, 3);
        A("Bed", 8, 4);
        A("MedkitFilled", 7, 3, anchor: false);
        // север: кают-компания под окнами, проход y=5 свободен
        A("Table", 5, 7); A("Table", 6, 7);
        A("Chair", 4, 7, East); A("Chair", 7, 7, West);
        A("Chair", 5, 6, North); A("Chair", 6, 6, North);
        A("Chair", 5, 8); A("Chair", 6, 8);
        A("WaterCooler", 8, 8);

        // =============== ГРУЗОВОЙ ОТСЕК (x 10..17): сквозной проход y=5, зона погрузки по центру
        // юг
        A("LockerSalvageSpecialist", 10, 2);
        A("SuitStorageEVA", 11, 2);
        A("Table", 13, 2); A("Chair", 13, 3);
        A("Rack", 14, 2);
        A("ToolboxMechanicalFilled", 14, 2, anchor: false);
        A("FireExtinguisher", 14, 2, anchor: false);
        A("Rack", 15, 2);
        A("MedkitFilled", 15, 2, anchor: false);
        A("OreProcessor", 17, 2);
        // запад: стеллажи, проход к шлюзу (10,5) свободен
        A("ShelfMetal", 10, 6, East); A("ShelfMetal", 10, 7, East);
        A("Rack", 10, 8);
        // восток
        A("ShelfMetal", 17, 6, West);
        A("LockerMedical", 17, 7);
        A("VendingMachineSalvage", 17, 8);
        A("Recycler", 16, 8);
        // ящики: у стен и в зоне погрузки, шлюзы и проходы не перекрыты
        foreach (var (x, y) in new[] { (10, 3), (10, 4), (11, 8), (14, 3), (14, 7), (15, 7), (15, 8), (17, 3), (17, 4) })
            A("CrateGenericSteel", x, y, anchor: false);

        // =============== МАШИННОЕ ОТДЕЛЕНИЕ (x 19..22): генератор -> подстанция -> АПЦ, баллоны, ремонт
        A("GeneratorBasic", 19, 7);
        A("CableHV", 19, 7);
        A("CableHV", 19, 8);
        A("SubstationBasic", 19, 8);
        A("CableMV", 19, 8);
        A("CableMV", 19, 9);
        A("APCBasic", 19, 9);
        for (var x = 2; x <= 22; x++)
            for (var y = 2; y <= 8; y++)
                if (Inside(x, y))
                    A("CableApcExtension", x, y);
        foreach (var ((x, y), (kind, _)) in Hull)
            if (kind == "wall")
                A("CableApcExtension", x, y);

        A("GasPort", 19, 3);
        A("AirCanister", 19, 3);
        A("GasVentPump", 19, 2, North);
        A("AirAlarm", 4, 9);
        A("AirAlarm", 15, 9);
        A("OxygenCanister", 20, 3);
        A("OxygenCanister", 21, 3);
        A("AirCanister", 20, 4);
        A("PortableScrubber", 21, 7);
        A("ClosetToolFilled", 20, 7);
        A("WeldingFuelTank", 20, 8);
        A("ClosetFireFilled", 20, 2);
        A("EmergencyOxygenTank", 22, 4, anchor: false);
        A("FireExtinguisher", 19, 4, anchor: false);
        A("CrateGenericSteel", 22, 6, anchor: false);

        // =============== ОГНЕВАЯ ПАЛУБА (x 24..27): турель, перила, бампер
        A("GoobRailTurretBase", 24.5f, 5f, anchor: false);
        A("GoobRailTurretMG", 24.5f, 5f, East, anchor: false);
        foreach (var x in new[] { 24, 25, 26 }) { A("Railing", x, 3); A("Railing", x, 7, North); }
        A("Railing", 24, 3, West); A("Railing", 24, 7, West);
        A("Railing", 26, 3, East); A("Railing", 26, 7, East);
        A("GoobRailBumperLeft", 27, 4, East);
        A("GoobRailBumper", 27, 5, East);
        A("GoobRailBumperRight", 27, 6, East);
        A("FireExtinguisher", 25, 7, anchor: false);

        // =============== СВЕТ: плафоны вдоль бортов, прожекторы и маяки
        foreach (var x in new[] { 4, 7, 11, 14, 17, 20 })
        {
            if (Inside(x, 8)) A("Poweredlight", x, 8);
            if (Inside(x, 2)) A("Poweredlight", x, 2, North);
        }

        // прожекторы и маяки - настенные: спрайт крепится на внешнюю грань борта,
        // смещение наружу от центра стенового тайла по направлению взгляда
        const float WallOff = 0.3f;
        A("GoobRailSearchlight", 9, 1 - WallOff);
        A("GoobRailSearchlight", 13, 1 - WallOff);
        A("GoobRailSearchlight", 9, 9 + WallOff, North);
        A("GoobRailSearchlight", 15, 9 + WallOff, North);
        A("GoobRailSearchlight", 1 - WallOff, 4, West);
        A("GoobRailSearchlight", 23 + WallOff, 4, East);
        A("GoobRailSearchlight", 23 + WallOff, 6, East);
        foreach (var x in new[] { 4, 18 })
        {
            A("GoobRailBeacon", x, 1 - WallOff);
            A("GoobRailBeacon", x, 9 + WallOff, North);
        }
        return l;
    }
}