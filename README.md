# CamEngine

CAM350 15 마무리 전 단계의 손 많이 가는 거버 편집을 거의 자동으로 처리하는 사내 CAM 엔진입니다.
C# (.NET 10) 엔진이 모든 데이터와 계산을 맡고, CAD식 HTML 화면(WebView2)은 보이는 만큼만 받아 그립니다.

설계 기준: [기초 사양서](https://claude.ai/artifact/JvCXwg9baQ4WdLDaKnmQVS) (v1.0, 2026-12-11)

## 현재 단계: 1단계 — 기하 코어 + 거버 읽기·쓰기

| 구성 | 내용 |
| --- | --- |
| `src/Cam.Core` | 내부 단위(정수 64비트, 1 = 0.01nm), 열 단위 도형 저장(FeatureStore), 애퍼처·매크로·블록, X2 속성, 원호 수학(허용 오차 기준 분할), 도형 → 다각형(Clipper2), 극성 합성, 도형 비교·XOR 비교 |
| `src/Cam.IO.Gerber` | 거버 RS-274X + X2 읽기(옛 문법 포함), 최소 용량 쓰기(필요한 소수 자리만, 모달 좌표, 원호 그대로) |
| `src/Cam.Cli` | 명령줄 도구 `cam` |
| `tests/Cam.Tests` | 단위·기하(답을 아는 면적)·왕복 시험 |
| `samples` | 시험용 거버(기능별) |

### 품질 기준

읽기 → 쓰기 → 다시 읽기 했을 때 **도형 단위로 똑같고 모양 XOR이 0**이어야 합니다. 쓰기가 정확히 표현하지 못하는 좌표(1nm보다 고운 값)는 반올림하고 보고서에 알립니다.

## 빌드·시험

```bash
dotnet build -c Release
dotnet test
```

## 명령줄 도구

```bash
cam info samples/basic_mm.gbr
cam roundtrip samples/basic_mm.gbr out.gbr            # 읽기·쓰기·다시 읽기·도형 비교·XOR
cam roundtrip in.gbr out.gbr --compact                 # 용량 최소(필요한 소수 자리만)
cam roundtrip in.gbr out.gbr --unit in --no-xor        # inch로 쓰기, 대용량은 XOR 생략
cam svg samples/macros_inch.gbr out.svg                # 최종 모양을 SVG로
cam gen-big big.gbr --count 1000000                    # 대용량 시험 파일
```

(`cam` = `dotnet src/Cam.Cli/bin/Release/net10.0/cam.dll`)

## 측정 (2코어 시험 환경, 2026-12-11)

| 작업 | 도형 100만 개 (42.7MB) |
| --- | --- |
| 읽기 | 0.6초 |
| 쓰기 | 0.45초 |
| 도형 비교 | 0.1초 |
| 모양 XOR(도형 10만 개) | 17초 — 한 코어. 구역 분할 병렬은 다음 단계 |

## 다음 단계

1. 공간 색인(R-tree) + 구역(타일) 분할 + 병렬 XOR·계산
2. 작업 단위 형식 + 레시피 실행기(작업 그래프)
3. 기능: 용량 줄이기(짧은 라인 복원·원호 다시 맞추기) → 레이어 자동 분리 → GND → 커버레이 …
4. 화면(WebGPU), CAM350 15 연결
