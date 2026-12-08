# SaveMapImport

RimWorld 1.7용 모드. 새 정착지를 만들 때 기존 `.rws` 세이브의 지도를 선택해 가져오는 기능을 제공하는 프로젝트입니다.

## 현재 구현
- 새 정착지 위치 선택 화면에 **기존 지도 가져오기** 버튼 추가
- 로컬 세이브 파일 목록 표시
- 선택한 세이브 내부의 지도 목록과 지도 크기 표시
- 가져오기 옵션을 항목별로 설정하고 게임 설정에 저장
- 선택한 원본 지도의 크기를 새 정착지 지도 생성에 적용

## 가져오기 옵션
각 항목은 독립적으로 `가져오기`, `기본 유지`, `제거`를 선택할 수 있습니다.

| 항목 | 기본값 |
|---|---|
| 지형, 지붕, 구조물 | 가져오기 |
| 식물, 동물 | 가져오기 |
| 폰, 메카노이드 | 가져오기 |
| 아이템, 구역 및 영역 | 가져오기 |
| 시체, 오염물 | 기본 유지 |
| 중복 폰 제외 | 항상 적용, 변경 불가 |

## 구현 범위 안내
현재 초기 구현은 세이브/지도 선택 UI, 설정 저장, 원본 지도 크기 적용까지입니다. **원본 세이브의 지도 객체와 각 항목 데이터를 새 지도에 복원하는 기능은 아직 구현 중이며, 이 커밋은 완성된 전체 지도 이식 기능이 아닙니다.** 이후 단계에서 RimWorld의 Scribe 로딩, 팩션/폰 참조 재연결, 항목별 배치와 실패 시 기본 생성 복귀를 구현해야 합니다.

## 빌드
RimWorldModBase의 공통 지침을 따릅니다. Windows에서 모드 루트의 `Build.bat`을 실행하세요. .NET SDK 10과 RimWorld 1.7 게임 DLL, Harmony 3 참조가 필요합니다.

## 참고
- [RimWorldModBase 개발 지침](https://github.com/RimWorldLilly/RimWorldModBase/blob/master/README.MD)
- [RimWorldLib 게임 소스](https://github.com/RimWorldLilly/RimWorldLib/tree/main/Assembly-CSharp)
- [SaveMaps 참고 모드](https://github.com/RimWorldLilly/SaveMaps)
