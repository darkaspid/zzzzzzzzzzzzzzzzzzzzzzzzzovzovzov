<#
 Install-Inferno.ps1  -  жёсткие пожары / горение / давление / взрывы для GoobStation
 Запуск:  powershell -ExecutionPolicy Bypass -File .\Install-Inferno.ps1 [-Root C:\SS14\Goob...] [-Build] [-Revert] [-ExplosionMul 1.6]

 Что делает:
  * Content.Server/_Inferno/InfernoSystem.cs  - новая серверная система (всё в одном файле, ванильный код не трогает)
      - горящие сущности калечат всё вокруг (предметы, структуры, мобов), поджигают соседей
      - пол под огнём: плитка -> Обгоревшая -> Обугленная (-> голая обшивка при сильном огне)
      - конструкции покрываются копотью (оверлей-спрайт), раскалённый газ плавит/поджигает
      - перепад давления (>350 кПа) ломает структуры, видны дымки от напряжения
      - взрыв: огненный шар, ударная волна, угли, дым, подпалины на полу, поджог, ожог плитки, долгое тление
  * Resources/Textures/_Inferno  - процедурно сгенерированные текстуры/RSI-анимации (углы, дым, пламя, шар, волна, копоть, подпалины, плитки)
  * Resources/Prototypes/_Inferno - эффекты-сущности и плитки
  * Патчит damagePerIntensity во всех explosion-прототипах (бэкап *.inferno.bak, маркер INFERNO-PATCHED)
 Нужен Windows PowerShell 5.1 (System.Drawing).
#>
[CmdletBinding()]
param([string]$Root, [switch]$Revert, [switch]$Build, [double]$ExplosionMul = 1.6)
$ErrorActionPreference = 'Stop'
$inv = [Globalization.CultureInfo]::InvariantCulture

if ($PSVersionTable.PSEdition -eq 'Core') {
    $a = @('-NoProfile','-ExecutionPolicy','Bypass','-File',$PSCommandPath,'-ExplosionMul',$ExplosionMul.ToString($inv))
    if ($Root) { $a += @('-Root',$Root) }; if ($Revert) { $a += '-Revert' }; if ($Build) { $a += '-Build' }
    & powershell.exe @a; exit $LASTEXITCODE
}

# ---------- поиск билда ----------
if (-not $Root) {
    $c = @(Get-ChildItem 'C:\SS14' -Directory -ErrorAction SilentlyContinue | Where-Object {
        (Test-Path "$($_.FullName)\Content.Server") -and (Test-Path "$($_.FullName)\Resources") })
    $pick = $c | Where-Object { $_.Name -match 'goob' } | Select-Object -First 1
    if (-not $pick) { $pick = $c | Select-Object -First 1 }
    if ($pick) { $Root = $pick.FullName }
    if ($c.Count -gt 1) { Write-Host ("Найдено билдов: " + (($c | % Name) -join ', ') + "  (укажи -Root, если выбран не тот)") -ForegroundColor Yellow }
}
if (-not $Root -or -not (Test-Path "$Root\Content.Server")) { throw "Билд не найден. Передай -Root C:\путь\к\GoobStation" }
Write-Host "Билд: $Root" -ForegroundColor Cyan

$dirSrv = "$Root\Content.Server\_Inferno"
$dirProto = "$Root\Resources\Prototypes\_Inferno"
$dirTex = "$Root\Resources\Textures\_Inferno"
$utf8 = New-Object Text.UTF8Encoding $false

function Get-ExplosionFiles {
    Get-ChildItem "$Root\Resources\Prototypes" -Recurse -Filter *.yml -ErrorAction SilentlyContinue |
        Select-String -Pattern '^\s*-?\s*type:\s*explosion\b' -List | ForEach-Object { $_.Path }
}

if ($Revert) {
    foreach ($d in $dirSrv,$dirProto,$dirTex) { if (Test-Path $d) { Remove-Item $d -Recurse -Force; Write-Host "удалено $d" } }
    Get-ChildItem "$Root\Resources\Prototypes" -Recurse -Filter *.inferno.bak | ForEach-Object {
        $orig = $_.FullName -replace '\.inferno\.bak$',''
        Move-Item $_.FullName $orig -Force; Write-Host "восстановлено $orig" }
    Write-Host 'Откат готов.' -ForegroundColor Green; exit 0
}

