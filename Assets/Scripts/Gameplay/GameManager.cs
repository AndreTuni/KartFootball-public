using System.Collections;
using Unity.Netcode;
using UnityEngine;

public class GameManager : NetworkBehaviour
{
    public static GameManager Instance { get; private set; }

    [Header("Debug")]
    public bool verboseLogs = true;

    private void Log(string message)
    {
        if (!verboseLogs)
            return;

        Debug.Log($"[GameManager] {message}");
    }

    [Header("Goal Presentation")]
    public float goalBannerSeconds = 2f;

    public NetworkVariable<bool> GoalBannerVisible =
        new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

    public NetworkVariable<int> GoalBannerTeam =
        new NetworkVariable<int>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

    [Header("References")]
    public NetworkBall ball;
    public Transform ballSpawnPoint;

    [Header("Match Rules")]
    public float matchDurationSeconds = 60f;
    public float countdownSeconds = 3f;
    public float postGoalResetSeconds = 2f;
    public int mercyGoalDifference = 3;

    [Header("Network State")]
    public NetworkVariable<MatchPhase> Phase = new NetworkVariable<MatchPhase>(
        MatchPhase.Lobby,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    public NetworkVariable<float> RemainingTime = new NetworkVariable<float>(
        60f,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    public NetworkVariable<int> BlueScore = new NetworkVariable<int>(
        0,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    public NetworkVariable<int> OrangeScore = new NetworkVariable<int>(
        0,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    public NetworkVariable<float> CountdownRemaining =
    new NetworkVariable<float>(
        0f,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    private Coroutine matchRoutine;
    private Coroutine postGoalRoutine;

    private bool goalLocked;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
    }

    public override void OnNetworkSpawn()
    {
        Log($"OnNetworkSpawn. IsServer={IsServer}, IsClient={IsClient}, IsHost={IsHost}");

        if (!IsServer)
            return;
        if (IsServer)
        {
            GoalBannerVisible.Value = false;
            GoalBannerTeam.Value = (int)FootballTeam.Blue;
        }
        Phase.Value = MatchPhase.Lobby;
        RemainingTime.Value = matchDurationSeconds;
        BlueScore.Value = 0;
        OrangeScore.Value = 0;

        Log("Server initialized match state.");
    }

    [ContextMenu("SERVER Start Match")]
    public void ServerStartMatchFromInspector()
    {
        if (Application.isPlaying && IsServer)
            ServerStartMatch();
    }

    public void ServerStartMatch()
    {
        if (!IsServer)
            return;

        if (matchRoutine != null)
            StopCoroutine(matchRoutine);

        matchRoutine = StartCoroutine(ServerMatchRoutine());
    }

    private IEnumerator ServerMatchRoutine()
    {
        BlueScore.Value = 0;
        OrangeScore.Value = 0;
        RemainingTime.Value = matchDurationSeconds;
        CountdownRemaining.Value = countdownSeconds;

        goalLocked = false;

        ServerSetAllPlayerInputs(false);
        ServerResetKickoff();

        yield return ServerCountdownRoutine();

        while (RemainingTime.Value > 0f && Phase.Value != MatchPhase.Finished)
        {
            if (Phase.Value == MatchPhase.Playing)
            {
                RemainingTime.Value = Mathf.Max(
                    0f,
                    RemainingTime.Value - Time.deltaTime
                );
            }

            yield return null;
        }

        if (Phase.Value != MatchPhase.Finished)
        {
            ServerFinishMatch("Time limit reached.");
        }
    }
    private void ServerSetAllPlayerInputs(bool unlocked)
    {
        if (!IsServer)
            return;

        NetworkFootballKartAuthority[] players =
            FindObjectsByType<NetworkFootballKartAuthority>(FindObjectsSortMode.None);

        foreach (NetworkFootballKartAuthority player in players)
        {
            if (player != null && player.IsSpawned)
                player.ServerSetInputUnlocked(unlocked);
        }
    }

    public void ServerRegisterGoal(FootballTeam scoringTeam)
    {
        Debug.Log(
            $"[GameManager] ServerRegisterGoal invoked. " +
            $"IsServer={IsServer}, team={scoringTeam}, phase={Phase.Value}"
        );

        if (!IsServer)
            return;

        if (Phase.Value != MatchPhase.Playing)
        {
            Debug.LogWarning(
                $"[GameManager] Goal rejected: " +
                $"current phase is {Phase.Value}."
            );

            return;
        }

        if (scoringTeam == FootballTeam.Blue)
            BlueScore.Value++;
        else
            OrangeScore.Value++;

        Log(
            $"GOAL scored by {scoringTeam}. " +
            $"Blue={BlueScore.Value}, Orange={OrangeScore.Value}"
        );

        StartCoroutine(ServerPostGoalSequence(scoringTeam));
    }

    private IEnumerator ServerPostGoalSequence(FootballTeam scoringTeam)
    {
        if (!IsServer)
            yield break;

        Phase.Value = MatchPhase.GoalPause;

        GoalBannerTeam.Value = (int)scoringTeam;
        GoalBannerVisible.Value = true;

        ServerSetInputUnlockedForAll(false);

        yield return new WaitForSeconds(goalBannerSeconds);

        GoalBannerVisible.Value = false;

        ServerResetKickoff();

        Phase.Value = MatchPhase.Countdown;
        CountdownRemaining.Value = countdownSeconds;

        while (CountdownRemaining.Value > 0f)
        {
            CountdownRemaining.Value -= Time.deltaTime;
            yield return null;
        }

        CountdownRemaining.Value = 0f;

        Phase.Value = MatchPhase.Playing;

        ServerSetInputUnlockedForAll(true);
    }

    private void ServerSetInputUnlockedForAll(bool unlocked)
    {
        if (!IsServer)
            return;

        NetworkFootballKartAuthority[] authorities =
            FindObjectsByType<NetworkFootballKartAuthority>(FindObjectsSortMode.None);

        foreach (NetworkFootballKartAuthority authority in authorities)
        {
            if (authority == null)
                continue;

            authority.ServerSetInputUnlocked(unlocked);
        }

        Log($"Input unlocked for all karts: {unlocked}");
    }

    private IEnumerator ServerPostGoalResetRoutine()
    {
        Phase.Value = MatchPhase.GoalPause;
        ServerSetAllPlayerInputs(false);

        yield return new WaitForSeconds(postGoalResetSeconds);

        ServerResetKickoff();

        yield return ServerCountdownRoutine();

        postGoalRoutine = null;
    }

    private IEnumerator ServerCountdownRoutine()
    {
        ServerSetAllPlayerInputs(false);

        Phase.Value = MatchPhase.Countdown;

        float countdown = countdownSeconds;

        while (countdown > 0f)
        {
            CountdownRemaining.Value = countdown;
            countdown -= Time.deltaTime;
            yield return null;
        }

        CountdownRemaining.Value = 0f;

        goalLocked = false;
        Phase.Value = MatchPhase.Playing;

        ServerSetAllPlayerInputs(true);
    }

    private void ServerResetKickoff()
    {
        Log("ServerResetKickoff called.");

        Transform resolvedBallSpawn = ResolveBallSpawnPoint();

        Vector3 ballPosition =
            resolvedBallSpawn != null ? resolvedBallSpawn.position : new Vector3(0f, 1f, 0f);

        if (ball != null)
        {
            Log($"Resetting ball {ball.name} to {ballPosition}. IsSpawned={ball.IsSpawned}");

            if (ball.IsSpawned)
                ball.ServerReset(ballPosition);
            else
                Debug.LogWarning(
                    "[GameManager] Ball reference exists but is not spawned."
                );
        }
        else
        {
            Debug.LogWarning(
                "[GameManager] Ball reference is NULL. It must be spawned and registered."
            );
        }

        ServerResetPlayersToSpawnPoints();
    }

    private void ServerResetPlayersToSpawnPoints()
    {
        PlayerTeam[] players = FindObjectsByType<PlayerTeam>(FindObjectsSortMode.None);
        SpawnPoint[] spawns = FindObjectsByType<SpawnPoint>(FindObjectsSortMode.None);

        foreach (PlayerTeam player in players)
        {
            if (player == null || !player.IsSpawned)
                continue;

            SpawnPoint spawn = FindSpawnForPlayer(player, spawns);

            if (spawn != null)
                player.ServerTeleport(spawn.transform);
        }
    }

    private SpawnPoint FindSpawnForPlayer(PlayerTeam player, SpawnPoint[] spawns)
    {
        foreach (SpawnPoint spawn in spawns)
        {
            if (spawn.team == player.Team && spawn.slot == player.Slot.Value)
                return spawn;
        }

        return null;
    }

    private void ServerFinishMatch(string reason)
    {
        if (!IsServer)
            return;

        if (postGoalRoutine != null)
        {
            StopCoroutine(postGoalRoutine);
            postGoalRoutine = null;
        }

        Phase.Value = MatchPhase.Finished;
        goalLocked = true;
        CountdownRemaining.Value = 0f;

        ServerSetAllPlayerInputs(false);

        FinishMatchClientRpc(reason);
    }

    public NetworkBall RegisteredBall => ball;

    public void ServerRegisterBall(NetworkBall newBall)
    {
        if (!IsServer)
            return;

        if (newBall == null)
        {
            Log("ServerRegisterBall received NULL.");
            return;
        }

        ball = newBall;

        Log(
            $"Ball registered: {ball.name}, " +
            $"NetworkObjectId={ball.NetworkObjectId}"
        );
    }

    [ClientRpc]
    private void FinishMatchClientRpc(string reason)
    {
        /* Debug.Log(
            $"Match finished. Blue {BlueScore.Value} - Orange {OrangeScore.Value}. Reason: {reason}"
        ); */
    }

    private Transform ResolveBallSpawnPoint()
    {
        if (ballSpawnPoint != null)
        {
            Log(
                $"Using assigned BallSpawnPoint: {ballSpawnPoint.name} at {ballSpawnPoint.position}"
            );
            return ballSpawnPoint;
        }

        BallSpawnPoint foundSpawn = FindFirstObjectByType<BallSpawnPoint>();

        if (foundSpawn != null)
        {
            ballSpawnPoint = foundSpawn.transform;
            Log($"Found BallSpawnPoint automatically: {ballSpawnPoint.name} at {ballSpawnPoint.position}");

            return ballSpawnPoint;
        }

        Debug.LogWarning(
            "[GameManager] No BallSpawnPoint found. Falling back to world center."
        );

        return null;
    }

    private void Start()
    {
        if (IsServer)
            StartCoroutine(AttachGoalTriggersAfterArenaBuild());
    }

    private IEnumerator AttachGoalTriggersAfterArenaBuild()
    {
        yield return null;
        yield return new WaitForFixedUpdate();
    }

}