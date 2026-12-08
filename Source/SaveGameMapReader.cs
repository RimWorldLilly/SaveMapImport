using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using Verse;

namespace Lilly.SaveMapImport;

public sealed class SaveGameMapInfo
{
    public int Index;
    public string Label;
    public int Tile;
    public int Width;
    public int Height;
    public bool IsSettlement;
    public bool IsPlayerSettlement;
    public string ParentLoadId;
}

public static class SaveGameMapReader
{
    private static readonly Regex IntegerPattern = new(@"-?\d+", RegexOptions.Compiled);

    public static List<FileInfo> GetSaveFiles()
    {
        try
        {
            return GenFilePaths.AllSavedGameFiles
                .Where(file => file != null && file.Exists &&
                               file.Extension.Equals(".rws", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(file => file.LastWriteTime)
                .ToList();
        }
        catch (Exception exception)
        {
            Log.Error($"[SaveMapImport] Failed to enumerate save files: {exception}");
            return new List<FileInfo>();
        }
    }

    public static List<SaveGameMapInfo> ReadMaps(string savePath)
    {
        var result = new List<SaveGameMapInfo>();
        if (string.IsNullOrEmpty(savePath) || !File.Exists(savePath))
            return result;

        try
        {
            var document = new XmlDocument { XmlResolver = null };
            document.Load(savePath);
            var mapsNode = document.SelectSingleNode("/savegame/game/maps");
            if (mapsNode == null)
                throw new InvalidDataException("The save does not contain /savegame/game/maps.");

            var playerFactionLoadId = ReadPlayerFactionLoadId(document);
            var worldObjectsNode = document.SelectSingleNode(
                "/savegame/game/world/worldObjects/worldObjects");
            var index = 0;

            foreach (XmlNode mapNode in mapsNode.ChildNodes)
            {
                if (mapNode.NodeType != XmlNodeType.Element)
                    continue;

                // Map.ExposeData serializes MapInfo under "mapInfo", and
                // MapInfo.ExposeData stores the IntVec3 dimensions as "size".
                var parentLoadId = mapNode.SelectSingleNode("mapInfo/parent")?.InnerText;
                var sizeText = mapNode.SelectSingleNode("mapInfo/size")?.InnerText ??
                               mapNode.SelectSingleNode("size")?.InnerText ?? "";
                var tileText = ReadParentTile(worldObjectsNode, parentLoadId);

                var dimensions = IntegerPattern.Matches(sizeText)
                    .Cast<Match>()
                    .Select(match => int.TryParse(match.Value, NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out var value) ? value : 0)
                    .ToArray();

                var (isSettlement, isPlayerSettlement) =
                    ReadSettlementFlags(mapNode, worldObjectsNode, playerFactionLoadId);

                if (dimensions.Length < 3 || dimensions[0] <= 0 || dimensions[2] <= 0)
                {
                    index++;
                    continue;
                }

                int.TryParse(tileText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tile);
                var kindLabel = isPlayerSettlement
                    ? "★ 플레이어 정착지"
                    : isSettlement ? "정착지" : $"지도 {index + 1}";

                result.Add(new SaveGameMapInfo
                {
                    Index = index,
                    Tile = tile,
                    Width = dimensions[0],
                    Height = dimensions[2],
                    IsSettlement = isSettlement,
                    IsPlayerSettlement = isPlayerSettlement,
                    ParentLoadId = mapNode.SelectSingleNode("mapInfo/parent")?.InnerText,
                    Label = $"{kindLabel}  |  타일 {tile}  |  {dimensions[0]} × {dimensions[2]}"
                });
                index++;
            }
        }
        catch (Exception exception)
        {
            Log.Error($"[SaveMapImport] Failed to read maps from '{savePath}': {exception}");
            result.Clear();
        }

        return result;
    }

    private static string ReadPlayerFactionLoadId(XmlDocument document)
    {
        var factions = document.SelectNodes(
            "/savegame/game/world/factionManager/allFactions/li");
        if (factions == null)
            return null;

        foreach (XmlNode faction in factions)
        {
            if (!string.Equals(faction.SelectSingleNode("def")?.InnerText,
                    "PlayerColony", StringComparison.OrdinalIgnoreCase))
                continue;

            var loadId = faction.SelectSingleNode("loadID")?.InnerText;
            if (!int.TryParse(loadId, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var numericId))
                return null;

            return $"Faction_{numericId}";
        }

        return null;
    }

    private static string ReadParentTile(XmlNode worldObjectsNode, string parentLoadId)
    {
        if (worldObjectsNode == null || string.IsNullOrEmpty(parentLoadId) ||
            !parentLoadId.StartsWith("WorldObject_", StringComparison.Ordinal))
            return "-1";

        var numericId = parentLoadId.Substring("WorldObject_".Length);
        var parentNode = worldObjectsNode.ChildNodes
            .Cast<XmlNode>()
            .FirstOrDefault(node =>
                node.NodeType == XmlNodeType.Element &&
                string.Equals(node.SelectSingleNode("ID")?.InnerText,
                    numericId, StringComparison.Ordinal));

        var tileText = parentNode?.SelectSingleNode("tile")?.InnerText;
        return int.TryParse(tileText, NumberStyles.Integer,
            CultureInfo.InvariantCulture, out _) ? tileText : "-1";
    }

    private static (bool IsSettlement, bool IsPlayerSettlement) ReadSettlementFlags(
        XmlNode mapNode, XmlNode worldObjectsNode, string playerFactionLoadId)
    {
        if (worldObjectsNode == null)
            return (false, false);

        var parentLoadId = mapNode.SelectSingleNode("mapInfo/parent")?.InnerText;
        if (string.IsNullOrEmpty(parentLoadId) ||
            !parentLoadId.StartsWith("WorldObject_", StringComparison.Ordinal))
            return (false, false);

        var numericId = parentLoadId.Substring("WorldObject_".Length);
        foreach (XmlNode worldObject in worldObjectsNode.ChildNodes)
        {
            if (worldObject.NodeType != XmlNodeType.Element ||
                !string.Equals(worldObject.SelectSingleNode("ID")?.InnerText,
                    numericId, StringComparison.Ordinal))
                continue;

            var className = worldObject.Attributes?["Class"]?.Value ?? "";
            var isSettlement = className.IndexOf("Settlement", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!isSettlement)
                return (false, false);

            var factionLoadId = worldObject.SelectSingleNode("faction")?.InnerText;
            var isPlayerSettlement = !string.IsNullOrEmpty(playerFactionLoadId) &&
                                     string.Equals(factionLoadId, playerFactionLoadId,
                                         StringComparison.Ordinal);
            return (true, isPlayerSettlement);
        }

        return (false, false);
    }

    public static bool TryGetSelectedMap(out SaveGameMapInfo mapInfo)
    {
        mapInfo = null;
        var settings = SaveMapImportMod.Settings;
        if (settings == null || string.IsNullOrEmpty(settings.selectedSavePath))
            return false;

        var maps = ReadMaps(settings.selectedSavePath);
        mapInfo = maps.FirstOrDefault(map => map.Index == settings.selectedMapIndex);
        return mapInfo != null;
    }
}