# ---------- определяем namespace нужных типов ----------
function Find-Ns([string]$cls) {
    $f = Get-ChildItem "$Root\Content.Server","$Root\Content.Shared" -Recurse -Filter "$cls.cs" -ErrorAction SilentlyContinue |
         Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' } | Select-Object -First 1
    if (-not $f) { Write-Warning "не найден $cls.cs"; return $null }
    $m = Select-String -Path $f.FullName -Pattern '^\s*namespace\s+([\w\.]+)' | Select-Object -First 1
    if ($m) { return $m.Matches[0].Groups[1].Value } else { return $null }
}
$nsList = foreach ($t in 'FlammableComponent','FlammableSystem','AtmosphereSystem','DamageableComponent','DamageableSystem',
                         'DamageSpecifier','FixedPoint2','MobStateComponent','ExplosiveComponent','ContentTileDefinition') { Find-Ns $t }
$usings = ($nsList + @('System','System.Numerics','System.Collections.Generic','Robust.Shared.GameObjects','Robust.Shared.Map',
    'Robust.Shared.Map.Components','Robust.Shared.Random','Robust.Shared.Timing') | Where-Object { $_ } | Sort-Object -Unique |
    ForEach-Object { "using $_;" }) -join "`n"

# глубина отрисовки (проверяем, что значения enum существуют)
$dd = Get-ChildItem "$Root\Content.Shared","$Root\Content.Client" -Recurse -Filter 'DrawDepth.cs' -ErrorAction SilentlyContinue | Select-Object -First 1
$ddText = if ($dd) { Get-Content $dd.FullName -Raw } else { '' }
$dFx = if ($ddText -match '\bEffects\b') { 'Effects' } else { 'Overlays' }
$dFloor = if ($ddText -match '\bFloorObjects\b') { 'FloorObjects' } else { 'FloorTiles' }

New-Item -ItemType Directory -Force -Path $dirSrv,$dirProto | Out-Null

# ================= C# система =================
$cs = @'
//__USINGS__

namespace Content.Server._Inferno;

/// <summary>Сгенерировано Install-Inferno.ps1. Жёсткий огонь, давление и взрывы.</summary>
public sealed class InfernoSystem : EntitySystem
{
    // ---- крутилки ----
    private const float FireDamageMul = 2.0f;      // доп. урон от горения
    private const float HotGasTemp = 380f;         // К, с этого газ калечит структуры
    private const float OverPressure = 350f;       // кПа, с этого давление ломает структуры
    private const float StructureDamageMul = 0.6f; // доля доп. Structural-урона по закреплённым объектам
    private const int   SweepPerSecond = 200;      // сколько сущностей проверяем за проход

    [Dependency] private readonly AtmosphereSystem _atmos = default!;
    [Dependency] private readonly FlammableSystem _flam = default!;
    [Dependency] private readonly DamageableSystem _dmg = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly SharedTransformSystem _xform = default!;
    [Dependency] private readonly TileSystem _tile = default!;
    [Dependency] private readonly ITileDefinitionManager _tiles = default!;
    [Dependency] private readonly IRobustRandom _rng = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private readonly List<EntityUid> _pool = new();
    private int _cursor;
    private readonly Dictionary<EntityUid, int> _soot = new();
    private readonly List<After> _after = new();
    private TimeSpan _next;
    private int _budget;

    private sealed class After
    {
        public MapCoordinates C;
        public float R;
        public TimeSpan End;
    }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ExplosiveComponent, EntityTerminatingEvent>(OnExplosiveGone);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        if (now < _next)
            return;
        _next = now + TimeSpan.FromSeconds(0.75);
        _budget = 140;

