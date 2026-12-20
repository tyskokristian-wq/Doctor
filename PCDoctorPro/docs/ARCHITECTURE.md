# ARCHITECTURE

## Принципы

- **MVVM**: Views (XAML) ↔ ViewModels (`CommunityToolkit.Mvvm`) ↔ Services. Бизнес-логика вне UI.
- **DI**: `Microsoft.Extensions.DependencyInjection`, композиция в `App.xaml.cs`.
- **Асинхронность**: все долгие операции — `async` + `CancellationToken`, UI-поток не блокируется.
- **Разделение**: сбор данных (`Hardware`) → анализ (`Benchmarks`, `Core.Scoring`, `Core.Diagnostics`) → визуализация (`App`) → хранение (`Infrastructure`) → экспорт (`Reports`).
- **Портативность**: `Core`, `Infrastructure`, `Reports` — `net8.0` без Windows-зависимостей; `Hardware`, `Benchmarks` (GPU), `Worker`, `App` — `net8.0-windows`.

## Проекты

| Проект | TFM | Ответственность |
|---|---|---|
| Core | net8.0 | Модели, интерфейсы, Scoring Engine, Recommendation Engine, helpers |
| Hardware | net8.0-windows | WMI-инвентаризация, LibreHardwareMonitor-датчики, Mock |
| Benchmarks | net8.0-windows | Бенчмарки CPU/GPU/RAM/Storage, стресс, CoolingCheck, SafetyMonitor, Job Objects |
| Worker | net8.0-windows | Изолированный процесс нагрузки |
| Infrastructure | net8.0 | SQLite, настройки, лог, CSV |
| Reports | net8.0 | PDF/HTML/JSON/CSV |
| App | net8.0-windows | WPF, навигация, оркестрация тестов |

## Ключевые потоки

**Мониторинг**: `LibreSensorService` (фоновый `PeriodicTimer`) → `SensorsUpdated` → `MonitoringStore` (кольцевые буферы) → ViewModels → LiveCharts2. Пауза останавливает только запись в буферы, не опрос защиты.

**Тест**: `TestOrchestrator` собирает план → `BenchmarkRunner` (capability → run) → результат → инкрементальное сохранение в SQLite → scoring → рекомендации → финальное сохранение.

**Изоляция нагрузки**: `WorkerClient` (App) → `PCDoctorPro.Worker.exe` в kill-on-close Job Object, named pipe (progress/heartbeat/cancel), результат — JSON-файл. Host убивает воркер при отмене, safety-stop, потере heartbeat (15 с) или выходе из приложения.

**Защита**: `SafetyMonitor` — собственный таймер 500 мс, не зависит от UI. Любое нарушение → `SafetyStopRequested` → отмена токена нагрузки.

## Данные

- Пользовательские данные: `%AppData%\PCDoctorPro` (БД, настройки, логи).
- Отчёты по умолчанию: `%Documents%\PCDoctorPro\Reports`.
- Временные файлы бенчмарков: только `%TEMP%` + уникальный префикс `pcd_bench_`, самоочистка при старте.
