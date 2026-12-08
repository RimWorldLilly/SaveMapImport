using UnityEngine;
using Verse;

namespace Lilly.SaveMapImport;

public sealed class SaveMapImportMod : Mod
{
    public static SaveMapImportMod Instance;
    public static SaveMapImportSettings Settings;

    public SaveMapImportMod(ModContentPack content) : base(content)
    {
        Instance = this;
        Settings = GetSettings<SaveMapImportSettings>();
    }

    public override string SettingsCategory() => "Save Map Import";

    public override void DoSettingsWindowContents(Rect inRect)
    {
        Widgets.Label(new Rect(inRect.x, inRect.y, inRect.width, 30f),
            "세이브 및 지도 선택은 새 정착지 위치 선택 화면에서 진행합니다.");
        Widgets.Label(new Rect(inRect.x, inRect.y + 34f, inRect.width, 30f),
            "선택한 원본 지도 크기와 항목별 가져오기 설정은 게임 설정에 저장됩니다.");
    }
}