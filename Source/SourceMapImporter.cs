using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Xml;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Lilly.SaveMapImport;

/// <summary>
/// Loads one map node from an existing save through RimWorld's own Scribe/Map
/// serialization path, then transfers supported map data to the newly generated map.
/// The source save is opened read-only; no source file is ever rewritten.
/// </summary>
public static class SourceMapImporter
{
    public static bool TryImport(Map target, SaveGameMapInfo mapInfo, SaveMapImportSettings settings)
    {
        if (target == null || mapInfo == null || settings == null)
            return false;

        Map source = null;
        // Keep source faction instances alive until Scribe resolves references
        // from the selected map (Pawn.Faction, guest host, etc.).
        var sourceFactions = new List<Faction>();
        var sourceIdeos = new List<Ideo>();
        WorldObject sourceMapParent = null;
        var enteredGame = false;
        var enteredMaps = false;

        try
        {
            Scribe.loader.InitLoading(settings.selectedSavePath);

            if (!Scribe.EnterNode("game"))
                throw new InvalidOperationException("Save has no game node.");
            enteredGame = true;

            // The map node contains faction references by load ID, but the
            // faction objects live under game/world/factionManager. Load those
            // objects into the same Scribe cross-reference session first.
            var sourceIdeoListNode = Scribe.loader.curXmlParent["world"]?
                ["ideoManager"]?["ideos"];
            if (sourceIdeoListNode != null)
            {
                foreach (XmlNode ideoNode in sourceIdeoListNode.ChildNodes)
                {
                    if (ideoNode.NodeType != XmlNodeType.Element)
                        continue;

                    var sourceIdeo = ScribeExtractor.SaveableFromNode<Ideo>(
                        ideoNode, Array.Empty<object>());
                    if (sourceIdeo != null)
                        sourceIdeos.Add(sourceIdeo);
                }
            }

            var factionListNode = Scribe.loader.curXmlParent["world"]?
                ["factionManager"]?["allFactions"];
            if (factionListNode != null)
            {
                foreach (XmlNode factionNode in factionListNode.ChildNodes)
                {
                    if (factionNode.NodeType != XmlNodeType.Element)
                        continue;

                    var sourceFaction = ScribeExtractor.SaveableFromNode<Faction>(
                        factionNode, Array.Empty<object>());
                    if (sourceFaction != null)
                        sourceFactions.Add(sourceFaction);
                }
            }

            // MapInfo.parent is a Scribe reference to a MapParent world object.
            // Load only the selected source parent into this cross-reference
            // session before deserializing the map so that reference can resolve.
            if (!string.IsNullOrEmpty(mapInfo.ParentLoadId) &&
                mapInfo.ParentLoadId.StartsWith("WorldObject_", StringComparison.Ordinal))
            {
                var sourceWorldObjectsNode = Scribe.loader.curXmlParent["world"]?
                    ["worldObjects"]?["worldObjects"];
                var sourceWorldObjectId = mapInfo.ParentLoadId.Substring("WorldObject_".Length);
                var sourceParentNode = sourceWorldObjectsNode?.ChildNodes
                    .Cast<XmlNode>()
                    .FirstOrDefault(node =>
                        node.NodeType == XmlNodeType.Element &&
                        string.Equals(node.SelectSingleNode("ID")?.InnerText,
                            sourceWorldObjectId, StringComparison.Ordinal));

                if (sourceParentNode != null)
                {
                    sourceMapParent = ScribeExtractor.SaveableFromNode<WorldObject>(
                        sourceParentNode, Array.Empty<object>());
                }

                if (sourceMapParent == null)
                    Log.Warning($"[SaveMapImport] Could not load source MapParent '{mapInfo.ParentLoadId}'.");
            }

            if (!Scribe.EnterNode("maps"))
                throw new InvalidOperationException("Save has no maps node.");
            enteredMaps = true;

            // Game stores maps as a Scribe deep list (<maps><li .../>).
            // Scribe_Deep.Look expects a named child, not a numeric list index,
            // so select the actual list element and pass it to Scribe's loader.
            var mapNodes = Scribe.loader.curXmlParent.ChildNodes
                .Cast<XmlNode>()
                .Where(node => node.NodeType == XmlNodeType.Element)
                .ToList();

            if (mapInfo.Index < 0 || mapInfo.Index >= mapNodes.Count)
                throw new ArgumentOutOfRangeException(nameof(mapInfo.Index),
                    "Selected map index is outside the save's map list.");

            source = ScribeExtractor.SaveableFromNode<Map>(
                mapNodes[mapInfo.Index], Array.Empty<object>());

            if (source == null)
                throw new InvalidOperationException("Could not deserialize the selected map node.");

            Scribe.ExitNode();
            enteredMaps = false;
            Scribe.ExitNode();
            enteredGame = false;
            Scribe.loader.FinalizeLoading();

            if (sourceFactions.Count == 0)
                Log.Warning("[SaveMapImport] No source factions were loaded; pawn faction references may be unavailable.");

            // Keep the original parent while finalizing and reading source-map
            // data so source-side faction/home/incident properties remain accurate.
            // The source parent is never inserted into the active WorldObjectsHolder.
            source.info.parent = sourceMapParent as MapParent ?? target.info.parent;
            source.FinalizeLoading();

            TransferTerrainAndRoofs(source, target, settings);
            TransferThings(source, target, settings);
            TransferZonesAndAreas(source, target, settings);

            // The deserialized source map is temporary and never saved as an
            // active map in this world; detach it from the original world object
            // before cleanup to avoid retaining a foreign-world reference.
            source.info.parent = null;

            Log.Message($"[SaveMapImport] Imported map {mapInfo.Index} ({source.Size.x}x{source.Size.z}) into {target}.");
            return true;
        }
        catch (Exception exception)
        {
            if (Scribe.mode != LoadSaveMode.Inactive)
                Scribe.ForceStop();

            Log.Error($"[SaveMapImport] Map import failed; generated map will be retained. {exception}");
            return false;
        }
        finally
        {
            if (source != null)
            {
                try { source.Dispose(); }
                catch (Exception exception) { Log.Warning($"[SaveMapImport] Source map cleanup failed: {exception.Message}"); }
            }
        }
    }

    private static void TransferTerrainAndRoofs(Map source, Map target, SaveMapImportSettings settings)
    {
        if (settings.terrain == MapImportAction.Import)
        {
            var underGridField = FindPrivateField(typeof(TerrainGrid), "underGrid");
            var targetUnderGrid = underGridField?.GetValue(target.terrainGrid) as TerrainDef[];
            if (targetUnderGrid == null)
                Log.Warning("[SaveMapImport] Could not access TerrainGrid underGrid; empty source under-terrain cells cannot be cleared.");

            foreach (var cell in target.AllCells)
            {
                if (!cell.InBounds(source))
                    continue;

                var foundation = source.terrainGrid.FoundationAt(cell);
                var under = source.terrainGrid.UnderTerrainAt(cell);
                var top = source.terrainGrid.TopTerrainAt(cell);

                // Remove any generated foundation first. SetTerrain updates
                // the visible top terrain while a foundation remains active,
                // which can produce incorrect terrain-change side effects.
                if (target.terrainGrid.FoundationAt(cell) != null)
                    target.terrainGrid.RemoveFoundation(cell, false);

                if (top != null)
                    target.terrainGrid.SetTerrain(cell, top);

                // SetUnderTerrain dereferences its argument, so it cannot clear
                // a non-null generated under layer. Mirror its bookkeeping when
                // assigning null directly to the serialized grid.
                var cellIndex = target.cellIndices.CellToIndex(cell);
                var currentUnder = target.terrainGrid.UnderTerrainAt(cell);
                if (targetUnderGrid != null)
                {
                    if (currentUnder?.glowRadius > 0f)
                        target.glowGrid.DeregisterTerrain(cell);

                    targetUnderGrid[cellIndex] = under;

                    if (under?.glowRadius > 0f)
                        target.glowGrid.RegisterTerrain(cell);

                    target.events.Notify_TerrainChanged(cell);
                }
                else if (under != null)
                {
                    target.terrainGrid.SetUnderTerrain(cell, under);
                }

                // A foundation cannot coexist with an under-terrain layer.
                if (foundation != null)
                {
                    if (under != null)
                    {
                        Log.Warning($"[SaveMapImport] Source cell {cell} has both foundation and under-terrain; foundation takes precedence.");
                        if (targetUnderGrid != null)
                        {
                            var current = targetUnderGrid[cellIndex];
                            if (current?.glowRadius > 0f)
                                target.glowGrid.DeregisterTerrain(cell);
                            targetUnderGrid[cellIndex] = null;
                            target.events.Notify_TerrainChanged(cell);
                        }
                    }

                    target.terrainGrid.SetFoundation(cell, foundation);
                }

                target.terrainGrid.SetTerrainColor(cell, source.terrainGrid.ColorAt(cell));
            }
        }

        if (settings.roofs == MapImportAction.Import)
        {
            foreach (var cell in target.AllCells)
            {
                if (cell.InBounds(source))
                    target.roofGrid.SetRoof(cell, source.roofGrid.RoofAt(cell));
            }
        }
        else if (settings.roofs == MapImportAction.Remove)
        {
            foreach (var cell in target.AllCells)
                target.roofGrid.SetRoof(cell, null);
        }
    }

