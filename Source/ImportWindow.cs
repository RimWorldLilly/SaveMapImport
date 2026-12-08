using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Verse;

namespace Lilly.SaveMapImport;

public sealed class ImportWindow : Window
{
    private readonly List<FileInfo> saveFiles;
    private List<SaveGameMapInfo> maps = new();
    private Vector2 saveScroll;
    private Vector2 mapScroll;
    private Vector2 optionScroll;
    private string selectedPath;
    private int selectedMapIndex;
    private readonly SaveMapImportSettings optionDraft = new();

    public ImportWindow()
    {
        doCloseX = true;
        closeOnClickedOutside = true;
        absorbInputAroundWindow = true;
        forcePause = true;
        closeOnAccept = false;
        closeOnCancel = true;
        saveFiles = SaveGameMapReader.GetSaveFiles();

        selectedPath = SaveMapImportMod.Settings.selectedSavePath;
        selectedMapIndex = SaveMapImportMod.Settings.selectedMapIndex;
        CopyOptionValues(SaveMapImportMod.Settings, optionDraft);

        if (string.IsNullOrEmpty(selectedPath) || !File.Exists(selectedPath))
        {
            selectedPath = saveFiles.FirstOrDefault()?.FullName ?? "";
            selectedMapIndex = -1;
        }

        ReloadMaps();
    }

    public override Vector2 InitialSize => new(1180f, 760f);

    public override void DoWindowContents(Rect inRect)
    {
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(0f, 0f, inRect.width, 32f), "기존 세이브에서 지도 가져오기");
        Text.Font = GameFont.Small;

        const float gap = 10f;
        var contentY = 42f;
        var contentHeight = inRect.height - 100f;
        var leftWidth = inRect.width * 0.27f;
        var middleWidth = inRect.width * 0.31f;
        var rightWidth = inRect.width - leftWidth - middleWidth - gap * 2f;

        var left = new Rect(0f, contentY, leftWidth, contentHeight);
        var middle = new Rect(left.xMax + gap, contentY, middleWidth, contentHeight);
        var right = new Rect(middle.xMax + gap, contentY, rightWidth, contentHeight);

        DrawSaveList(left);
        DrawMapList(middle);
        DrawOptions(right);

