# SysCat

![SysCat Smooth (왼쪽 · left) and Pixel (오른쪽 · right), walking](docs/assets/walk.gif)

**한국어** · 노트북의 시스템 상태를 작은 고양이의 자세와 색으로 보여주는 Windows용 데스크톱 펫입니다. CPU를 많이 쓰면 걷거나 뛰고, 배터리가 부족하면 웅크리고, 자리를 비우면 잠듭니다. 마우스를 올리면 고개를 갸웃하고, 여러 상태가 겹칠 때 무엇을 먼저 보일지 순서를 정할 수 있습니다. 인터넷, AI, 관리자 권한, 별도 런타임 없이 exe 하나로 동작합니다. 그래픽은 두 가지이며 동작은 같습니다.

**English** · A Windows desktop pet that shows your laptop's system status through a small cat's pose and color. It walks or runs when the CPU is busy, curls up when the battery is low, and sleeps when you step away. It tilts its head when you hover over it, and you can choose which state shows first when several overlap. One exe, no internet, no AI, no admin rights, no extra runtime. Two graphic styles with identical behavior.

| | |
|---|---|
| `SysCat.smooth.exe` | 부드러운 실루엣 · Smooth vector silhouette |
| `SysCat.pixel.exe` | 32×32 도트 그래픽 · 32×32 pixel art |

```powershell
git clone https://github.com/sage-502/SysCat.git
cd SysCat
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

빌드하면 `dist` 폴더에 두 exe가 생깁니다. 둘 중 하나만 써도, 함께 실행해도 됩니다.
The build puts both exes in `dist`. Use either one, or run both side by side.

## 문서 · Documents

| | |
|---|---|
| 📘 [사용 설명서 (한국어)](docs/MANUAL.ko.md) | 설치, 상태별 반응, 설정, 자동 실행, 삭제, 제약사항 |
| 📗 [User manual (English)](docs/MANUAL.en.md) | Install, reactions, settings, autostart, uninstall, limitations |
| 🛠 [ARCHITECTURE.md](docs/ARCHITECTURE.md) | 내부 구조와 설계 결정 (한국어) · Internals and design decisions (Korean) |
| 📊 [BENCHMARK.md](docs/BENCHMARK.md) | 성능 측정 결과 (한국어) · Performance results (Korean) |

라이선스 · License: [MIT](LICENSE)

---

※ Made by Claude including this doc.