    private static void TransferThings(Map source, Map target, SaveMapImportSettings settings)
    {
        ClearNestedItemContainers(target, settings);

        var existing = target.listerThings.AllThings.ToList();
        foreach (var thing in existing)
        {
            var action = ActionFor(thing, settings);
            if (action == MapImportAction.Import || action == MapImportAction.Remove)
                thing.Destroy(DestroyMode.Vanish);
        }

        var importedPawnNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var importedPawns = new Dictionary<Pawn, Pawn>();
        var importedThings = new Dictionary<Thing, Thing>();
        foreach (var original in source.listerThings.AllThings.ToList())
        {
            if (original == null || original.Destroyed || !original.Spawned)
                continue;

            var action = ActionFor(original, settings);
            if (action != MapImportAction.Import)
                continue;

            if (!original.Position.InBounds(target))
                continue;

            if (original is Pawn sourcePawn)
            {
                var copiedPawn = TrySpawnPawn(sourcePawn, target, importedPawnNames);
                if (copiedPawn != null)
                    importedPawns[sourcePawn] = copiedPawn;
                continue;
            }

            if (original is Corpse sourceCorpse)
            {
                if (sourceCorpse.InnerPawn != null)
                {
                    var copiedPawn = TrySpawnPawn(sourceCorpse.InnerPawn, target,
                        importedPawnNames, sourceCorpse);
                    if (copiedPawn != null)
                        importedPawns[sourceCorpse.InnerPawn] = copiedPawn;
                }
                continue;
            }

            if (original is Building building)
            {
                TrySpawnThing(building, target, true, settings, importedPawnNames, importedPawns, importedThings);
                continue;
            }

            TrySpawnThing(original, target, false, settings, importedPawnNames, importedPawns, importedThings);
        }

        TransferPreservedThingContainerContents(source, target, settings);
        CopyPawnRelations(importedPawns);
        CopyAssignableThingState(importedThings, importedPawns);
        CopyBiocodableThingState(importedThings, importedPawns);
    }

    private static void CopyAssignableThingState(Dictionary<Thing, Thing> importedThings,
        Dictionary<Pawn, Pawn> importedPawns)
    {
        foreach (var pair in importedThings)
        {
            var sourceComp = pair.Key.TryGetComp<CompAssignableToPawn>();
            var targetComp = pair.Value.TryGetComp<CompAssignableToPawn>();
            if (sourceComp == null || targetComp == null)
                continue;

            foreach (var sourcePawn in sourceComp.AssignedPawnsForReading.ToList())
            {
                if (sourcePawn == null ||
                    !importedPawns.TryGetValue(sourcePawn, out var targetPawn) ||
                    targetPawn == null)
                    continue;

                try
                {
                    if (!targetComp.CanAssignTo(targetPawn).Accepted)
                        continue;

                    targetComp.TryAssignPawn(targetPawn);
                }
                catch (Exception exception)
                {
                    Log.Warning($"[SaveMapImport] Could not restore assignment of {targetPawn} to {pair.Value}: {exception.Message}");
                }
            }
        }
    }

    private static void CopyBiocodableThingState(Dictionary<Thing, Thing> importedThings,
        Dictionary<Pawn, Pawn> importedPawns)
    {
        foreach (var pair in importedThings)
        {
            var sourceComp = pair.Key.TryGetComp<CompBiocodable>();
            var targetComp = pair.Value.TryGetComp<CompBiocodable>();
            if (sourceComp == null || targetComp == null || !sourceComp.Biocoded ||
                sourceComp.CodedPawn == null)
                continue;

            if (!importedPawns.TryGetValue(sourceComp.CodedPawn, out var targetPawn) ||
                targetPawn == null)
                continue;

            try
            {
                targetComp.CodeFor(targetPawn);
            }
            catch (Exception exception)
            {
                Log.Warning($"[SaveMapImport] Could not remap biocode for {pair.Key}: {exception.Message}");
            }
        }
    }

    private static void CopySelfBiocodableState(Thing sourceThing, Thing targetThing,
        Pawn sourcePawn, Pawn targetPawn)
    {
        var sourceComp = sourceThing?.TryGetComp<CompBiocodable>();
        var targetComp = targetThing?.TryGetComp<CompBiocodable>();
        if (sourceComp == null || targetComp == null || !sourceComp.Biocoded ||
            sourceComp.CodedPawn != sourcePawn)
            return;

        try
        {
            targetComp.CodeFor(targetPawn);
        }
        catch (Exception exception)
        {
            Log.Warning($"[SaveMapImport] Could not copy self-biocode for {sourceThing}: {exception.Message}");
        }
    }

    private static void CopyPawnRelations(Dictionary<Pawn, Pawn> importedPawns)
    {
        foreach (var pair in importedPawns)
        {
            var sourcePawn = pair.Key;
            var targetPawn = pair.Value;
            if (sourcePawn?.relations == null || targetPawn?.relations == null)
                continue;

            foreach (var relation in sourcePawn.relations.DirectRelations.ToList())
            {
                if (relation?.def == null || relation.def.implied ||
                    relation.otherPawn == null ||
                    !importedPawns.TryGetValue(relation.otherPawn, out var targetRelatedPawn) ||
                    targetRelatedPawn == targetPawn ||
                    targetPawn.relations.DirectRelationExists(relation.def, targetRelatedPawn))
                    continue;

                try
                {
                    // Rebuild reverse-reference caches and reflexive relation
                    // entries using the newly generated pawn objects.
                    targetPawn.relations.AddDirectRelation(relation.def, targetRelatedPawn);
                }
                catch (Exception exception)
                {
                    Log.Warning($"[SaveMapImport] Could not copy relation {relation.def} for {sourcePawn}: {exception.Message}");
                }
            }
        }
    }

    private static void TransferZonesAndAreas(Map source, Map target, SaveMapImportSettings settings)
    {
        if (settings.areas == MapImportAction.KeepDefault)
            return;

        if (settings.areas == MapImportAction.Remove)
        {
            foreach (var zone in target.zoneManager.AllZones.ToList())
                zone.Delete();
            foreach (var area in target.areaManager.AllAreas.OfType<Area_Allowed>().ToList())
                area.Delete();

            // Built-in areas must remain registered with AreaManager. Clear
            // their cell masks instead of deleting the built-in Area objects.
            ClearBuiltInAreaMasks(target);
            return;
        }

        // Rebuild only supported user-defined zones. Built-in area masks and
        // mod-specific zone types are deliberately left alone rather than
        // constructing unknown types with potentially invalid dependencies.
        foreach (var zone in target.zoneManager.AllZones
                     .Where(zone => zone is Zone_Growing || zone is Zone_Stockpile).ToList())
            zone.Delete();

        foreach (var sourceZone in source.zoneManager.AllZones.OfType<Zone_Growing>())
        {
            var copiedZone = new Zone_Growing(target.zoneManager);
            copiedZone.SetPlantDefToGrow(sourceZone.PlantDefToGrow);
            copiedZone.allowSow = sourceZone.allowSow;
            copiedZone.allowCut = sourceZone.allowCut;
            copiedZone.RenamableLabel = sourceZone.RenamableLabel;
            copiedZone.color = sourceZone.color;
            copiedZone.Hidden = sourceZone.Hidden;

            foreach (var cell in sourceZone.Cells)
            {
                if (cell.InBounds(target) && target.zoneManager.ZoneAt(cell) == null)
                    copiedZone.AddCell(cell);
            }

            if (copiedZone.Cells.Any())
                target.zoneManager.RegisterZone(copiedZone);
        }

        // Stockpile zones need a target-owned StorageSettings instance. CopyFrom
        // preserves the priority and complete allowed-thing filter without
        // retaining references to the source zone.
        foreach (var sourceZone in source.zoneManager.AllZones.OfType<Zone_Stockpile>())
        {
            var copiedZone = new Zone_Stockpile(StorageSettingsPreset.DefaultStockpile, target.zoneManager)
            {
                RenamableLabel = sourceZone.RenamableLabel,
                color = sourceZone.color,
                Hidden = sourceZone.Hidden
            };

            foreach (var cell in sourceZone.Cells)
            {
                if (cell.InBounds(target) && target.zoneManager.ZoneAt(cell) == null)
                    copiedZone.AddCell(cell);
            }

            if (!copiedZone.Cells.Any())
                continue;

            target.zoneManager.RegisterZone(copiedZone);
            copiedZone.settings.CopyFrom(sourceZone.settings);
        }

        // Built-in area instances are created by the target map's
        // AreaManager. Copy their cell masks onto those existing instances.
        CopyBuiltInAreaMask<Area_Home>(source, target);
        CopyBuiltInAreaMask<Area_BuildRoof>(source, target);
        CopyBuiltInAreaMask<Area_NoRoof>(source, target);
        CopyBuiltInAreaMask<Area_SnowOrSandClear>(source, target);
        CopyBuiltInAreaMask<Area_PollutionClear>(source, target);

        // Area_Allowed is a user-editable area whose cells can be safely
        // remapped to the target map. Built-in areas are map-specific and are
        // not replaced.
        foreach (var area in target.areaManager.AllAreas.OfType<Area_Allowed>().ToList())
            area.Delete();

        foreach (var sourceArea in source.areaManager.AllAreas.OfType<Area_Allowed>())
        {
            if (!target.areaManager.TryMakeNewAllowed(out var copiedArea))
                break;

            copiedArea.RenamableLabel = sourceArea.RenamableLabel;
            copiedArea.SetColor(sourceArea.Color);

            // The public Area indexer marks its cell drawer dirty and avoids
            // reflection against Area.Set.
            foreach (var cell in target.AllCells)
            {
                if (cell.InBounds(source) && sourceArea[cell])
                    copiedArea[cell] = true;
            }
        }
    }

