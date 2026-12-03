# VGoalsPlanner — демостенд и инструкция по тестам

- Дата: 2026-12-03
- Назначение: отдельный стенд для ручных проверок UI и пересъёмки UserGuide
  (`../userguide/UserGuide.md`).
- Секреты и шаблон запроса: `test_data_sensitive.md` (в git не попадает).
- Статус на момент проверки: порты `5173`, `5016`, `5174`, `5017` не слушались —
  стенд нужно поднять. База `vgplanner_demo` должна быть в `postgres_db`.

---

## 1. Паспорт стенда

| Параметр | Значение |
|---|---|
| Приложение | VGoalsPlanner |
| Назначение | проверка UI, скриншоты и UserGuide на вымышленных данных |
| БД | `vgplanner_demo` (отдельная от рабочей `vgplannerdb`) |
| СУБД | PostgreSQL 18 + pgvector, контейнер `postgres_db` |
| Хост / порт БД | `localhost:5432` (из контейнера — `host.docker.internal:5432`) |
| Пользователь БД | `postgres` |
| Пароль БД | `VPOSTGRES_PWD` в `D:\Family\Developer\VDocker\.env` |
| UI | `http://localhost:5174` |
| API | `http://localhost:5017` |
| Keycloak | `http://localhost:8083`, realm `VEco` |
| Клиент / роль | `vgplanner` / `Owner` |
| Демо-пользователь | `ivattest` (как в текущих скриншотах) |
| VStorage | `http://localhost:5190` (общий; вложения идут в рабочее хранилище) |
| Рабочие порты, которые нельзя занимать | UI `5173`, API `5016` |
| Рабочая БД, которую нельзя менять | `vgplannerdb` |

> В UserGuide порты не зафиксированы. `5174/5017` — свободные порты для отдельного
> стенда, чтобы не пересекаться с рабочим. Если старый стенд поднимали на стандартных
> `5173/5016`, можно использовать их, но тогда он пересекается с рабочим.

---

## 2. Порты и сеть

| Что | Адрес | Публикация |
|---|---|---|
| UI | `http://localhost:5174` | `127.0.0.1:5174 → 80` |
| API | `http://localhost:5017` | `127.0.0.1:5017 → 8080` |
| API без токена | `http://localhost:5017/api/VTasks` | ожидается `401` |
| Keycloak | `http://localhost:8083` | общий `keycloak-server` |
| PostgreSQL | `localhost:5432` | общий `postgres_db` |
| VStorage | `http://localhost:5190` | общий `vstorage-api` |

Если UI запускается **из исходников** (`npm run dev`), Vite-прокси жёстко смотрит
на `http://localhost:5016` (см. `VGoalsPlanner.UIReact/vite.config.ts`). Для API на
`5017` нужен либо Docker-образ UI, либо правка `vite.config.ts`. В Docker-образе UI
nginx сам проксирует `/api` в `vgplanner-api:8080`.

Для UI на `5174` в клиенте `vgplanner` в Keycloak нужно аддитивно добавить:

- Valid redirect URIs: `http://localhost:5174/*`
- Valid post logout redirect URIs: `http://localhost:5174/*`
- Web origins: `http://localhost:5174`

Существующие `http://localhost:5173/*` и боевые URI не удалять.

---

## 3. База

### Проверить, что база есть

```powershell
docker exec postgres_db psql -U postgres -Atc "select datname from pg_database where datname='vgplanner_demo'"
```

Ожидается `vgplanner_demo`. Если пусто — создать:

```powershell
docker exec postgres_db psql -U postgres -c "CREATE DATABASE vgplanner_demo;"
```

Схему создают EF Core migrations при старте API (окружение `Docker`, не `Production`).
Отдельный `dotnet ef database update` не обязателен.

### Подключение

Строка для API:

```text
Host=localhost;Port=5432;Database=vgplanner_demo;Username=postgres;Password=<VPOSTGRES_PWD>
```

