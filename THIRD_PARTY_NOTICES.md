# Сторонние компоненты

Лицензия [MIT](LICENSE) относится к собственному коду OrbitDroid. Образы виртуальных устройств, Google Play, программы из Android SDK и дистрибутив scrcpy в этот репозиторий не входят.

## Компоненты, загружаемые при работе

| Компонент | Назначение | Условия |
| --- | --- | --- |
| Android Emulator 37.3.10, Platform Tools 37.0.3 | Виртуальное устройство и управление через ADB | [Google Android SDK License Agreement](https://developer.android.com/studio/terms) и лицензии отдельных компонентов |
| Google Play System Image, Android 15, API 35, x86_64, r09 | Системный образ виртуального устройства | [Условия Android SDK](https://developer.android.com/studio/terms) |
| [scrcpy 5.2](https://github.com/Genymobile/scrcpy/releases/tag/v5.2) от Genymobile | Отображение виртуальных дисплеев и ввод | [Apache License 2.0](https://github.com/Genymobile/scrcpy/blob/v5.2/LICENSE) для scrcpy. Для библиотек в архиве действуют их собственные лицензии |

Пункты 3.1 и 3.4 [соглашения Google](https://developer.android.com/studio/terms) ограничивают цели использования SDK и его распространение. Пункт 3.5 отдельно описывает компоненты с открытыми лицензиями. Загрузка пакетов у поставщика не расширяет предоставленные права.

Адреса загрузки и ожидаемые контрольные суммы указаны в [Runtime.cs](src/Runtime.cs) и [AppWindows.cs](src/AppWindows.cs). Для скачивания Android SDK программа запрашивает согласие с условиями Google.

## Обновления OrbitDroid

С версии 1.7 OrbitDroid читает [публичные релизы](https://github.com/SolovyanovDV/OrbitDroid-Releases/releases) через HTTPS средствами .NET Framework. Установщик содержит [лицензию OrbitDroid](LICENSE) и [сведения о сторонних компонентах](src/Notices.txt).

## Инструменты сборки

Для сборки используются компоненты Windows и .NET Framework. Установщик собирается через [Inno Setup](https://jrsoftware.org/inno-setup) Джордана Рассела и Мартийна Лаана. При распространении собранного установщика сохраняйте предусмотренные [лицензией Inno Setup](https://github.com/jrsoftware/issrc/blob/main/license.txt) уведомления.

Файл [index.jar](src/index.jar) содержит собственный модуль каталога OrbitDroid, собранный из [Index.java](src/Index.java). Для его пересборки нужны JDK и инструменты Android SDK. [Инструкция](docs/development.md).

## Товарные знаки и графика

Android и Google Play — товарные знаки Google LLC. OrbitDroid является независимым проектом.

Изображение робота Android в интерфейсе воспроизведено с изменениями на основе работы, созданной и опубликованной Google, на условиях [Creative Commons Attribution 3.0](https://creativecommons.org/licenses/by/3.0/). Использованы стилизованный силуэт головы, другая палитра и оформление с орбитой. [Правила использования графики Android](https://developer.android.com/distribute/marketing-tools/brand-guidelines).
