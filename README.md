# Bypass

Все исполняемые и системные файлы в папке [bin](https://github.com/Flowseal/zapret-discord-youtube/blob/main/bin) и скрипты [lua](https://github.com/Flowseal/zapret-discord-youtube/blob/main/lua) взяты из [zapret-win-bundle/zapret-winws](https://github.com/bol-van/zapret-win-bundle/tree/master/zapret-winws) и [zapret2/releases](https://github.com/bol-van/zapret2/releases). 

Проверяйте, что запускаете, используя сборки из интернета, и не используйте Яндекс Поиск! Он часто предлагает вредоносы по первым ссылкам, а настоящий репозиторий скрыт.

### АНТИВИРУСЫ

WinDivert может вызвать реакцию антивируса. WinDivert — это инструмент для перехвата и фильтрации трафика, необходимый для работы zapret. Он может использоваться как хорошими, так и плохими программами, но сам по себе не является вирусом.

*Выдержка из [readme.md](https://github.com/bol-van/zapret-win-bundle/blob/master/readme.md#%D0%B0%D0%BD%D1%82%D0%B8%D0%B2%D0%B8%D1%80%D1%83%D1%81%D1%8B) репозитория [bol-van/zapret-win-bundle](https://github.com/bol-van/zapret-win-bundle):*

Некоторые антивирусы склонны относить файлы WinDivert к классам повышенного риска или хакерским инструментам. Происходит удаление файла и помещение его в карантин. При этом детект обязательно имеет название `WinDivert` или `Not-a-virus:RiskTool.Multi.WinDivert`.

Добавьте папку с запретом в исключения антивируса, либо отключите детектирование PUA (потенциально нежелательных приложений). Например, в Касперском есть галочка «Обнаруживать легальные приложения, которые злоумышленники часто используют для нанесения вреда». При аккуратной и правильной настройке исключений — рекомендуется настроить исключение, но если вы не до конца понимаете что делаете — рекомендуется отключить детект PUA.

---

## Скриншоты

### Режим Antigravity Bypass - Grafit
![Antigravity Bypass](https://github.com/user-attachments/assets/c1ab5078-8c1f-409e-ac1e-5a8249ec377e)
### Режим Antigravity Bypass - Ocean
![Antigravity Bypass](https://github.com/user-attachments/assets/d6a9bb5e-31c8-4c29-8fca-fcb96f108d66)

### Режим Zapret (YouTube / Discord) - Grafit
![Zapret](https://github.com/user-attachments/assets/052c520c-9217-4c52-8ca1-aed5d7e4dc9c)
### Режим Zapret (YouTube / Discord) - Ocean
![Zapret](https://github.com/user-attachments/assets/effbf7b7-cc68-4ac7-89eb-72fb45c577db)

### Выбор стратегии Zapret
![Выбор стратегии Zapret](https://github.com/user-attachments/assets/befbfd41-42c0-40a0-aea0-de1e794e23f3)

### Настройки
![Настройки](https://github.com/user-attachments/assets/10f8c423-d4b7-4762-8203-803499af321a)


---

## Полный функционал приложения

### 1. Antigravity Bypass
- **Запуск и остановка одной кнопкой**: круглая кнопка в правом верхнем углу включает и выключает обход.
- **Автозагрузка и обновления с GitHub**: при запуске приложение проверяет последний релиз, скачивает и подготавливает актуальный бинарный файл. Кнопка **«Обновить»** позволяет проверить обновления вручную.
- **Автоопределение папки Antigravity**: при старте автоматически находит установленный Antigravity; кнопка **«Файлы»** открывает проводник Windows для ручного выбора папки с проверкой корректности.
- **Управление путями и соединением**: кнопки **«Путь»** (добавление/удаление путей) и **«Соединение»** (настройка сетевого транспорта).
- **Проверка и диагностика**:
  - **«Проверка»** — тестирует связь с серверами Antigravity, веб-сервисами и фоновой службой.
  - **«Диагностика»** — собирает диагностический отчёт для разбора проблем.
- **Мониторинг статусов**: в левой панели в реальном времени отображается состояние обхода, фоновой службы, Antigravity, Antigravity IDE и Antigravity CLI.

### 2. Zapret (YouTube / Discord)
- **Автообновление релизов**: автоматически загружает и распаковывает актуальную сборку Zapret (`winws2.exe`, стратегии и списки) с GitHub.
- **Раздельное управление сервисами**: отдельные тумблеры для **YouTube** и **Discord**.
- **Режим «Авто» (подбор самой быстрой стратегии)**: автоматически тестирует доступные стратегии, замеряет время отклика и запускает самую быструю для выбранных сервисов.
- **Ручной выбор стратегии**: окно выбора из всех доступных `.bat`-конфигов (`general`, `general (ALT)`, `general (FAKE TLS AUTO)` и др.).
- **Загрузка своих конфигов**: кнопка **«Файлы»** позволяет выбрать собственную папку со стратегиями (`*.bat`) или списками (`*.txt`).
- **Проверка и обновление**: кнопка **«Проверить»** тестирует доступность YouTube и Discord, а **«Обновить»** загружает свежие списки и релиз.

### 3. Интерфейс и удобство
- **Автообновление самой программы (`Bypass.exe`)**: при запуске приложение проверяет новые релизы `X2X13211/BypassAppUI` на GitHub, скачивает обновление (один `.exe` или архив `Bypass-win-x64.zip` для распакованной версии), аккуратно заменяет файлы после выхода и перезапускается.
- **Две темы оформления**: переключатель в шапке плавно меняет оформление между темами **«Grafit»** и **«Ocean»**.
- **Раздельные журналы событий**: у Antigravity Bypass и Zapret отдельные журналы логов, с кнопками **«Копировать»** и **«Очистить»**.
- **Системный трей и чистое завершение**: приложение отображается в системном трее Windows, а при закрытии окна автоматически завершает все связанные процессы (`antigravity-bypass-windows`, `winws2.exe`).
- **Настройки источников GitHub**: возможность указать собственные ссылки на GitHub Releases для Antigravity Bypass и Zapret.
- **FAQ, Поддержка, Донаты и Обратная связь**: встроенный раздел **FAQ** для обоих режимов, быстрая связь с поддержкой, окно **«Донаты»** и блок **«Есть идея или предложение?»**.

---

## Установка и запуск

### Windows 10 / 11
1. Скачайте портативный **`Bypass.exe`** (один файл) или архив **`Bypass-win-x64.zip`** из раздела [Releases](https://github.com/X2X13211/BypassAppUI/releases/latest).
2. При использовании архива распакуйте его в любую удобную папку (например, `C:\Programs\Bypass`). *(Не запускайте файл изнутри ZIP-архива.)*
3. Запустите **`Bypass.exe`** от имени администратора (права нужны для сетевых служб обхода и драйвера WinDivert).
4. При желании нажмите правой кнопкой мыши по `Bypass.exe` → **Отправить → Рабочий стол (создать ярлык)**.
5. При первом запуске приложение автоматически загрузит актуальные файлы Antigravity Bypass и Zapret:
   - Для **Antigravity Bypass**: нажмите круглую кнопку в правом верхнем углу.
   - Для **Zapret**: нажмите кнопку **Zapret** слева, включите нужные тумблеры (**YouTube** / **Discord**) и также нажмите круглую кнопку в правом верхнем углу.
---

## Структура решения

- `Bypass.Core` — общая ООП-библиотека (`net8.0`): работа с GitHub Releases, безопасный атомарный установщик Zapret с выгрузкой драйвера `WinDivert`, безопасная распаковка архивов, парсер стратегий и терминала, диагностика и журналирование ошибок.
- `AntigravityBypassUI` — клиент .NET MAUI (Windows 10/11).
- `Bypass.Launcher` — самораспаковывающийся single-file загрузчик (`Bypass.exe`) для запуска без распаковки архива.
- `Bypass.Tests` — функциональные и регрессионные xUnit-тесты (`net8.0`).

---

## Сборка и тестирование из исходников

Требуется **.NET 8 / .NET 9 SDK** с рабочей нагрузкой **.NET MAUI**:

```powershell
# Тесты
dotnet test Bypass.Tests\Bypass.Tests.csproj -c Release

# Сборка для Windows 10 / 11 (папка и архив Bypass-win-x64.zip)
dotnet publish AntigravityBypassUI\AntigravityBypassUI.csproj -f net8.0-windows10.0.19041.0 -c Release -r win-x64 --self-contained true -p:WindowsAppSDKSelfContained=true -o publish\Bypass
Compress-Archive -Path publish\Bypass\* -DestinationPath publish\Bypass-win-x64.zip -Force

# Портативный один файл Bypass.exe (самораспаковывающийся загрузчик с полным UI-пакетом)
dotnet publish Bypass.Launcher\Bypass.Launcher.csproj -f net8.0-windows -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish\SingleLauncher
```