        Burn();
        Sweep();
        Aftermath(now);
    }

    // ---------------- горящие сущности ----------------
    private void Burn()
    {
        var burning = new List<(EntityUid Uid, FlammableComponent Fl)>();
        var q = EntityQueryEnumerator<FlammableComponent>();
        while (q.MoveNext(out var uid, out var fl))
        {
            if (fl.OnFire && fl.FireStacks > 0.01f)
                burning.Add((uid, fl));
        }

        foreach (var (uid, fl) in burning)
        {
            if (TerminatingOrDeleted(uid))
                continue;

            var xf = Transform(uid);
            var mc = _xform.GetMapCoordinates(uid, xf);
            var stacks = Math.Min(fl.FireStacks, 15f);
            var mob = HasComp<MobStateComponent>(uid);

            // визуал
            if (_rng.Prob(0.55f)) Fx("InfernoEmber", mc, 0.45f);
            if (_rng.Prob(0.25f + stacks * 0.04f)) Fx("InfernoSmoke", mc, 0.4f);
            if (!mob && stacks > 1.5f && _rng.Prob(0.4f)) Fx("InfernoFlame", mc, 0.3f);

            // сам горящий
            if (stacks > 2f)
                Damage(uid, "Heat", Math.Min(14f, stacks * (mob ? 0.4f : 1.25f) * FireDamageMul), !mob);
            if (xf.Anchored && stacks > 1f)
                AddSoot(uid);

            // соседи: предметы, структуры, люди
            foreach (var e in _lookup.GetEntitiesInRange<DamageableComponent>(xf.Coordinates, 1.15f))
            {
                var o = e.Owner;
                if (o == uid || TerminatingOrDeleted(o))
                    continue;

                var oMob = HasComp<MobStateComponent>(o);
                if (stacks > 1f)
                    Damage(o, "Heat", Math.Min(8f, stacks * 0.85f * FireDamageMul), !oMob);
                if (Transform(o).Anchored && stacks > 1.5f)
                    AddSoot(o);
                if (stacks > 2.5f && TryComp<FlammableComponent>(o, out var ofl) && !ofl.OnFire &&
                    _rng.Prob(0.12f + stacks * 0.025f))
                    _flam.AdjustFireStacks(o, 1f + stacks * 0.25f, ofl, ignite: true);
            }

            // пол
            if (stacks > 1f && xf.GridUid is { } grid && _rng.Prob(0.08f + stacks * 0.025f))
                BurnTile(grid, mc.Position, stacks > 9f);
        }
    }

    // ---------------- раскалённый газ и давление ----------------
    private void Sweep()
    {
        if (_cursor >= _pool.Count)
        {
            _pool.Clear();
            _cursor = 0;
            var q = EntityQueryEnumerator<DamageableComponent, TransformComponent>();
            while (q.MoveNext(out var u, out _, out var x))
            {
                if (x.GridUid != null)
                    _pool.Add(u);
            }
            foreach (var k in new List<EntityUid>(_soot.Keys))
            {
                if (TerminatingOrDeleted(k))
                    _soot.Remove(k);
            }
        }

        for (var i = 0; i < SweepPerSecond && _cursor < _pool.Count; i++)
        {
            var uid = _pool[_cursor++];
            if (TerminatingOrDeleted(uid) || HasComp<MobStateComponent>(uid))
                continue;

            var mix = _atmos.GetContainingMixture(uid, false, false);
            if (mix == null)
                continue;

            var xf = Transform(uid);
            var t = mix.Temperature;
            var p = mix.Pressure;

            if (t > HotGasTemp)
            {
                var amt = Math.Min(35f, (t - HotGasTemp) / 20f);
                Damage(uid, "Heat", amt, true);
                if (xf.Anchored) AddSoot(uid);
                var mc = _xform.GetMapCoordinates(uid, xf);
                if (t > 620f && _rng.Prob(0.35f)) Fx("InfernoEmber", mc, 0.5f);
                if (t > 560f && TryComp<FlammableComponent>(uid, out var fl) && !fl.OnFire && _rng.Prob(0.35f))
                    _flam.AdjustFireStacks(uid, 1f, fl, ignite: true);
                if (t > 620f && xf.GridUid is { } g && _rng.Prob(0.2f))
                    BurnTile(g, mc.Position, t > 1100f);
            }

            if (p > OverPressure)
            {
                var over = (p - OverPressure) / 100f;
                Damage(uid, "Blunt", Math.Min(40f, over * over * 2f), true);
                if (xf.Anchored && _rng.Prob(0.3f))
                    Fx("InfernoSmoke", _xform.GetMapCoordinates(uid, xf), 0.5f);
            }
        }
    }

    // ---------------- взрывы ----------------
    private void OnExplosiveGone(Entity<ExplosiveComponent> ent, ref EntityTerminatingEvent args)
    {
        if (!ent.Comp.Exploded)
            return;

        var mc = _xform.GetMapCoordinates(ent.Owner);
        if (mc.MapId == MapId.Nullspace)
            return;

        var gridUid = Transform(ent.Owner).GridUid;
        var power = Math.Max(ent.Comp.TotalIntensity, 10f);
        var radius = Math.Clamp(MathF.Sqrt(power) / 4.5f, 2f, 16f);
        _budget += 200;

        Fx(power > 2500f ? "InfernoShockwaveBig" : "InfernoShockwave", mc, 0f);
        Fx("InfernoFireball", mc, 0f);

        for (var i = 0; i < (int)Math.Clamp(radius * 6f, 10f, 90f); i++) Fx("InfernoEmber", mc, radius * 0.9f);
        for (var i = 0; i < (int)Math.Clamp(radius * 2.5f, 5f, 36f); i++) Fx("InfernoSmoke", mc, radius * 0.8f);
        for (var i = 0; i < (int)Math.Clamp(radius * 1.5f, 3f, 20f); i++) Fx("InfernoScorch" + _rng.Next(1, 4), mc, radius * 0.8f);

        if (gridUid is { } grid)
        {
            var n = (int)Math.Clamp(radius * radius, 4f, 160f);
            for (var i = 0; i < n; i++)
            {
                var a = _rng.NextFloat() * MathF.Tau;
                var r = MathF.Sqrt(_rng.NextFloat()) * radius;
                BurnTile(grid, mc.Position + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r, power > 1500f);
            }
        }

        // поджог и добивание огнём
        var stacks = Math.Clamp(3f + power / 700f, 3f, 14f);
        foreach (var e in _lookup.GetEntitiesInRange<FlammableComponent>(mc, radius * 1.3f))
        {
            if (e.Owner != ent.Owner && !TerminatingOrDeleted(e.Owner))
                _flam.AdjustFireStacks(e.Owner, stacks, e.Comp, ignite: true);
        }
        foreach (var e in _lookup.GetEntitiesInRange<DamageableComponent>(mc, radius * 0.8f))
        {
            if (e.Owner == ent.Owner || TerminatingOrDeleted(e.Owner))
                continue;
            var mob = HasComp<MobStateComponent>(e.Owner);
            Damage(e.Owner, "Heat", Math.Clamp(power / 45f, 5f, 160f), !mob);
        }

        _after.Add(new After { C = mc, R = radius, End = _timing.CurTime + TimeSpan.FromSeconds(5 + radius * 0.8f) });
    }

    private void Aftermath(TimeSpan now)
    {
        for (var i = _after.Count - 1; i >= 0; i--)
        {
            var a = _after[i];
            if (now > a.End) { _after.RemoveAt(i); continue; }

            var n = (int)Math.Clamp(a.R, 2f, 10f);
            for (var k = 0; k < n; k++)
                Fx(_rng.Prob(0.5f) ? "InfernoSmoke" : "InfernoEmber", a.C, a.R);

            if (_rng.Prob(0.45f))
            {
                foreach (var e in _lookup.GetEntitiesInRange<FlammableComponent>(a.C, a.R))
                {
                    if (!e.Comp.OnFire && !TerminatingOrDeleted(e.Owner))
                    {
                        _flam.AdjustFireStacks(e.Owner, 3f, e.Comp, ignite: true);
                        break;
                    }
                }
            }
        }
    }

    // ---------------- хелперы ----------------
    private void Damage(EntityUid uid, string type, float amount, bool ignoreResistances)
    {
        if (amount <= 0f || TerminatingOrDeleted(uid))
            return;
        var spec = new DamageSpecifier();
        spec.DamageDict[type] = FixedPoint2.New(amount);
        if (Transform(uid).Anchored && type is "Heat" or "Blunt" or "Shock")
            spec.DamageDict["Structural"] = FixedPoint2.New(amount * StructureDamageMul);
        _dmg.TryChangeDamage(uid, spec, ignoreResistances: ignoreResistances);
    }

    private void Fx(string proto, MapCoordinates mc, float spread)
    {
        if (_budget <= 0)
            return;
        _budget--;
        var p = mc.Position;
        if (spread > 0f)
        {
            var a = _rng.NextFloat() * MathF.Tau;
            var r = MathF.Sqrt(_rng.NextFloat()) * spread;
            p += new Vector2(MathF.Cos(a), MathF.Sin(a)) * r;
        }
        Spawn(proto, new MapCoordinates(p, mc.MapId));
    }

    private void AddSoot(EntityUid uid)
    {
        _soot.TryGetValue(uid, out var level);
        if (level >= 4)
            return;

        var chance = level switch
        {
            0 => 0.9f,
            1 => 0.7f,
            2 => 0.5f,
            _ => 0.3f,
        };
        if (!_rng.Prob(chance))
            return;

        _soot[uid] = level + 1;
        var offset = new Vector2(_rng.NextFloat(-0.35f, 0.35f), _rng.NextFloat(-0.35f, 0.35f));
        SpawnAttachedTo(_rng.Prob(0.5f) ? "InfernoSoot1" : "InfernoSoot2", new EntityCoordinates(uid, offset));
    }

    /// <summary>плитка -> обгоревшая -> обугленная -> (heavy) голая обшивка</summary>
    private void BurnTile(EntityUid gridUid, Vector2 world, bool heavy)
    {
        if (!TryComp<MapGridComponent>(gridUid, out var grid))
            return;
        var idx = _maps.WorldToTile(gridUid, grid, world);
        var tr = _maps.GetTileRef(gridUid, grid, idx);
        if (_tiles[tr.Tile.TypeId] is not ContentTileDefinition def || def.IsSubFloor)
            return;

        string? next = def.ID switch
        {
            "FloorInfernoScorched" => "FloorInfernoCharred",
            "FloorInfernoCharred" => heavy ? "Plating" : null,
            _ => "FloorInfernoScorched",
        };
        if (next == null || !_tiles.TryGetDefinition(next, out var tileDef) || tileDef is not ContentTileDefinition nd)
            return;

        _tile.ReplaceTile(tr, nd);
    }
}

