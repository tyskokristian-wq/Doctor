# HARDWARE_SUPPORT

## Поддерживается

- CPU: Intel / AMD (x64), настольные и мобильные; P/E-ядра отображаются при наличии данных.
- GPU: NVIDIA / AMD / Intel, встроенные и дискретные, несколько адаптеров; выбор адаптера в UI.
- RAM: DDR3/DDR4/DDR5 (+LPDDR), модули через SMBIOS, MT/s отдельно от MHz DRAM.
- Storage: SATA SSD / NVMe / HDD / USB; SMART через `MSStorageDriver_*`, NVMe critical warnings; запись — только временные файлы.
- Материнская плата: SMBIOS, BIOS/UEFI, Secure Boot (реестр), TPM (WMI), датчики платы/VRM.
- Аккумулятор: Win32_Battery + `GetSystemPowerStatus`; износ = Full/Design×100.
- Охлаждение: температуры, вентиляторы (с учётом Fan Stop), реакция на нагрузку.

## Источники данных

1. LibreHardwareMonitor (датчики) — основной.
2. WMI/CIM (инвентаризация) — `Win32_*`, `MSStorageDriver_*`.
3. Windows API — `GlobalMemoryStatusEx`, `GetSystemPowerStatus`, прошивка/UEFI.
4. Локальная база `TjMaxDatabase` (только проверенные записи).

## Без прав администратора

Приложение работает; часть датчиков (EC/SuperIO, часть SMART) может отсутствовать. UI показывает статус «No data», а не нули. Доступен перезапуск через UAC.

## Виртуальные машины

Датчики обычно отсутствуют — мониторинг покажет «No data», нагрузочные тесты будут заблокированы защитой. Это корректное поведение.
