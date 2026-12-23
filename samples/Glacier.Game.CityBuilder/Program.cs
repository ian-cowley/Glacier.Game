using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Glacier.Game.WorldGen;

bool isPhase1 = args.Any(a => a.Equals("--phase1", StringComparison.OrdinalIgnoreCase));
string[] pathArgs = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();

string folderName = isPhase1 ? "male_phase1" : "male_phase0";
string baseDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "assets", "city", folderName));
if (pathArgs.Length > 0) baseDir = Path.GetFullPath(pathArgs[0]);

string kitDir = Path.Combine(baseDir, "kit");
string cacheDir = Path.Combine(baseDir, "cache");
string bakuDir = Path.Combine(baseDir, "baku_export");
string pureBundle = Path.Combine(baseDir, isPhase1 ? "male_phase1.glaciercity" : "male_phase0.glaciercity");
string selfContainedBundle = Path.Combine(baseDir, isPhase1 ? "male_phase1_with_glb.glaciercity" : "male_phase0_with_glb.glaciercity");

var sw = Stopwatch.StartNew();
Console.WriteLine($"Generating Malé, Maldives {(isPhase1 ? "Phase 1 (12K / 880K)" : "Phase 0 (1K)")} city -> {baseDir}");
CityBlueprint bp = isPhase1
    ? CityBlueprint.CreateMaleMaldivesPhase1(seed: 1902)
    : CityBlueprint.CreateMaleMaldivesPhase0(seed: 1901);

CityData city = CityParcelGenerator.Generate(bp);
long genMs = sw.ElapsedMilliseconds;
int overlaps = CollisionFreeScatterer.VerifyZeroBuildingOverlaps(city);

long pureBytes = CityBundleWriter.WriteBundle(city, pureBundle, kitDirectory: kitDir, includeGlbCache: false);
long fullBytes = CityBundleWriter.WriteBundle(city, selfContainedBundle, kitDirectory: kitDir, glbCacheDirectory: cacheDir, includeGlbCache: true);

// Export full dataset for Phase 0; cap Baku Cycles render view at 140K prioritized instances for crisp fast rendering
// while keeping ALL 880K+ rows inside male_phase1.glaciercity.
int maxBaku = isPhase1 ? 140000 : 0;
CityBundleWriter.ExportBakuSceneData(city, bakuDir, maxBakuInstances: maxBaku);
sw.Stop();

Console.WriteLine($"Generation time: {genMs} ms (total pipeline {sw.ElapsedMilliseconds} ms)");
Console.WriteLine($"Archetypes     : {bp.Archetypes.Count}");
Console.WriteLine($"Buildings      : {city.Buildings.Count:N0}");
Console.WriteLine($"Instances      : {city.Instances.Count:N0}");
Console.WriteLine($"Roads          : {city.Roads.Count:N0}");
Console.WriteLine($"Piers          : {city.Piers.Count:N0}");
Console.WriteLine($"BVH Overlaps   : {overlaps}");
Console.WriteLine($"Pure bundle    : {pureBytes:N0} bytes ({pureBytes / (1024.0 * 1024.0):F2} MB) -> {pureBundle}");
Console.WriteLine($"Full w/ GLB    : {fullBytes:N0} bytes ({fullBytes / (1024.0 * 1024.0):F2} MB) -> {selfContainedBundle}");

if (isPhase1)
{
    Console.WriteLine("\nCategory summary:");
    foreach (var grp in city.Instances.GroupBy(i => bp.Archetypes[i.ArchetypeId].Category).OrderBy(g => g.Key))
        Console.WriteLine($"  {grp.Key,-14} {grp.Count(),8:N0}");

    if (overlaps != 0) { Console.Error.WriteLine($"ERROR: {overlaps} overlapping buildings!"); Environment.Exit(2); }
    if (city.Buildings.Count < 12000) { Console.Error.WriteLine($"ERROR: Only {city.Buildings.Count} buildings (< 12,000)."); Environment.Exit(3); }
    if (city.Instances.Count < 880000) { Console.Error.WriteLine($"ERROR: Only {city.Instances.Count} instances (< 880,000)."); Environment.Exit(4); }
    if (fullBytes >= 15L * 1024 * 1024) { Console.Error.WriteLine($"ERROR: Self-contained bundle {fullBytes} bytes exceeded 15 MB budget."); Environment.Exit(5); }
    Console.WriteLine("\nSUCCESS: Phase 1 city generation gates passed.");
}
else
{
    if (overlaps != 0) { Console.Error.WriteLine($"ERROR: {overlaps} overlapping buildings!"); Environment.Exit(2); }
    if (city.Buildings.Count < 1000) { Console.Error.WriteLine($"ERROR: Only {city.Buildings.Count} buildings (< 1,000)."); Environment.Exit(3); }
    if (fullBytes >= 2L * 1024 * 1024) { Console.Error.WriteLine($"ERROR: Self-contained bundle {fullBytes} bytes exceeded 2 MB budget."); Environment.Exit(4); }
    Console.WriteLine("\nSUCCESS: Phase 0 city generation gates passed.");
}
