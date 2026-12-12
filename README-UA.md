# Кросплатформна система моніторингу серверів зі скороченням телеметрії на боці джерела

[English version](README.md)

Система моніторингу з агентом, який встановлюється на кожен сервер, і центрального вебзастосунку:
контролер з вебінтерфейсом і зареєстровані агенти. Агент раз на секунду збирає метрики CPU, пам'яті, диска й мережі
на Linux і Windows, **скорочує телеметрію на самому сервері перед відправленням**, а бекенд зберігає її в PostgreSQL
з TimescaleDB і показує у вебінтерфейсі.

## Автор

- **ПІБ:** Сидорук Михайло
- **Група:** ФеІ-32с
- **Керівник:** Патинко Андрій, доцент кафедри системного проектування
- **Дата виконання:** 12.12.2026

## Загальна інформація

- **Тип проєкту:** вебзастосунок для моніторингу серверів з агентом, що встановлюється на кожен сервер
- **Мови програмування:** C# (агент, бекенд, спільна бібліотека), TypeScript (вебінтерфейс), Python (аналіз трафіку)
- **Фреймворки й бібліотеки:** .NET 10 Worker Service, ASP.NET Core Minimal API, Entity Framework Core, React, MUI,
  PostgreSQL з TimescaleDB, SQLite (черга агента), xUnit, Vitest, matplotlib
- **Розгортання:** Docker Compose; CI на GitHub Actions

## Функціонал

- Збирання метрик CPU, пам'яті, диска й мережі раз на секунду на Linux (`/proc`) і Windows (PDH)
- Скорочення телеметрії на агенті: фільтр Swing або Deadband з гарантованою похибкою epsilon і кодек Gorilla
- Пакети в бінарному форматі через HTTP POST раз на 10–30 с і локальна черга SQLite на випадок втрати мережі
- Реєстрація агента одноразовим кодом і окремий токен для кожного хоста, відкликання токена
- Відновлення сигналу 1 Гц на бекенді та зберігання в гіпертаблиці TimescaleDB
- Вебінтерфейс: список хостів зі статусами, сторінка хоста з поточними значеннями й графіками, архівування та
  видалення хоста

## Дослідження

Цей проєкт є практичною частиною курсової роботи зі скорочення телеметрії.

- **Об'єкт дослідження:** процес збирання та зберігання телеметрії серверних хостів.
- **Предмет дослідження:** методи зменшення обсягу телеметрії до її передавання.
- **Мета:** виміряними числами показати, що агент передає на X % менше байтів, а графік, який відновлює сервер,
ніколи не відрізняється від реального сигналу більше ніж за вказану похибку Y.

**Твердження, яке треба довести.** Якщо надсилати кожну метрику раз на секунду у сирому бінарному вигляді, це
16 байтів на точку, приблизно 7,2 МБ на сервер за добу. Агент скорочує цей обсяг у два кроки:
1. **Фільтр із втратами** (Swing або Deadband) надсилає лише ті точки, які потрібні, щоб відновити сигнал у межах
   допустимої похибки epsilon, наприклад 1 % від діапазону метрики.
2. **Кодек без втрат** (Gorilla) записує ці точки дуже малою кількістю бітів.

Бекенд відновлює з отриманого одну точку на секунду, і кожна відновлена точка гарантовано відрізняється від
виміряної не більше ніж на epsilon. Відсоток скорочення має сенс лише поруч із похибкою, тому кожен результат
містить обидва числа.

**Поточні результати** (Swing + Gorilla, epsilon 1 % від діапазону, один пакет кожні 30 с, один сервер):

| Джерело | Профіль | Сирий бінарний | З конвеєром | Зекономлено трафіку | Найбільша похибка |
|---|---|---|---|---|---|
| Live Linux, 24 години | idle | 7,21 МБ/добу | 1,74 МБ/добу | 75,9 % | 1 % від діапазону |
| Live Linux, 24 години | load | 7,21 МБ/добу | 0,99 МБ/добу | 86,3 % | 1 % від діапазону |
| Live Windows, 24 години | idle | 7,21 МБ/добу | 0,72 МБ/добу | 90,0 % | 1 % від діапазону |
| Live Windows, 24 години | load | 7,21 МБ/добу | 0,90 МБ/добу | 87,5 % | 1 % від діапазону |

