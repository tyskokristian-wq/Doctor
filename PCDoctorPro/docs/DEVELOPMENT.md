# DEVELOPMENT

## Правила кода

- C# 12, `Nullable enable`, `ImplicitUsings enable`. Никаких пустых `catch` без комментария.
- Никаких выдуманных данных: недоступное = `null` + `DataAvailability` + «—» в UI.
- Новые датчики: добавить маппинг в `LibreSensorService` + sanity-границы в `Sanitize`.
- Новые тесты: реализовать `IBenchmark` (capability + run + `AlgorithmVersion`), зарегистрировать в `TestOrchestrator` и `WorkerJobs` (если воркерный).
- Новые правила рекомендаций: метод в `RecommendationEngine` с `RuleId`, наблюдаемым значением и достоверностью.
- Веса скоринга — только через `ScoreWeights` + тесты нормализации.
- XAML: только стилизованные контролы из `Themes/`, строки — в `Localization/`.

## Добавление языка

1. Скопируйте `Localization/Strings.en.xaml` → `Strings.<code>.xaml`, переведите значения (ключи те же).
2. Добавьте код в `AppSettings.Validate` и `SettingsViewModel.Languages`.
3. `LocalizationService.Apply` подхватит словарь автоматически.

## Отладка

- Демо-режим: `PCDoctorPro.exe --demo` (mock-данные + плашка).
- Логи: `%AppData%\PCDoctorPro\logs\pcdoctorpro.log` (ротация 10 МБ × 14).
- Живые тесты железа: только вручную, см. `docs/TESTING.md`.

## Контрольный список PR

- [ ] Сборка Release без предупреждений о nullable.
- [ ] `scripts\test.ps1` — зелёный.
- [ ] Новые строки локализованы (RU+EN).
- [ ] Обновлены `CHANGELOG.md` и `IMPLEMENTATION_STATUS.md`.