    private static void ClearBuiltInAreaMasks(Map map)
    {
        CopyBuiltInAreaMask<Area_Home>(map, map, clear: true);
        CopyBuiltInAreaMask<Area_BuildRoof>(map, map, clear: true);
        CopyBuiltInAreaMask<Area_NoRoof>(map, map, clear: true);
        CopyBuiltInAreaMask<Area_SnowOrSandClear>(map, map, clear: true);
        CopyBuiltInAreaMask<Area_PollutionClear>(map, map, clear: true);
    }

    private static void CopyBuiltInAreaMask<T>(Map source, Map target, bool clear = false)
        where T : Area
    {
        if (source?.areaManager == null || target?.areaManager == null)
            return;

        var sourceArea = source.areaManager.Get<T>();
        var targetArea = target.areaManager.Get<T>();
        if (targetArea == null)
            return;

        foreach (var cell in target.AllCells)
        {
            var shouldContainCell = !clear && sourceArea != null &&
                                    cell.InBounds(source) && sourceArea[cell];
            targetArea[cell] = shouldContainCell;
        }
    }

    private static MapImportAction ActionFor(Thing thing, SaveMapImportSettings settings)
    {
        if (thing is Corpse)
            return settings.corpses;
        if (thing is Filth)
            return settings.filth;
        if (thing is Pawn pawn)
        {
            if (pawn.RaceProps.IsMechanoid)
                return settings.mechanoids;
            if (pawn.RaceProps.Animal)
                return settings.animals;
            return settings.pawns;
        }
        if (thing.def.category == ThingCategory.Plant)
            return settings.plants;
        if (thing is Building)
            return settings.structures;
        if (thing.def.category == ThingCategory.Item)
            return settings.items;
        return MapImportAction.KeepDefault;
    }

    private static void TrySpawnThing(Thing original, Map target, bool building, SaveMapImportSettings settings, HashSet<string> importedPawnNames, Dictionary<Pawn, Pawn> importedPawns, Dictionary<Thing, Thing> importedThings)
    {
        try
        {
            var copy = original is MinifiedThing sourceMinified
                ? MakeMinifiedThingCopy(sourceMinified, settings)
                : ThingMaker.MakeThing(original.def, original.Stuff);
            if (copy == null)
                return;

            CopyBasicThingState(original, copy, copyMapPosition: true);

            if (original is Plant sourcePlant && copy is Plant copiedPlant)
            {
                copiedPlant.Growth = sourcePlant.Growth;
                copiedPlant.Age = sourcePlant.Age;
            }

            if (original is Filth sourceFilth && copy is Filth copiedFilth)
            {
                copiedFilth.thickness = Math.Min(sourceFilth.thickness, copiedFilth.def.filth.maxThickness);
                copiedFilth.AddSources(sourceFilth.sources);
            }

            if (building)
                GenSpawn.SpawnBuildingAsPossible((Building)copy, target, false);
            else
                GenSpawn.Spawn(copy, original.Position, target, original.Rotation, WipeMode.Vanish);

            if (!copy.Spawned)
            {
                // A blocked placement must not leave a newly-created,
                // unspawned Thing outside any holder.
                if (!copy.Destroyed)
                    copy.Destroy(DestroyMode.Vanish);
                return;
            }

            if (copy.Spawned)
            {
                importedThings[original] = copy;
                CopyVanillaCompState(original, copy);
                CopySimpleThingContainerContents(original, copy, settings);

                if (original is IStoreSettingsParent sourceStorage &&
                    copy is IStoreSettingsParent targetStorage)
                {
                    var sourceSettings = sourceStorage.GetStoreSettings();
                    var targetSettings = targetStorage.GetStoreSettings();
                    if (sourceSettings != null && targetSettings != null)
                        targetSettings.CopyFrom(sourceSettings);
                }

                if (original is Building_Casket sourceCasket &&
                    copy is Building_Casket copiedCasket)
                {
                    CopyCasketContents(sourceCasket, copiedCasket, target, settings,
                        importedPawnNames, importedPawns);
                }
            }

            if (original is Filth sourceFilthAfterSpawn && copy is Filth copiedFilthAfterSpawn &&
                copiedFilthAfterSpawn.Spawned)
            {
                // Filth.SpawnSetup initializes its lifetime fields. Restore the
                // source age/lifetime after spawning so copied filth keeps its
                // remaining lifetime instead of receiving a fresh one.
                SetPrivateField(copiedFilthAfterSpawn, "growTick",
                    Find.TickManager.TicksGame - sourceFilthAfterSpawn.TicksSinceThickened);
                SetPrivateField(copiedFilthAfterSpawn, "disappearAfterTicks",
                    sourceFilthAfterSpawn.DisappearAfterTicks);
                target.mapDrawer.MapMeshDirty(copiedFilthAfterSpawn.Position, MapMeshFlagDefOf.Things);
            }
        }
        catch (Exception exception)
        {
            Log.Warning($"[SaveMapImport] Skipped {original}: {exception.Message}");
        }
    }

    private static void ClearNestedItemContainers(Map map, SaveMapImportSettings settings)
    {
        if (map?.listerThings == null || settings.items == MapImportAction.KeepDefault)
            return;

        foreach (var parent in map.listerThings.AllThings.OfType<ThingWithComps>().ToList())
        {
            // Clear all default-map basic containers when item import/remove is
            // selected. This prevents contents from being dropped onto the map
            // when their parent building is replaced later in this pass.
            // Only the exact base component is handled; derived genepack,
            // relic and egg containers carry additional semantic state.
            foreach (var container in parent.AllComps
                         .Where(comp => comp.GetType() == typeof(CompThingContainer))
                         .Cast<CompThingContainer>())
            {
                var owner = container.GetDirectlyHeldThings();
                if (owner == null)
                    continue;

                foreach (var heldThing in owner.ToList())
                {
                    if (heldThing == null || heldThing.def.category != ThingCategory.Item ||
                        ActionFor(heldThing, settings) == MapImportAction.KeepDefault)
                        continue;

                    owner.Remove(heldThing);
                    if (!heldThing.Destroyed)
                        heldThing.Destroy(DestroyMode.Vanish);
                }
            }
        }
    }

    private static void TransferPreservedThingContainerContents(Map source, Map target,
        SaveMapImportSettings settings)
    {
        if (settings.items != MapImportAction.Import ||
            settings.structures != MapImportAction.KeepDefault)
            return;

        var targetBuildings = target.listerThings.AllThings
            .OfType<Building>()
            .Where(building => ActionFor(building, settings) == MapImportAction.KeepDefault)
            .ToList();

        foreach (var sourceBuilding in source.listerThings.AllThings.OfType<Building>())
        {
            if (ActionFor(sourceBuilding, settings) != MapImportAction.KeepDefault ||
                !sourceBuilding.Spawned ||
                sourceBuilding.GetComps<CompThingContainer>()
                    .All(comp => comp.GetType() != typeof(CompThingContainer)))
                continue;

            // Structure=KeepDefault means the target map retains the generated
            // building. Match by exact ThingDef and anchor cell before copying
            // the source container contents into that existing counterpart.
            var targetBuilding = targetBuildings.FirstOrDefault(candidate =>
                candidate.def == sourceBuilding.def &&
                candidate.Position == sourceBuilding.Position);
            if (targetBuilding == null)
                continue;

            CopySimpleThingContainerContents(sourceBuilding, targetBuilding, settings);
        }
    }