Live-рядки отримано з добового прогону на віртуальних машинах GitHub Actions (GitHub-hosted runners з 4 vCPU,
16 ГБ пам'яті та SSD на 14 ГБ: `ubuntu-24.04` і `windows-2025`). При прямому вимірюванні між raw- і swing-агентом
на тій самій машині swing-агент надіслав на 88–93 % менше байтів. Ці агенти працювали з абсолютними межами похибки
(1 процентний пункт, 110000 Б/с), які на тихій машині ширші за 1 % діапазону; програвання трейсів із межами агентів
відтворює виміряні байти з точністю до 0,1 процентного пункту. Усі таблиці, по кожній
метриці й конфігурації, наведено в [`Result_Log.md`](Result_Log.md).

## Документація

| Документ | Що в ньому |
|---|---|
| [`ARCHITECTURE.md`](ARCHITECTURE.md) | Складові системи, автентифікація агентів, ендпоінти, потоки даних, база даних, конфігурація |
| [`TELEMETRY_PIPELINE.md`](TELEMETRY_PIPELINE.md) | Як агент скорочує свій трафік: збирання, фільтри, якорі, Gorilla, формат пакета і як бекенд відновлює сигнал |
| [`analytics/README-UA.md`](analytics/README-UA.md) | Аналіз трафіку: що він вимірює і як запустити його на датасеті |
| [`.github/workflows/README-UA.md`](.github/workflows/README-UA.md) | CI-воркфлоу і як запустити добовий live-тест на GitHub-hosted раннерах Linux і Windows |
| [`Result_Log.md`](Result_Log.md) | Виміряні результати |

## Структура репозиторію

| Шлях | Що це |
|---|---|
| `src/Monitoring.Agent` | Агент: .NET 10 Worker Service для Linux і Windows |
| `src/Monitoring.Backend` | Бекенд: ASP.NET Core Minimal API, який також віддає вебінтерфейс |
| `src/Monitoring.Shared` | Спільний код обох сторін: формат пакета, Gorilla, фільтри, відновлення |
| `src/Monitoring.Web` | Вебінтерфейс: React, TypeScript, MUI |
| `tests/Monitoring.Tests.Unit` | Тести xUnit |
| `tests/e2e`, `docker/` | Скрипти й образи для наскрізних і live-тестів |
| `analytics/` | Аналіз трафіку, поза застосунком |

## Основні класи і файли

| Клас / файл | Призначення |
|---|---|
| `src/Monitoring.Shared/Filters/SwingFilter.cs` | Фільтр Swing: кусково-лінійна апроксимація з похибкою не більше epsilon |
| `src/Monitoring.Shared/Filters/DeadbandFilter.cs` | Фільтр Deadband: надсилає точку, коли значення відходить більше ніж на epsilon |
| `src/Monitoring.Shared/Gorilla/GorillaEncoder.cs`, `GorillaDecoder.cs` | Кодек Gorilla: delta-of-delta для міток часу, XOR для значень |
| `src/Monitoring.Shared/Reconstruction/SignalReconstructor.cs` | Відновлення сигналу між вузлами, спільне для бекенду, тестів і replay |
| `src/Monitoring.Shared/Protocol/BatchEnvelopeWriter.cs`, `BatchEnvelopeReader.cs` | Запис і читання бінарного конверта пакета |
| `src/Monitoring.Agent/Worker.cs` | Цикл агента: такт 1 Гц і таймер відправлення |
| `src/Monitoring.Agent/Collectors/` | Збирачі метрик для Linux (`/proc`) і Windows (PDH) |
| `src/Monitoring.Agent/Pipeline/SeriesPipeline.cs`, `BatchAssembler.cs` | Фільтр, якорі й кодер для кожної метрики; складання пакета |
| `src/Monitoring.Agent/Outbox/SqliteOutbox.cs`, `Transport/OutboxSender.cs` | Локальна черга пакетів і їх відправлення з повторами |
| `src/Monitoring.Backend/Auth/AgentTokenAuthenticationHandler.cs` | Перевірка токена агента |
| `src/Monitoring.Backend/Enrollment/EnrollmentService.cs` | Обмін коду реєстрації на токен агента |
| `src/Monitoring.Backend/Ingest/BatchValidator.cs`, `IngestService.cs` | Перевірка пакета, декодування, відновлення й запис в одній транзакції |
| `src/Monitoring.Backend/Metrics/MetricQueryService.cs` | Серії для графіків через `time_bucket` |
| `src/Monitoring.Web/src/pages/HostList.tsx`, `HostDetail.tsx`, `ArchivedHosts.tsx` | Сторінки вебінтерфейсу |
| `src/Monitoring.Web/src/components/MetricChart.tsx`, `HostDangerZone.tsx` | Графік метрики; відкликання, архівування й видалення хоста |

## Як запустити

### Що потрібно

| Інструмент | Для чого |
|---|---|
| Docker (Docker Desktop на Windows) | база даних, образ сервера, контейнер з агентом Ubuntu, тести бекенду |
| .NET 10 SDK | збирання та локальний запуск бекенду й агента |
| Node.js 24 | локальний запуск вебінтерфейсу |
| Python 3.12 або новіший | лише аналіз трафіку (`analytics/`) |

### Клонуйте репозиторій

```bash
git clone https://github.com/MikeSydo/crossplatform-server-monitoring.git
cd crossplatform-server-monitoring
```

### 1. Налаштуйте облікові дані бази даних

PowerShell:

```powershell
Copy-Item .env.example .env
```

bash:

```bash
cp .env.example .env
```

Відредагуйте `.env` і задайте `POSTGRES_DB`, `POSTGRES_USER` і `POSTGRES_PASSWORD`. Залиште
`ASPNETCORE_ENVIRONMENT=Development`: доки вхід користувачів не реалізовано, ендпоінти хостів і метрик, а з ними й
вебінтерфейс, існують лише в Development. Рядок `COMPOSE_FILE` змушує звичайний `docker compose` також публікувати
базу даних на `127.0.0.1:5432`.

### 2. Запустіть сервер

**Варіант A: усе в Docker.** Образ вбудовує вебінтерфейс у бекенд, тож один контейнер обслуговує обидва.

```powershell
docker compose up --build -d
```

- Вебінтерфейс і API: http://localhost:8080
- Бекенд застосовує міграції бази даних під час старту.
- Зупинка: `docker compose down`; додайте `-v`, щоб видалити й дані.

**Варіант B: бекенд і вебінтерфейс на вашій машині, база даних у Docker.** Цей варіант для роботи над кодом.

1. Запустіть лише базу даних:

   ```powershell
   docker compose up -d db
   ```

2. Передайте бекенду рядок підключення (один раз). Він зберігається в user secrets, ніколи у файлі налаштувань.
   Використайте значення з вашого `.env`:

   ```powershell
   dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Database=<POSTGRES_DB>;Username=<POSTGRES_USER>;Password=<POSTGRES_PASSWORD>" --project src/Monitoring.Backend
   ```

3. Запустіть бекенд у Development:

   ```powershell
   dotnet run --project src/Monitoring.Backend --launch-profile http
   ```

   Він слухає http://localhost:5103; Swagger UI доступний на http://localhost:5103/swagger.

4. У другому терміналі запустіть вебінтерфейс. Його dev-сервер перенаправляє `/api` на бекенд:

   PowerShell:

   ```powershell
   cd src/Monitoring.Web
   npm ci
   $env:VITE_BACKEND_URL = "http://localhost:5103"
   npm run dev
   ```

   bash:

   ```bash
   cd src/Monitoring.Web
   npm ci
   export VITE_BACKEND_URL=http://localhost:5103
   npm run dev
   ```

   Відкрийте http://localhost:5173.

### 3. Створіть хост і отримайте код реєстрації

Кожен агент належить до запису хоста, а хост реєструється одноразовим кодом, дійсним 30 хвилин.

- **У вебінтерфейсі:** відкрийте список хостів, оберіть **Create host**, введіть назву й скопіюйте код. Він
  показується лише один раз.
- **Або через API** (для варіанта B використовуйте порт 5103):

  PowerShell:

  ```powershell
  Invoke-RestMethod -Method Post http://localhost:8080/api/hosts -ContentType 'application/json' -Body '{"displayName":"web-01"}'
  ```

  bash:

  ```bash
  curl -X POST http://localhost:8080/api/hosts -H 'Content-Type: application/json' -d '{"displayName":"web-01"}'
  ```

  Поле `enrollmentCode` у відповіді і є кодом.

Втрачений або прострочений код замінюється на сторінці хоста або через `POST /api/hosts/{id}/enrollment-codes`.

### 4. Встановіть і зареєструйте агента

Агент має дві команди: `enroll --server <URL> --code <CODE>` обмінює код на власний токен агента, а `run` запускає
збирання й відправлення. Токен зберігається в каталозі стану агента: у файлі з правами 0600 на Linux і під захистом
DPAPI на Windows. Він ніколи не потрапляє в логи. Налаштування, як-от фільтр, допустимі похибки та інтервал
відправлення, описано в розділі 6 `ARCHITECTURE.md`.

**Варіант A: на вашій машині розробника.** Оберіть каталог стану, у який ви можете писати; типовий каталог
(`/var/lib/monitoring-agent` або `%ProgramData%\MonitoringAgent`) потребує прав адміністратора.

PowerShell:

```powershell
$env:Agent__StateDirectory = "$PWD\.agent-state"
dotnet run --project src/Monitoring.Agent -- enroll --server http://localhost:8080 --code <CODE>
dotnet run --project src/Monitoring.Agent -- run
```

bash:

```bash
export Agent__StateDirectory="$PWD/.agent-state"
dotnet run --project src/Monitoring.Agent -- enroll --server http://localhost:8080 --code <CODE>
dotnet run --project src/Monitoring.Agent -- run
```

Зупиніть його через Ctrl+C; перед виходом він надсилає останній пакет. Якщо на Windows бракує лічильників мережі або
CPU, лічильники продуктивності системи пошкоджені; їх відновлює `lodctr /R` у терміналі адміністратора.

**Варіант B: готовий контейнер з агентом Ubuntu.** Тестовий стек запускає власну базу даних, бекенд у Development і
агента на Ubuntu 24.04, який під час першого старту сам створює свій хост і реєструється:

```powershell
docker compose -f docker-compose.yml -f docker-compose.test.yml up --build -d
```

- Бекенд і вебінтерфейс: http://localhost:5103. Агент з'являється як хост `test-ubuntu`.
- Стек використовує власний проєкт (`monitoring-test`) і томи, тож не зачіпає даних основного стека.
- Зупинка: `docker compose -f docker-compose.yml -f docker-compose.test.yml down`; додайте `-v`, щоб видалити його
  дані.

У контейнері CPU і пам'ять описують віртуальну машину Docker, мережа охоплює лише власний інтерфейс контейнера, а
диск є файловою системою контейнера. Для реальних чисел використовуйте реальний хост.

**Варіант C: віддалений сервер, копіюванням опублікованого агента.**

Спершу зробіть бекенд доступним із цього сервера. Compose публікує його лише на `127.0.0.1:8080`; змініть запис
`ports` сервісу `backend` у `docker-compose.yml` (наприклад, на `"8080:8080"`) або поставте перед ним зворотний
проксі. Поза тестовою мережею використовуйте TLS, бо токен агента є обліковими даними.

1. Опублікуйте самодостатнього агента на своїй машині. На цільовому сервері .NET не потрібен:

   ```powershell
   dotnet publish src/Monitoring.Agent -c Release -r linux-x64 --self-contained -o out/agent-linux
   ```

   Для серверів Windows використовуйте `-r win-x64 -o out/agent-windows`.

2. Скопіюйте весь вихідний каталог на сервер, наприклад:

   ```powershell
   scp -r out/agent-linux user@server:/tmp/monitoring-agent
   ```

3. **На сервері Linux** встановіть агента під окремим користувачем і зареєструйте його:

   ```bash
   sudo mv /tmp/monitoring-agent /opt/monitoring-agent
   sudo useradd --system --home-dir /var/lib/monitoring-agent --shell /usr/sbin/nologin monitoring
   sudo install -d -m 700 -o monitoring /var/lib/monitoring-agent
   sudo -u monitoring /opt/monitoring-agent/Monitoring.Agent enroll --server http://<backend-host>:8080 --code <CODE>
   ```

   Потім запустіть його як сервіс systemd. Створіть `/etc/systemd/system/monitoring-agent.service`:

   ```ini
   [Unit]
   Description=Monitoring agent
   After=network-online.target
   Wants=network-online.target

   [Service]
   Type=notify
   User=monitoring
   ExecStart=/opt/monitoring-agent/Monitoring.Agent run
   Restart=on-failure

   [Install]
   WantedBy=multi-user.target
   ```

   ```bash
   sudo systemctl daemon-reload
   sudo systemctl enable --now monitoring-agent
   journalctl -u monitoring-agent -f
   ```

4. **На сервері Windows** скопіюйте `out/agent-windows` у `C:\monitoring-agent` і в PowerShell адміністратора
   зареєструйте агента та встановіть його як Windows Service:

   ```powershell
   C:\monitoring-agent\Monitoring.Agent.exe enroll --server http://<backend-host>:8080 --code <CODE>
   New-Service -Name MonitoringAgent -BinaryPathName '"C:\monitoring-agent\Monitoring.Agent.exe" run' -StartupType Automatic
   Start-Service MonitoringAgent
   ```

   Токен зберігається в `%ProgramData%\MonitoringAgent` під захистом DPAPI на рівні машини, тож обліковий запис
   сервісу може його прочитати. Сервіс пише лог у журнал подій Windows Application.

Протягом хвилини хост стає `Online` у вебінтерфейсі, і його графіки починають заповнюватися. Якщо агент зупиниться,
хост стане `Offline` через 120 с.

### 5. Запустіть тести

```powershell
dotnet test tests/Monitoring.Tests.Unit
```

Тести бекенду запускають контейнер TimescaleDB, тому Docker має бути запущений.

```powershell
cd src/Monitoring.Web
npm test
```

```powershell
python -m unittest discover -s analytics/tests
```

Сам аналіз трафіку, на датасеті й на GitHub-hosted раннерах, описано в `analytics/README-UA.md` і
`.github/workflows/README-UA.md`.

## Приклади API

Повний перелік ендпоінтів наведено в розділі 3 `ARCHITECTURE.md`; у Development бекенд також віддає Swagger UI.

**POST /api/hosts** створює хост і повертає перший код реєстрації:

```json
{ "displayName": "web-01" }
```

Відповідь:

```json
{ "hostId": "0193a5c2-...", "enrollmentCode": "<CODE>", "expiresAt": "2026-12-12T10:30:00+00:00" }
```

**POST /api/agent/enroll** обмінює код на токен агента (це робить команда `enroll` агента):

```json
{ "code": "<CODE>", "hostname": "web-01", "osFamily": "Linux", "osVersion": "Ubuntu 24.04", "agentVersion": "1.0.0" }
```

Відповідь: `{ "hostId": "0193a5c2-...", "token": "mst_..." }`. Токен повертається лише один раз.

**POST /api/agent/batches** приймає бінарний пакет із заголовком `Authorization: Bearer mst_...`; відповідь `202`
для нового пакета і `200` для повтору.

**GET /api/hosts** повертає список хостів:

```json
[{ "id": "0193a5c2-...", "displayName": "web-01", "hostname": "web-01", "osFamily": "Linux", "status": "Online", "lastSeenAt": "2026-12-12T10:05:12+00:00" }]
```

**GET /api/hosts/{id}/metrics/{kind}?from=&to=&maxPoints=** повертає серію для графіка:

```json
{ "kind": "cpu.usage", "unit": "%", "instance": "", "bucketSeconds": 8, "points": [{ "ts": "2026-12-12T10:00:00+00:00", "value": 3.4 }] }
```

Також є `POST /api/hosts/{id}/enrollment-codes`, `POST /api/hosts/{id}/revoke`, `POST /api/hosts/{id}/archive`,
`POST /api/hosts/{id}/unarchive`, `DELETE /api/hosts/{id}` і `GET /api/hosts/{id}/metrics/latest`.

## Інструкція для користувача

1. **Список хостів** (Hosts): назва, ім'я машини, ОС, статус і час останньої активності кожного хоста; пошук і
   фільтр за статусом. Кнопка **Create host** відкриває діалог створення хоста.
2. **Створення хоста:** введіть назву й натисніть Create. Діалог один раз показує код реєстрації (дійсний 30 хвилин) і
   готову команду `enroll` для агента. Хост має статус `Pending`, доки агент не зареєструється.
3. **Сторінка хоста:** відомості про хост, картки поточних значень п'яти метрик і графіки з вибором проміжку від
   15 хвилин до 7 діб. Пауза в даних показується розривом графіка.
4. **Небезпечні дії** внизу сторінки хоста: **Revoke** відкликає токен агента (статус `Revoked`), **Archive** ховає
   хост зі списку зі збереженням даних, **Delete** остаточно видаляє хост і всі його дані після введення точної назви.
5. **Archived:** список архівованих хостів, звідки хост можна повернути.

## Скриншоти

| Екран | Файл |
|---|---|
| Список хостів зі статусами | ![Список хостів](docs/screenshots/main-page.png) |
| Код реєстрації і команда для агента | ![Код реєстрації](docs/screenshots/enrollment-modal.png) |
| Хост до реєстрації агента | ![Pending](docs/screenshots/pending-host.png) |
| Сторінка хоста з поточними значеннями | ![Сторінка хоста](docs/screenshots/online-host-top.png) |
| Графіки метрик | ![Графіки](docs/screenshots/host-charts-1.png) |
| Небезпечні дії | ![Небезпечні дії](docs/screenshots/danger-zone.png) |
| Архівовані хости | ![Архів](docs/screenshots/archived-page.png) |

## Проблеми і рішення

| Проблема | Рішення |
|---|---|
| Вебінтерфейс порожній або API повертає 404 на `/api/hosts` | Залиште `ASPNETCORE_ENVIRONMENT=Development` у `.env`: ендпоінти хостів існують лише в Development |
| `enroll` повертає помилку коду | Код діє 30 хвилин і використовується один раз; видайте новий на сторінці хоста |
| Агент отримує 401 і зупиняє відправлення | Токен відкликано; зареєструйте агента знову новим кодом, черга пакетів збережеться |
| Хост став `Offline` | Агент не надсилав даних понад 120 с; перевірте сервіс агента (`journalctl -u monitoring-agent` або журнал подій Windows) |
| На Windows бракує метрик CPU або мережі | Пошкоджені лічильники продуктивності; виконайте `lodctr /R` у терміналі адміністратора |
| Агент на іншому сервері не з'єднується з бекендом | Compose публікує бекенд лише на `127.0.0.1:8080`; змініть `ports` або поставте зворотний проксі |
| Тести бекенду падають на старті | Запустіть Docker: тести піднімають контейнер TimescaleDB |

## Обмеження

- **Вхід користувачів ще не реалізовано.** Вхід користувачів і ролі `Admin` та `Viewer` ще не побудовано. Доки їх
  немає, ендпоінти хостів і метрик, а з ними й вебінтерфейс, існують лише в Development. Відкривайте такий сервер лише
  в довіреній мережі.
- **TLS за замовчуванням немає.** Агент і бекенд спілкуються через HTTP, тому токен агента в заголовку `Authorization`
  і телеметрія передаються незашифрованими. Поза тестовою мережею поставте перед бекендом зворотний проксі з TLS або
  увімкніть HTTPS.
- **Умови дослідження.** Live-числа отримано з одного добового прогону на кожну ОС на віртуальних машинах GitHub
  Actions із синтетичним навантаженням, а не на виробничих серверах; трейси датасету синтетичні. Головні числа
  наведено для похибки 1 % від діапазону кожної метрики, а реальний агент використовує абсолютні межі. Враховуються
  лише тіла HTTP-запитів.

## Використані джерела

- Документація .NET: Worker Services, ASP.NET Core Minimal API (Microsoft Learn)
- Документація React і MUI
- Документація TimescaleDB і PostgreSQL
- Документація Docker Compose і GitHub Actions
- T. Pelkonen et al. Gorilla: a fast, scalable, in-memory time series database. VLDB, 2015
- H. Elmeleegy et al. Online piece-wise linear approximation of numerical streams with precision guarantees. VLDB, 2009
- I. Lazaridis, S. Mehrotra. Capturing sensor-generated time series with quality guarantees. ICDE, 2003
- RFC 6750 (Bearer Token Usage), RFC 9562 (UUID)

## Ліцензія

Код, документація і датасети поширюються за ліцензією MIT, див. [`LICENSE`](LICENSE).