'@
[IO.File]::WriteAllText("$dirSrv\InfernoSystem.cs", $cs.Replace('//__USINGS__', $usings), $utf8)
Write-Host 'C#: готово' -ForegroundColor Green

# ================= генератор спрайтов =================
$gfx = @'
using System;
using System.Drawing;
using System.IO;

public static class InfernoGfx
{
    public delegate int Px(int x, int y, int f);

    static int H(int x, int y, int s)
    {
        unchecked
        {
            int h = x * 374761393 + y * 668265263 + s * 1274126177;
            h = (h ^ (h >> 13)) * 1274126177;
            return h ^ (h >> 16);
        }
    }
    static float Rnd(int x, int y, int s) { return (H(x, y, s) & 0xFFFF) / 65535f; }
    static float Vn(float x, float y, int s)
    {
        int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
        float fx = x - xi, fy = y - yi;
        fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
        float a = Rnd(xi, yi, s), b = Rnd(xi + 1, yi, s), c = Rnd(xi, yi + 1, s), d = Rnd(xi + 1, yi + 1, s);
        return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
    }
    static float Fbm(float x, float y, int s)
    {
        float v = 0, a = 0.5f;
        for (int i = 0; i < 4; i++) { v += a * Vn(x, y, s + i * 17); x *= 2; y *= 2; a *= 0.5f; }
        return v;
    }
    static float Cl(float v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }
    static int B(float v) { return (int)Math.Max(0, Math.Min(255, v)); }
    static int C(float a, float r, float g, float b) { return (B(a * 255) << 24) | (B(r) << 16) | (B(g) << 8) | B(b); }
    static void Lerp(float t, float r0, float g0, float b0, float r1, float g1, float b1, out float r, out float g, out float b)
    { r = r0 + (r1 - r0) * t; g = g0 + (g1 - g0) * t; b = b0 + (b1 - b0) * t; }
    static int Fire(float t, float a)
    {
        float r, g, b; t = Cl(t);
        if (t < 0.35f) Lerp(t / 0.35f, 120, 10, 0, 230, 60, 5, out r, out g, out b);
        else if (t < 0.7f) Lerp((t - 0.35f) / 0.35f, 230, 60, 5, 255, 170, 20, out r, out g, out b);
        else Lerp((t - 0.7f) / 0.3f, 255, 170, 20, 255, 245, 190, out r, out g, out b);
        return C(a, r, g, b);
    }
    static void Sheet(string path, int w, int h, int frames, Px px)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using (Bitmap bmp = new Bitmap(w * frames, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
        {
            for (int f = 0; f < frames; f++)
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        bmp.SetPixel(f * w + x, y, Color.FromArgb(px(x, y, f)));
            bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }
    }

    public static void Ember(string p)
    {
        Random rnd = new Random(5);
        float[] sx = new float[7], sy = new float[7], vx = new float[7], vy = new float[7];
        for (int i = 0; i < 7; i++) { sx[i] = 6 + (float)rnd.NextDouble() * 20; sy[i] = 18 + (float)rnd.NextDouble() * 12; vx[i] = ((float)rnd.NextDouble() - 0.5f) * 2.2f; vy[i] = -(1.2f + (float)rnd.NextDouble() * 1.6f); }
        Sheet(p, 32, 32, 8, delegate (int x, int y, int f)
        {
            float best = 0;
            for (int i = 0; i < 7; i++)
            {
                float px = sx[i] + vx[i] * f + (float)Math.Sin(f * 0.9 + i) * 0.8f;
                float py = sy[i] + vy[i] * f;
                float d = (float)Math.Sqrt((x - px) * (x - px) + (y - py) * (y - py));
                float life = 1f - f / 8f;
                float v = Cl(1.3f - d / (1.2f + life)) * life * 1.4f;
                if (v > best) best = v;
            }
            if (best <= 0.05f) return 0;
            return Fire(best, Cl(best * 1.5f));
        });
    }

    public static void Smoke(string p)
    {
        Sheet(p, 32, 32, 8, delegate (int x, int y, int f)
        {
            float t = f / 7f;
            float cx = 16 + (float)Math.Sin(f * 0.5) * 2, cy = 24 - t * 12, rad = 4 + t * 11;
            float dx = x - cx, dy = y - cy, d = (float)Math.Sqrt(dx * dx + dy * dy);
            float n = Fbm(x * 0.22f + f * 0.3f, y * 0.22f - f * 0.4f, 3);
            float edge = rad * (0.7f + n * 0.6f);
            float v = Cl(1f - d / edge);
            float a = v * (0.75f - t * 0.7f) * (0.6f + n * 0.6f);
            if (a <= 0.02f) return 0;
            float g = 60 + n * 60 + (1 - t) * 25;
            return C(a, g + (1 - t) * 20, g, g - 8);
        });
    }

    public static void Flame(string p)
    {
        Sheet(p, 32, 32, 6, delegate (int x, int y, int f)
        {
            float nx = (x - 15.5f) / 15.5f, ny = (29f - y) / 27f;
            if (ny < 0 || ny > 1.05f) return 0;
            float sway = (float)Math.Sin(f * 1.7f + ny * 4f) * 0.12f * ny;
            float h = 0.78f + 0.2f * (float)Math.Sin(f * 2.1f) + (Rnd(f, 3, 9) - 0.5f) * 0.15f;
            if (ny > h) return 0;
            float w = 0.62f * (float)Math.Pow(1f - ny / h, 0.7f) * (1f - 0.2f * ny) + 0.04f;
            float d = Math.Abs(nx - sway);
            w *= 0.75f + Fbm(x * 0.3f, y * 0.3f - f * 0.9f, 11) * 0.6f;
            if (d > w) return 0;
            float heat = (1f - d / w) * 0.75f + (1f - ny / h) * 0.35f;
            return Fire(heat, Cl((1f - d / w) * 2f));
        });
    }

    public static void Fireball(string p)
    {
        Sheet(p, 64, 64, 8, delegate (int x, int y, int f)
        {
            float t = f / 7f, R = 10 + 22 * (float)Math.Sqrt(t);
            float dx = x - 31.5f, dy = y - 31.5f, d = (float)Math.Sqrt(dx * dx + dy * dy);
            float n = Fbm(x * 0.12f + f, y * 0.12f - f, 21);
            float edge = R * (0.75f + n * 0.5f);
            if (d > edge) return 0;
            float k = d / edge;
            float heat = (1f - k) * (1.15f - t * 0.95f) + n * 0.15f;
            float a = Cl((1f - k) * 3f) * (1f - Cl((t - 0.55f) / 0.45f) * 0.8f);
            if (heat < 0.18f) { float g = 40 + n * 40; return C(a * 0.8f, g, g, g); }
            return Fire(heat, a);
        });
    }

    public static void Shock(string p, int S)
    {
        Sheet(p, S, S, 8, delegate (int x, int y, int f)
        {
            float t = (f + 1) / 8f, c = (S - 1) / 2f;
            float dx = x - c, dy = y - c, d = (float)Math.Sqrt(dx * dx + dy * dy) / c;
            float r = 0.12f + 0.85f * (1f - (1f - t) * (1f - t));
            float th = 0.12f * (1f - t) + 0.02f;
            float rr = r * (0.96f + Fbm(x * 0.08f, y * 0.08f, 31) * 0.08f);
            float k = Math.Abs(d - rr) / th;
            float a = k < 1f ? (1f - k) * (1f - t * 0.8f) : 0f;
            float fill = d < rr ? (1f - d / rr) * 0.12f * (1f - t) : 0f;
            float tot = Cl(a + fill);
            if (tot < 0.02f) return 0;
            float heat = Cl(a * 1.1f);
            return C(tot, 255, 190 + 60 * heat, 120 + 120 * heat);
        });
    }

    public static void Scorch(string p, int seed)
    {
        Sheet(p, 32, 32, 1, delegate (int x, int y, int f)
        {
            float dx = x - 15.5f, dy = y - 15.5f, d = (float)Math.Sqrt(dx * dx + dy * dy) / 15.5f;
            float ang = (float)Math.Atan2(dy, dx);
            float n = Fbm(x * 0.25f, y * 0.25f, seed);
            float streak = Fbm(ang * 2.5f + seed, d * 1.5f, seed + 5);
            float v = (1f - d * (0.8f + streak * 0.5f)) + (n - 0.5f) * 0.7f;
            float a = Cl(v * 1.3f) * 0.85f;
            if (a < 0.05f) return 0;
            float s = 10 + n * 20;
            return C(a, s + 8, s, s - 4);
        });
    }

    public static void Soot(string p, int level)
    {
        Sheet(p, 32, 32, 1, delegate (int x, int y, int f)
        {
            float n = Fbm(x * 0.45f, y * 0.07f + level * 3, 41);
            float edge = 1f - Cl(Math.Min(Math.Min(x, 31 - x), Math.Min(y, 31 - y)) / 10f);
            float v = Cl(n * 1.6f - 0.35f + edge * 0.5f);
            float a = v * (level == 1 ? 0.45f : 0.75f);
            if (a < 0.03f) return 0;
            return C(a, 12, 9, 7);
        });
    }

    public static void Tile(string p, bool charred)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(p));
        using (Bitmap bmp = new Bitmap(128, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
        {
            for (int v = 0; v < 4; v++)
                for (int y = 0; y < 32; y++)
                    for (int x = 0; x < 32; x++)
                    {
                        int gx = v * 32 + x;
                        float n = Fbm(gx * 0.18f, y * 0.18f, 51 + v), m = Fbm(gx * 0.07f, y * 0.07f, 61 + v);
                        float bv = charred ? 22 + n * 18 : 58 + n * 30;
                        float soot = Cl((m - 0.35f) * 3f);
                        bv *= 1f - soot * (charred ? 0.6f : 0.55f);
                        if (x == 0 || y == 0 || x == 31 || y == 31) bv *= 0.75f;
                        float r = bv * 1.05f + (charred ? 4 : 6) * (1 - soot), g = bv, b = bv * 0.92f;
                        float crack = Math.Abs(Fbm(gx * 0.11f, y * 0.11f, 71 + v) - 0.5f);
                        if (charred && crack < 0.025f)
                        {
                            float k = 1f - crack / 0.025f;
                            r += (230 - r) * k * 0.8f; g += (90 - g) * k * 0.8f; b += (20 - b) * k * 0.5f;
                        }
                        else if (!charred && crack < 0.012f) { r *= 0.5f; g *= 0.5f; b *= 0.5f; }
                        bmp.SetPixel(gx, y, Color.FromArgb(255, B(r), B(g), B(b)));
                    }
            bmp.Save(p, System.Drawing.Imaging.ImageFormat.Png);
        }
    }
}
'@
Add-Type -ReferencedAssemblies 'System.Drawing' -TypeDefinition $gfx

function Write-Rsi([string]$dir, [int]$size, $states) {
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $parts = foreach ($s in $states) {
        if ($s.d) { $ds = ($s.d | ForEach-Object { $_.ToString($inv) }) -join ','; "{`"name`":`"$($s.n)`",`"delays`":[[$ds]]}" }
        else { "{`"name`":`"$($s.n)`"}" }
    }
    $json = "{`"version`":1,`"license`":`"CC0-1.0`",`"copyright`":`"Generated by Install-Inferno.ps1`",`"size`":{`"x`":$size,`"y`":$size},`"states`":[" + ($parts -join ',') + "]}"
    [IO.File]::WriteAllText("$dir\meta.json", $json, $utf8)
}

