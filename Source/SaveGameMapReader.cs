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

            var index = 0;
            foreach (XmlNode mapNode in mapsNode.ChildNodes)
            {
                if (mapNode.NodeType != XmlNodeType.Element)
                    continue;

                var info = mapNode.SelectSingleNode("info");
                var tileText = info?.SelectSingleNode("tile")?.InnerText ?? "-1";
                var sizeText = info?.SelectSingleNode("size")?.InnerText ??
                               mapNode.SelectSingleNode("size")?.InnerText ?? "";

                var dimensions = IntegerPattern.Matches(sizeText)
                    .Cast<Match>()
                    .Select(match => int.TryParse(match.Value, NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out var value) ? value : 0)
                    .ToArray();

                if (dimensions.Length < 3 || dimensions[0] <= 0 || dimensions[2] <= 0)
                {
                    index++;
                    continue;
                }

                int.TryParse(tileText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tile);
                result.Add(new SaveGameMapInfo
                {
                    Index = index,
                    Tile = tile,
                    Width = dimensions[0],
                    Height = dimensions[2],
                    Label = $"지도 {index + 1}  |  타일 {tile}  |  {dimensions[0]} × {dimensions[2]}"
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