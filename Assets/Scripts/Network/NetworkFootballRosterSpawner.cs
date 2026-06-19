using System.Collections;
using System.Collections.Generic;
using Unity.MLAgents.Policies;
using Unity.Netcode;
using UnityEngine;

public class NetworkFootballRosterSpawner : MonoBehaviour
{
    [Header("Network kart prefab variants")]
    public GameObject networkKartPrefab1v1;
    public GameObject networkKartPrefab2v2;

    [Header("Model identifiers used by the WebUI")]
    public string oneVsOneModelId = "football_1v1_final";
    public string twoVsTwoModelId = "football_2v2_final";

    [Header("Runtime roster configuration")]
    public FootballGameMode gameMode = FootballGameMode.TwoVsTwo;
    public string selectedModelId = "auto_by_mode";
    public bool fillEmptySlotsWithAI = true;

    [Header("Lifecycle")]
    public bool autoBuildOnServerStart = false;
    public float buildDelaySeconds = 0.25f;

    [Header("Network degradation")]
    public NetworkDegradationMode degradationMode =
        NetworkDegradationMode.Normal;

    [Range(0f, 1f)]
    public float packetLoss = 0.35f;

    public float minLatency = 0.10f;
    public float maxLatency = 0.45f;

    public float takeoverAfterSeconds = 0.35f;
    public float recoveryHoldSeconds = 0.75f;

    public float minInitialStableSeconds = 2f;
    public float maxInitialStableSeconds = 5f;

    public float minStableSeconds = 6f;
    public float maxStableSeconds = 14f;

    public float minDegradedSeconds = 4f;
    public float maxDegradedSeconds = 8f;

    [Header("Spawn safety")]
    public LayerMask groundMask;
    public float kartHeightAboveGround = 0.8f;
    public float groundRayStartHeight = 30f;
    public float groundRayDistance = 80f;

    [Header("Team collision rules")]
    public bool ignoreTeammatePhysicalCollisions = true;

    [Header("References")]
    public GameManager gameManager;

    [Header("Debug")]
    public bool verboseLogs = true;

    public bool IsRosterReady { get; private set; }

    private Coroutine buildRoutine;
    private bool asyncDegradationInitialized;
    private MatchPhase previousObservedPhase = MatchPhase.Lobby;

    public int DegradedHumanClientCount { get; private set; }

    private struct AsyncKartDegradationState
    {
        public bool isDegraded;
        public float timer;
    }

    private readonly Dictionary<ulong, AsyncKartDegradationState>
        asyncDegradationStates =
            new Dictionary<ulong, AsyncKartDegradationState>();

    private struct FootballSlot
    {
        public FootballTeam team;
        public int slot;

        public FootballSlot(FootballTeam team, int slot)
        {
            this.team = team;
            this.slot = slot;
        }
    }

    private readonly FootballSlot[] orderedSlots =
    {
        new FootballSlot(FootballTeam.Blue, 0),
        new FootballSlot(FootballTeam.Orange, 0),
        new FootballSlot(FootballTeam.Blue, 1),
        new FootballSlot(FootballTeam.Orange, 1)
    };

    private void Start()
    {
        if (autoBuildOnServerStart)
            StartCoroutine(AutoBuildWhenServerReady());
    }

    private void Update()
    {
        if (NetworkManager.Singleton == null ||
            !NetworkManager.Singleton.IsServer)
        {
            return;
        }

        if (gameManager == null)
            gameManager = FindFirstObjectByType<GameManager>();

        MatchPhase currentPhase =
            gameManager != null
                ? gameManager.Phase.Value
                : MatchPhase.Lobby;

        if (currentPhase != previousObservedPhase)
        {
            HandleObservedPhaseChanged(currentPhase);
            previousObservedPhase = currentPhase;
        }

        if (currentPhase != MatchPhase.Playing)
            return;

        if (degradationMode == NetworkDegradationMode.Normal)
        {
            if (asyncDegradationInitialized || DegradedHumanClientCount > 0)
                ResetAsyncDegradationState();

            return;
        }

        if (!asyncDegradationInitialized)
            InitializeAsyncPerClientDegradation();

        UpdateAsyncPerClientDegradation();
    }

    private IEnumerator AutoBuildWhenServerReady()
    {
        while (NetworkManager.Singleton == null ||
               !NetworkManager.Singleton.IsListening)
        {
            yield return null;
        }

        if (!NetworkManager.Singleton.IsServer)
            yield break;

        ServerBuildOrRebuildRoster();
    }

