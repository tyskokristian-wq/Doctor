# BUILD

## Требования

- Windows 10/11 x64, .NET 8 SDK (или новее, см. `global.json` — rollForward latestMajor).
- Для установщика: Inno Setup 6.x.

## Команды

```powershell
.\scripts\setup.ps1     # проверка SDK + restore
.\scripts\build.ps1     # сборка решения (Release)
.\scripts\test.ps1      # безопасные тесты
.\scripts\publish.ps1   # self-contained win-x64 + portable ZIP
```

BAT-обёртки для двойного нажатия: `build.bat`, `run.bat`, `publish.bat`.

## Артефакты

- `artifacts\publish\win-x64\app\PCDoctorPro.exe` — приложение.
- `artifacts\publish\win-x64\app\PCDoctorPro.Worker.exe` — изолированный воркер (обязателен рядом).
- `artifacts\PCDoctorPro-Portable-win-x64.zip` — portable-версия.
- `installer\Output\PCDoctorPro-Setup-1.0.0.exe` — установщик (собирается в Inno Setup из `installer\setup.iss`).

Single-file публикация намеренно отключена: аппаратные библиотеки и нативные зависимости надёжнее работают в обычной папке.

## Подпись

Сертификат кодовой подписи отсутствует: EXE и установщик **не подписаны**. Windows SmartScreen может показать предупреждение. Для релиза приобретите сертификат и подпишите артефакты (`signtool`), фиктивные подписи не используются.

## CI

`.github/workflows/build.yml`: restore → build → safe tests → publish portable → artifact.
