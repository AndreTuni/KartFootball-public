FROM ubuntu:22.04

RUN apt-get update && apt-get install -y --no-install-recommends \
    ca-certificates \
    libasound2 \
    libcurl4 \
    libgcc-s1 \
    libglib2.0-0 \
    libnss3 \
    libpulse0 \
    libstdc++6 \
    libx11-6 \
    libxcursor1 \
    libxext6 \
    libxi6 \
    libxinerama1 \
    libxrandr2 \
    libxrender1 \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app

ARG SERVER_BUILD_DIR=Server/Build
COPY ${SERVER_BUILD_DIR}/ /app/Server/Build/

RUN chmod +x /app/Server/Build/KartFootballServer.x86_64 \
    && mkdir -p /app/config \
    && mkdir -p /app/results/ServerSideCSVs \
    && mkdir -p /app/results/HumanFeedbackCSVs \
    && mkdir -p /app/Server/Logs \
    && mkdir -p /app/Server/Build/KartFootballServer_Data/ML-Agents/Timers

EXPOSE 7778/udp
EXPOSE 8086/tcp

ENTRYPOINT ["/app/Server/Build/KartFootballServer.x86_64"]
CMD ["-batchmode", "-nographics", "-server", "-config", "/app/config/server_config.json", "-logFile", "/app/Server/Logs/football_server.log"]
