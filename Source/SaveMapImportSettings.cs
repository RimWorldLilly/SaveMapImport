using Verse;

namespace Lilly.SaveMapImport;

public enum MapImportAction
{
    Import = 0,
    KeepDefault = 1,
    Remove = 2
}

public sealed class SaveMapImportSettings : ModSettings
{
    public string selectedSavePath = "";
    public int selectedMapIndex;
    public bool pendingImport;

    public MapImportAction terrain = MapImportAction.Import;
    public MapImportAction roofs = MapImportAction.Import;
    public MapImportAction structures = MapImportAction.Import;
    public MapImportAction plants = MapImportAction.Import;
    public MapImportAction animals = MapImportAction.Import;
    public MapImportAction pawns = MapImportAction.Import;
    public MapImportAction mechanoids = MapImportAction.Import;
    public MapImportAction items = MapImportAction.Import;
    public MapImportAction corpses = MapImportAction.KeepDefault;
    public MapImportAction filth = MapImportAction.KeepDefault;
    public MapImportAction areas = MapImportAction.Import;

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref selectedSavePath, "selectedSavePath", "");
        Scribe_Values.Look(ref selectedMapIndex, "selectedMapIndex", 0);
        Scribe_Values.Look(ref pendingImport, "pendingImport", false);
        Scribe_Values.Look(ref terrain, "terrain", MapImportAction.Import);
        Scribe_Values.Look(ref roofs, "roofs", MapImportAction.Import);
        Scribe_Values.Look(ref structures, "structures", MapImportAction.Import);
        Scribe_Values.Look(ref plants, "plants", MapImportAction.Import);
        Scribe_Values.Look(ref animals, "animals", MapImportAction.Import);
        Scribe_Values.Look(ref pawns, "pawns", MapImportAction.Import);
        Scribe_Values.Look(ref mechanoids, "mechanoids", MapImportAction.Import);
        Scribe_Values.Look(ref items, "items", MapImportAction.Import);
        Scribe_Values.Look(ref corpses, "corpses", MapImportAction.KeepDefault);
        Scribe_Values.Look(ref filth, "filth", MapImportAction.KeepDefault);
        Scribe_Values.Look(ref areas, "areas", MapImportAction.Import);
    }
}