$fx = "$dirTex\Effects"
[InfernoGfx]::Ember("$fx\ember.rsi\ember.png");       Write-Rsi "$fx\ember.rsi" 32 @(@{n='ember'; d=@(0.1)*8})
[InfernoGfx]::Smoke("$fx\smoke.rsi\smoke.png");       Write-Rsi "$fx\smoke.rsi" 32 @(@{n='smoke'; d=@(0.2)*8})
[InfernoGfx]::Flame("$fx\flame.rsi\flame.png");       Write-Rsi "$fx\flame.rsi" 32 @(@{n='flame'; d=@(0.1)*6})
[InfernoGfx]::Fireball("$fx\fireball.rsi\fireball.png"); Write-Rsi "$fx\fireball.rsi" 64 @(@{n='fireball'; d=@(0.08)*8})
[InfernoGfx]::Shock("$fx\shockwave.rsi\shockwave.png", 96);   Write-Rsi "$fx\shockwave.rsi" 96 @(@{n='shockwave'; d=@(0.07)*8})
[InfernoGfx]::Shock("$fx\shockwave_big.rsi\shockwave_big.png", 192); Write-Rsi "$fx\shockwave_big.rsi" 192 @(@{n='shockwave_big'; d=@(0.07)*8})
foreach ($i in 1..3) { [InfernoGfx]::Scorch("$fx\scorch.rsi\scorch$i.png", 100 + $i * 7) }
Write-Rsi "$fx\scorch.rsi" 32 @(@{n='scorch1'},@{n='scorch2'},@{n='scorch3'})
[InfernoGfx]::Soot("$fx\soot.rsi\soot1.png", 1); [InfernoGfx]::Soot("$fx\soot.rsi\soot2.png", 2)
Write-Rsi "$fx\soot.rsi" 32 @(@{n='soot1'},@{n='soot2'})
[InfernoGfx]::Tile("$dirTex\Tiles\scorched.png", $false)
[InfernoGfx]::Tile("$dirTex\Tiles\charred.png", $true)
Write-Host 'Текстуры: готово' -ForegroundColor Green

