# Asan PC NetConfig

Windows 10 / 11 · .NET Framework 4.8 환경에서 고정 IPv4(`/24`), DNS, 컴퓨터 이름, 작업그룹, NetClient6 설정을 백업·복원합니다. v1.0.0은 C# WinForms로 구현한 단일 `WinExe`입니다.

[![Latest Release](https://img.shields.io/github/v/release/nikin78/asan_pc_netconfig)](https://github.com/nikin78/asan_pc_netconfig/releases/latest)
[![Windows 10 / 11 · .NET Framework 4.8](https://img.shields.io/badge/Windows%2010%2F11-.NET%20Framework%204.8-006769)](https://github.com/nikin78/asan_pc_netconfig)
[![MIT License](https://img.shields.io/badge/license-MIT-blue)](LICENSE)

[변경 기록](CHANGELOG.md)

## 빠른 시작

1. [Releases](https://github.com/nikin78/asan_pc_netconfig/releases/latest)에서 `Asan_PC_NetConfig_v{VERSION}.exe` 단일 실행 파일을 다운로드합니다.
2. 파일을 더블클릭하고 UAC 관리자 권한 요청을 승인합니다. 콘솔 창 없이 WinForms가 열립니다.
3. 기존 PC에서는 `1. 백업`에서 저장 위치 토글칩(`바탕화면` · `C:\` · `D:\` · `직접 선택...`)을 눌러 백업하고, 새 PC에서는 `2. 복원`에서 복원·개통 점검 후 `넷클라 설치 · 자동입력`을 실행합니다.

![Asan PC NetConfig 2페이지 GUI 및 NetClient6 도킹 사이드 창 예시](docs/images/gui_overview.svg)

```mermaid
flowchart LR
    A["1. 백업 · JSON 로컬 저장"] --> B["2. 복원 · DB 매칭 및 Wi-Fi 사전 설정"]
    B --> C["IPv4 4중 적용 · 병렬 개통 Ping"]
    C -->|응답 실패| D["지원 내선 보고 카드 복사"]
    C -->|개통 통과| E["넷클라 설치 · 자동입력 및 도킹 도우미"]
    D --> C
```

## 주요 기능

| 영역 | 동작 요약 |
| --- | --- |
| 2페이지 비동기 GUI | `1. 백업` / `2. 복원` 전환, 물리 유선·무선 어댑터 분리 표시, `async/await` 무프리징 조회 |
| 로컬 퀵 저장 | 드롭다운 없이 원클릭 토글칩으로 `@네트워크백업_{관리번호}_{IP}_{YYYYMMDD_HHMM}.json` 저장 (구 `AsanNetBackup_*.json` 호환) |
| IPv4 · 이름 복원 | `netsh` → WMI → 레지스트리 → 유선 어댑터 리셋 4중 적용, WMI 손상 시 자동 폴백, 재부팅 전 확인 |
| Wi-Fi 사전 설정 | IP 복원 전에도 `WiFi(ASAN)_자동설정.exe` 실행(`WorkingDirectory` 고정) 및 `Wi-Fi-ASAN.xml` 폴백 지원 |
| NetClient6 연동 | 개통 Ping 통과 시 활성화, Win32 `Edit` 3중 가드(`WM_SETTEXT` + Read-Back) 검증 입력, 저장 버튼 자동 클릭 금지 |
| 도킹 사이드 창 | 메인 창 우/좌측 자동 도킹(`348px`), `ManualRequired` 최상단 강조, 1클릭 복사 및 재시도 |
| 무인 오류 로깅 | 처리되지 않은 예외·비동기 오류를 `%LOCALAPPDATA%\AsanPcNetConfig\Logs`에 마스킹 저장 후 하단 상태바 링크 표시 |

## 외부 CSV 및 현장 설정 오버라이드

| 항목 | 적용 우선순위 및 키 |
| --- | --- |
| 자산 DB CSV | `실행 폴더\Asan_AssetDB.csv` → `%LOCALAPPDATA%\AsanPcNetConfig\Asan_AssetDB.csv` → `바탕화면·C:\·D:\` → `.exe` 내장 GZip 리소스 ([샘플 CSV](data/Asan_AssetDB.sample.csv)) |
| 현장 설정 우선순위 | `Process` → `User` → `Machine` 환경 변수 → 실행 폴더 `site.local.json` → 빌드 내장값 ([설정 예시](config/site.sample.json)) |
| 현장 설정 키 | `ASAN_DNS_PRIMARY`, `ASAN_DNS_SECONDARY`, `ASAN_WIFI_SSID`, `ASAN_BACKUP_SERVER`, `ASAN_SUPPORT_EXTENSION` |

## 무결성 검증 및 빌드·테스트

다운로드한 실행 파일의 SHA-256 해시는 릴리즈의 `SHA256SUMS.txt`와 대조해 검증합니다.

```powershell
Get-FileHash .\Asan_PC_NetConfig_v{VERSION}.exe -Algorithm SHA256
```

Windows 기본 `MSBuild.exe`로 단일 `WinExe`를 빌드합니다. 현장 배포용 `-EmbedDb` 빌드는 로컬 `data/Asan_AssetDB.csv`와 `config/site.local.json`을 내장합니다. 기본 출력은 `dist/Asan_PC_NetConfig_v{VERSION}.exe`와 `dist/SHA256SUMS.txt`입니다.

```powershell
.\scripts\build.ps1
.\scripts\build.ps1 -EmbedDb
.\tests\run_tests.ps1
```

`-EmbedDb`로 빌드한 완제품은 `.\tests\run_tests.ps1 -EmbeddedExecutable .\dist\Asan_PC_NetConfig_v1.0.0.exe`로 리소스와 한글·읽기 전용 경로의 GUI 기동을 검사할 수 있습니다.

## 주의사항 및 라이선스

이 소프트웨어는 보증 없이 현 상태(AS IS)로 제공됩니다. 승인된 PC에서만 실행하고 복원 전 백업 파일과 대상 어댑터를 확인하세요.

버그 제보는 민감 정보를 제거한 재현 절차와 함께 [GitHub Issues](https://github.com/nikin78/asan_pc_netconfig/issues)에 등록해 주세요. [MIT License](LICENSE)
