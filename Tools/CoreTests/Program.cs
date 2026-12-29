using System;
using System.Linq;
using System.Numerics;
using Content.Goobstation.Common.SoftSim.Core;

var failed = 0;
void Check(bool ok, string name)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}");
    if (!ok) failed++;
}

foreach (var kind in Enum.GetValues<SoftSimKind>())
{
    var profile = LatticeProfile.For(kind);
    var lattice = new SoftLattice();
    var bounded = true;

    // Violent input with uneven frame times, including a long hitch.
    for (var f = 0; f < 600; f++)
    {
        var sign = f / 7 % 2 == 0 ? 1 : -1;
        lattice.Update(profile, f % 50 == 0 ? 2f : 1f / 45f, new Vector2(80, -60) * sign, new Vector2(1, 0));
        var output = new Vector2[SoftLattice.Count];
        lattice.Resolve(profile, output);
        foreach (var o in output)
            bounded &= float.IsFinite(o.X) && float.IsFinite(o.Y) && o.Length() <= profile.MaxOffset + 0.001f;
    }

    Check(bounded, $"{kind}: stays finite and inside limits");
    for (var f = 0; f < 600; f++)
        lattice.Update(profile, 1f / 60f, Vector2.Zero, Vector2.Zero);
    Check(lattice.IsAtRest(), $"{kind}: returns to rest");
}

var flag = new SoftLattice();
var flagProfile = LatticeProfile.For(SoftSimKind.Flag);
for (var f = 0; f < 300; f++)
    flag.Update(flagProfile, 1f / 60f, Vector2.Zero, new Vector2(1, 0));
Check(flag.Offset[1].X > 1f && flag.Offset[7] == Vector2.Zero, "flag: hem follows wind, rail pinned");

var chain = new BoneChain();
for (var f = 0; f < 180; f++)
    chain.Update(1f / 60f, new Vector2(4, 0), Vector2.Zero);
Check(chain.Offset[3].X < chain.Offset[1].X && chain.Offset[1].X < 0 && chain.Offset[0] == Vector2.Zero,
    "cloth: hem trails behind movement most");
for (var f = 0; f < 600; f++)
    chain.Update(1f / 60f, Vector2.Zero, Vector2.Zero);
Check(chain.IsAtRest(), "cloth: settles");

var run = new CableNetwork();
for (var x = 0; x < 11; x++)
    run.AddTile(x, 0, x == 0 ? 4 : x == 10 ? 8 : 4 | 8, 2f);

var held = run.Arms(5, 0)[0][0];
void Simulate(Vector2? pull, int frames)
{
    for (var f = 0; f < frames; f++)
    {
        run.ClearSnags();
        if (pull is { } value)
            run.Snag(held, value);
        run.Update(1f / 60f);
    }
}

Simulate(new Vector2(0, 500), 300);
Check(MathF.Abs(held.Offset.Y - 96f) < 0.01f, "cable: never further than three tiles");
var left = run.Arms(3, 0)[0][0].Offset.Y;
var mid = run.Arms(4, 0)[0][0].Offset.Y;
Check(left > 20 && mid > left && mid < 96, "cable: neighbor tiles are dragged along");
Check(MathF.Abs((96 - mid) - (mid - left)) < 4f, "cable: taut (straight run)");
Simulate(new Vector2(0, 96), 600);
Check(MathF.Abs(run.Arms(4, 0)[0][0].Offset.Y - mid) < 1f, "cable: stays taut while the object rests");

var seamless = true;
for (var x = 0; x < 10; x++)
    seamless &= ReferenceEquals(run.Arms(x, 0)[0].Last(), run.Arms(x + 1, 0).Last().Last());
Check(seamless, "cable: tiles share border nodes");
Simulate(null, 600);
Check(Enumerable.Range(0, 11).All(x => run.IsTileAtRest(x, 0)), "cable: springs back when released");

var tee = new CableNetwork();
tee.AddTile(0, 0, 4, 2f);
tee.AddTile(1, 0, 1 | 4 | 8, 2f);
tee.AddTile(2, 0, 8, 2f);
tee.AddTile(1, 1, 2, 2f);
for (var f = 0; f < 200; f++)
{
    tee.ClearSnags();
    tee.Snag(tee.Arms(1, 0)[0][0], new Vector2(30, -30));
    tee.Update(1f / 60f);
}
Check(tee.Arms(1, 1)[0].Last().Offset.Length() > 3f, "cable: junction branches move together");

var trip = new CableNetwork();
trip.AddTile(0, 0, 4, 0f, true);
trip.AddTile(1, 0, 8, 0f, true);
for (var f = 0; f < 60; f++)
{
    trip.ClearSnags();
    trip.Snag(trip.Arms(0, 0)[0].Last(), new Vector2(0, 8));
    trip.Update(1f / 60f);
}
Check(trip.Arms(0, 0)[0].Last().Offset.Y == 8 && trip.Arms(0, 0)[0][0].Offset == Vector2.Zero
      && trip.Arms(0, 0)[0][2].Offset.Y > 2, "tripwire: two-tile wire bends between its pegs");

var corner = new CableNetwork();
corner.AddTile(0, 0, 4, 0f, true);
corner.AddTile(1, 0, 8 | 1, 0f, true);
corner.AddTile(1, 1, 2, 0f, true);
corner.ClearSnags();
corner.Snag(corner.Arms(0, 0)[0].Last(), new Vector2(0, 8));
for (var f = 0; f < 60; f++)
    corner.Update(1f / 60f);
Check(corner.Arms(1, 0)[0][0].Offset == Vector2.Zero && corner.Arms(1, 1)[0][2].Offset == Vector2.Zero
      && corner.Arms(0, 0)[0].Last().Offset.Y == 8, "tripwire: corner post holds, held snag survives caching");

var cape = new BoneChain();
for (var f = 0; f < 120; f++)
    cape.Update(1f / 60f, new Vector2(3, 0), Vector2.Zero);
Check(cape.Offset[3].X < -4f && cape.Flare > 0.3f, "cloth: clearly visible at walking speed");

var w = SoftMath.Wind(101, 101, 101, 20, 101, null, Vector2.Zero);
Check(w.X > 0.9f && MathF.Abs(w.Y) < 0.01f, "wind: blows toward low pressure");
Check(SoftMath.Wind(101, 101, 101, null, 101, null, Vector2.Zero) == Vector2.Zero, "wind: walls block");
Check(SoftMath.Wind(40, 40, 40, 40, 40, 101, Vector2.UnitY).Y > 0.9f, "wind: gust after equalization");

Console.WriteLine(failed == 0 ? "ALL PASSED" : $"{failed} FAILED");
return failed;