Из контейнера API:

```text
Host=host.docker.internal;Port=5432;Database=vgplanner_demo;Username=postgres;Password=<VPOSTGRES_PWD>
```

Пароль не хранить в этом файле — только в `test_data_sensitive.md` или в переменной
окружения.

---

## 4. Таблицы

Все имена — PascalCase; в SQL их нужно брать в двойные кавычки:
`SELECT * FROM "VGoals";`.

| Таблица | Назначение | Ключевые поля |
|---|---|---|
| `VUsers` | пользователи | `UserId` (uuid, PK), `UserName` |
| `VGoals` | дерево целей | `Id`, `ParentGoalId`, `UserId`, `Title`, `Status`, `Priority`, `OrderIndex`, `IsDeleted` |
| `VTasks` | задачи | `Id`, `GoalId`, `UserId`, `Title`, `Status`, `Priority`, `Deadline`, `ElaborationLevel`, `Tags` (jsonb), `Links` (jsonb), `RecurrenceDays`, `OrderIndex`, `IsDeleted` |
| `VDays` | календарные дни | `Id`, `UserId`, `Date`, `SpecialNote`; уникально `(UserId, Date)` |
| `VDayVTasks` | план дня | `VDayId`, `VTaskId` (составной PK), `IsActive`, `OrderIndex` |
| `VTaskLogs` | журнал работы | `Id`, `VTaskId`, `DayId`, `CreatedByUserId`, `Note`, `TimeSpentMinutes`, `OldStatus`, `NewStatus`, `Attachments` (jsonb) |
| `VTaskAttachments` | вложения задач | `Id`, `VTaskId`, `UserId`, `FileName`, `ContentType`, `SizeBytes`, `StorageKey`, `StorageObjectId` |
| `VNotifications` | напоминания | `Id`, `DayId`, `UserId`, `Title`, `Description`, `Deadline`, `IsRead`, `IsCompleted` |
| `VDayStatistics` | снимки статистики | `Id`, `UserId`, `Date`, `GoalsTotal`, `TasksNew`, `TasksInProgress`, `TasksCompleted`, `TasksOnHold`, `TasksCancelled` |
| `AuditLogs` | аудит изменений | `Id`, `EntityType`, `EntityId`, `Action`, `UserId`, `Timestamp`, `ChangesJson` |
| `__EFMigrationsHistory` | служебная таблица EF | не редактировать вручную |

Связи:

- `VTasks.GoalId → VGoals.Id`
- `VGoals.ParentGoalId → VGoals.Id` (self-reference)
- `VDayVTasks.VDayId → VDays.Id`, `VDayVTasks.VTaskId → VTasks.Id`
- `VTaskLogs.VTaskId → VTasks.Id`, `VTaskLogs.DayId → VDays.Id`
- `VTaskAttachments.VTaskId → VTasks.Id`
- `VNotifications.DayId → VDays.Id`
- `VDayStatistics.UserId → VUsers.UserId`

Быстрые проверки:

```sql
SELECT count(*) FROM "VGoals";
SELECT count(*) FROM "VTasks";
SELECT count(*) FROM "VDays";
SELECT count(*) FROM "VTaskLogs";
SELECT "UserId", "UserName" FROM "VUsers";
```

---

## 5. Пользователь и вход

| Параметр | Значение |
|---|---|
| Realm | `VEco` |
| Клиент | `vgplanner` |
| Логин | `ivattest` |
| Роль | клиентская роль `vgplanner` → `Owner` |
| Пароль | в `test_data_sensitive.md` / выдан владельцу в чате |
| Вход | `http://localhost:5174` |

`VUsers.UserId` — это Keycloak `sub`, а не логин. Если данные в `vgplanner_demo`
принадлежат `ivattest`, входить нужно им. Новый пользователь (`vgplanner.demo`)
старые строки не увидит без перепривязки `UserId` или повторного seed.

---