    private static void CopySimpleThingContainerContents(Thing source, Thing target,
        SaveMapImportSettings settings)
    {
        if (settings.items != MapImportAction.Import ||
            source is not ThingWithComps sourceWithComps ||
            target is not ThingWithComps targetWithComps)
            return;

        var targetContainers = targetWithComps.AllComps
            .Where(comp => comp.GetType() == typeof(CompThingContainer))
            .Cast<CompThingContainer>()
            .ToList();

        foreach (var sourceContainer in sourceWithComps.AllComps
                     .Where(comp => comp.GetType() == typeof(CompThingContainer))
                     .Cast<CompThingContainer>())
        {
            var targetContainer = targetContainers.FirstOrDefault();
            if (targetContainer == null)
                continue;
            targetContainers.Remove(targetContainer);

            var sourceOwner = sourceContainer.GetDirectlyHeldThings();
            var targetOwner = targetContainer.GetDirectlyHeldThings();
            if (sourceOwner == null || targetOwner == null)
                continue;

            foreach (var sourceThing in sourceOwner.ToList())
            {
                if (sourceThing == null || sourceThing.Destroyed ||
                    sourceThing.def.category != ThingCategory.Item ||
                    ActionFor(sourceThing, settings) != MapImportAction.Import)
                    continue;

                var copiedThing = MakeHeldThingCopy(sourceThing, settings);
                if (copiedThing == null)
                    continue;

                if (!targetOwner.TryAdd(copiedThing))
                {
                    if (!copiedThing.Destroyed)
                        copiedThing.Destroy(DestroyMode.Vanish);
                    Log.Warning($"[SaveMapImport] Could not add nested item {sourceThing} to {target}.");
                    continue;
                }

                CopyVanillaCompState(sourceThing, copiedThing);
            }
        }
    }

    private static void CopyCasketContents(Building_Casket source, Building_Casket target,
        Map targetMap, SaveMapImportSettings settings, HashSet<string> importedPawnNames,
        Dictionary<Pawn, Pawn> importedPawns)
    {
        var sourceContents = source?.GetDirectlyHeldThings();
        var targetContents = target?.GetDirectlyHeldThings();
        if (sourceContents == null || targetContents == null)
            return;

        foreach (var sourceThing in sourceContents.ToList())
        {
            if (sourceThing == null || sourceThing.Destroyed ||
                ActionFor(sourceThing, settings) != MapImportAction.Import)
                continue;

            if (sourceThing is Pawn sourcePawn)
            {
                var copiedPawn = TryCopyHeldPawn(sourcePawn, targetMap, targetContents,
                    importedPawnNames);
                if (copiedPawn != null)
                    importedPawns[sourcePawn] = copiedPawn;
                continue;
            }

            if (sourceThing is Corpse sourceCorpse)
            {
                if (sourceCorpse.InnerPawn != null)
                {
                    var copiedPawn = TryCopyHeldPawn(sourceCorpse.InnerPawn, targetMap,
                        targetContents, importedPawnNames, sourceCorpse);
                    if (copiedPawn != null)
                        importedPawns[sourceCorpse.InnerPawn] = copiedPawn;
                }
                continue;
            }

            var copiedThing = MakeHeldThingCopy(sourceThing, settings);
            if (copiedThing == null)
                continue;

            if (!targetContents.TryAdd(copiedThing))
            {
                if (!copiedThing.Destroyed)
                    copiedThing.Destroy(DestroyMode.Vanish);
                Log.Warning($"[SaveMapImport] Could not add stored item {sourceThing} to imported casket {target}.");
                continue;
            }

            CopyVanillaCompState(sourceThing, copiedThing);
        }
    }

    private static Pawn TryCopyHeldPawn(Pawn source, Map targetMap, ThingOwner targetContents,
        HashSet<string> importedPawnNames, Corpse sourceCorpse = null)
    {
        Pawn pawn = null;
        try
        {
            if (source?.kindDef == null || targetContents == null)
                return null;

            var sourceName = source.Name?.ToStringFull;
            if (!string.IsNullOrEmpty(sourceName) && !importedPawnNames.Add(sourceName))
                return null;

            if (!string.IsNullOrEmpty(sourceName) &&
                targetMap.mapPawns.AllPawnsSpawned.Any(existingPawn =>
                    string.Equals(existingPawn.Name?.ToStringFull, sourceName,
                        StringComparison.OrdinalIgnoreCase)))
                return null;

            pawn = PawnGenerator.GeneratePawn(source.kindDef, ResolveFaction(source.Faction));
            if (pawn == null)
                return null;

            CopyPawnGenes(source, pawn);
            CopySkills(source, pawn);
            CopyPawnIdentityAndTraits(source, pawn);
            CopyPawnAge(source, pawn);
            ClearGeneratedPawnGear(pawn);

            // Add the pawn to the target casket first so its MapHeld/parent
            // holder chain points at the newly generated map during restoration.
            if (!targetContents.TryAdd(pawn))
            {
                pawn.Destroy(DestroyMode.Vanish);
                return null;
            }

            CopyPawnGuestState(source, pawn);
            CopyPawnIdeology(source, pawn);
            CopyPawnGear(source, pawn);
            if (source.RaceProps.Animal)
                CopyAnimalTraining(source, pawn);
            if (source.RaceProps.IsMechanoid)
                CopyMechanoidState(source, pawn);
            CopyPawnHealth(source, pawn);
            CopyPawnNeeds(source, pawn);

            if (sourceCorpse != null)
            {
                // Pawn.Kill handles held pawns by replacing the pawn in its
                // ThingOwner with a correctly linked Corpse. This preserves
                // the grave/casket container relationship without fabricating
                // a Corpse object manually.
                if (!pawn.Dead)
                    pawn.Kill(null, null);

                var copiedCorpse = pawn.Corpse;
                if (copiedCorpse == null)
                {
                    Log.Warning($"[SaveMapImport] Could not recreate stored corpse for {source}.");
                    if (pawn.holdingOwner == targetContents)
                        targetContents.Remove(pawn);
                    if (!pawn.Destroyed)
                        pawn.Destroy(DestroyMode.Vanish);
                    return null;
                }

                copiedCorpse.Rotation = sourceCorpse.Rotation;
                copiedCorpse.HitPoints = Math.Min(sourceCorpse.HitPoints, copiedCorpse.MaxHitPoints);
                copiedCorpse.Age = sourceCorpse.Age;

                var sourceRot = sourceCorpse.GetComp<CompRottable>();
                var copiedRot = copiedCorpse.GetComp<CompRottable>();
                if (sourceRot != null && copiedRot != null)
                {
                    copiedRot.RotProgress = sourceRot.RotProgress;
                    copiedRot.disabled = sourceRot.disabled;
                }
            }

            return pawn;
        }
        catch (Exception exception)
        {
            Log.Warning($"[SaveMapImport] Could not copy casket occupant {source}: {exception.Message}");
            if (pawn != null && !pawn.Destroyed && pawn.Corpse == null)
            {
                if (pawn.holdingOwner == targetContents)
                    targetContents.Remove(pawn);
                pawn.Destroy(DestroyMode.Vanish);
            }
            return null;
        }
    }

