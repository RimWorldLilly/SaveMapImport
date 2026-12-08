using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Lilly.SaveMapImport;

[StaticConstructorOnStartup]
public static class Patches
{
    static Patches()
    {
        new Harmony("Lilly.SaveMapImport").PatchAll(Assembly.GetExecutingAssembly());
    }
}

[HarmonyPatch(typeof(Page_SelectStartingSite), nameof(Page_SelectStartingSite.ExtraOnGUI))]
public static class PageSelectStartingSitePatch
{
    public static void Postfix()
    {
        const float width = 190f;
        const float height = 34f;
        var rect = new UnityEngine.Rect(12f, 12f, width, height);
        if (Widgets.ButtonText(rect, "기존 지도 가져오기"))
            Find.WindowStack.Add(new ImportWindow());
    }
}

[HarmonyPatch(typeof(MapGenerator), nameof(MapGenerator.GenerateMap))]
public static class MapGeneratorGenerateMapPatch
{
    public static void Prefix(ref IntVec3 mapSize, MapParent parent)
    {
        if (parent is not Settlement || parent.Faction != Faction.OfPlayer)
            return;

        if (!SaveGameMapReader.TryGetSelectedMap(out var sourceMap))
            return;

        mapSize = new IntVec3(sourceMap.Width, 0, sourceMap.Height);
        Log.Message($"[SaveMapImport] Using source map size {mapSize} from map index {sourceMap.Index}.");
    }
}