    public void ApplyRuntimeConfiguration(
        FootballGameMode newGameMode,
        string newModelId,
        NetworkDegradationMode newDegradationMode,
        bool newFillEmptySlotsWithAI
    )
    {
        gameMode = newGameMode;

        selectedModelId = string.IsNullOrWhiteSpace(newModelId)
            ? "auto_by_mode"
            : newModelId.Trim();

        degradationMode = newDegradationMode;
        fillEmptySlotsWithAI = newFillEmptySlotsWithAI;

        IsRosterReady = false;
        ResetAsyncDegradationState();

        Log(
            $"Runtime configuration applied: " +
            $"mode={gameMode}, model={selectedModelId}, " +
            $"degradation={degradationMode}, aiFill={fillEmptySlotsWithAI}"
        );
    }

    public void ServerBuildOrRebuildRoster()
    {
        if (NetworkManager.Singleton == null ||
            !NetworkManager.Singleton.IsServer)
        {
            Debug.LogWarning(
                "[NetworkFootballRosterSpawner] Only the server can build the roster."
            );

            return;
        }

        if (buildRoutine != null)
            StopCoroutine(buildRoutine);

        buildRoutine = StartCoroutine(BuildRosterRoutine());
    }

    private IEnumerator BuildRosterRoutine()
    {
        IsRosterReady = false;

        if (gameManager == null)
            gameManager = FindFirstObjectByType<GameManager>();

        yield return new WaitForSeconds(buildDelaySeconds);

        ClearExistingRoster();

        // Allow NGO to update Client.PlayerObject after despawning.
        yield return null;
        yield return new WaitForFixedUpdate();

        GameObject activePrefab = ResolveActiveKartPrefab();

        if (activePrefab == null)
        {
            Debug.LogError(
                "[NetworkFootballRosterSpawner] No active kart prefab could be resolved."
            );

            buildRoutine = null;
            yield break;
        }

        List<ulong> connectedClients = new List<ulong>();

        foreach (ulong clientId in NetworkManager.Singleton.ConnectedClientsIds)
            connectedClients.Add(clientId);

        connectedClients.Sort();

        int targetSlotCount =
            gameMode == FootballGameMode.OneVsOne ? 2 : 4;

        if (connectedClients.Count > targetSlotCount)
        {
            Debug.LogWarning(
                $"[NetworkFootballRosterSpawner] " +
                $"{connectedClients.Count} clients are connected, but mode " +
                $"{gameMode} only provides {targetSlotCount} slots. " +
                "Additional clients will not receive a kart."
            );
        }

        int humanCount = Mathf.Min(
            connectedClients.Count,
            targetSlotCount
        );

        int spawnedBots = 0;

        for (int i = 0; i < targetSlotCount; i++)
        {
            FootballSlot slot = orderedSlots[i];

            bool humanSlot = i < humanCount;

            if (humanSlot)
            {
                ulong clientId = connectedClients[i];

                NetworkObject humanObject =
                    SpawnHumanPlayerObject(activePrefab, clientId);

                ConfigureKart(
                    humanObject,
                    true,
                    clientId,
                    slot.team,
                    slot.slot,
                    $"Player {i + 1}"
                );

                continue;
            }

            if (!fillEmptySlotsWithAI)
                continue;

            NetworkObject botObject = SpawnBotObject(activePrefab);

            ConfigureKart(
                botObject,
                false,
                NetworkManager.ServerClientId,
                slot.team,
                slot.slot,
                $"AI Bot {i + 1}"
            );

            spawnedBots++;
        }

        yield return null;
        yield return new WaitForFixedUpdate();

        ConfigureTeamCollisionRules();

        IsRosterReady = true;
        buildRoutine = null;

        Log(
            $"Roster ready: mode={gameMode}, humans={humanCount}, " +
            $"bots={spawnedBots}, prefab={activePrefab.name}"
        );
    }

    private void ClearExistingRoster()
    {
        NetworkFootballKartAuthority[] existingKarts =
            FindObjectsByType<NetworkFootballKartAuthority>(
                FindObjectsSortMode.None
            );

        foreach (NetworkFootballKartAuthority authority in existingKarts)
        {
            if (authority == null)
                continue;

            NetworkObject networkObject = authority.NetworkObject;

            if (networkObject != null && networkObject.IsSpawned)
            {
                networkObject.Despawn(true);
            }
            else
            {
                Destroy(authority.gameObject);
            }
        }

        asyncDegradationStates.Clear();
        asyncDegradationInitialized = false;
        DegradedHumanClientCount = 0;

        Log($"Cleared {existingKarts.Length} existing kart(s).");
    }