    private static void CopyVanillaCompState(Thing source, Thing target)
    {
        if (source == null || target == null)
            return;

        TryCopyComponentState(source, "refuelable", () =>
        {
            var sourceComp = source.TryGetComp<CompRefuelable>();
            var targetComp = target.TryGetComp<CompRefuelable>();
            if (sourceComp == null || targetComp == null)
                return;

            SetPrivateField(targetComp, "fuel", sourceComp.Fuel);
            SetPrivateField(targetComp, "configuredTargetFuelLevel",
                GetPrivateField(sourceComp, "configuredTargetFuelLevel"));
            targetComp.allowAutoRefuel = sourceComp.allowAutoRefuel;
        });

        TryCopyComponentState(source, "battery", () =>
        {
            var sourceComp = source.TryGetComp<CompPowerBattery>();
            var targetComp = target.TryGetComp<CompPowerBattery>();
            if (sourceComp != null && targetComp != null)
                targetComp.SetStoredEnergyPct(sourceComp.StoredEnergyPct);
        });

        TryCopyComponentState(source, "power", () =>
        {
            var sourceComp = source.TryGetComp<CompPowerTrader>();
            var targetComp = target.TryGetComp<CompPowerTrader>();
            if (sourceComp != null && targetComp != null)
                targetComp.PowerOn = sourceComp.PowerOn;
        });

        TryCopyComponentState(source, "flickable", () =>
        {
            var sourceComp = source.TryGetComp<CompFlickable>();
            var targetComp = target.TryGetComp<CompFlickable>();
            if (sourceComp == null || targetComp == null)
                return;

            targetComp.SwitchIsOn = sourceComp.SwitchIsOn;
            SetPrivateField(targetComp, "wantSwitchOn",
                GetPrivateField(sourceComp, "wantSwitchOn"));
        });

        TryCopyComponentState(source, "breakdown", () =>
        {
            var sourceComp = source.TryGetComp<CompBreakdownable>();
            var targetComp = target.TryGetComp<CompBreakdownable>();
            if (sourceComp?.BrokenDown == true && targetComp != null && !targetComp.BrokenDown)
                targetComp.DoBreakdown();
        });

        TryCopyComponentState(source, "forbidden", () =>
        {
            var sourceComp = source.TryGetComp<CompForbiddable>();
            var targetComp = target.TryGetComp<CompForbiddable>();
            if (sourceComp != null && targetComp != null)
                targetComp.Forbidden = sourceComp.Forbidden;
        });

        TryCopyComponentState(source, "rottable", () =>
        {
            var sourceComp = source.TryGetComp<CompRottable>();
            var targetComp = target.TryGetComp<CompRottable>();
            if (sourceComp == null || targetComp == null)
                return;

            targetComp.RotProgress = sourceComp.RotProgress;
            targetComp.disabled = sourceComp.disabled;
        });

        TryCopyComponentState(source, "apparel charges", () =>
        {
            var sourceComp = source.TryGetComp<CompApparelVerbOwner_Charged>();
            var targetComp = target.TryGetComp<CompApparelVerbOwner_Charged>();
            if (sourceComp == null || targetComp == null)
                return;

            SetPrivateField(targetComp, "remainingCharges", sourceComp.RemainingCharges);

            if (sourceComp is CompApparelReloadable sourceReloadable &&
                targetComp is CompApparelReloadable targetReloadable)
            {
                SetPrivateField(targetReloadable, "replenishInTicks",
                    GetPrivateField(sourceReloadable, "replenishInTicks"));
            }
        });

        TryCopyComponentState(source, "equippable ability charges", () =>
        {
            var sourceComp = source.TryGetComp<CompEquippableAbilityReloadable>();
            var targetComp = target.TryGetComp<CompEquippableAbilityReloadable>();
            if (sourceComp == null || targetComp == null)
                return;

            targetComp.RemainingCharges = sourceComp.RemainingCharges;
            SetPrivateField(targetComp, "replenishInTicks",
                GetPrivateField(sourceComp, "replenishInTicks"));
        });

        TryCopyComponentState(source, "colorable", () =>
        {
            var sourceComp = source.TryGetComp<CompColorable>();
            var targetComp = target.TryGetComp<CompColorable>();
            if (sourceComp == null || targetComp == null)
                return;

            if (sourceComp.DesiredColor.HasValue)
                targetComp.DesiredColor = sourceComp.DesiredColor;
            else if (sourceComp.Active)
                targetComp.SetColor(sourceComp.Color);
            else
                targetComp.Disable();
        });

        TryCopyComponentState(source, "styleable", () =>
        {
            var sourceComp = source.TryGetComp<CompStyleable>();
            var targetComp = target.TryGetComp<CompStyleable>();
            if (sourceComp == null || targetComp == null)
                return;

            // ThingStyleDef is a shared Def reference; SourcePrecept is a
            // world/Ideology reference and is intentionally not transplanted.
            targetComp.styleDef = sourceComp.styleDef;
            targetComp.everSeenByPlayer = sourceComp.everSeenByPlayer;
            targetComp.cachedStyleCategoryDef = null;
        });

        TryCopyComponentState(source, "changeable projectile", () =>
        {
            var sourceComp = source.TryGetComp<CompChangeableProjectile>();
            var targetComp = target.TryGetComp<CompChangeableProjectile>();
            if (sourceComp == null || targetComp == null)
                return;

            targetComp.LoadShell(sourceComp.LoadedShell, sourceComp.loadedCount);
            var sourceSettings = sourceComp.GetStoreSettings();
            var targetSettings = targetComp.GetStoreSettings();
            if (sourceSettings != null && targetSettings != null)
                targetSettings.CopyFrom(sourceSettings);
        });

        TryCopyComponentState(source, "ingredients", () =>
        {
            var sourceComp = source.TryGetComp<CompIngredients>();
            var targetComp = target.TryGetComp<CompIngredients>();
            if (sourceComp == null || targetComp == null)
                return;

            targetComp.ingredients.Clear();
            if (sourceComp.ingredients != null)
                targetComp.ingredients.AddRange(sourceComp.ingredients);
            SetPrivateField(targetComp, "cachedMergeCompatibilityTags", null);
        });

        TryCopyComponentState(source, "book", () => CopyBookState(source, target));
    }

    private static void CopyBookState(Thing source, Thing target)
    {
        if (source is not Book sourceBook || target is not Book targetBook)
            return;

        // These are book-local values. The cached generated description is not
        // copied because it can contain context from the source settlement.
        SetPrivateField(targetBook, "title", GetPrivateField(sourceBook, "title"));
        SetPrivateField(targetBook, "descriptionFlavor",
            GetPrivateField(sourceBook, "descriptionFlavor"));
        SetPrivateField(targetBook, "generations",
            GetPrivateField(sourceBook, "generations"));
        targetBook.SetJoyFactor(sourceBook.JoyFactor);
        targetBook.SetMentalBreakChance(sourceBook.MentalBreakChancePerHour);

        var sourceDoers = sourceBook.BookComp?.Doers?.ToList();
        var targetDoers = targetBook.BookComp?.Doers?.ToList();
        if (sourceDoers == null || targetDoers == null)
            return;

        var count = Math.Min(sourceDoers.Count, targetDoers.Count);
        for (var i = 0; i < count; i++)
        {
            var sourceDoer = sourceDoers[i];
            var targetDoer = targetDoers[i];
            if (sourceDoer == null || targetDoer == null ||
                sourceDoer.GetType() != targetDoer.GetType())
                continue;

            var doerType = sourceDoer.GetType();
            if (doerType == typeof(BookOutcomeDoerGainSkillExp) ||
                doerType == typeof(ReadingOutcomeDoerGainResearch) ||
                doerType == typeof(ReadingOutcomeDoerGainAnomalyResearch))
            {
                CopyBookDefFloatValues(sourceDoer, targetDoer);
            }
            else if (doerType == typeof(BookOutcomeDoer_GiveQuest))
            {
                // Quest instances belong to the source world and must never be
                // shared. An undiscovered quest can be regenerated in the
                // target world from the same QuestScriptDef; an already-given
                // quest is deliberately not duplicated.
                var sourceQuest = GetPrivateField(sourceDoer, "quest");
                if (sourceQuest != null)
                {
                    SetPrivateField(targetDoer, "hasQuest", false);
                    SetPrivateField(targetDoer, "questDef", null);
                    SetPrivateField(targetDoer, "giveNext", false);
                }
                else
                {
                    SetPrivateField(targetDoer, "hasQuest",
                        GetPrivateField(sourceDoer, "hasQuest"));
                    SetPrivateField(targetDoer, "questDef",
                        GetPrivateField(sourceDoer, "questDef"));
                    SetPrivateField(targetDoer, "giveNext",
                        GetPrivateField(sourceDoer, "giveNext"));
                }
            }
        }
    }

    private static void CopyBookDefFloatValues(object sourceDoer, object targetDoer)
    {
        var sourceValues = GetPrivateField(sourceDoer, "values") as IDictionary;
        var targetValues = GetPrivateField(targetDoer, "values") as IDictionary;
        if (sourceValues == null || targetValues == null)
            return;

        targetValues.Clear();
        foreach (DictionaryEntry entry in sourceValues)
            targetValues[entry.Key] = entry.Value;
    }

    private static void TryCopyComponentState(Thing source, string componentName, Action copy)
    {
        try
        {
            copy();
        }
        catch (Exception exception)
        {
            Log.Warning($"[SaveMapImport] Could not copy {componentName} state for {source}: {exception.Message}");
        }
    }

