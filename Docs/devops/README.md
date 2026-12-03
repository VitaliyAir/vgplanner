# VGoalsPlanner — DevOps

Папка: `docs/devops`. Здесь локальная сборка и релиз VGoalsPlanner.
Общий движок релиза — `..\..\..\VDocker\scripts\release.ps1` (`-App vgplanner`).

## Что нужно

- Docker Desktop с Linux-контейнерами.
- .NET 10 SDK — если собирать API вне Docker.
- Node 22 — если собирать UI вне Docker.
- PostgreSQL `postgres_db` на `localhost:5432` (база `vgplannerdb`).
- Keycloak `keycloak-server` на `localhost:8083` (realm `VEco`).

## Локальная сборка и запуск

Из папки `VDocker`:

```powershell
cd D:\Family\Developer\VDocker

# VStorage + VGoalsPlanner (API и UI)
docker compose --profile vgplanner up -d --build

# Только пересобрать образы
docker compose -f docker-compose.yml -f docker-compose.server.yml --profile vgplanner build vgplanner-api vgplanner-ui

# Остановить
docker compose --profile vgplanner down
```

| Что | Адрес |
|---|---|
| VGoalsPlanner UI | http://localhost:5173 |
| VGoalsPlanner API | http://localhost:5016 |
| Версия API | http://localhost:5016/api/version |
| VStorage API | http://localhost:5190 |

Порты и секреты — в `VDocker\.env` (`VGPLANNER_API_PORT`, `VGPLANNER_DB`, ...).

Без Docker:

```powershell
cd D:\Family\Developer\VGoalsPlanner
dotnet build VGoalsPlanner.API\VGoalsPlanner.API.csproj -c Release
dotnet run --project VGoalsPlanner.API
cd VGoalsPlanner.UIReact
npm ci
npm run dev
```

## Релиз одной командой

```powershell
cd D:\Family\Developer\VGoalsPlanner

.\docs\devops\script.ps1              # API и UI: 1.0.3 -> 1.0.4, UI 1.0.4 -> 1.0.5
.\docs\devops\script.ps1 -Target api   # только API
.\docs\devops\script.ps1 -Target ui    # только UI
.\docs\devops\script.ps1 -Part minor
.\docs\devops\script.ps1 -SkipBump
.\docs\devops\script.ps1 -SkipBuild
.\docs\devops\script.ps1 -DryRun
```

Скрипт:

1. Инкрементит `VGoalsPlanner.API\version.txt` и/или `VGoalsPlanner.UIReact\version.txt`.
2. Собирает `vapps-vds/vgplanner-api` и/или `vapps-vds/vgplanner-ui`.
3. Ставит теги `:latest` и `:<версия>`.
4. Сохраняет архив в `VDocker\releases\vapps-vgplanner-<версия>.tar`
   (если версии разные — `vapps-vgplanner-api<a>-ui<u>.tar`).
5. Печатает `ssh`/`scp`/`docker load`/`compose up` и проверку `curl`.

> Старый `scripts\release.ps1` остаётся для совместимости (он делает то же через
> `bump-version.ps1`, но пишет `vapps-<версия>.tar`). Новый единый путь — этот
> `docs\devops\script.ps1`.

## Деплой на VDS

```bash
ssh devops@155.212.168.28 "mkdir -p ~/vapps/releases"
scp -i ~/.ssh/vds_ed25519 VDocker/releases/vapps-vgplanner-1.0.4.tar devops@155.212.168.28:~/vapps/releases/
ssh devops@155.212.168.28 "docker load -i ~/vapps/releases/vapps-vgplanner-1.0.4.tar && cd ~/vapps/deploy && docker compose up -d --force-recreate --pull never --no-build vgplanner-api vgplanner-ui"
```

Проверка:

```bash
curl -fsS https://planner.155-212-168-28.sslip.io/api/version
```

## Важно

- API и UI версионируются отдельно; при `-Target both` обе версии инкрементятся.
- Версия API — в `GET /api/version`; версия UI — в подписи шапки и в labels образа.
- Секреты — только в `VDocker\.env`; скрипт их не читает и не печатает.
- Архивы образов в git не коммитить: `VDocker\releases\` — локальная папка.