    private NetworkObject SpawnHumanPlayerObject(
        GameObject prefab,
        ulong clientId
    )
    {
        if (NetworkManager.Singleton.ConnectedClients.TryGetValue(
            clientId,
            out NetworkClient client
        ))
        {
            if (client.PlayerObject != null &&
                client.PlayerObject.IsSpawned)
            {
                return client.PlayerObject;
            }
        }

        GameObject instance = Instantiate(prefab);

        NetworkObject networkObject =
            instance.GetComponent<NetworkObject>();

        if (networkObject == null)
        {
            Destroy(instance);

            Debug.LogError(
                $"[NetworkFootballRosterSpawner] Prefab {prefab.name} " +
                "does not contain a NetworkObject."
            );

            return null;
        }

        networkObject.SpawnAsPlayerObject(clientId, true);

        return networkObject;
    }

    private NetworkObject SpawnBotObject(GameObject prefab)
    {
        GameObject instance = Instantiate(prefab);

        NetworkObject networkObject =
            instance.GetComponent<NetworkObject>();

        if (networkObject == null)
        {
            Destroy(instance);

            Debug.LogError(
                $"[NetworkFootballRosterSpawner] Prefab {prefab.name} " +
                "does not contain a NetworkObject."
            );

            return null;
        }

        // A bot is a normal server-owned NetworkObject,
        // not a PlayerObject.
        networkObject.Spawn(true);

        return networkObject;
    }

    private void ConfigureKart(
        NetworkObject kartObject,
        bool humanControlled,
        ulong ownerClientId,
        FootballTeam team,
        int slot,
        string displayName
    )
    {
        if (kartObject == null)
            return;

        PlayerTeam teamComponent =
            kartObject.GetComponent<PlayerTeam>();

        if (teamComponent != null)
            teamComponent.ServerConfigure(team, slot);

        BehaviorParameters behaviorParameters =
            kartObject.GetComponent<BehaviorParameters>();

        if (behaviorParameters != null)
            behaviorParameters.TeamId = (int)team;

        NetworkFootballKartAuthority authority =
            kartObject.GetComponent<NetworkFootballKartAuthority>();

        if (authority != null)
        {
            FootballKartMetrics metrics =
                kartObject.GetComponent<FootballKartMetrics>();

            if (metrics == null)
                metrics = kartObject.gameObject.AddComponent<FootballKartMetrics>();

            metrics.ResetMetrics();

            authority.ServerConfigure(
                humanControlled,
                displayName
            );

            if (humanControlled)
            {
                bool takeoverEnabled =
                    degradationMode ==
                    NetworkDegradationMode.AsyncBadWithTakeover;

                authority.ServerConfigureNetworkConditions(
                    false,
                    takeoverEnabled,
                    packetLoss,
                    minLatency,
                    maxLatency,
                    takeoverAfterSeconds,
                    recoveryHoldSeconds
                );
            }
            else
            {
                authority.ServerConfigureNetworkConditions(
                    false,
                    false,
                    0f,
                    0f,
                    0f,
                    takeoverAfterSeconds,
                    recoveryHoldSeconds
                );
            }

            bool inputsCurrentlyUnlocked =
                gameManager != null &&
                gameManager.Phase.Value == MatchPhase.Playing;

            authority.ServerSetInputUnlocked(inputsCurrentlyUnlocked);
        }

        Transform spawn = FindSpawn(team, slot);

        if (spawn == null)
        {
            Debug.LogError(
                $"[NetworkFootballRosterSpawner] Spawn not found: " +
                $"team={team}, slot={slot}."
            );

            return;
        }

        Vector3 spawnPosition =
            GetSafeSpawnPosition(spawn);

        NetworkKartController controller =
            kartObject.GetComponent<NetworkKartController>();

        if (controller != null)
        {
            controller.ResetKart(
                spawnPosition,
                spawn.rotation
            );
        }
        else
        {
            Rigidbody rb = kartObject.GetComponent<Rigidbody>();

            if (rb != null)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                rb.position = spawnPosition;
                rb.rotation = spawn.rotation;
            }

            kartObject.transform.SetPositionAndRotation(
                spawnPosition,
                spawn.rotation
            );
        }

