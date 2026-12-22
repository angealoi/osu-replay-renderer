# osu-replay-renderer

osu!lazer 리플레이를 영상으로 만드는 윈도우용 프로그램입니다. osu!lazer의 게임 코드(`osu.Game`)를 그대로 불러 써서, lazer 전용 모드와 판정까지 게임과 똑같이 그려집니다.

[nahkd123/osu-replay-viewer](https://github.com/nahkd123/osu-replay-viewer)를 최신 osu!lazer에 맞게 옮기고, 그 위에 GUI와 HUD, 빠른 렌더링을 더한 것입니다.

## 기능

- **GUI**: 리플레이를 목록에서 고르고 설정을 바꾼 뒤 버튼 하나로 렌더링합니다. osu!lazer 폴더는 자동으로 찾습니다.
- **exe 하나**: 설정 창과 렌더러가 한 파일입니다. 설정과 결과 영상은 exe 옆의 `data`, `videos` 폴더에 저장됩니다.
- **lazer 데이터를 건드리지 않음**: 비트맵과 스킨은 lazer 폴더에서 읽기만 하고, 데이터베이스는 사본을 떠서 씁니다.
- **인트로 카드와 결과 카드**: 곡 정보, 난이도 수치, 랭크 상태, 결과와 온라인 순위표, PP.
- **게임 중 HUD**: 난이도 그래프(aim / speed / reading), 실시간 순위표, 키 입력 기록과 BPM, 히트 에러 바, UR, PP, 점수와 진행 막대. 위치는 배치 편집기에서 옮길 수 있습니다.
- **모션 블러**: 영상 한 프레임마다 여러 프레임을 그려 섞습니다 (최대 16배).
- **빠른 렌더링**: 프레임을 그래픽 카드에서 섞고 색 변환까지 한 뒤 한 번만 읽어 오며, 영상을 여러 구간으로 나눠 동시에 렌더링합니다.
- **인코더**: H.264, HEVC, AV1 (NVIDIA), H.264 (Intel, AMD), libx264, libx265.

## 필요한 것

- Windows 10 이상 (64비트)
- osu!lazer와 그 안에 저장된 리플레이
- [FFmpeg](https://ffmpeg.org/): exe 옆에 두거나 PATH에 있어야 합니다
- 온라인 순위표와 프로필 사진을 쓰려면 osu! API v2의 OAuth 애플리케이션 (Client ID와 Client Secret). 없어도 렌더링은 됩니다.

## 빌드

[.NET 10 SDK](https://dotnet.microsoft.com/download)가 필요합니다.

```powershell
dotnet publish osu-replay-renderer-gui -c Release -o dist
```

`dist\osu-replay-renderer.exe`가 만들어집니다.

## 구조

| 폴더 | 역할 |
|---|---|
| `osu-replay-viewer` | 리플레이를 재생하고 영상으로 뽑는 엔진. 명령줄로도 쓸 수 있습니다. |
| `osu-replay-renderer-gui` | 설정 창 (WPF). 엔진을 뒤에서 실행하고 진행률을 보여 줍니다. |

배포본에서는 같은 exe가 인자 없이 실행되면 설정 창으로, 렌더링 인자를 받으면 엔진으로 동작합니다.

## 알아 둘 점

- 업로드할 영상은 H.264로 만드세요. AV1은 받지 않는 곳이 많습니다.
- 여러 구간 동시 렌더링은 30초보다 짧은 영상과, 속도가 점점 바뀌는 모드(Wind Up, Wind Down, Adaptive Speed)에서는 쓰이지 않습니다.

## 출처와 라이선스

이 저장소의 코드는 [GNU GPL-3.0](LICENSE)입니다. 고쳐서 배포할 때는 소스를 같은 라이선스로 공개해야 합니다. 저작권 표시는 [NOTICE.md](NOTICE.md)에 있습니다.

원작 osu-replay-viewer는 MIT 라이선스이고, 그 라이선스와 저작권 표시(Copyright (c) 2021 nahkd)는 [LICENSE-osu-replay-viewer.txt](LICENSE-osu-replay-viewer.txt)에 그대로 남겨 두었습니다.

### 기반이 된 코드

| 프로젝트 | 쓰임 | 라이선스 |
|---|---|---|
| [nahkd123/osu-replay-viewer](https://github.com/nahkd123/osu-replay-viewer) | 이 프로젝트의 출발점. 저장소 기록이 그대로 이어져 있습니다. | MIT |

### 라이브러리

빌드할 때 NuGet에서 받아 오며, 이 저장소에 소스가 들어 있지는 않습니다.

| 프로젝트 | 쓰임 | 라이선스 |
|---|---|---|
| [ppy/osu](https://github.com/ppy/osu) (`ppy.osu.Game`과 네 가지 룰셋) | 게임 재생, 판정, 난이도와 PP 계산, 화면 요소 | MIT |
| [ppy/osu-framework](https://github.com/ppy/osu-framework) | 그래픽, 소리, 입력의 바탕 | MIT |
| [ppy/osu-resources](https://github.com/ppy/osu-resources) | 게임의 글꼴, 효과음, 그림 (결과 카드의 랭크 효과음 포함) | CC BY-NC 4.0 (비상업적 이용만 허용) |
| [realm/realm-dotnet](https://github.com/realm/realm-dotnet) | lazer 데이터베이스 읽기 | Apache-2.0 |
| [ManagedBass](https://github.com/ManagedBass/ManagedBass) | 소리 라이브러리 BASS의 .NET 연결부 | MIT |
| [BASS](https://www.un4seen.com/) | 소리 재생과 디코딩 | 독점 라이선스. 비상업적 이용은 무료 |
| [SoundTouch.Net](https://github.com/owoudenberg/soundtouch.net) | 속도 변경 모드의 소리 처리 | LGPL-2.1 |

그 밖에 `osu.Game`이 끌어오는 라이브러리들은 각자의 라이선스를 따릅니다.

### 따로 실행하는 프로그램

| 프로젝트 | 쓰임 | 라이선스 |
|---|---|---|
| [FFmpeg](https://ffmpeg.org/) | 영상 인코딩, 곡 디코딩, 구간 이어 붙이기. 별도 프로그램으로 실행하며 이 저장소에 들어 있지 않습니다. | LGPL-2.1 이상. 빌드에 따라 GPL |

### 동작과 모양을 참고한 것

아래 프로젝트들에서는 **코드, 글꼴, 그림을 가져오지 않았습니다.** 어떻게 동작하는지와 크기·비율 같은 수치를 보고 C#으로 새로 만들었습니다.

| 프로젝트 | 참고한 것 | 라이선스 |
|---|---|---|
| [Wieku/danser-go](https://github.com/Wieku/danser-go) | 모션 블러의 가중치 방식(프레임을 가우시안으로 섞는 방법과 그 폭), 그래픽 카드에서 YUV로 바꾸는 구조, 런처 형태의 GUI | GPL-3.0 |
| [ParaliyzedEvo/EvosOverlay](https://github.com/ParaliyzedEvo/EvosOverlay) | 왼쪽 아래 난이도 그래프와 판정 표시의 구성, 그래프를 구간별 최댓값으로 그리는 방식, 순위표 구성 | GPL-3.0 |
| [tosuapp/tosu](https://github.com/tosuapp/tosu) | 오버레이 조각의 위치를 지정하는 방식 (배치 편집기) | LGPL-3.0 |
| [tosuapp/counters](https://github.com/tosuapp/counters) 의 KeyOverlay by HosizoraN | 키 입력 기록의 배치와 크기 | 라이선스 표시 없음 |
| tosuapp/counters 의 BTMC Key Overlay by L1te | 키별 BPM 계산 방식 | MIT |
| tosuapp/counters 의 HitErrorMeter by KapiWilq | 히트 에러 바의 배치, 판정 구간별 길이와 색 구분 | 라이선스 표시 없음 |
| tosuapp/counters 의 ANON OVERLAY by ANON TOKYO | 콤보·UR·PP의 배치, 위쪽 가운데의 점수·정확도·진행 막대 배치 | CC BY-ND 4.0 |
| [cpol의 리플레이 영상](https://www.youtube.com/watch?v=hNfyXPRv4iE) | 인트로 카드에 넣을 정보와 랭크 상태 표시, 결과 화면에서 효과음을 쓰는 방식 | 해당 없음 (영상) |

### 온라인 서비스

| 서비스 | 쓰임 |
|---|---|
| [osu! API v2](https://osu.ppy.sh/docs/index.html) | 순위표, 사용자 정보, 비트맵의 랭크 상태. 사용자가 직접 만든 OAuth 애플리케이션으로 접속합니다 (Client Credentials). |
| `assets.ppy.sh`, `a.ppy.sh` | 배경이 없는 비트맵의 표지 그림, 프로필 사진 |

osu!는 ppy Pty Ltd의 상표입니다. 이 프로젝트는 ppy나 osu! 팀과 관계가 없습니다.