    private static FieldInfo FindPrivateField(Type type, string fieldName)
    {
        while (type != null)
        {
            var field = type.GetField(fieldName,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (field != null)
                return field;

            type = type.BaseType;
        }

        return null;
    }

    private static object GetPrivateField(object instance, string fieldName)
    {
        if (instance == null)
            throw new ArgumentNullException(nameof(instance));

        var field = FindPrivateField(instance.GetType(), fieldName);
        if (field == null)
            throw new MissingFieldException(instance.GetType().FullName, fieldName);
        return field.GetValue(instance);
    }

    private static void SetPrivateField(object instance, string fieldName, object value)
    {
        if (instance == null)
            throw new ArgumentNullException(nameof(instance));

        var field = FindPrivateField(instance.GetType(), fieldName);
        if (field == null)
            throw new MissingFieldException(instance.GetType().FullName, fieldName);
        field.SetValue(instance, value);
    }

    private static Pawn TrySpawnPawn(Pawn original, Map target,
        HashSet<string> importedPawnNames, Corpse sourceCorpse = null)
    {
        try
        {
            if (original.kindDef == null)
                return null;

            // Never import two source pawns with the same full name. This rule
            // is intentionally unconditional and has no user-facing toggle.
            var sourceName = original.Name?.ToStringFull;
            if (!string.IsNullOrEmpty(sourceName) && !importedPawnNames.Add(sourceName))
                return null;

            if (!string.IsNullOrEmpty(sourceName) &&
                target.mapPawns.AllPawnsSpawned.Any(pawn =>
                    string.Equals(pawn.Name?.ToStringFull, sourceName, StringComparison.OrdinalIgnoreCase)))
                return null;

            // Pawns are regenerated from their kind rather than copied as raw
            // objects: their references, IDs and world ownership are not portable.
            var faction = ResolveFaction(original.Faction);
            var pawn = PawnGenerator.GeneratePawn(original.kindDef, faction);
            if (pawn == null)
                return null;

            CopyPawnGenes(original, pawn);
            CopySkills(original, pawn);
            CopyPawnIdentityAndTraits(original, pawn);
            CopyPawnAge(original, pawn);

            var sourcePosition = sourceCorpse?.Position ?? original.Position;
            var cell = sourcePosition;
            var positionOccupiedByPawn = cell.InBounds(target) &&
                target.mapPawns.AllPawnsSpawned.Any(existingPawn => existingPawn.Position == cell);

            // Preserve exact source coordinates whenever the cell can host a
            // pawn. Only search nearby when the location is blocked/out of bounds.
            if (!cell.InBounds(target) || !cell.Standable(target) || positionOccupiedByPawn)
            {
                cell = CellFinder.RandomClosewalkCellNear(sourcePosition, target, 5,
                    candidate => candidate.Standable(target) && !candidate.Fogged(target) &&
                                 !target.mapPawns.AllPawnsSpawned.Any(existingPawn =>
                                     existingPawn.Position == candidate));
            }

            if (!cell.IsValid)
                cell = CellFinder.RandomSpawnCellForPawnNear(sourcePosition, target);

            GenSpawn.Spawn(pawn, cell, target, WipeMode.Vanish);
            ClearGeneratedPawnGear(pawn);
            CopyPawnGuestState(original, pawn);
            CopyPawnIdeology(original, pawn);
            CopyPawnGear(original, pawn);
            if (original.RaceProps.Animal)
                CopyAnimalTraining(original, pawn);
            if (original.RaceProps.IsMechanoid)
                CopyMechanoidState(original, pawn);
            CopyPawnHealth(original, pawn);
            CopyPawnNeeds(original, pawn);

            if (sourceCorpse != null)
            {
                // Let RimWorld create the corpse through its normal death path.
                // This keeps the inner Pawn/Corpse holder relationship valid.
                if (!pawn.Dead)
                    pawn.Kill(null, null);

                var copiedCorpse = pawn.Corpse;
                if (copiedCorpse == null)
                {
                    Log.Warning($"[SaveMapImport] Could not create corpse for {original}.");
                    return null;
                }

                copiedCorpse.Rotation = sourceCorpse.Rotation;
                copiedCorpse.HitPoints = Math.Min(sourceCorpse.HitPoints, copiedCorpse.MaxHitPoints);
                copiedCorpse.Age = sourceCorpse.Age;

                var sourceRot = sourceCorpse.GetComp<CompRottable>();
                var copiedRot = copiedCorpse.GetComp<CompRottable>();
                if (sourceRot != null && copiedRot != null)
                {
                    copiedRot.RotProgress = sourceRot.RotProgress;
                    copiedRot.disabled = sourceRot.disabled;
                }
            }

            return pawn;
        }
        catch (Exception exception)
        {
            Log.Warning($"[SaveMapImport] Skipped pawn {original}: {exception.Message}");
            return null;
        }
    }

    private static void CopyPawnGenes(Pawn source, Pawn target)
    {
        if (!ModsConfig.BiotechActive || source.genes == null || target.genes == null)
            return;

        try
        {
            foreach (var generatedGene in target.genes.GenesListForReading.ToList())
                target.genes.RemoveGene(generatedGene);

            target.genes.SetXenotypeDirect(source.genes.Xenotype);
            target.genes.xenotypeName = source.genes.xenotypeName;
            target.genes.iconDef = source.genes.iconDef;
            target.genes.hybrid = source.genes.hybrid;

            foreach (var sourceGene in source.genes.Endogenes)
            {
                if (sourceGene?.def != null)
                    target.genes.AddGene(sourceGene.def, false);
            }

            foreach (var sourceGene in source.genes.Xenogenes)
            {
                if (sourceGene?.def != null)
                    target.genes.AddGene(sourceGene.def, true);
            }
        }
        catch (Exception exception)
        {
            Log.Warning($"[SaveMapImport] Could not copy genes for {source}: {exception.Message}");
        }
    }

    private static void CopySkills(Pawn source, Pawn target)
    {
        if (source.skills == null || target.skills == null)
            return;

        foreach (var sourceSkill in source.skills.skills)
        {
            var targetSkill = target.skills.GetSkill(sourceSkill.def);
            if (targetSkill == null)
                continue;

            targetSkill.Level = sourceSkill.Level;
            targetSkill.passion = sourceSkill.passion;
            targetSkill.xpSinceLastLevel = sourceSkill.xpSinceLastLevel;
        }
    }

    private static void CopyPawnIdentityAndTraits(Pawn source, Pawn target)
    {
        if (source.Name != null)
            target.Name = source.Name;

        // PawnGenerator may choose a different random gender for the same kind.
        // Preserve the source pawn's actual gender, including for animals.
        target.gender = source.gender;

        if (source.story == null || target.story == null)
            return;

        try
        {
            target.story.Childhood = source.story.Childhood;
            target.story.Adulthood = source.story.Adulthood;
            target.story.bodyType = source.story.bodyType;
            target.story.headType = source.story.headType;
            target.story.hairDef = source.story.hairDef;
            target.story.HairColor = source.story.HairColor;
            target.story.skinColorOverride = source.story.skinColorOverride;
            target.story.title = source.story.title;
            target.story.birthLastName = source.story.birthLastName;
            target.story.favoriteColor = source.story.favoriteColor;
            target.story.furDef = source.story.furDef;
        }
        catch (Exception exception)
        {
            Log.Warning($"[SaveMapImport] Could not copy complete appearance for {source}: {exception.Message}");
        }

        if (source.story.traits == null || target.story.traits == null)
            return;

        // Genes are copied before identity. Keep target gene-sourced traits
        // created by AddGene while replacing only PawnGenerator's ordinary traits.
        foreach (var existingTrait in target.story.traits.allTraits
                     .Where(trait => trait.sourceGene == null).ToList())
            target.story.traits.RemoveTrait(existingTrait, true);

        foreach (var sourceTrait in source.story.traits.allTraits)
        {
            // Gene-sourced traits depend on the source pawn's xenotype/gene graph
            // and must not be attached to a newly generated pawn without that graph.
            if (sourceTrait?.def == null || sourceTrait.sourceGene != null)
                continue;

            try
            {
                target.story.traits.GainTrait(
                    new Trait(sourceTrait.def, sourceTrait.Degree, true), true);
            }
            catch (Exception exception)
            {
                Log.Warning($"[SaveMapImport] Could not copy trait {sourceTrait}: {exception.Message}");
            }
        }
    }

    private static Faction ResolveFaction(Faction sourceFaction)
    {
        if (sourceFaction == null || Find.FactionManager == null)
            return null;

        var factions = Find.FactionManager.AllFactionsListForReading;
        var exactMatch = factions.FirstOrDefault(faction => faction == sourceFaction);
        if (exactMatch != null)
            return exactMatch;

        var namedMatch = factions.FirstOrDefault(faction => faction.def == sourceFaction.def &&
            string.Equals(faction.Name, sourceFaction.Name, StringComparison.OrdinalIgnoreCase));
        if (namedMatch != null)
            return namedMatch;

        // Several factions can share a FactionDef (e.g. multiple hostile
        // factions). Only use a def-only fallback when it is unambiguous.
        var sameDef = factions.Where(faction => faction.def == sourceFaction.def).ToList();
        if (sameDef.Count == 1)
            return sameDef[0];

        Log.Warning($"[SaveMapImport] Could not uniquely map source faction {sourceFaction.Name} ({sourceFaction.def}). " +
                    "Pawns using it will not be assigned to an arbitrary faction.");
        return null;
    }

    private static void CopyPawnGuestState(Pawn source, Pawn target)
    {
        if (source.guest == null || target.guest == null)
            return;

        var status = source.guest.GuestStatus;
        var hostFaction = ResolveFaction(source.guest.HostFaction);
        if (status == GuestStatus.Guest)
        {
            // Ordinary visitors are not automatically made guests unless the
            // source save explicitly records a host faction for them.
            if (hostFaction == null || target.Faction == null ||
                target.Faction == hostFaction || target.Faction.HostileTo(hostFaction))
                return;

            target.guest.SetGuestStatus(hostFaction, GuestStatus.Guest);
        }
        else if (status == GuestStatus.Prisoner)
        {
            hostFaction ??= Faction.OfPlayer;
            // Prisoners must remain members of their original faction. A
            // missing/unmappable source faction cannot safely be represented.
            if (target.Faction == null || target.Faction == hostFaction)
                return;

            target.guest.SetGuestStatus(hostFaction, GuestStatus.Prisoner);
        }
        else if (status == GuestStatus.Slave)
        {
            target.guest.SetGuestStatus(Faction.OfPlayer, GuestStatus.Slave);
        }
        else
        {
            return;
        }

        try
        {
            if (source.guest.ExclusiveInteractionMode != null)
                target.guest.SetExclusiveInteraction(source.guest.ExclusiveInteractionMode);

            target.guest.Recruitable = source.guest.Recruitable;
            target.guest.joinStatus = source.guest.joinStatus;
            target.guest.Released = source.guest.Released;
            target.guest.will = source.guest.will;
            target.guest.slaveInteractionMode = source.guest.slaveInteractionMode;
            target.guest.getRescuedThoughtOnUndownedBecauseOfPlayer =
                source.guest.getRescuedThoughtOnUndownedBecauseOfPlayer;

            if (source.guest.ideoForConversion != null)
            {
                var conversionIdeo = ResolveIdeo(source.guest.ideoForConversion,
                    source.Faction, target.Faction);
                if (conversionIdeo != null)
                    target.guest.ideoForConversion = conversionIdeo;
            }
            SetPrivateField(target.guest, "resistance", source.guest.Resistance);
            SetPrivateField(target.guest, "everEnslaved", source.guest.EverEnslaved);

            if (GetPrivateField(source.guest, "enabledNonExclusiveInteractions")
                is List<PrisonerInteractionModeDef> interactions)
            {
                foreach (var interaction in interactions)
                    target.guest.ToggleNonExclusiveInteraction(interaction, true);
            }

            var slaveFaction = ResolveFaction(source.guest.SlaveFaction);
            if (slaveFaction != null)
                SetPrivateField(target.guest, "slaveFactionInt", slaveFaction);
        }
        catch (Exception exception)
        {
            Log.Warning($"[SaveMapImport] Could not fully copy guest state for {source}: {exception.Message}");
        }
    }

    private static void CopyMechanoidState(Pawn source, Pawn target)
    {
        if (source.needs?.energy != null && target.needs?.energy != null)
        {
            target.needs.energy.CurLevel = source.needs.energy.CurLevel;
            SetPrivateField(target.needs.energy, "selfShutdown",
                GetPrivateField(source.needs.energy, "selfShutdown"));
        }

        var sourceComp = source.TryGetComp<CompMechanoid>();
        var targetComp = target.TryGetComp<CompMechanoid>();
        if (sourceComp == null || targetComp == null)
            return;

        // Use the game's state-transition methods so the target pawn's job and
        // attack-target registration are updated for the newly generated map.
        if (sourceComp.Deactivated)
            targetComp.Deactivate();
        else if (sourceComp.Awake)
            targetComp.WakeUp();
        else
            targetComp.ToSleep();
    }

    private static void CopyAnimalTraining(Pawn source, Pawn target)
    {
        if (source.training == null || target.training == null)
            return;

        // GetSteps is internal in the game assembly. Reflect it so partially
        // completed training (not only fully learned training) can be preserved.
        var getSteps = typeof(Pawn_TrainingTracker).GetMethod(
            "GetSteps", BindingFlags.Instance | BindingFlags.NonPublic);

        foreach (var trainable in DefDatabase<TrainableDef>.AllDefsListForReading)
        {
            try
            {
                if (source.training.GetWanted(trainable))
                    target.training.SetWantedRecursive(trainable, true);

                int sourceSteps = 0;
                if (getSteps != null)
                {
                    sourceSteps = (int)getSteps.Invoke(source.training, new object[] { trainable });
                }
                else if (source.training.HasLearned(trainable))
                {
                    sourceSteps = trainable.steps;
                }

                sourceSteps = Math.Max(0, Math.Min(sourceSteps, trainable.steps));
                if (sourceSteps <= 0)
                    continue;

                if (source.training.HasLearned(trainable))
                {
                    target.training.Train(trainable, null, true);
                    continue;
                }

                for (int i = 0; i < sourceSteps; i++)
                    target.training.Train(trainable, null, false);
            }
            catch (Exception exception)
            {
                Log.Warning($"[SaveMapImport] Could not copy animal training {trainable}: {exception.Message}");
            }
        }
    }

    private static void CopyPawnIdeology(Pawn source, Pawn target)
    {
        if (!ModsConfig.IdeologyActive || source.ideo?.Ideo == null || target.ideo == null)
            return;

        var resolvedIdeo = ResolveIdeo(source.ideo.Ideo, source.Faction, target.Faction);
        if (resolvedIdeo == null)
        {
            Log.Warning($"[SaveMapImport] Could not map ideology '{source.ideo.Ideo.name}' for {source}; generated ideology kept.");
            return;
        }

        try
        {
            target.ideo.SetIdeo(resolvedIdeo);
            SetPrivateField(target.ideo, "certaintyInt", source.ideo.Certainty);
        }
        catch (Exception exception)
        {
            Log.Warning($"[SaveMapImport] Could not copy ideology for {source}: {exception.Message}");
        }
    }

    private static Ideo ResolveIdeo(Ideo sourceIdeo, Faction sourceFaction, Faction targetFaction)
    {
        if (sourceIdeo == null || !ModsConfig.IdeologyActive || Find.IdeoManager == null)
            return null;

        // Preserve faction membership semantics first: a pawn following its
        // source faction's primary ideology should follow the mapped faction's
        // primary ideology in the current world.
        if (sourceFaction?.ideos?.PrimaryIdeo == sourceIdeo &&
            targetFaction?.ideos?.PrimaryIdeo != null)
            return targetFaction.ideos.PrimaryIdeo;

        var currentIdeos = Find.IdeoManager.IdeosListForReading;
        var sourceName = sourceIdeo.name;
        var sourceMemes = sourceIdeo.memes ?? new List<MemeDef>();

        var exactMatches = currentIdeos.Where(candidate =>
            candidate != null &&
            string.Equals(candidate.name, sourceName, StringComparison.OrdinalIgnoreCase) &&
            SameIdeoMemes(candidate, sourceMemes)).ToList();
        if (exactMatches.Count == 1)
            return exactMatches[0];

        var nameMatches = currentIdeos.Where(candidate =>
            candidate != null &&
            string.Equals(candidate.name, sourceName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (nameMatches.Count == 1)
            return nameMatches[0];

        var memeMatches = currentIdeos.Where(candidate =>
            candidate != null && SameIdeoMemes(candidate, sourceMemes)).ToList();
        if (memeMatches.Count == 1)
            return memeMatches[0];

        return null;
    }

    private static bool SameIdeoMemes(Ideo candidate, List<MemeDef> sourceMemes)
    {
        if (candidate?.memes == null || sourceMemes == null ||
            candidate.memes.Count != sourceMemes.Count)
            return false;

        return sourceMemes.All(meme => candidate.memes.Contains(meme));
    }

    private static void CopyPawnNeeds(Pawn source, Pawn target)
    {
        if (source.needs?.AllNeeds == null || target.needs == null)
            return;

        foreach (var sourceNeed in source.needs.AllNeeds)
        {
            if (sourceNeed?.def == null)
                continue;

            try
            {
                var targetNeed = target.needs.TryGetNeed(sourceNeed.def);
                if (targetNeed != null)
                    targetNeed.CurLevel = sourceNeed.CurLevel;
            }
            catch (Exception exception)
            {
                Log.Warning($"[SaveMapImport] Could not copy need {sourceNeed.def} for {source}: {exception.Message}");
            }
        }
    }

    private static void CopyPawnHealth(Pawn source, Pawn target)
    {
        if (source.health?.hediffSet?.hediffs == null || target.health == null)
            return;

        foreach (var sourceHediff in source.health.hediffSet.hediffs.ToList())
        {
            if (sourceHediff?.def == null)
                continue;

            try
            {
                BodyPartRecord targetPart = null;
                if (sourceHediff.Part != null)
                {
                    var matchingParts = target.RaceProps.body.GetPartsWithDef(sourceHediff.Part.def);
                    targetPart = matchingParts.FirstOrDefault(part =>
                        part.Label == sourceHediff.Part.Label) ?? matchingParts.FirstOrDefault();

                    // Do not attach a body-part hediff to an unrelated part if
                    // the generated pawn has a different body definition.
                    if (targetPart == null)
                    {
                        Log.Warning($"[SaveMapImport] Could not map body part for hediff {sourceHediff.def}.");
                        continue;
                    }
                }

                var copiedHediff = HediffMaker.MakeHediff(sourceHediff.def, target, targetPart);
                if (copiedHediff == null)
                    continue;

                var existingMatches = target.health.hediffSet.hediffs
                    .Where(hediff => hediff.def == sourceHediff.def && hediff.Part == targetPart)
                    .ToList();

                // AddHediff runs PostAdd callbacks and may merge the new
                // object with an existing hediff. It also resets ageTicks, so
                // CopyFrom must be applied to the object that actually remains
                // in the target HediffSet, after AddHediff has completed.
                target.health.AddHediff(copiedHediff, targetPart);

                var actualHediff = target.health.hediffSet.hediffs
                    .FirstOrDefault(hediff => ReferenceEquals(hediff, copiedHediff))
                    ?? existingMatches.FirstOrDefault(hediff =>
                        target.health.hediffSet.hediffs.Contains(hediff));

                if (actualHediff == null)
                    continue;

                // This transfers age, source metadata, severity and matching
                // HediffComp state without retaining the source Pawn reference.
                // The mapped BodyPartRecord is already owned by the new Pawn.
                actualHediff.CopyFrom(sourceHediff);
                actualHediff.Part = targetPart;
                target.health.hediffSet.DirtyCache();
            }
            catch (Exception exception)
            {
                Log.Warning($"[SaveMapImport] Could not copy hediff {sourceHediff.def}: {exception.Message}");
            }
        }
    }

    private static void CopyPawnAge(Pawn source, Pawn target)
    {
        if (source.ageTracker == null || target.ageTracker == null)
            return;

        target.ageTracker.AgeChronologicalTicks = source.ageTracker.AgeChronologicalTicks;
        target.ageTracker.AgeBiologicalTicks = source.ageTracker.AgeBiologicalTicks;
    }

    private static void ClearGeneratedPawnGear(Pawn pawn)
    {
        // PawnGenerator may equip apparel, weapons and inventory before import.
        // Remove those generated contents first so the source loadout is not
        // duplicated. Do this before setting prisoner/slave status, since those
        // status transitions may drop any currently worn equipment.
        pawn.equipment?.DestroyAllEquipment(DestroyMode.Vanish);
        pawn.apparel?.DestroyAll(DestroyMode.Vanish);
        pawn.inventory?.DestroyAll(DestroyMode.Vanish);
    }

    private static void CopyPawnGear(Pawn source, Pawn target)
    {
        if (source.equipment != null && target.equipment != null)
        {
            foreach (var sourceEquipment in source.equipment.AllEquipmentListForReading)
            {
                var copy = MakeHeldThingCopy(sourceEquipment) as ThingWithComps;
                if (copy == null)
                    continue;

                try
                {
                    target.equipment.AddEquipment(copy);
                    CopySelfBiocodableState(sourceEquipment, copy, source, target);
                    CopyVanillaCompState(sourceEquipment, copy);
                }
                catch (Exception exception)
                {
                    Log.Warning($"[SaveMapImport] Could not copy equipment {sourceEquipment}: {exception.Message}");
                    if (!copy.Destroyed)
                        copy.Destroy(DestroyMode.Vanish);
                }
            }
        }

        if (source.apparel != null && target.apparel != null)
        {
            foreach (var sourceApparel in source.apparel.WornApparel)
            {
                var copy = MakeHeldThingCopy(sourceApparel) as Apparel;
                if (copy == null)
                    continue;

                try
                {
                    target.apparel.Wear(copy, false, false);
                    CopySelfBiocodableState(sourceApparel, copy, source, target);
                    CopyVanillaCompState(sourceApparel, copy);
                }
                catch (Exception exception)
                {
                    Log.Warning($"[SaveMapImport] Could not copy apparel {sourceApparel}: {exception.Message}");
                    if (!copy.Destroyed)
                        copy.Destroy(DestroyMode.Vanish);
                }
            }
        }

        if (source.inventory?.innerContainer != null && target.inventory?.innerContainer != null)
        {
            foreach (var sourceItem in source.inventory.innerContainer.InnerListForReading)
            {
                var copy = MakeHeldThingCopy(sourceItem);
                if (copy == null)
                    continue;

                try
                {
                    target.inventory.TryAddAndUnforbid(copy);
                    CopySelfBiocodableState(sourceItem, copy, source, target);
                    CopyVanillaCompState(sourceItem, copy);
                    if (!copy.Destroyed && !copy.Spawned &&
                        !target.inventory.innerContainer.Contains(copy))
                        copy.Destroy(DestroyMode.Vanish);
                }
                catch (Exception exception)
                {
                    Log.Warning($"[SaveMapImport] Could not copy inventory item {sourceItem}: {exception.Message}");
                    if (!copy.Destroyed)
                        copy.Destroy(DestroyMode.Vanish);
                }
            }
        }
    }

    private static Thing MakeHeldThingCopy(Thing source, SaveMapImportSettings settings = null)
    {
        try
        {
            var copy = source is MinifiedThing sourceMinified
                ? MakeMinifiedThingCopy(sourceMinified, settings)
                : ThingMaker.MakeThing(source.def, source.Stuff);
            if (copy == null)
                return null;

            CopyBasicThingState(source, copy, copyMapPosition: false);
            return copy;
        }
        catch (Exception exception)
        {
            Log.Warning($"[SaveMapImport] Could not clone held thing {source}: {exception.Message}");
            return null;
        }
    }

    private static MinifiedThing MakeMinifiedThingCopy(MinifiedThing source,
        SaveMapImportSettings settings = null)
    {
        if (source?.InnerThing == null)
        {
            Log.Warning($"[SaveMapImport] Skipped minified item {source}: source inner thing is missing.");
            return null;
        }

        var copy = ThingMaker.MakeThing(source.def, source.Stuff) as MinifiedThing;
        var innerCopy = ThingMaker.MakeThing(source.InnerThing.def, source.InnerThing.Stuff);
        if (copy == null || innerCopy == null)
        {
            copy?.Destroy(DestroyMode.Vanish);
            innerCopy?.Destroy(DestroyMode.Vanish);
            return null;
        }

        CopyBasicThingState(source.InnerThing, innerCopy, copyMapPosition: true);
        CopyVanillaCompState(source.InnerThing, innerCopy);

        if (settings != null)
            CopySimpleThingContainerContents(source.InnerThing, innerCopy, settings);

        // Assigning InnerThing transfers ownership into MinifiedThing's own
        // ThingOwner and is the game's supported way to recreate a minified item.
        copy.InnerThing = innerCopy;
        return copy;
    }

    private static void CopyArtState(Thing source, Thing target)
    {
        var sourceComp = source.TryGetComp<CompArt>();
        var targetComp = target.TryGetComp<CompArt>();
        if (sourceComp == null || targetComp == null)
            return;

        // Clear any artwork generated while the target Thing was constructed.
        // The source TaleReference points into the source world's TaleManager,
        // so never reuse it on the newly imported map.
        targetComp.Clear();
        if (!sourceComp.Active)
            return;

        var sourceTaleReference = sourceComp.TaleRef;
        if (sourceTaleReference == null)
            return;

        targetComp.Title = sourceComp.Title;
        SetPrivateField(targetComp, "authorNameInt", sourceComp.AuthorName);

        // A tale-less reference keeps CompArt active and lets RimWorld generate
        // a safe generic description. Reuse only the deterministic seed, not
        // the Tale/world object itself.
        var targetTaleReference = new TaleReference();
        SetPrivateField(targetTaleReference, "seed",
            GetPrivateField(sourceTaleReference, "seed"));
        SetPrivateField(targetComp, "taleRef", targetTaleReference);
    }

    private static void CopyBasicThingState(Thing source, Thing target, bool copyMapPosition)
    {
        if (source == null || target == null)
            return;

        if (target.def.stackLimit > 1)
            target.stackCount = Math.Min(source.stackCount, target.def.stackLimit);

        target.HitPoints = Math.Min(source.HitPoints, target.MaxHitPoints);

        if (copyMapPosition)
        {
            target.Position = source.Position;
            target.Rotation = source.Rotation;
        }

        if (target.def.CanHaveFaction && source.Faction != null)
            target.SetFactionDirect(ResolveFaction(source.Faction));

        var sourceQuality = source.TryGetComp<CompQuality>();
        var targetQuality = target.TryGetComp<CompQuality>();
        if (sourceQuality != null && targetQuality != null)
        {
            // Passing a generation context here creates new random CompArt data.
            // Keep quality independent; CopyArtState below restores the source's
            // display metadata without carrying its source-world Tale reference.
            targetQuality.SetQuality(sourceQuality.Quality, null);
        }

        TryCopyComponentState(source, "artwork", () => CopyArtState(source, target));
    }
}