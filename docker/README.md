# KartFootball Dedicated Server Docker

This folder dockerizes the Linux headless Unity build already present on the
dedicated server.

Expected server layout:

```text
~/tesi/Football/
├── config/server_config.json
├── results/
│   ├── HumanFeedbackCSVs/
│   └── ServerSideCSVs/
├── Server/
│   ├── Build/KartFootballServer.x86_64
│   └── Logs/
└── docker/
```

Build and run from `~/tesi/Football/docker`:

```bash
cp .env.example .env
docker compose build
docker compose up -d
```

Useful commands:

```bash
docker compose logs -f
docker compose down
docker compose restart
```

Published ports:

- `7778/udp`: Unity Netcode / game server.
- `8086/tcp`: local WebUI.

Persistent host folders:

- `../config` is mounted read-only at `/app/config`.
- `../results` stores server telemetry and human feedback CSVs.
- `../Server/Logs` stores the Unity server log.

The container starts the build with:

```bash
/app/Server/Build/KartFootballServer.x86_64 \
  -batchmode \
  -nographics \
  -server \
  -config /app/config/server_config.json \
  -logFile /app/Server/Logs/football_server.log
```

If you test locally with a build folder named `Build` instead of `Server/Build`,
set this in `.env`:

```bash
SERVER_BUILD_DIR=Build
```
