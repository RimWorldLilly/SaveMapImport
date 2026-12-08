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
        if (parent is not Settlement || parent.Faction != Faction.OfPlayer || Find.Maps.Count > 0)
            return;

        var settings = SaveMapImportMod.Settings;
        if (settings == null || !settings.pendingImport)
            return;

        if (SaveGameMapReader.TryGetSelectedMap(out var sourceMap))
            mapSize = new IntVec3(sourceMap.Width, 0, sourceMap.Height);
    }

    public static void Postfix(Map __result, MapParent parent)
    {
        if (__result == null || parent is not Settlement ||
            parent.Faction != Faction.OfPlayer || Find.Maps.Count > 1)
            return;

        var settings = SaveMapImportMod.Settings;
        if (settings == null || !settings.pendingImport ||
            !SaveGameMapReader.TryGetSelectedMap(out var sourceMap))
            return;

        if (SourceMapImporter.TryImport(__result, sourceMap, settings))
        {
            settings.pendingImport = false;
            settings.Write();
            Messages.Message("기존 정착지 지도 가져오기를 완료했습니다.", MessageTypeDefOf.PositiveEvent, false);
        }
        else
        {
            Messages.Message("지도 가져오기에 실패했습니다. 기본 생성 지도를 유지합니다.", MessageTypeDefOf.RejectInput, false);
        }
    }
}