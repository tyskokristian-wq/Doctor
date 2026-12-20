# Third-Party Notices

PC Doctor Pro использует следующие сторонние компоненты. Проверяйте актуальные
тексты лицензий в репозиториях проектов перед коммерческим распространением.

| Компонент | Версия | Лицензия | Назначение |
|---|---|---|---|
| LibreHardwareMonitorLib | 0.9.3 | MPL-2.0 | Аппаратные датчики |
| CommunityToolkit.Mvvm | 8.2.2 | MIT | MVVM |
| LiveChartsCore.SkiaSharpView.WPF | 2.0.0-rc2 | MIT | Графики |
| PDFsharp | 6.1.0 | MIT | PDF-отчёты |
| Vortice.Direct3D11 / DXGI / D3DCompiler / Mathematics | 3.4.0 | MIT | GPU-бенчмарк (Direct3D 11) |
| Microsoft.Extensions.* | 8.0.0 | MIT | DI, логирование, хостинг |
| Microsoft.Data.Sqlite | 8.0.0 | MIT (+ SQLite Public Domain) | Хранилище истории |
| System.Management | 8.0.0 | MIT | WMI |
| System.Text.Json | 8.0.0 | MIT | Сериализация |
| xUnit, Microsoft.NET.Test.Sdk, coverlet | — | Apache-2.0 / MIT | Тесты (не входят в поставку) |

Примечания:
- **MPL-2.0 (LibreHardwareMonitorLib)**: допускается коммерческое использование;
  изменения в файлах под MPL должны распространяться под MPL. Проект использует
  библиотеку без модификаций, как внешнюю зависимость NuGet.
- **Vortice**: managed-обёртка над системным DirectX; требует Windows с Direct3D 11.
- Шрифты для PDF-отчётов читаются из системной папки Fonts машины, формирующей
  отчёт (обычно Segoe UI). Убедитесь, что ваше использование соответствует
  лицензии шрифта.
- Проект не требует интернета и не передаёт данные на внешние серверы.
