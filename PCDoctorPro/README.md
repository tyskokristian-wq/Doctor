# PC Doctor Pro

Профессиональное десктопное приложение для комплексной диагностики персональных компьютеров и ноутбуков (Windows 10/11 x64).

Программа определяет установленное оборудование, считывает реальные показания аппаратных датчиков, выполняет безопасные диагностические тесты и контролируемые стресс-тесты, анализирует охлаждение, считает прозрачные оценки, выдаёт рекомендации и формирует профессиональные отчёты.

## Возможности

- **Мониторинг в реальном времени**: температуры, загрузка, частоты, напряжения, мощность, обороты вентиляторов; графики, запись в CSV.
- **Диагностика компонентов**: CPU, GPU (настоящий Direct3D 11 тест), RAM, SSD/HDD (SMART/NVMe), материнская плата, охлаждение, питание, аккумулятор.
- **Режимы тестирования**: быстрая диагностика (1–3 мин), полная (15–30 мин), выборочная, проверка охлаждения, стресс-тесты с независимой защитой.
- **Безопасность**: независимый `SafetyMonitor` (температурные лимиты, потеря датчиков, watchdog рабочего процесса), изолированный процесс нагрузки `PCDoctorPro.Worker.exe` в Job Object с `KillOnJobClose`.
- **Оценки**: Performance / Cooling / Health / Stability / Overall + Confidence и Coverage. Каждая оценка содержит основание, веса, отсутствующие данные и предупреждения.
- **Рекомендации**: rule-based движок с указанием наблюдаемых значений и достоверности.
- **История и сравнение**: SQLite, фильтры, сравнение «до/после» с предупреждениями о несопоставимости.
- **Отчёты**: PDF (с кириллицей), HTML, JSON, CSV; виды: краткий, подробный, технический, для сервисного центра.
- **Локализация**: русский и английский. Тёмная тема, масштабирование 100–200%.

## Системные требования

- Windows 10 x64 (1809+) или Windows 11 x64.
- .NET 8 Desktop Runtime — для framework-dependent сборки; portable/self-contained версия runtime не требует.
- Для части датчиков желательны права администратора (приложение работает и без них, с понятными статусами недоступности).

## Технологии

C# 12, .NET 8, WPF, MVVM (`CommunityToolkit.Mvvm`), `LibreHardwareMonitorLib`, WMI (`System.Management`), `Vortice.Direct3D11` (GPU-тест), `LiveChartsCore` (графики), `PDFsharp` (PDF), `Microsoft.Data.Sqlite`, `Microsoft.Extensions.*` (DI, логирование), xUnit.

Подробнее: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), [docs/SCORING.md](docs/SCORING.md), [docs/SAFETY.md](docs/SAFETY.md).

## Быстрый старт (Windows)

```powershell
# 1. Проверка инструментов и восстановление зависимостей
.\scripts\setup.ps1

# 2. Сборка
.\scripts\build.ps1

# 3. Безопасные тесты (без нагрузочных и без живого железа)
.\scripts\test.ps1

# 4. Запуск
.\run.bat
```

Двойным нажатием без консоли: `build.bat`, `run.bat`, `publish.bat`.

## Публикация

```powershell
.\scripts\publish.ps1   # -> artifacts\publish\win-x64\app\PCDoctorPro.exe + PCDoctorPro-Portable-win-x64.zip
```

Установщик: откройте `installer\setup.iss` в Inno Setup 6 после публикации. Подробнее: [docs/BUILD.md](docs/BUILD.md).

Демо-режим (синтетические данные, для знакомства с интерфейсом):

```powershell
.\artifacts\publish\win-x64\app\PCDoctorPro.exe --demo
```

В демо-режиме в верхней панели отображается заметная плашка «Демонстрационные данные».

## Структура проекта

```
src/
  PCDoctorPro.App/            WPF-приложение (Views, ViewModels, Controls, Themes, Localization)
  PCDoctorPro.Core/           Переносимые модели, интерфейсы, Scoring Engine, Recommendation Engine
  PCDoctorPro.Hardware/       WMI-инвентаризация, LibreHardwareMonitor-датчики, Mock-провайдер
  PCDoctorPro.Benchmarks/     CPU/RAM/Storage/GPU-бенчмарки, стресс-тесты, SafetyMonitor, Job Objects
  PCDoctorPro.Worker/         Изолированный процесс нагрузки (named pipe протокол)
  PCDoctorPro.Infrastructure/ SQLite, настройки, файловый лог, CSV-запись
  PCDoctorPro.Reports/        PDF/HTML/JSON/CSV-отчёты
tests/
  PCDoctorPro.UnitTests/        Переносимые тесты (scoring, БД, отчёты, настройки)
  PCDoctorPro.IntegrationTests/ Тесты защиты, ядер бенчмарков, безопасности файлов
  PCDoctorPro.HardwareTests/    Mock-сценарии + живые тесты (Category=LiveHardware, только вручную)
scripts/  installer/  docs/  artifacts/
```

## Ограничения диагностики

Программная диагностика не заменяет физические измерения. Полный список: [docs/LIMITATIONS.md](docs/LIMITATIONS.md). Статус реализации: [IMPLEMENTATION_STATUS.md](IMPLEMENTATION_STATUS.md).

## Лицензии

Исходный код проекта — см. `LICENSE` (если отсутствует, все права принадлежат автору репозитория до выбора лицензии).
Сторонние компоненты и условия коммерческого использования: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