        Log(
            $"Configured {(humanControlled ? "HUMAN" : "AI")} " +
            $"{displayName}: team={team}, slot={slot}, " +
            $"owner={ownerClientId}, spawn={spawn.name}"
        );
    }

    private void HandleObservedPhaseChanged(MatchPhase currentPhase)
    {
        if (currentPhase == MatchPhase.Playing)
        {
            asyncDegradationInitialized = false;
            return;
        }

        ResetAsyncDegradationState();
    }

    private void InitializeAsyncPerClientDegradation()
    {
        asyncDegradationStates.Clear();

        foreach (NetworkFootballKartAuthority kart in FindNetworkKarts())
        {
            if (!IsEligibleHumanKartForDegradation(kart))
                continue;

            asyncDegradationStates[kart.OwnerClientId] =
                new AsyncKartDegradationState
                {
                    isDegraded = false,
                    timer = RandomDuration(
                        minInitialStableSeconds,
                        maxInitialStableSeconds
                    )
                };

            ApplyNetworkStateToKart(kart, false);

            Log(
                $"Initialized stable network window for " +
                $"{kart.displayName.Value}, owner={kart.OwnerClientId}"
            );
        }

        DegradedHumanClientCount = 0;
        asyncDegradationInitialized = true;
    }

    private void UpdateAsyncPerClientDegradation()
    {
        int degradedCount = 0;
        HashSet<ulong> activeHumanClientIds = new HashSet<ulong>();

        foreach (NetworkFootballKartAuthority kart in FindNetworkKarts())
        {
            if (!IsEligibleHumanKartForDegradation(kart))
                continue;

            ulong ownerClientId = kart.OwnerClientId;
            activeHumanClientIds.Add(ownerClientId);

            if (!asyncDegradationStates.TryGetValue(
                ownerClientId,
                out AsyncKartDegradationState state
            ))
            {
                state = new AsyncKartDegradationState
                {
                    isDegraded = false,
                    timer = RandomDuration(
                        minInitialStableSeconds,
                        maxInitialStableSeconds
                    )
                };

                ApplyNetworkStateToKart(kart, false);
            }

            state.timer -= Time.deltaTime;

            if (state.timer <= 0f)
            {
                state.isDegraded = !state.isDegraded;

                state.timer = state.isDegraded
                    ? RandomDuration(minDegradedSeconds, maxDegradedSeconds)
                    : RandomDuration(minStableSeconds, maxStableSeconds);

                ApplyNetworkStateToKart(kart, state.isDegraded);

                Log(
                    $"Network window changed for {kart.displayName.Value}, " +
                    $"owner={ownerClientId}, " +
                    $"state={(state.isDegraded ? "DEGRADED" : "STABLE")}, " +
                    $"duration={state.timer:0.00}s"
                );
            }

            if (state.isDegraded)
                degradedCount++;

            asyncDegradationStates[ownerClientId] = state;
        }

        RemoveStaleAsyncDegradationStates(activeHumanClientIds);
        DegradedHumanClientCount = degradedCount;
    }

    private void RemoveStaleAsyncDegradationStates(
        HashSet<ulong> activeHumanClientIds
    )
    {
        List<ulong> staleClientIds = new List<ulong>();

        foreach (ulong clientId in asyncDegradationStates.Keys)
        {
            if (!activeHumanClientIds.Contains(clientId))
                staleClientIds.Add(clientId);
        }

        foreach (ulong staleClientId in staleClientIds)
            asyncDegradationStates.Remove(staleClientId);
    }

    private bool IsEligibleHumanKartForDegradation(
        NetworkFootballKartAuthority kart
    )
    {
        if (kart == null)
            return false;

        if (!kart.IsSpawned)
            return false;

        return kart.isHumanControlledKart;
    }

    private void ApplyNetworkStateToKart(
        NetworkFootballKartAuthority kart,
        bool degraded
    )
    {
        if (kart == null || !kart.IsSpawned)
            return;

        bool takeoverEnabled =
            degradationMode == NetworkDegradationMode.AsyncBadWithTakeover;

        kart.ServerConfigureNetworkConditions(
            degraded,
            takeoverEnabled,
            packetLoss,
            minLatency,
            maxLatency,
            takeoverAfterSeconds,
            recoveryHoldSeconds
        );
    }

    private float RandomDuration(float minSeconds, float maxSeconds)
    {
        float min = Mathf.Min(minSeconds, maxSeconds);
        float max = Mathf.Max(minSeconds, maxSeconds);

        return Mathf.Max(0.05f, Random.Range(min, max));
    }

    private void ResetAsyncDegradationState()
    {
        SetAllHumanKartsStable();

        asyncDegradationStates.Clear();
        asyncDegradationInitialized = false;
        DegradedHumanClientCount = 0;
    }

    private void SetAllHumanKartsStable()
    {
        foreach (NetworkFootballKartAuthority kart in FindNetworkKarts())
        {
            if (kart == null || !kart.IsSpawned)
                continue;

            if (!kart.isHumanControlledKart)
                continue;

            ApplyNetworkStateToKart(kart, false);
        }
    }

    private NetworkFootballKartAuthority[] FindNetworkKarts()
    {
        return FindObjectsByType<NetworkFootballKartAuthority>(
            FindObjectsSortMode.None
        );
    }

    private GameObject ResolveActiveKartPrefab()
    {
        if (selectedModelId == oneVsOneModelId)
            return networkKartPrefab1v1;

        if (selectedModelId == twoVsTwoModelId)
            return networkKartPrefab2v2;

        // auto_by_mode or unknown identifier.
        return gameMode == FootballGameMode.OneVsOne
            ? networkKartPrefab1v1
            : networkKartPrefab2v2;
    }

    private Transform FindSpawn(FootballTeam team, int slot)
    {
        SpawnPoint[] spawnPoints =
            FindObjectsByType<SpawnPoint>(
                FindObjectsSortMode.None
            );

        foreach (SpawnPoint spawn in spawnPoints)
        {
            if (spawn.team == team && spawn.slot == slot)
                return spawn.transform;
        }

        return null;
    }

    private Vector3 GetSafeSpawnPosition(Transform spawn)
    {
        Vector3 rayOrigin =
            spawn.position +
            Vector3.up * groundRayStartHeight;

        if (Physics.Raycast(
            rayOrigin,
            Vector3.down,
            out RaycastHit hit,
            groundRayDistance,
            groundMask,
            QueryTriggerInteraction.Ignore
        ))
        {
            return hit.point +
                   Vector3.up * kartHeightAboveGround;
        }

        Debug.LogWarning(
            $"[NetworkFootballRosterSpawner] No Ground under {spawn.name}. " +
            $"Using spawn transform position."
        );

        return spawn.position +
               Vector3.up * kartHeightAboveGround;
    }

    private void ConfigureTeamCollisionRules()
    {
        if (!ignoreTeammatePhysicalCollisions)
            return;

        NetworkFootballKartAuthority[] karts =
            FindObjectsByType<NetworkFootballKartAuthority>(
                FindObjectsSortMode.None
            );

        for (int i = 0; i < karts.Length; i++)
        {
            for (int j = i + 1; j < karts.Length; j++)
            {
                NetworkFootballKartAuthority first = karts[i];
                NetworkFootballKartAuthority second = karts[j];

                if (first == null || second == null)
                    continue;

                PlayerTeam firstTeam =
                    first.GetComponent<PlayerTeam>();

                PlayerTeam secondTeam =
                    second.GetComponent<PlayerTeam>();

                if (firstTeam == null || secondTeam == null)
                    continue;

                if (firstTeam.Team != secondTeam.Team)
                    continue;

                IgnoreCollisionsBetween(
                    first.gameObject,
                    second.gameObject
                );

                Log(
                    $"Ignoring teammate collisions: " +
                    $"{first.displayName.Value} <-> " +
                    $"{second.displayName.Value}, team={firstTeam.Team}"
                );
            }
        }
    }

    private void IgnoreCollisionsBetween(
        GameObject first,
        GameObject second
    )
    {
        Collider[] firstColliders =
            first.GetComponentsInChildren<Collider>(true);

        Collider[] secondColliders =
            second.GetComponentsInChildren<Collider>(true);

        foreach (Collider firstCollider in firstColliders)
        {
            if (firstCollider == null || firstCollider.isTrigger)
                continue;

            foreach (Collider secondCollider in secondColliders)
            {
                if (secondCollider == null || secondCollider.isTrigger)
                    continue;

                Physics.IgnoreCollision(
                    firstCollider,
                    secondCollider,
                    true
                );
            }
        }
    }

    private void Log(string message)
    {
        if (!verboseLogs)
            return;

        Debug.Log($"[NetworkFootballRosterSpawner] {message}");
    }
}

