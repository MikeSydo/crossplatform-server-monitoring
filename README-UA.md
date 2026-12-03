# Кросплатформна система моніторингу серверів зі скороченням телеметрії на боці джерела

[English version](README.md)

Система моніторингу з агентом, який встановлюється на кожен сервер, і центрального вебзастосунку:
контролер з вебінтерфейсом і зареєстровані агенти. Агент раз на секунду збирає метрики CPU, пам'яті, диска й мережі
на Linux і Windows, **скорочує телеметрію на самому сервері перед відправленням**, а бекенд зберігає її в PostgreSQL
з TimescaleDB і показує у вебінтерфейсі.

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
| Датасет, 30 днів | idle | 7,17 МБ/добу | 0,86 МБ/добу | 88,0 % | 1 % від діапазону |
| Датасет, 30 днів | load | 7,17 МБ/добу | 1,85 МБ/добу | 74,3 % | 1 % від діапазону |
| Live Linux, 24 години | idle | 7,21 МБ/добу | 1,74 МБ/добу | 75,9 % | 1 % від діапазону |
| Live Linux, 24 години | load | 7,21 МБ/добу | 0,99 МБ/добу | 86,3 % | 1 % від діапазону |
| Live Windows, 24 години | idle | 7,21 МБ/добу | 0,72 МБ/добу | 90,0 % | 1 % від діапазону |
| Live Windows, 24 години | load | 7,21 МБ/добу | 0,90 МБ/добу | 87,5 % | 1 % від діапазону |

Live-рядки отримано з добового прогону на реальних GitHub-hosted серверах Linux і Windows. При прямому вимірюванні
між raw- і swing-агентом на тому самому сервері swing-агент надіслав на 88–93 % менше байтів. Усі таблиці, по кожній
метриці й конфігурації, наведено в [`Result_Log.md`](Result_Log.md).

## Документація

| Документ | Що в ньому |
|---|---|
| [`ARCHITECTURE.md`](ARCHITECTURE.md) | Складові системи, автентифікація агентів, ендпоінти, потоки даних, база даних, конфігурація |
| [`TELEMETRY_PIPELINE.md`](TELEMETRY_PIPELINE.md) | Як агент скорочує свій трафік: збирання, фільтри, якорі, Gorilla, формат пакета і як бекенд відновлює сигнал |
| [`analytics/README-UA.md`](analytics/README-UA.md) | Аналіз трафіку: що він вимірює і як запустити його на датасеті |
| [`.github/workflows/README-UA.md`](.github/workflows/README-UA.md) | CI-воркфлоу і як запустити добовий live-тест на реальних серверах Linux і Windows |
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

## Як запустити

### Що потрібно

| Інструмент | Для чого |
|---|---|
| Docker (Docker Desktop на Windows) | база даних, образ сервера, контейнер з агентом Ubuntu, тести бекенду |
| .NET 10 SDK | збирання та локальний запуск бекенду й агента |
| Node.js 24 | локальний запуск вебінтерфейсу |
| Python 3.12 або новіший | лише аналіз трафіку (`analytics/`) |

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

Сам аналіз трафіку, на датасеті й на реальних серверах, описано в `analytics/README-UA.md` і
`.github/workflows/README-UA.md`.
