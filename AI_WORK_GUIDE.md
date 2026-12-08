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
- 여러 지도가 있으면 선택 가능. 기본 선택은 첫 번째 지도이며, 메인 정착지 판별 개선이 필요하다.
- 지도 크기는 원본 지도 크기를 사용한다.
- 중복 폰 제외는 항상 활성화되며 사용자가 변경할 수 없다.
- 항목별로 독립적인 가져오기/기본 유지/제거 선택.
- 설정은 게임 설정에 저장한다.
- 기본값: 지형/지붕/구조물/식물/동물/폰/메카노이드/아이템/구역 및 영역=가져오기, 시체/오염물=기본 유지.

## 현재 구현 상태 (초기 구현 커밋)
- `SaveGameMapReader.cs`: `.rws` XML에서 `game/maps/li` 목록 및 각 지도의 타일/크기 메타데이터를 읽는다.
- `ImportWindow.cs`: 3열 선택 UI와 항목별 옵션 UI.
- `SaveMapImportSettings.cs`: 선택된 세이브/지도 및 옵션을 ModSettings에 저장.
- `Patches.cs`: 시작 지점 선택 화면 버튼과 플레이어 정착지 생성 시 원본 지도 크기 적용.
- **아직 구현되지 않음:** 원본 지도 XML을 실제 게임 Map 인스턴스에 안전하게 복원하는 단계, 지형/지붕/구조물/식물/동물/폰/메카노이드/아이템/시체/오염물/구역 데이터의 선택적 이식, 중복 폰 ID/팩션/월드 참조 재연결, 메인 정착지 자동 판별.
- 현재 "선택 저장"은 선택값 저장과 지도 크기 적용만 수행한다. 전체 지도 데이터 이식이 완료된 것으로 표현하지 않는다.

## 구현 시 핵심 주의점
- RimWorld 1.7 게임 소스: https://github.com/RimWorldLilly/RimWorldLib/tree/main/Assembly-CSharp
- `ScribeLoader.InitLoading(path)`는 파일을 XML로 읽어 `Scribe.mode=LoadingVars`로 진입한다. 전체 세이브의 `maps/li` 노드를 독립적으로 로드하려면 Map의 ExposeData, CrossRef, PostLoadInit 및 Game/World 참조 의존성을 분석해야 한다.
- 다른 저장소 SaveMaps의 blueprint 로더는 별도 Blueprint 스키마를 읽는 것이므로 일반 `.rws` map node에 그대로 적용하면 안 된다.
- 원본 세이브는 읽기 전용으로 다루며 절대 덮어쓰지 않는다.
- 지도 크기 외의 데이터 이식은 테스트 전 완료로 주장하지 않는다.
- 맵 생성 실패 또는 원본 파일 오류 시 기본 생성으로 안전하게 복귀하도록 설계한다.

## 주요 파일
- `Source/SaveMapImport.csproj`
- `Source/SaveMapImportMod.cs`
- `Source/SaveMapImportSettings.cs`
- `Source/SaveGameMapReader.cs`
- `Source/ImportWindow.cs`
- `Source/Patches.cs`
- `About/About.xml`
- `Build.bat`