# ================= прототипы =================
function Entity-Yaml($id, $name, $rsi, $state, $depth, $life, $light) {
    $y = "- type: entity`n  id: $id`n  name: $name`n  save: false`n  categories: [ HideSpawnMenu ]`n  components:`n" +
         "  - type: Sprite`n    noRot: true`n    drawdepth: $depth`n    sprite: _Inferno/Effects/$rsi`n    layers:`n    - state: $state`n      shader: unshaded`n"
    if ($state -like 'scorch*' -or $state -like 'soot*' -or $state -eq 'smoke') { $y = $y -replace '      shader: unshaded`n','' -replace "      shader: unshaded\r?\n", '' }
    if ($light) { $y += "  - type: PointLight`n    radius: $($light[0])`n    energy: $($light[1])`n    color: `"#ff8a2a`"`n    castShadows: false`n" }
    if ($life -gt 0) { $y += "  - type: TimedDespawn`n    lifetime: $($life.ToString($inv))`n" }
    return $y
}
$yaml = @()
$yaml += Entity-Yaml 'InfernoEmber'        'ember'      'ember.rsi'         'ember'         $dFx 0.8  @(1.5,1.2)
$yaml += Entity-Yaml 'InfernoSmoke'        'smoke'      'smoke.rsi'         'smoke'         $dFx 1.6  $null
$yaml += Entity-Yaml 'InfernoFlame'        'flames'     'flame.rsi'         'flame'         $dFx 1.2  @(3,2.2)
$yaml += Entity-Yaml 'InfernoFireball'     'fireball'   'fireball.rsi'      'fireball'      $dFx 0.64 @(7,6)
$yaml += Entity-Yaml 'InfernoShockwave'    'shockwave'  'shockwave.rsi'     'shockwave'     $dFx 0.56 @(5,3)
$yaml += Entity-Yaml 'InfernoShockwaveBig' 'shockwave'  'shockwave_big.rsi' 'shockwave_big' $dFx 0.56 @(9,5)
foreach ($i in 1..3) { $yaml += Entity-Yaml "InfernoScorch$i" 'scorch mark' 'scorch.rsi' "scorch$i" $dFloor 900 $null }
$yaml += Entity-Yaml 'InfernoSoot1' 'soot' 'soot.rsi' 'soot1' $dFx 0 $null
$yaml += Entity-Yaml 'InfernoSoot2' 'soot' 'soot.rsi' 'soot2' $dFx 0 $null
[IO.File]::WriteAllText("$dirProto\effects.yml", ($yaml -join "`n"), $utf8)

$tiles = @'
- type: tile
  id: FloorInfernoScorched
  name: tiles-inferno-scorched
  sprite: /Textures/_Inferno/Tiles/scorched.png
  variants: 4
  placementVariants: [ 0, 1, 2, 3 ]
  baseTurf: Plating
  isSubfloor: false
  footstepSounds:
    collection: FootstepFloor
  friction: 0.3
  heatCapacity: 10000

- type: tile
  id: FloorInfernoCharred
  name: tiles-inferno-charred
  sprite: /Textures/_Inferno/Tiles/charred.png
  variants: 4
  placementVariants: [ 0, 1, 2, 3 ]
  baseTurf: Plating
  isSubfloor: false
  footstepSounds:
    collection: FootstepFloor
  friction: 0.3
  heatCapacity: 10000
'@
[IO.File]::WriteAllText("$dirProto\tiles.yml", $tiles, $utf8)
Write-Host 'Прототипы: готово' -ForegroundColor Green

# ================= усиление взрывов =================
$patched = 0
foreach ($f in (Get-ExplosionFiles)) {
    $lines = [IO.File]::ReadAllLines($f)
    if ($lines.Length -gt 0 -and $lines[0] -match 'INFERNO-PATCHED') { continue }
    Copy-Item $f "$f.inferno.bak" -Force
    $out = New-Object 'System.Collections.Generic.List[string]'
    $out.Add('# INFERNO-PATCHED'); $in = $false; $ind = 0
    foreach ($l in $lines) {
        if ($l -match '^(\s*)damagePerIntensity:') { $in = $true; $ind = $Matches[1].Length; $out.Add($l); continue }
        if ($in) {
            if ($l -match '^(\s*)([A-Za-z]+):\s*([0-9.]+)\s*$' -and $Matches[1].Length -gt $ind) {
                $v = [double]::Parse($Matches[3], $inv) * $ExplosionMul
                $out.Add("$($Matches[1])$($Matches[2]): $($v.ToString('0.###', $inv))"); continue
            }
            elseif ($l.Trim() -ne '' -and (($l.Length - $l.TrimStart().Length) -le $ind)) { $in = $false }
        }
        $out.Add($l)
    }
    [IO.File]::WriteAllLines($f, $out, $utf8); $patched++
}
Write-Host "Взрывы: пропатчено файлов - $patched (x$ExplosionMul урона)" -ForegroundColor Green

if ($Build) {
    Push-Location $Root
    try { dotnet build Content.Server -c Debug --no-restore 2>&1 | Select-Object -Last 25 } finally { Pop-Location }
}
Write-Host "`nГотово. Собери проект (dotnet build) и запусти. Откат: -Revert" -ForegroundColor Cyan
