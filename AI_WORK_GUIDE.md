# SaveMapImport - AI 작업 안내

## 프로젝트 개요
- RimWorld 1.7 모드, .NET 10, Harmony 3.
- 저장소: https://github.com/RimWorldLilly/SaveMapImport
- PackageId: `Lilly.SaveMapImport`
- 목표: 새 정착지를 생성할 때 기존 `.rws` 세이브의 메인 정착지 지도를 가져온다.
- 공통 빌드/버전/경로 규칙은 RimWorldModBase README.MD를 따른다.

## 사용자 확정 UI/동작
- 새 정착지 위치 선택 화면에 진입하면 지도 가져오기 창을 연다.
- 창은 좌측 세이브 파일, 중앙 해당 세이브의 지도 목록, 우측 가져오기 옵션의 3분할.
- 여러 지도가 있으면 선택 가능. 기본 선택은 월드 오브젝트 참조를 따라 `Settlement`와 `PlayerColony` 진영이 일치하는 플레이어 정착지 지도이며, 판별 불가 시 첫 지도를 선택한다.
- 지도 크기는 원본 지도 크기를 사용한다.
- 중복 폰 제외는 항상 활성화되며 사용자가 변경할 수 없다.
- 항목별로 독립적인 가져오기/기본 유지/제거 선택.
- 설정은 게임 설정에 저장한다.
- 기본값: 지형/지붕/구조물/식물/동물/폰/메카노이드/아이템/구역 및 영역=가져오기, 시체/오염물=기본 유지.

