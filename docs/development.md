# Разработка OrbitDroid

[Сборка приложения и установщика](../README.md#сборка) · [Руководство](usage.md) · [Сторонние компоненты](../THIRD_PARTY_NOTICES.md)

## Структура проекта

| Файлы в [src](../src) | Задачи |
| --- | --- |
| `App.cs`, `Main.xaml`, `Tray.cs` | Библиотека WPF, действия пользователя, трей и возврат главного окна |
| `UI.proj`, `build.ps1` | Компиляция обеих оконных форм в BAML через MSBuild из .NET Framework и сборка EXE |
| `GitHubUpdates.cs`, `UpdatePanel.cs` | Проверка релизов, уведомления, проверка и запуск установщика |
| `Runtime.cs`, `Engine.cs` | Загрузка и проверка компонентов, виртуальное устройство, ADB, установка APK |
| `Index.java`, `index.jar` | Список запускаемых приложений и их значки |
| `AppWindows.cs` | Отдельные дисплеи scrcpy и повторное открытие окон |
| `Shortcuts.cs`, `StartMenu.cs`, `AppTarget.cs` | Ярлыки, синхронизация «Пуска» и запуск по имени пакета |
| `Taskbar.cs`, `Pinning.cs`, `Pin.xaml` | Идентификаторы AppUserModelID и запрос закрепления |
| `Deployment.cs`, `OrbitDroid.iss`, `*.profile` | Установка, выбор папки данных, обновление ярлыков и удаление |

## Проверка обновлений

Выполните из корня проекта в PowerShell. Первый запуск тестов работает без сети. Вариант `--online` дополнительно получает публичный релиз без авторизации, загружает и проверяет установщик, удаляет временный файл, затем проверяет отмену повторной загрузки. Тесты не запускают установку и Android.

```powershell
$test = Join-Path $env:TEMP 'OrbitDroid-UpdateTests.exe'
.\src\build.ps1 -Harness "$PWD\tests\UpdateTests.cs" -Output $test
& $test
& $test --online
```

## Публикация релиза

Исходники, документация, скриншоты и новые релизы хранятся в [SolovyanovDV/OrbitDroid](https://github.com/SolovyanovDV/OrbitDroid).

1. Синхронизируйте версии в `App.cs` и `OrbitDroid.iss`. Соберите приложение и установщик из проверенного коммита. Сохраните имя продукта `OrbitDroid` и описание файла `Установка OrbitDroid`.
2. Выполните локальные тесты и проверьте установку. Получите SHA-256 файла командой `Get-FileHash -LiteralPath .\src\dist\OrbitDroid-Setup.exe -Algorithm SHA256`.
3. Создайте стабильный релиз с числовым тегом вида `v1.8` или `v1.8.1` на коммите сборки. Приложите `OrbitDroid-Setup.exe` размером до 100 МиБ, укажите SHA-256 и отметьте релиз как Latest. [Постоянная ссылка](https://github.com/SolovyanovDV/OrbitDroid/releases/latest/download/OrbitDroid-Setup.exe) зависит от имени файла.
4. Проверьте скачивание без входа в GitHub и выполните тесты с `--online`.

Версия 1.7 обращается к `SolovyanovDV/OrbitDroid-Releases` и отклоняет перенаправление запроса метаданных. Поэтому прежний репозиторий сохранён в архиве с последним установщиком 1.7.1. Оставьте прежний адрес и файл доступными, чтобы пользователи 1.7 могли перейти на обновления из основного репозитория.

OrbitDroid получает [последний стабильный релиз](https://docs.github.com/en/rest/releases/releases#get-the-latest-release) из `SolovyanovDV/OrbitDroid` и с согласия пользователя загружает [файл по его идентификатору](https://docs.github.com/en/rest/releases/assets#get-a-release-asset). Клиент разрешает HTTPS-переадресации загрузки только на серверы файлов GitHub. Поле `digest` с SHA-256 обязательно. Хеш подтверждает совпадение файла с опубликованным на GitHub. Ограничьте право публикации доверенными аккаунтами.

## Пересборка модуля Android

Обычная сборка использует готовый `src/index.jar`. Архив содержит один файл `classes.dex`. Исходник находится в [Index.java](../src/Index.java). Модуль запускается через `app_process` на устройстве OrbitDroid. После чтения каталога программа удаляет временный файл с устройства.

Для пересборки установите JDK 17, платформу Android 35 и Android SDK Build Tools 35.0.1. Переменная `ANDROID_HOME` должна указывать на SDK. Выполните в PowerShell из корня репозитория.

```powershell
Push-Location .\src
try {
    New-Item -ItemType Directory -Force -Path classes | Out-Null
    javac -encoding UTF-8 -source 8 -target 8 -cp "$env:ANDROID_HOME\platforms\android-35\android.jar" -d classes Index.java
    if ($LASTEXITCODE -ne 0) { throw 'javac failed' }
    & "$env:ANDROID_HOME\build-tools\35.0.1\d8.bat" --min-api 26 --no-desugaring --output index.jar classes\dev\orbitdroid\Index.class
    if ($LASTEXITCODE -ne 0) { throw 'd8 failed' }
    .\build.ps1
} finally {
    Pop-Location
}
```

В версиях 1.5–1.7.1 модуль собран компилятором Eclipse ECJ 3.26.0 в режиме Java 8 и D8 из Android Build Tools 30.0.3. Другая версия компилятора может дать другой бинарный результат.

## Локальная проверка

1. Соберите приложение и установщик из корня репозитория. Для проверки установки используйте отдельную учётную запись Windows, чтобы изолировать данные и ярлыки.
2. При наличии настроенного устройства выполните `.\src\OrbitDroid.exe --launch com.google.android.deskclock`. Повторный запуск должен вернуть то же окно «Часы».
3. Проверьте, что крестик главного окна скрывает библиотеку, а левый щелчок по значку в трее возвращает её.
4. Установите собственный тестовый APK. Сверьте его название в библиотеке и меню «Пуск». После удаления приложения в Android дождитесь обновления списка.
5. Выйдите из OrbitDroid через трей. При удалении программы оставьте данные и проверьте, что повторная установка в ту же папку восстанавливает профиль.

Устройство использует имя `OrbitDroid_35`, адрес `emulator-5578` и сервер ADB на порту 5049. Для ручной синхронизации ярлыков есть команда `.\src\OrbitDroid.exe --sync-start`. Она изменяет «Пуск» текущего пользователя.

Для коммитов оставляйте в проекте только код и ресурсы. Имя пользователя Windows, профили, ключи ADB, журналы и содержимое виртуального устройства не нужны для сборки.