        var footerY = inRect.height - 44f;
        Widgets.Label(new Rect(0f, footerY + 5f, inRect.width - 250f, 30f),
            "현재 단계: 세이브/지도 선택 및 원본 지도 크기 적용");
        if (Widgets.ButtonText(new Rect(inRect.width - 240f, footerY, 110f, 34f), "취소"))
            Close();
        if (Widgets.ButtonText(new Rect(inRect.width - 120f, footerY, 120f, 34f), "선택 저장"))
            SaveSelection();
    }

    private void DrawSaveList(Rect rect)
    {
        Widgets.DrawMenuSection(rect);
        Widgets.Label(new Rect(rect.x + 8f, rect.y + 6f, rect.width - 16f, 26f), "세이브 파일");
        var view = new Rect(0f, 0f, rect.width - 20f, Math.Max(0f, saveFiles.Count * 42f));
        Widgets.BeginScrollView(new Rect(rect.x + 5f, rect.y + 34f, rect.width - 10f, rect.height - 40f),
            ref saveScroll, view);
        for (var i = 0; i < saveFiles.Count; i++)
        {
            var file = saveFiles[i];
            var row = new Rect(0f, i * 42f, view.width, 38f);
            var label = file.Name;
            if (Widgets.ButtonText(row, label, true, false,
                    string.Equals(selectedPath, file.FullName, StringComparison.OrdinalIgnoreCase)))
            {
                selectedPath = file.FullName;
                selectedMapIndex = -1;
                ReloadMaps();
            }
        }
        Widgets.EndScrollView();
    }

    private void DrawMapList(Rect rect)
    {
        Widgets.DrawMenuSection(rect);
        Widgets.Label(new Rect(rect.x + 8f, rect.y + 6f, rect.width - 16f, 26f), "선택한 세이브의 지도");
        var view = new Rect(0f, 0f, rect.width - 20f, Math.Max(0f, maps.Count * 48f));
        Widgets.BeginScrollView(new Rect(rect.x + 5f, rect.y + 34f, rect.width - 10f, rect.height - 40f),
            ref mapScroll, view);
        for (var i = 0; i < maps.Count; i++)
        {
            var map = maps[i];
            var row = new Rect(0f, i * 48f, view.width, 44f);
            if (Widgets.ButtonText(row, map.Label, true, false, selectedMapIndex == map.Index))
                selectedMapIndex = map.Index;
        }
        Widgets.EndScrollView();
        if (maps.Count == 0)
            Widgets.Label(new Rect(rect.x + 10f, rect.y + 70f, rect.width - 20f, 50f),
                "지도 정보를 읽을 수 없습니다. 다른 세이브 파일을 선택하세요.");
    }

    private void DrawOptions(Rect rect)
    {
        Widgets.DrawMenuSection(rect);
        Widgets.Label(new Rect(rect.x + 8f, rect.y + 6f, rect.width - 16f, 26f), "가져오기 옵션");
        var view = new Rect(0f, 0f, rect.width - 20f, 560f);
        Widgets.BeginScrollView(new Rect(rect.x + 5f, rect.y + 34f, rect.width - 10f, rect.height - 40f),
            ref optionScroll, view);

        var y = 0f;
        var settings = optionDraft;
        DrawActionRow(view.width, ref y, "지형", () => settings.terrain, value => settings.terrain = value);
        DrawActionRow(view.width, ref y, "지붕 (자연/인공)", () => settings.roofs, value => settings.roofs = value);
        DrawActionRow(view.width, ref y, "구조물", () => settings.structures, value => settings.structures = value);
        DrawActionRow(view.width, ref y, "식물 (재배/야생)", () => settings.plants, value => settings.plants = value);
        DrawActionRow(view.width, ref y, "동물 (가축/야생)", () => settings.animals, value => settings.animals = value);
        DrawActionRow(view.width, ref y, "폰", () => settings.pawns, value => settings.pawns = value);
        DrawActionRow(view.width, ref y, "메카노이드", () => settings.mechanoids, value => settings.mechanoids = value);
        DrawActionRow(view.width, ref y, "아이템", () => settings.items, value => settings.items = value);
        DrawActionRow(view.width, ref y, "시체", () => settings.corpses, value => settings.corpses = value);
        DrawActionRow(view.width, ref y, "오염물", () => settings.filth, value => settings.filth = value);
        DrawActionRow(view.width, ref y, "구역 및 영역", () => settings.areas, value => settings.areas = value);

        y += 12f;
        Widgets.Label(new Rect(4f, y, view.width - 8f, 28f), "☑ 중복 폰 제외 (항상 적용, 변경 불가)");
        y += 32f;
        Widgets.Label(new Rect(4f, y, view.width - 8f, 60f),
            "지도 크기는 선택한 원본 지도 크기를 사용합니다. 가져오지 않는 항목의 처리 방식은 각각 독립적으로 설정됩니다.");
        Widgets.EndScrollView();
    }

    private static void DrawActionRow(float width, ref float y, string label,
        Func<MapImportAction> getAction, Action<MapImportAction> setAction)
    {
        Widgets.Label(new Rect(4f, y + 4f, width * 0.48f, 28f), label);
        var button = new Rect(width * 0.5f, y, width * 0.47f, 30f);
        if (Widgets.ButtonText(button, ActionLabel(getAction())))
        {
            var options = new List<FloatMenuOption>
            {
                new("가져오기", () => setAction(MapImportAction.Import)),
                new("기본 유지", () => setAction(MapImportAction.KeepDefault)),
                new("제거", () => setAction(MapImportAction.Remove))
            };
            Find.WindowStack.Add(new FloatMenu(options));
        }
        y += 34f;
    }

    private static string ActionLabel(MapImportAction action) => action switch
    {
        MapImportAction.Import => "가져오기",
        MapImportAction.KeepDefault => "기본 유지",
        MapImportAction.Remove => "제거",
        _ => "가져오기"
    };

    private static void CopyOptionValues(SaveMapImportSettings source, SaveMapImportSettings target)
    {
        target.terrain = source.terrain;
        target.roofs = source.roofs;
        target.structures = source.structures;
        target.plants = source.plants;
        target.animals = source.animals;
        target.pawns = source.pawns;
        target.mechanoids = source.mechanoids;
        target.items = source.items;
        target.corpses = source.corpses;
        target.filth = source.filth;
        target.areas = source.areas;
    }

    private void ReloadMaps()
    {
        maps = SaveGameMapReader.ReadMaps(selectedPath);
        if (!maps.Any(map => map.Index == selectedMapIndex))
        {
            selectedMapIndex = maps.FirstOrDefault(map => map.IsPlayerSettlement)?.Index
                               ?? maps.FirstOrDefault()?.Index
                               ?? -1;
        }
    }

    private void SaveSelection()
    {
        if (string.IsNullOrEmpty(selectedPath) || !File.Exists(selectedPath))
        {
            Messages.Message("먼저 원본 세이브 파일을 선택하세요.", MessageTypeDefOf.RejectInput, false);
            return;
        }

        if (!maps.Any(map => map.Index == selectedMapIndex))
        {
            Messages.Message("가져올 지도를 선택하세요.", MessageTypeDefOf.RejectInput, false);
            return;
        }

        CopyOptionValues(optionDraft, SaveMapImportMod.Settings);
        SaveMapImportMod.Settings.selectedSavePath = selectedPath;
        SaveMapImportMod.Settings.selectedMapIndex = selectedMapIndex;
        SaveMapImportMod.Settings.pendingImport = true;
        SaveMapImportMod.Settings.Write();
        Messages.Message("세이브와 지도 선택을 저장했습니다. 다음 새 정착지 생성에 한 번 적용됩니다.",
            MessageTypeDefOf.PositiveEvent, false);
        Close();
    }
}