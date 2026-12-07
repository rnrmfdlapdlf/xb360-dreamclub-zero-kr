# 드림클럽 제로 한글 패치

드림클럽 제로 일본판 정품 게임(ISO / XEX / GOD)과 DLC의 텍스트에 한국어 번역을 적용하는 Windows용 패치 프로그램입니다.

## 샘플 이미지
<p align="center">
  <img src="samples/sample1.jpg" width="49%">
  <img src="samples/sample2.jpg" width="49%"><br>
  <img src="samples/sample3.jpg" width="49%">
  <img src="samples/sample4.jpg" width="49%">
</p>

## 요구 사항

* Windows 10 이상
* 사용자가 직접 준비한 정품 게임(ISO 파일 / XEX 폴더 / GOD 폴더) 또는 지원 원본 DLC

## 사용법

1. `DreamClubZeroKoreanPatcher.exe`를 실행합니다.
2. 원본 게임을 `원본 파일` 영역에 끌어 놓거나, 영역을 눌러 파일을 선택합니다.
   * ISO: `.iso` 파일
   * XEX: `default.xex`가 들어 있는 폴더 또는 `default.xex` 파일
   * GOD: GOD 폴더 또는 GOD 헤더 파일
3. `패치 옵션`에서 치트와 출력 형식(ISO / GOD / XEX, 여러 개 선택 가능)을 고른 뒤 `한글 패치`를 누릅니다.
4. 원본과 같은 폴더에 결과물이 생성됩니다. 같은 이름이 있으면 `_1`, `_2`…를 붙입니다.
   * ISO: `원본이름_repacked.iso`
   * GOD: `원본이름_GOD` 폴더
   * XEX: `원본이름_XEX` 폴더

원본은 변경하지 않습니다. 작업 중 오류가 나면 이번에 만든 임시 폴더와 덜 만들어진 결과물을 지웁니다.

### DLC 텍스트 패치

1. 원본 DLC 패키지가 들어 있는 폴더를 `원본 파일` 영역에 끌어 놓습니다. 하위 폴더도 검색합니다.
2. `한글 패치`를 누르면 원본 폴더 옆에 `폴더명_repacked` 폴더를 생성합니다. 그 안에는 원래 DLC 파일명과 하위 폴더 구조를 유지합니다. 예: `DLC/00000002/ABC` → `DLC_repacked/00000002/ABC`.
3. 원본 폴더는 변경하지 않습니다. DLC 이외 파일은 결과에 복사하지 않으며,결과 폴더가 이미 있으면 덮어쓰지 않습니다. 일부 DLC가 실패하면 성공한 결과는 남기고 실패 항목을 표시합니다.
4. DLC만 처리할 때는 원본 게임이 필요하지 않습니다. 원본 게임과 DLC 폴더를 함께 넣으면 게임을 먼저 패치하고 이어서 DLC를 패치합니다.

## 다운로드

**[릴리즈 페이지](../../releases)** 에서 다운로드하세요.

본 패치를 다운로드하거나 사용하는 경우 아래의 면책조항 및 이용안내를 확인하고 이에 동의한 것으로 간주합니다.

## 면책조항

본 프로젝트는 비영리 목적의 팬 번역 프로젝트이며, 원작의 저작권은 해당 권리자에게 있습니다.

본 프로젝트는 게임 데이터, 실행 파일 또는 기타 저작권이 있는 원본 데이터를 포함하거나 배포하지 않습니다.

패치를 사용하려면 사용자가 합법적으로 취득한 원본 게임이 필요합니다.

프로젝트 운영자는 본 패치의 사용으로 인해 발생하는 어떠한 손해나 문제에 대해서도 책임을 지지 않습니다.

권리자의 요청이 있을 경우 본 프로젝트는 관련 자료의 공개를 중단하거나 삭제하는 등 필요한 조치를 취할 수 있습니다.

## 라이선스

이 프로젝트는 MIT License를 따릅니다. 자세한 내용은 LICENSE 파일을 참고해 주세요.

Copyright (c) 2026 Gideon

### Fonts

이 프로젝트는 경기천년체 폰트를 사용하고 있습니다.

© GYEONGGI PROVINCE. All Rights Reserved.

### Third-Party Software

This product includes software developed by in <in@fishtank.com>.

자세한 내용은 'docs/THIRD_PARTY_NOTICES' 디렉터리를 참고해 주세요.

| 이름 | 용도 | 저작권 / 라이선스 |
|---|---|---|
| extract-xiso | ISO 해제·재생성 | Copyright (c) 2003 in, BSD License |
| iso2god-rs | GOD 변환 | Copyright (c) 2023 Ilia Pozdnyakov, MIT License |
| XexTool v6.3 | XEX 처리 | xorloser |