## 현재 구현 상태 (초기 구현 커밋)
- `SaveGameMapReader.cs`: `.rws` XML에서 `game/maps/li` 목록과 `mapInfo/size`를 읽고, `mapInfo/parent`가 가리키는 월드 오브젝트에서 타일 및 정착지 진영을 읽어 플레이어 정착지 지도를 식별한다.
- `ImportWindow.cs`: 3열 선택 UI와 항목별 옵션 UI.
- `SaveMapImportSettings.cs`: 선택된 세이브/지도 및 옵션을 ModSettings에 저장.
- `Patches.cs`: 시작 지점 선택 화면 버튼과 플레이어 정착지 생성 시 원본 지도 크기 적용.
- `SourceMapImporter.cs`: 원본 `game/world/factionManager/allFactions`의 진영 객체와 선택 지도의 `mapInfo/parent`가 가리키는 `game/world/worldObjects/worldObjects/li` 월드 오브젝트를 먼저 로드해 Scribe 교차 참조를 등록한 다음, `game/maps`의 실제 `<li>` 노드를 인덱스로 선택해 `ScribeExtractor.SaveableFromNode<Map>`로 로드하고, 지형(상층/기초/지하층/색상)/지붕/Thing 카테고리/식물 성장도와 나이/성장 구역/저장 구역/기본 Area 마스크/사용자 지정 허용 구역 이식을 시도한다. 지형 Remove는 빈 지면을 만들 수 없으므로 새 지도 생성기의 지형을 유지한다. 구조물 생성 전 원본 위치와 회전을 Thing에 설정해야 `SpawnBuildingAsPossible`가 올바른 좌표를 기준으로 검사하므로 이 설정을 유지한다. Thing 소속 진영은 `ResolveFaction`으로 현재 월드의 진영 인스턴스에 매핑한다. 폰 재생성 시 생성 폰의 기본 장비/의복/인벤토리를 먼저 제거한 뒤 원본의 이름/나이/성별/외형(머리/체형/색상/백스토리)/일반 특성/스킬/욕구 현재 수치/장착 무기/의복/인벤토리를 복사한다. `Hediff.CopyFrom` 및 `HediffWithComps.CopyFrom`를 이용해 기본 Hediff 정의/부위와 경과 시간/출처/심각도, 동일 타입 HediffComp가 지원하는 세부 상태를 복사한다. Hediff.Part는 대상 폰의 BodyPartRecord로 다시 연결한다. 외부 Pawn/Map 참조가 포함된 모드 전용 HediffComp는 이식 보장 범위가 아니다. 가져온 폰 사이의 직접 관계는 새 폰 객체 참조로 다시 연결하며, 지도 내에서 함께 이식되지 않은 관계 대상은 생략한다. 동물 훈련은 항목별 학습 상태/진행 단계/훈련 대기 설정 복사를 지원한다. 저장 구역은 셀/이름/색상/숨김/우선순위/허용 품목 필터를 복사한다. 기본 영역(Home/BuildRoof/NoRoof/SnowOrSandClear/PollutionClear)은 target AreaManager의 기존 인스턴스에 셀 마스크만 복사한다. Remove에서는 기본 Area 객체를 삭제하지 않고 해당 마스크를 모두 false로 초기화한다. 저장 건물도 저장 설정 우선순위와 허용 품목 필터를 복사한다. 기본 ThingComp 중 CompRefuelable/CompPowerBattery/CompPowerTrader/CompFlickable/CompBreakdownable/CompForbiddable/CompRottable 상태를 복사한다. Book은 제목/풍미 설명/즐거움 배율/정신 붕괴 확률을 복사하고, `CompReadable`의 vanilla 기술 경험치·연구 결과 Dictionary를 대상 doer에 복사한다. Quest book은 원본 Quest 인스턴스를 공유하지 않는다. 아직 생성 전이면 QuestScriptDef만 복사하고, 이미 생성된 경우 중복 Quest를 만들지 않도록 대상의 해당 outcome을 비활성화한다. CompQuality는 품질 값만 설정해 임의의 새 작품 생성을 방지하고, CompArt는 활성 작품의 제목/작가와 seed만 복사한다. 원본 TaleReference의 Tale 객체는 원본 월드 참조이므로 공유하지 않고 새 TaleReference(null tale)를 만들어 독립시킨다. CompApparelVerbOwner_Charged/CompApparelReloadable 및 CompEquippableAbilityReloadable의 충전량과 재충전 대기 틱도 복사하며, 폰의 장비/의복/인벤토리에도 적용한다. 메카노이드는 에너지 잔량, 셧다운 플래그 및 휴면/활성/비활성 상태를 복사한다. 포로/노예는 진영 참조를 현재 월드 진영으로 다시 매핑한 뒤 GuestStatus, 저항도·의지·상호작용 설정을 복사한다. Ideology 활성 시 원본 이념을 Scribe 로드하고 현재 월드의 이름/밈 조합 또는 매핑된 진영 주 이념으로 다시 연결한다. 진영 매핑은 동일 Def+이름을 우선하며, Def만 같은 후보는 1개일 때만 사용한다. 매핑 불가/모호한 인간형 폰을 Faction.OfPlayer로 대체하면 안 된다. 유전자는 Xenotype 및 Endogene/Xenogene 구성을 Def 기반으로 재생성하고 유전자 기반 특성을 복원한다. 유전자별 타이머·사용자 지정 컴포넌트, 메카니터·충전기 참조 및 Hediff 전용 컴포넌트 세부 상태는 미구현.
- `Patches.cs`: 첫 플레이어 정착지 생성 시 1회 이식을 수행하고 성공 후 pendingImport를 해제한다.
- 중복 폰은 이름 기준으로 항상 제외한다. 폰은 PawnKindDef 기반 재생성 방식이며 원본 좌표를 우선 유지하고 점유 셀에서만 가까운 빈 셀로 이동한다. 원본 폰 전체 상태 복제는 아니다. 시체는 InnerPawn을 재생성해 RimWorld Kill 경로로 Corpse를 생성하고 나이/RotProgress를 복사한다. 모드별 구역/영역/컴포넌트 전체 보존은 미완성. 기본 Area 마스크와 Area_Allowed, Zone_Growing, Zone_Stockpile은 별도로 지원한다.
- 실패하면 원본 세이브를 변경하지 않고 새로 생성된 기본 지도를 유지한다.
- 인게임 테스트 및 빌드는 아직 수행하지 않았다.

## 구현 시 핵심 주의점
- RimWorld 1.7 게임 소스: https://github.com/RimWorldLilly/RimWorldLib/tree/main/Assembly-CSharp
- `ScribeLoader.InitLoading(path)`는 파일을 XML로 읽어 `Scribe.mode=LoadingVars`로 진입한다. 전체 세이브의 `maps/li` 노드를 독립적으로 로드하려면 Map의 ExposeData, CrossRef, PostLoadInit 및 Game/World 참조 의존성을 분석해야 한다.
- 다른 저장소 SaveMaps의 blueprint 로더는 별도 Blueprint 스키마를 읽는 것이므로 일반 `.rws` map node에 그대로 적용하면 안 된다.
- 원본 세이브는 읽기 전용으로 다루며 절대 덮어쓰지 않는다. 원본 MapParent를 참조 해석에 사용하고 소스 지도 정리 전까지 유지한 뒤, 임시 소스 지도를 해당 월드 참조에서 분리한다.
- 지도 크기 외의 데이터 이식은 테스트 전 완료로 주장하지 않는다.
- 맵 생성 실패 또는 원본 파일 오류 시 기본 생성으로 안전하게 복귀하도록 설계한다.

