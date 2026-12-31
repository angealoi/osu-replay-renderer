# osu-replay-renderer

osu!lazer 리플레이를 영상으로 만들어 주는 윈도우 프로그램입니다.

osu!lazer의 게임 코드를 그대로 불러 쓰기 때문에, lazer 전용 모드와 판정까지 게임에서 보던 그대로 나옵니다. osu!stable에서 플레이한 리플레이는 stable의 점수와 순위표로 보여 줍니다.

**[프로그램 내려받기](https://github.com/angealoi/osu-replay-renderer/releases/latest)** · [예시 영상 받기 (mp4, 소리 포함, 35초)](https://github.com/angealoi/osu-replay-renderer/raw/lazer-upgrade/docs/sample.mp4)

![인트로 카드, 플레이, 결과 카드가 차례로 나오는 예시](demo.webp)

<sub>모션 블러 8배로 렌더링한 예시입니다. 곡: USAO - Knight Rider, 비트맵: Visionary (archie's Another). 곡, 비트맵, 배경 이미지의 권리는 각 제작자에게 있습니다.</sub>

- [화면](#화면)
- [사용법](#사용법)
- [기능](#기능)
- [자주 걸리는 점](#자주-걸리는-점)
- [직접 빌드하기](#직접-빌드하기)
- [출처와 라이선스](#출처와-라이선스)

## 화면

### 만들어지는 영상

| 인트로 카드 | 결과 카드 |
|---|---|
| ![인트로 카드](intro.jpg) | ![결과 카드](result.jpg) |

![플레이 중 화면](play.jpg)

맵의 배경 이미지는 인트로와 결과에서 흐리게 깔리고 카드 위쪽에도 들어갑니다. 플레이 중에는 어둡게 깔리며, 어둡기는 설정에서 바꿉니다.

온라인 순위표와 프로필 사진은 osu! API 정보를 넣었을 때 나옵니다. 위 예시는 넣지 않고 만든 것입니다.

### 프로그램

리플레이를 고르고 **렌더링 시작**을 누르면 됩니다.

![리플레이 탭](window-replays.png)

해상도, 인코더, HUD, 소리 등을 정합니다.

![설정 탭](window-settings.png)

HUD 조각과 플레이필드를 끌어서 옮기고 크기를 바꿉니다.

![HUD 배치 편집 창](hud-editor.jpg)

배치는 모드마다 따로 둡니다. 아래는 mania의 배치 편집 창입니다.

![mania 모드의 HUD 배치 편집 창](hud-editor-mania.jpg)

## 사용법

### 준비물

| 필요한 것 | 설명 |
|---|---|
| Windows 10 이상 (64비트) | |
| osu!lazer | 렌더링할 리플레이가 lazer 안에 저장되어 있어야 합니다. 폴더는 자동으로 찾습니다. |
| [FFmpeg](https://ffmpeg.org/) | 내려받는 zip에 들어 있습니다. 직접 빌드했다면 `ffmpeg.exe`를 프로그램 옆에 두거나 PATH에 등록합니다. |
| osu! API 정보 (선택) | 온라인 순위표와 프로필 사진에 씁니다. 없어도 렌더링은 됩니다. |

### 순서

1. [Releases](https://github.com/angealoi/osu-replay-renderer/releases/latest)에서 `osu-replay-renderer-with-ffmpeg.zip`을 받아 압축을 풀고, 안에 있는 `osu-replay-renderer.exe`를 실행합니다. 설치는 필요 없습니다.
2. **리플레이** 탭에서 리플레이를 고릅니다. lazer에 없는 리플레이는 **리플레이 파일(.osr) 직접 열기**로 엽니다. osu!stable에서 저장한 리플레이도 이렇게 엽니다. 그 리플레이의 맵은 lazer에 들어 있어야 합니다.
3. **설정** 탭에서 해상도, 인코더, 화질, HUD 등을 정합니다.
4. 렌더링을 시작합니다. 영상은 exe 옆의 `videos` 폴더에 생깁니다.

서명이 없는 exe라서 처음 실행할 때 윈도우가 "PC 보호" 창을 띄울 수 있습니다. **추가 정보 → 실행**을 누르면 열립니다.

설정은 exe 옆의 `data` 폴더에 저장됩니다. 프로그램을 지울 때는 exe와 이 두 폴더를 지웁니다. 실행할 때 풀린 임시 파일도 지우려면 `%TEMP%\.net\osu-replay-renderer` 폴더까지 지우면 됩니다.

### osu! API 정보 넣기 (선택)

1. osu! 웹사이트의 [계정 설정](https://osu.ppy.sh/home/account/edit) 맨 아래 **OAuth**에서 새 애플리케이션을 만듭니다.
2. 나온 **Client ID**와 **Client Secret**을 설정 탭에 넣습니다.

![설정 탭의 osu! API 칸](settings-api.png)

로그인하지 않았거나 오프라인 클라이언트에서 한 플레이의 리플레이에는 계정 정보가 없고 이름만 있습니다. 이름은 누구나 정할 수 있으므로 이런 플레이에는 프로필 사진을 붙이지 않습니다. 설정 탭의 **계정 정보가 없는 리플레이의 프로필**에 osu! 계정 이름이나 번호를 적어 두면 그 계정의 사진과 국기를 씁니다.

## 기능

| 기능 | 설명 |
|---|---|
| 인트로 카드 | 곡, 난이도, 난이도 수치, 랭크 상태를 영상 처음에 보여 줍니다. |
| 결과 카드 | 랭크, 점수, 정확도, PP, 온라인 순위표를 영상 끝에 보여 줍니다. |
| 게임 중 HUD | 난이도 그래프(aim / speed / reading), 실시간 순위표, 키 입력 기록과 BPM, 히트 에러 바, UR, PP, 점수, 진행 막대. 키 입력 기록은 화면 오른쪽에 두는 모양과 왼쪽에 두는 모양 중에서 모드마다 따로 고릅니다. |
| HUD 배치 편집 | HUD 조각을 원하는 위치로 옮기고 크기를 바꿀 수 있습니다. osu!, taiko, catch, mania 모드마다 배치를 따로 둡니다. |
| stable 리플레이 | osu!stable에서 플레이한 리플레이는 점수가 stable 방식으로 올라가고, 순위표도 stable 기록으로 나옵니다. 스피너 보너스는 stable처럼 1000씩 오르고, Classic 모드 아이콘은 표시하지 않습니다. 스탠다드 모드에만 적용되며 설정에서 끌 수 있습니다. |
| 모션 블러 | 영상 한 프레임마다 여러 프레임을 그려서 섞습니다 (최대 32배). |
| 빠른 렌더링 | 영상을 여러 구간으로 나눠 동시에 렌더링합니다. |
| 인코더 | NVIDIA(H.264, HEVC, AV1), Intel과 AMD(H.264), CPU(libx264, libx265). |

**lazer 데이터는 건드리지 않습니다.** 비트맵과 스킨은 lazer 폴더에서 읽기만 하고, 데이터베이스는 사본을 떠서 씁니다.

## 자주 걸리는 점

- **프로필 사진이 안 나올 때**: 로그인하지 않고 한 플레이나 오프라인 클라이언트의 리플레이에는 계정 정보가 없습니다. 설정 탭의 **계정 정보가 없는 리플레이의 프로필**에 osu! 계정을 적어 두면 그 계정의 사진이 나옵니다.
- **stable 리플레이의 점수가 끝에서 조금 바뀔 때**: stable 점수는 재생하면서 다시 계산합니다. 플레이 도중의 점수가 실제와 조금 다를 수 있고, 마지막 판정 뒤에 리플레이에 기록된 점수로 맞춰집니다.
- **HUD가 플레이 영역을 가릴 때**: taiko, catch, mania는 플레이 영역의 모양이 달라서 osu!에 맞춘 배치가 겹칠 수 있습니다. 설정 탭에서 모드를 고르고 **배치 편집...** 으로 그 모드의 배치를 따로 정합니다.
- **키 입력 기록을 화면 왼쪽에 두고 싶을 때**: 설정 탭의 **추가 HUD 조각의 위치**에서 모드를 고른 다음, **키 입력 기록** 아래 목록에서 **왼쪽용**을 고릅니다. 타일이 화면 안쪽으로 흐르는 모양으로 바뀌고, 이 선택은 모드마다 따로 저장됩니다.
- **업로드가 안 될 때**: 트위터 같은 곳은 AV1을 받지 않습니다. 올릴 영상은 H.264로 만드세요.
- **파일을 작게 만들고 싶을 때**: AV1이나 HEVC에 낮은 화질 설정을 고릅니다. 보관용에 맞습니다.
- **여러 구간 동시 렌더링이 꺼지는 경우**: 30초보다 짧은 영상, 그리고 속도가 점점 바뀌는 모드(Wind Up, Wind Down, Adaptive Speed)에서는 한 구간으로 렌더링합니다.

## 직접 빌드하기

[.NET 10 SDK](https://dotnet.microsoft.com/download)가 필요합니다.

```powershell
dotnet publish osu-replay-renderer-gui -c Release -o osu-replay-renderer-gui\bin\dist
```

`osu-replay-renderer-gui\bin\dist\osu-replay-renderer.exe`가 만들어집니다.

| 폴더 | 역할 |
|---|---|
| `osu-replay-viewer` | 리플레이를 재생하고 영상으로 뽑는 엔진. 명령줄로도 쓸 수 있습니다. |
| `osu-replay-renderer-gui` | 설정 창. 엔진을 뒤에서 실행하고 진행률을 보여 줍니다. |

배포본은 exe 하나입니다. 인자 없이 실행하면 설정 창으로, 렌더링 인자를 주면 엔진으로 동작합니다.

## 출처와 라이선스

### 이 프로젝트의 라이선스

**[GNU GPL-3.0](../LICENSE)** 입니다. 고쳐서 배포할 때는 소스를 같은 라이선스로 공개해야 합니다. 저작권 표시는 [docs/LICENSE.md](LICENSE.md)에 있습니다.

이 프로젝트는 [nahkd123/osu-replay-viewer](https://github.com/nahkd123/osu-replay-viewer)(MIT, Copyright (c) 2021 nahkd)를 최신 osu!lazer에 맞게 옮기고 기능을 더한 것입니다. 저장소 기록이 원작에서 그대로 이어져 있고, 원작의 라이선스와 저작권 표시는 [같은 파일](LICENSE.md#osu-replay-viewer)에 남겨 두었습니다.

### 쓰는 방식에 따른 구분

출처는 쓰는 방식에 따라 네 가지로 나뉩니다.

| 구분 | 뜻 |
|---|---|
| [라이브러리](#라이브러리) | 프로그램 안에 포함되어 함께 배포됩니다. |
| [따로 실행하는 프로그램](#따로-실행하는-프로그램) | 포함되지 않습니다. 사용자가 따로 설치합니다. |
| [참고한 것](#참고한-것) | 코드, 글꼴, 그림을 가져오지 않았습니다. 동작 방식과 수치만 보고 새로 만들었습니다. |
| [온라인 서비스](#온라인-서비스) | 실행 중에 접속해서 정보를 받아 옵니다. |

### 라이브러리

빌드할 때 NuGet에서 받아 옵니다. 이 저장소에 소스가 들어 있지는 않습니다.

| 프로젝트 | 쓰임 | 라이선스 |
|---|---|---|
| [ppy/osu](https://github.com/ppy/osu) | 게임 재생, 판정, 난이도와 PP 계산, 화면 요소. `ppy.osu.Game`과 네 가지 룰셋 패키지. | MIT |
| [ppy/osu-framework](https://github.com/ppy/osu-framework) | 그래픽, 소리, 입력의 바탕 | MIT |
| [ppy/osu-resources](https://github.com/ppy/osu-resources) | 게임의 글꼴, 효과음, 그림. 인트로 카드와 결과 카드의 효과음도 여기 것입니다. | CC BY-NC 4.0 |
| [realm/realm-dotnet](https://github.com/realm/realm-dotnet) | lazer 데이터베이스 읽기 | Apache-2.0 |
| [ManagedBass](https://github.com/ManagedBass/ManagedBass) | 소리 라이브러리 BASS를 .NET에서 쓰게 해 주는 연결부 | MIT |
| [BASS](https://www.un4seen.com/) | 소리 재생과 디코딩 | 독점 라이선스 |
| [SoundTouch.Net](https://github.com/owoudenberg/soundtouch.net) | 속도 변경 모드의 소리 처리 | LGPL-2.1 |
| [FFmpeg](https://ffmpeg.org/) 라이브러리 | osu!framework가 배경 영상을 재생할 때 쓰는 `avcodec` 등. 아래의 `ffmpeg.exe`와는 별개입니다. | LGPL-2.1 이상 |

- **CC BY-NC 4.0**과 **BASS**는 비상업적 이용만 무료로 허용합니다. 이 프로그램으로 수익을 내려면 각각의 조건을 따로 확인해야 합니다.
- `osu.Game`이 함께 끌어오는 그 밖의 라이브러리들은 각자의 라이선스를 따릅니다. 전체 목록은 릴리즈 zip 안의 `licenses` 폴더에 있습니다.

### 따로 실행하는 프로그램

| 프로젝트 | 쓰임 | 라이선스 |
|---|---|---|
| [FFmpeg](https://ffmpeg.org/) (`ffmpeg.exe`) | 영상 인코딩, 곡 디코딩, 구간 이어 붙이기 | LGPL-2.1 이상. 빌드에 따라 GPL. 릴리즈 zip에 든 것은 [gyan.dev](https://www.gyan.dev/ffmpeg/builds/) 빌드로 GPL-3.0 |

### 참고한 것

아래 프로젝트들에서는 **코드, 글꼴, 그림을 가져오지 않았습니다.** 어떻게 동작하는지와 크기·비율 같은 수치를 보고 C#으로 새로 만들었습니다.

**렌더링**

| 프로젝트 | 참고한 것 | 라이선스 |
|---|---|---|
| [Wieku/danser-go](https://github.com/Wieku/danser-go) | 모션 블러에서 프레임을 가우시안 가중치로 섞는 방법과 그 폭, 그래픽 카드에서 YUV로 바꾸는 구조, 런처 형태의 GUI, stable 리플레이의 스피너 점수를 리플레이 프레임에서 계산하는 방식(원판의 가속, 분당 477회전 제한, 반 바퀴 단위 점수) | GPL-3.0 |

**HUD**

| 프로젝트 | 참고한 것 | 라이선스 |
|---|---|---|
| [ParaliyzedEvo/EvosOverlay](https://github.com/ParaliyzedEvo/EvosOverlay) | 난이도 그래프와 판정 표시의 구성, 그래프를 구간별 최댓값으로 그리는 방식, 순위표 구성 | GPL-3.0 |
| [tosuapp/tosu](https://github.com/tosuapp/tosu) | 오버레이 조각의 위치를 지정하는 방식 | LGPL-3.0 |
| [KeyOverlay by HosizoraN](https://github.com/tosuapp/counters/tree/master/counters/KeyOverlay%20by%20HosizoraN) | 키 입력 기록의 배치와 크기 | 라이선스 표시 없음 |
| [BTMC Key Overlay by L1te](https://github.com/tosuapp/counters/tree/master/counters/BTMC%20Key%20Overlay%20by%20L1te) | 키별 BPM을 계산하는 방식 | MIT |
| [HitErrorMeter by KapiWilq](https://github.com/tosuapp/counters/tree/master/counters/HitErrorMeter%20by%20KapiWilq) | 히트 에러 바의 배치, 판정 구간별 길이와 색 구분 | 라이선스 표시 없음 |
| [ANON OVERLAY by ANON TOKYO](https://github.com/tosuapp/counters/tree/master/counters/ANON%20OVERLAY%20by%20ANON%20TOKYO) | 콤보·UR·PP의 배치, 위쪽 가운데의 점수·정확도·진행 막대 배치 | CC BY-ND 4.0 |

네 카운터는 모두 [tosuapp/counters](https://github.com/tosuapp/counters) 저장소에 있습니다. 이 저장소 자체에는 라이선스 표시가 없고, 카운터마다 따로 정해져 있습니다. "라이선스 표시 없음"은 해당 카운터 폴더에 라이선스 파일이 없다는 뜻입니다.

**카드**

| 출처 | 참고한 것 | 라이선스 |
|---|---|---|
| [cpol의 리플레이 영상](https://www.youtube.com/watch?v=hNfyXPRv4iE) | 인트로 카드에 넣을 정보와 랭크 상태 표시, 결과 화면에서 효과음을 쓰는 방식 | 해당 없음 (영상) |

### 온라인 서비스

| 서비스 | 쓰임 |
|---|---|
| [osu! API v2](https://osu.ppy.sh/docs/index.html) | 순위표, 사용자 정보, 비트맵의 랭크 상태. 사용자가 직접 만든 OAuth 애플리케이션으로 접속합니다. |
| `assets.ppy.sh` | 배경이 없는 비트맵의 표지 그림 |
| `a.ppy.sh` | 프로필 사진 |

---

osu!는 ppy Pty Ltd의 상표입니다. 이 프로젝트는 ppy나 osu! 팀과 관계가 없습니다.
