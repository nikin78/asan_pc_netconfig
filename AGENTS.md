# AGENTS.md — Asan_PC_NetConfig

## 1. 언어 및 자율 실행 원칙
- 모든 설명과 보고는 **한국어**로 10줄 이내로 간결하게 작성한다.
- 워크스페이스 내 코드 수정, 빌드, 테스트, 커밋, 푸시는 중간 승인 질문 없이 자율적으로 진행한다. `--force`는 금지한다.
- 변경 폭이 크거나 사전 확인이 필요한 구간은 직전 정상 상태를 `git commit`(원격 설정 시 `git push`, `--force` 금지)으로 백업한 뒤 계속 진행한다.
- **개발 PC 절대 보호:** 실제 IP/DNS/NIC 변경(`netsh`, `Set-NetIP*`, `Disable-NetAdapter`), 컴퓨터명/작업그룹 변경(`Rename-Computer`, `Add-Computer`), 실제 재부팅, 워크스페이스 외부 삭제는 절대 실행하지 않는다.

## 2. 토큰 절약 — 대용량/생성 파일 전체 읽기 금지
- 아래 파일의 본문은 직접 읽지 않는다:
  - `data/Asan_AssetDB.csv` (비추적 실데이터 CSV)
  - `reference/*` (보관 자료)
  - `dist/*` (`dist/*.exe`, `dist/*.bat` 등 빌드 산출물)