## 6. Запуск стенда

Стенд можно поднять двумя способами.

### 6.1. Docker-образы (рекомендуется)

Нужны образы `vapps/vgplanner-api` и `vapps/vgplanner-ui` (локальная сборка,
UI собран с `http://localhost:8083/realms/VEco`). Боевые `vapps-vds/*` для локального
стенда не подходят: у них другой OIDC authority.

```powershell
docker network create vgplanner-demo-net 2>$null

# API: 5017 -> 8080, в сети demo, с alias vgplanner-api (его ждёт nginx UI)
docker run -d --name vgplanner-demo-api `
  --network vgplanner-demo-net --network-alias vgplanner-api `
  --restart unless-stopped `
  -p 127.0.0.1:5017:8080 `
  -e "ConnectionStrings__GoalPlannerDbConnection=Host=host.docker.internal;Port=5432;Database=vgplanner_demo;Username=postgres;Password=<VPOSTGRES_PWD>" `
  -e "Authentication__Authority=http://localhost:8083/realms/VEco" `
  -e "Authentication__InternalAuthority=http://host.docker.internal:8083" `
  -e "Authentication__RequireHttpsMetadata=false" `
  -e "VStorage__BaseUrl=http://host.docker.internal:5190" `
  -e "VStorage__ClientSecret=<VGPLANNER_VSTORAGE_CLIENT_SECRET>" `
  vapps/vgplanner-api

# UI: 5174 -> 80
docker run -d --name vgplanner-demo-ui `
  --network vgplanner-demo-net `
  --restart unless-stopped `
  -p 127.0.0.1:5174:80 `
  vapps/vgplanner-ui
```

Значения `<...>` брать из `test_data_sensitive.md`; в команды и логи их не печатать.

Проверка:

```powershell
curl.exe -s -o NUL -w "ui=%{http_code}`n"   http://localhost:5174/
curl.exe -s -o NUL -w "api=%{http_code}`n"  http://localhost:5017/api/VTasks
```

Ожидается UI `200`, API `401` без токена.

### 6.2. Из исходников

```powershell
cd D:\Family\Developer\VGoalsPlanner

$env:ConnectionStrings__GoalPlannerDbConnection = "Host=localhost;Port=5432;Database=vgplanner_demo;Username=postgres;Password=<VPOSTGRES_PWD>"
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --project VGoalsPlanner.API --urls http://localhost:5017
```

UI — отдельно; Vite-прокси по умолчанию смотрит на `5016`, поэтому для `5017`
нужно либо поднять API на `5016`, либо поправить `vite.config.ts`.

---

## 7. Проверки

### 7.1. Смоук

| Проверка | Ожидание |
|---|---|
| `GET http://localhost:5174/` | `200` |
| `GET http://localhost:5017/api/VTasks` без токена | `401` |
| Вход `ivattest` через Keycloak | успешный, роль `Owner` принята |
| `GET /api/version` | `200`, версия и commit |
| БД `vgplanner_demo` | существует, миграции применены |

### 7.2. Ручные сценарии UserGuide

1. **Планирование**: пустой день, переключение День/Неделя/Месяц, кнопки `+T`, `+A`, `+N`.
2. **Цели и задачи**: пустое дерево, «+ Новая цель», дочерние цели, «Показать завершенные».
3. **Создание цели**: название, описание, приоритет, «Создать».
4. **Создание задачи**: название, описание, проработанность, дедлайн, оценка, теги, «Добавить».
5. **Планирование**: задача появляется в дне, статус, «Активна», активные задачи справа.
6. **История**: журнал задачи, заметка, потраченное время, смена статуса, сводка дня.
7. **Статистика**: строка «Сейчас», снимки по дням, «Показать ещё».
8. **Поиск**: список, фильтры по тегу/статусу/приоритету/проработанности.
9. **Вложения**: загрузка/скачивание/удаление (VStorage `5190`).