## 주요 파일
- `Source/SaveMapImport.csproj`
- `Source/Mod.cs`
- `Source/SaveMapImportSettings.cs`
- `Source/SaveGameMapReader.cs`
- `Source/ImportWindow.cs`
- `Source/Patches.cs`
- `About/About.xml`
- `Build.bat`

- `Building_Casket`의 직접 보관 컨테이너는 내부 생존 폰을 PawnKindDef 기반으로 재생성해 target casket의 ThingOwner에 추가하고, 일반 폰 상태 복원 루틴을 적용한다. 보관 시체는 새 Pawn을 컨테이너에 추가한 뒤 Pawn.Kill을 호출해 원본 Corpse의 보관 관계를 생성하고 부패 진행도를 복원한다. `CompTransporter`의 참조형 적재 폰/작업 목록은 아직 복제하지 않는다.

- `ImportWindow`은 가져오기 옵션을 창 내부 draft로 편집한다. `선택 저장`에서만 ModSettings에 반영/Write하고, `취소` 또는 창 닫기는 draft를 폐기한다.

- 정확히 `CompThingContainer` 타입의 기본 ThingOwner 컨테이너는 내부 일반 Item을 기본 속성 복사 경로로 가져온다. `structures=KeepDefault`인 경우 원본과 대상의 건물 Def/위치가 동일한 대상 기본 건물에 원본 컨테이너의 일반 Item을 옮긴다. `items=Import/Remove`이면 대상 기본 컨테이너의 기존 일반 Item을 먼저 제거해 건물 파괴 시 아이템이 지도에 흘러나오지 않도록 한다. 파생형(`CompGenepackContainer`, `CompRelicContainer`, `CompEggContainer`) 및 CompDryadHolder/CompEntityHolder/CompTransporter는 별도 연관 상태가 있으므로 일반 컨테이너 복제 대상에서 제외한다.

- `MinifiedThing`을 맵/컨테이너/폰 장비에서 복사할 때는 wrapper만 생성하지 않는다. `InnerThing`도 ThingDef와 재료 기준으로 새 인스턴스를 만들고 기본 내구도/품질/진영/위치/회전 및 지원되는 vanilla comp 상태를 적용한 뒤, `MinifiedThing.InnerThing` setter로 소유권을 연결한다.

- 맵 Thing의 `CompAssignableToPawn` 지정 폰은 전체 폰 복사 후 `AssignedPawnsForReading`을 새 Pawn 사전으로 매핑하고 `CanAssignTo`/`TryAssignPawn`으로 복원한다. 생체 인식 아이템의 `CompBiocodable.CodedPawn`도 새 Pawn 참조로 다시 CodeFor한다. 폰 자신의 장비/의복/인벤토리에 있는 자기 생체 인식 아이템은 폰을 복사하는 시점에 직접 재코드한다.

- Hediff는 `HediffSet.AddDirect`가 ageTicks를 0으로 초기화하고 PostAdd 콜백을 수행하므로, `AddHediff` 이후 target HediffSet에 실제로 추가되거나 병합된 Hediff 인스턴스에 `CopyFrom`을 호출한다. 적용 후 `HediffSet.DirtyCache()`로 건강/능력 캐시를 갱신한다.

- CompColorable은 DesiredColor/활성 Color 상태를 복사하고 CompStyleable은 ThingStyleDef 및 everSeenByPlayer만 복사한다. `SourcePrecept`는 원본 Ideology 참조라 이식하지 않는다. CompChangeableProjectile은 LoadedShell/loadedCount 및 허용 탄종 StorageSettings를 복사한다.

- `CompIngredients.ingredients` ThingDef 목록을 복사하고 캐시된 병합 호환성 태그를 무효화해 가공품의 원재료 이력과 스택 병합 규칙을 보존한다.