## 3. 절대 준수 기술·보안·도메인 제약
- **C# `.NET Framework 4.8` 단일 `WinExe` 아키텍처:**
  - 앱은 Windows 10 / 11용 `.NET Framework 4.8` `AnyCPU`(`Prefer32Bit=false`) 단일 `WinExe`로 빌드하며 외부 런타임 NuGet/DLL 의존성 0개, 패커·난독화 금지, `app.manifest`(`requireAdministrator` + Per-Monitor V2 DPI)를 준수한다.
  - Windows 내장 `MSBuild.exe`/`csc.exe`(C# 5.0)에서도 추가 SDK 없이 즉시 컴파일되도록 C# 5.0 호환 문법을 유지하고 Win32 핸들·GDI·COM 누수를 방지한다.
- **Zero USB Write & 로컬 안전 저장:** USB·공유폴더(원본 실행 경로)에 1바이트도 쓰지 않는다. 실행 중 `.exe` 자체 변조는 금지하며, DB 갱신본과 자동 오류 로그·리포트는 `%LOCALAPPDATA%\AsanPcNetConfig` 등 검증된 고정 로컬 디스크에만 기록하고 내장 DB는 RAM(`MemoryStream` + `GZipStream`)에서만 해제한다.
- **WMI 손상 PC 대응:** 골든 이미지 복제 PC에서 `Win32_ComputerSystem`, `Win32_NetworkAdapter*`, `NetAdapter`, `NetTCPIP` 호출 실패 시 세션 내 서킷 브레이커로 즉시 `.NET NetworkInterface`/레지스트리/`netsh` 폴백으로 동작해야 한다.
- **도메인·자산 DB 고정 규칙:**
  - 네트워크는 `/24`(`255.255.255.0`)를 사용한다. DNS, Wi-Fi SSID, 연결 확인 서버, 지원 내선은 `Process → User → Machine 환경 변수 → 실행 폴더 site.local.json → 빌드 내장 리소스(-EmbedDb/-SiteConfig)` 순으로 로드하며, 5개 값이 모두 비어 있는 비내장 빌드도 예외 없이 기동해야 한다. Git 추적 파일에는 `config/site.sample.json` 더미 값만 유지한다.
  - 자산 DB 로드 우선순위는 `실행 폴더\Asan_AssetDB.csv → %LOCALAPPDATA%\AsanPcNetConfig\Asan_AssetDB.csv → 바탕화면·C:\·D:\의 Asan_AssetDB.csv → .exe 내장 GZip 리소스` 순으로 한다.
  - 기종 분류: 재활용(`S8, S9, D1, H1, H2, H7` + **2024년형 `C24xxxxH3`**) / 폐기(`S5, H4, H5, H6, H8, S4, H0, HS, HD` + **구형 `C13/C14xxxxH3`**).
  - 끝자리 `_` 자동 제거, `DB_IP` 중복(다건 매칭) 시 첫 1건 맹목 덮어쓰기 금지(후보 목록 반환 및 사용자 선택 안내).
  - 백업 JSON 기본 파일명은 `@네트워크백업_{관리번호}_{IP}_{YYYYMMDD_HHMM}.json`을 사용하고, 복원 시 기존 `AsanNetBackup_*.json`과 신규 `@네트워크백업_*.json`을 모두 호환 로드한다.
  - `WiFi(ASAN)_자동설정.exe`는 지정된 드라이버 하위 폴더의 제한된 깊이만 탐색하고 실행 시 반드시 `WorkingDirectory`를 해당 `.exe` 폴더로 고정한다(실패/미존재 시 `Wi-Fi-ASAN.xml` `netsh wlan add profile` 폴백).
- **NetClient6 규칙:** UIA 금지(실기 0건), `n6cfg.db` 변조·직접 주입 금지, **저장/등록 버튼 자동 클릭 절대 금지**. `n6clientui.exe` 미실행 시 0ms 즉시 반환하며, 실행 중일 때만 Win32 `Edit` 컨트롤(`EnumChildWindows` + `GetClassName == "Edit"` + `GetDlgCtrlID`)로 `1070`(관리번호), `1085`(사용부서), `1087`(설치장소), `1089`(세부위치), `1050`(사번), `1051`(사용자명), `1053`(부서명), `1055/1057/1059/1061/1063`을 읽고, 자동입력은 `ClassName == "Edit"`, `IsWindowEnabled`, `(GWL_STYLE & ES_READONLY) == 0` 3중 가드 통과 후 `WM_SETTEXT` + `WM_COMMAND(EN_UPDATE/EN_CHANGE)` + `WM_GETTEXT` Read-Back 검증으로 수행한다.

## 배포 및 민감정보 감사 정책
1. **감사 대상(필수):** `HEAD` 기준 현재 추적 파일, 이번 릴리즈의 신규 변경분(`git diff`), 신규 `README.md`/`docs/`/`tests/`, 신규 릴리즈 노트 및 비내장 공개 산출물.
2. **감사 대상의 절대 차단 항목:** 실제 직원 실명, 실제 개인/업무 민감 데이터, 외부 API 키/토큰.
3. **레거시 이력 예외(배포 보류 금지):** `v1.0.0` 이전 과거 `main` 커밋 이력 및 `v0.*`/`v6.*` 태그에 잔존한 사내 사설 IP와 현장 설정값은 저장소 소유자가 명시적으로 허용한 레거시 이력임. 따라서 **`HEAD` 추적 파일과 신규 변경분·신규 릴리즈 노트에 문제가 없다면, 과거 커밋/태그 이력만을 이유로 `git push`나 `gh release`를 보류하지 않는다.**
4. **신규 코드 작성 원칙 유지:** 새 소스·테스트·문서·릴리즈 노트에는 실제 사내 IP·계정 평문을 직접 쓰지 않고 `config/site.local.json`(비추적) 또는 더미 값(`192.0.2.x`)만 사용하며, 감사 중 만든 임시 스크립트는 즉시 삭제한다.
5. **배포 산출물:** Windows 10 / 11용 `.NET Framework 4.8` `AnyCPU` 단일 `WinExe`의 파일명은 `dist/Asan_PC_NetConfig_v{VERSION}.exe`다. 비내장 공개 배포에는 민감정보 감사 기준을 통과한 산출물 및 해당 `SHA256SUMS.txt`를 사용한다.
6. **릴리즈 산출물 배포 허용:** 저장소 소유자는 실제 자산 DB와 현장 설정 리소스를 내장한 완제품의 GitHub Release 업로드를 승인했다. 저장소 가시성(`Public`/`Private`)과 무관하게 `scripts/build.ps1 -EmbedDb`로 생성한 `dist/Asan_PC_NetConfig_v{VERSION}.exe`와 `dist/SHA256SUMS.txt`를 별도 보류 없이 GitHub Release(`--latest`)에 업로드한다. `.gitignore` 대상인 `data/Asan_AssetDB.csv`, `config/site.local.json`, `dist/`는 Git 커밋에 스테이징하지 않는다.

## 4. 완료 검증 기준
- `VERSION`을 배포 파일명의 기준으로 삼고 `AssemblyInfo.cs`와 `AsanPcNetConfig.csproj`의 버전을 동기화한다. 저장소 링크는 `nikin78/asan_pc_netconfig`를 사용한다.
- `scripts/build.ps1` 기본·`-EmbedDb` 빌드에서 컴파일 경고와 외부 런타임 DLL이 0개인지 확인한다. `tests/run_tests.ps1`로 테스트 전수 통과, PE GUI 서브시스템, 내장 리소스, 한글 읽기 전용 경로의 첫 화면 표시와 실행 폴더 무기록을 검증한다.
