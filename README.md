# KartFootball

KartFootball is a Unity vehicular football prototype used to study server-side AI takeover under degraded network conditions. The project combines Netcode for GameObjects, Unity ML-Agents policies, a dedicated Linux server build, a local WebUI for experiment control, server-side telemetry, and post-match feedback analysis.

The prototype extends the earlier KartSim racing setup from a track-following task to an open-ended 1v1/2v2 football task involving ball interaction, passes, shots, goals, collisions, teammate/opponent context, network degradation, and AI takeover.

## Main Features

- Server-authoritative Unity multiplayer with Netcode for GameObjects.
- Dedicated headless server mode for Ubuntu Server.
- WebUI for runtime configuration and blind-test orchestration.
- Simulated packet loss and latency.
- AI takeover when human input becomes stale.
- ML-Agents policies for AI-controlled players and takeover behaviour.
- Server-side telemetry CSV logging.
- Human post-match feedback CSV logging.
- Python analysis pipeline for objective metrics, subjective scores, takeover windows, and lateral impact on other players.
- Docker support for reproducible dedicated-server experiments.

## Repository Layout

```text
Assets/Scripts/
  Arena/                Arena construction
  Deploy/               Dedicated server bootstrap, WebUI, blind-test flow
  Gameplay/             Match rules, goals, team state, ball logic
  Network/              Networked karts, agents, roster spawning
  Telemetry/            CSV logging, feedback, football metrics
  Training/             ML-Agents training environment

config/                 ML-Agents training YAML files
docker/                 Dedicated-server Docker setup
Metrics/                Python analysis scripts
results/                Training output and analysis output
elaborato/              Thesis LaTeX files
```

## Requirements

For Unity development:

- Unity version matching the project install.
- Netcode for GameObjects.
- Unity ML-Agents.
- Linux dedicated server build support if producing server builds.

For Python analysis/training utilities:

```powershell
python -m venv .venv
.\.venv\Scripts\pip install -r requirements.txt
```

On Linux:

```bash
python3 -m venv .venv
source .venv/bin/activate
pip install -r requirements.txt
```

## Training

Training configurations are stored in `config/`.

Example:

```bash
mlagents-learn config/football_bc.yaml --run-id football_bc_touch_ball
mlagents-learn config/football_ppo_touch_ball.yaml --run-id football_ppo_touch_ball
mlagents-learn config/football_selfplay_1v1.yaml --run-id football_selfplay_1v1
mlagents-learn config/football_selfplay_2v2_teamplay.yaml --run-id football_selfplay_2v2_teamplay
```

The training pipeline uses behavioral cloning initialization followed by PPO curriculum/self-play stages. Generated training runs are stored under `results/`.

## Dedicated Server

The server bootstrap reads a JSON config from:

```text
config/server_config.json
```

Default runtime values include:

```json
{
  "run_id": "default_run",
  "experiment_name": "football_bad_network_with_takeover",
  "server_port": 7778,
  "web_admin_port": 8086,
  "auto_start_server": true,
  "reject_late_clients": true,
  "minimum_clients_to_start": 1,
  "auto_start_delay_seconds": 5.0,
  "blind_test_enabled": false,
  "auto_start_blind_test": false,
  "blind_test_random_seed": -1,
  "blind_test_repeat_batches": false,
  "blind_test_scenarios": [
    "normal",
    "bad_without_takeover",
    "bad_with_takeover"
  ],
  "packet_loss": 0.35,
  "min_latency": 0.10,
  "max_latency": 0.45,
  "takeover_after_seconds": 0.35,
  "recovery_hold_seconds": 0.75,
  "min_initial_stable_seconds": 2.0,
  "max_initial_stable_seconds": 5.0,
  "min_stable_seconds": 6.0,
  "max_stable_seconds": 14.0,
  "min_degraded_seconds": 4.0,
  "max_degraded_seconds": 8.0
}
```

Manual server launch on Ubuntu:

```bash
./Server/Build/KartFootballServer.x86_64 \
  -batchmode \
  -nographics \
  -server \
  -config config/server_config.json \
  -logFile Server/Logs/football_server.log
```

Ports:

- `7778/udp`: Unity Netcode game server.
- `8086/tcp`: local WebUI.

Logs:

```bash
tail -f Server/Logs/football_server.log
```

## Docker Deployment

The `docker/` folder contains a reproducible wrapper for the Linux headless build.

Expected server layout:

```text
~/tesi/Football/
  config/server_config.json
  results/
  Server/Build/KartFootballServer.x86_64
  Server/Logs/
  docker/
```

Run:

```bash
cd ~/tesi/Football/docker
cp .env.example .env
docker compose build
docker compose up -d
```

Follow logs:

```bash
docker compose logs -f
tail -f ~/tesi/Football/Server/Logs/football_server.log
```

Stop:

```bash
docker compose down
```

The WebUI is available on the local network at:

```text
http://SERVER_IP:8086
```

## Telemetry and Feedback

Server telemetry is written to:

```text
results/ServerSideCSVs/
```

Human feedback is written to:

```text
results/HumanFeedbackCSVs/
```

Telemetry includes:

- Network state: latency, packet loss, dropped/received inputs.
- Takeover state: activation count, active duration, control source.
- Movement: speed, displacement, distance travelled, stuck events.
- Football performance: touches, meaningful touches, passes, goals, shots, possession losses.
- Collision metrics: wall/opponent/teammate/ball collisions, direct collisions with degraded karts, direct collisions with takeover-controlled karts.
- Human/takeover split metrics for events produced under each control source.

## Analysis

Run the analysis pipeline:

```powershell
.\.venv\Scripts\python.exe Metrics\analyze_football_logs.py `
  --log-dir results\ServerSideCSVs `
  --feedback-dir results\HumanFeedbackCSVs `
  --out-dir results\Analysis `
  --takeover-proximity-radius 12 `
  --include-ai
```

Remote/server-share example:

```powershell
.\.venv\Scripts\python.exe Metrics\analyze_football_logs.py `
  --log-dir "\\192.168.1.11\FootballResults\ServerSideCSVs" `
  --feedback-dir "\\192.168.1.11\FootballResults\HumanFeedbackCSVs" `
  --out-dir results\Analysis `
  --takeover-proximity-radius 12 `
  --include-ai
```

Main outputs:

```text
results/Analysis/all_samples_enriched.csv
results/Analysis/match_kart_summary.csv
results/Analysis/degraded_window_summary.csv
results/Analysis/takeover_window_summary.csv
results/Analysis/lateral_takeover_impact.csv
results/Analysis/lateral_takeover_impact_summary.csv
results/Analysis/feedback_enriched.csv
results/Analysis/scenario_summary.csv
results/Analysis/scenario_feedback_summary.csv
results/Analysis/scenario_comparison.csv
results/Analysis/charts/
```

The analysis derives subjective composite scores aligned with the KartSim analysis:

- `subjective_seamlessness`
- `subjective_agency`
- `subjective_driving_qoe`

It also computes lateral takeover impact, measuring how takeover-controlled karts affect nearby teammates and opponents.

## Notes

- The WebUI is intended for local-network use.
- Keep `results/` mounted or backed up during experiments.
- Generated Unity folders such as `Library/`, `Temp/`, `Build/`, and `Logs/` are ignored by Git.
