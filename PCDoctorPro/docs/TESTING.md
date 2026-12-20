# TESTING

## Запуск

```powershell
.\scripts\test.ps1   # только безопасные тесты (Category != LiveHardware)
```

Живые тесты железа запускаются **только вручную** на физическом Windows-ПК:

```powershell
dotnet test tests\PCDoctorPro.HardwareTests -c Release --filter 'Category=LiveHardware'
```

Нагрузочные/стресс-тесты **никогда** не запускаются командой `dotnet test`.

## Покрытие

- UnitTests (net8.0, переносимые): scoring (пустые/критические/граничные), веса, сравнение с эталоном, износ батареи, маскирование серийных номеров, настройки (дефолты/повреждение/валидация), SQLite (CRUD/фильтры/миграции), референсная БД, отчёты JSON/CSV/HTML/PDF.
- IntegrationTests: SafetyMonitor (лимит/потеря/stale/ошибки/таймаут/норма), строгость пользовательских лимитов, детерминизм ядер CPU, безопасность файлов storage-тестов (свои удаляются, чужие — никогда), процедурная GPU-сцена.
- HardwareTests: 12 mock-сценариев + 2 живых smoke-теста (graceful degradation).

## MockHardwareProvider

Сценарии: HealthyDesktop, CpuOverheat, GpuOverheat, NoSensors, MemoryErrors, WornSsd, CriticalSmart, NoAdmin, NoDiscreteGpu, MultiGpu, LaptopWornBattery, SensorLoss (+ зависший воркер тестируется таймаутом heartbeat в WorkerClient).
Используется только в тестах и `--demo`-режиме с плашкой «Демонстрационные данные».
