# Changelog

Формат основан на [Keep a Changelog](https://keepachangelog.com/ru/1.0.0/).

## [1.0.0] - 2026-12-20

### Добавлено
- Пер initial release: полный цикл «обнаружение → мониторинг → тесты → оценки → рекомендации → отчёты».
- Мониторинг LibreHardwareMonitor + WMI-инвентаризация всех основных компонентов.
- CPU-бенчмарки (single/multi/int/float/array/matrix) с контрольными суммами и анализом стабильности.
- GPU-бенчмарк Direct3D 11 (offscreen, процедурная сцена, FPS/1% low/0.1% low, прогрев).
- Тесты RAM (bandwidth/latency/integrity) с резервом памяти и честными ограничениями покрытия.
- Тесты накопителей (seq/rand/latency) с уникальными временными файлами и самоочисткой.
- 10-этапная проверка охлаждения и мультисигнальный анализ троттлинга.
- Контролируемые стресс-тесты (CPU/GPU/RAM/combined) с рампой нагрузки.
- SafetyMonitor: температурные лимиты, stale/lost-датчики, таймауты, лимиты ошибок, watchdog воркера.
- Изолированный PCDoctorPro.Worker.exe + Job Object (KillOnJobClose) + named pipe протокол.
- Scoring Engine (5 оценок + confidence/coverage), прозрачные объяснения, кап при критических флагах.
- Recommendation Engine (20+ правил) с наблюдаемыми значениями и достоверностью.
- SQLite-история с миграциями, сравнение «до/после», пользовательские базовые значения.
- Отчёты PDF/HTML/JSON/CSV, 4 вида, скрытие серийных номеров, кириллица в PDF.
- WPF-интерфейс: тёмная тема, 20 страниц, графики LiveCharts2, трей, RU/EN локализация.
- xUnit-тесты: scoring, БД, отчёты, настройки, защита, ядра бенчмарков, mock-сценарии.
- Скрипты setup/build/test/publish, BAT-обёртки, Inno Setup-скрипт, Windows CI.
- Документация: ARCHITECTURE, SCORING, HARDWARE_SUPPORT, SAFETY, TESTING, BUILD, USER_GUIDE, LIMITATIONS, DEVELOPMENT.