Скриншоты — 1600×1000; GIF — 10–15 с, 8–12 fps, 1280×720, < 8 МБ.
Не показывать пароли, токены и реальные данные.

---

## 8. Обслуживание

| Операция | Команда |
|---|---|
| Состояние | `docker ps --filter name=vgplanner-demo` |
| Логи API | `docker logs -f --tail 100 vgplanner-demo-api` |
| Логи UI | `docker logs -f --tail 100 vgplanner-demo-ui` |
| Рестарт | `docker restart vgplanner-demo-api vgplanner-demo-ui` |
| Остановить | `docker stop vgplanner-demo-api vgplanner-demo-ui` |
| Поднять | `docker start vgplanner-demo-api vgplanner-demo-ui` |
| Удалить контейнеры | `docker rm -f vgplanner-demo-api vgplanner-demo-ui` |

После пересоздания только API UI обычно не требует рестарта: в nginx VGoals есть
`resolver 127.0.0.11`. Если UI всё же отдаёт 502/401 — `docker restart vgplanner-demo-ui`.

### Сброс демо-БД (осторожно)

Удаляет **только** `vgplanner_demo`; рабочую `vgplannerdb` не трогать.

```powershell
docker exec postgres_db psql -U postgres -c "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname='vgplanner_demo'"
docker exec postgres_db psql -U postgres -c "DROP DATABASE IF EXISTS vgplanner_demo"
docker exec postgres_db psql -U postgres -c "CREATE DATABASE vgplanner_demo"
docker restart vgplanner-demo-api
```

Перед сбросом сделать дамп, если данные ещё нужны:

```powershell
docker exec postgres_db pg_dump -U postgres -Fc -d vgplanner_demo > D:\Family\Developer\VDocker\backup\vgplanner_demo.dump
```

---

## 9. Частые проблемы

| Симптом | Причина / решение |
|---|---|
| UI `502` | API не поднялся или UI в другой сети; проверь `vgplanner-api` alias и `docker logs`. |
| API `401` после входа | Не совпал `Authority`/`InternalAuthority` или redirect URI в Keycloak. |
| `relation "..." does not exist` | API не применил миграции; проверь `ASPNETCORE_ENVIRONMENT` и лог старта. |
| `database "vgplanner_demo" does not exist` | Создать БД (см. §3) и перезапустить API. |
| Порт занят | Рабочий стенд на `5173/5016`; для demo использовать `5174/5017`. |
| Вложения `503` | VStorage `5190` недоступен; проверь контейнер и `VStorage__BaseUrl`. |

---

## 10. Передача

Готовый блок для оператора/агента — в `test_data_sensitive.md` (там же пароли и
строка подключения). В этот файл секреты не вставлять.

Короткая версия:

```text
PRODUCT: VGoalsPlanner
PROJECT_ROOT: D:\Family\Developer\VGoalsPlanner
ARTIFACTS_ROOT: D:\Family\Developer\VGoalsPlanner\docs\userguide
DB_NAME: vgplanner_demo
API_PORT: 5017
UI_PORT: 5174
PUBLIC_HOST: localhost
IDP: Keycloak, REALM: VEco, CLIENT_ID: vgplanner, REQUIRED_ROLE: Owner
DEMO_USER: ivattest
DESKTOP_VIEWPORT: 1600x1000
GIF_SPEC: 10-15s, 8-12 fps, 1280x720, < 8 MB
```

---

## 11. Безопасность

- `test_data_sensitive.md` исключён из git по вхождению `data_sensitive` в имя.
- Пароли и client secret — только в `test_data_sensitive.md` / переменных окружения.
- В скриншотах, GIF и логах не должно быть токенов и заполненных полей пароля.
- Данные только вымышленные; рабочую `vgplannerdb` и рабочие контейнеры не трогать.
- VStorage общий: вложения попадут в рабочее хранилище; для полной изоляции нужен
  отдельный demo-VStorage с своими `data`/`keys`.
