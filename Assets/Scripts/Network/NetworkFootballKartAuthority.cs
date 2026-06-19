using System.Collections;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(NetworkKartController))]
[RequireComponent(typeof(NetworkKartInputRouter))]
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(PlayerTeam))]
public class NetworkFootballKartAuthority : NetworkBehaviour
{
    [Header("Server Role")]
    public bool isHumanControlledKart = true;

    [Header("Input")]
    public float inputSendRate = 30f;

    [Header("Bad Connection Simulation")]
    public bool simulateBadConnection = false;
    [Range(0f, 1f)] public float simulatedPacketLoss = 0.35f;
    public float minSimulatedLatency = 0.10f;
    public float maxSimulatedLatency = 0.45f;

    [Header("AI Takeover")]
    public bool enableTakeover = false;
    public float takeoverAfterSeconds = 0.35f;
    public float recoveryHoldSeconds = 0.75f;

    [Header("Debug")]
    public bool verboseLogs = false;

    public NetworkVariable<float> inputAgeSeconds =
        new NetworkVariable<float>(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

    public NetworkVariable<bool> takeoverActive =
        new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

    public NetworkVariable<float> inputLatencyMs =
        new NetworkVariable<float>(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

    public NetworkVariable<int> simulatedPacketsReceived =
        new NetworkVariable<int>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

    public NetworkVariable<int> simulatedPacketsDropped =
        new NetworkVariable<int>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

    public NetworkVariable<float> configuredPacketLossPercent =
        new NetworkVariable<float>(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

    public NetworkVariable<FixedString64Bytes> displayName =
        new NetworkVariable<FixedString64Bytes>(
            "Player",
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

    private struct PendingInput
    {
        public KartInputData input;
        public double clientSendTime;
        public double releaseTime;
    }

    private readonly Queue<PendingInput> pendingInputs = new Queue<PendingInput>();

    private NetworkKartInputRouter router;
    private NetworkKartController kartController;
    private Rigidbody rb;
    private PlayerKartInput oldSimpleInput;

    private float inputSendTimer;
    private int localInputSequence;

    private bool inputUnlocked;
    private double lastFreshInputServerTime;
    private float stableInputTimer;

    public bool IsAiCurrentlyDriving =>
    !isHumanControlledKart || takeoverActive.Value;

    public bool IsHumanInputDegraded =>
    isHumanControlledKart && IsConnectionCurrentlyDegraded;

    private void Awake()
    {
        router = GetComponent<NetworkKartInputRouter>();
        kartController = GetComponent<NetworkKartController>();
        rb = GetComponent<Rigidbody>();
        oldSimpleInput = GetComponent<PlayerKartInput>();
    }

    public override void OnNetworkSpawn()
    {
        // Evita doppio input: il vecchio PlayerKartInput era utile nei test,
        // ma ora l'authority multiplayer legge input e li manda via RPC.
        if (oldSimpleInput != null)
            oldSimpleInput.enabled = false;

        if (IsServer)
        {
            kartController.enabled = true;
            rb.isKinematic = false;

            router.DisableInput();

            lastFreshInputServerTime = NetworkManager.Singleton.ServerTime.Time;
            stableInputTimer = 0f;

            inputAgeSeconds.Value = 0f;
            takeoverActive.Value = false;
            inputLatencyMs.Value = 0f;
            simulatedPacketsReceived.Value = 0;
            simulatedPacketsDropped.Value = 0;
            configuredPacketLossPercent.Value = simulateBadConnection
                ? simulatedPacketLoss * 100f
                : 0f;

            // Log(
            //     $"Spawned on server. human={isHumanControlledKart}, " +
            //     $"owner={OwnerClientId}, badConnection={simulateBadConnection}, takeover={enableTakeover}"
            // );
        }
        else
        {
            // Il client non simula la fisica authoritative.
            kartController.enabled = false;
            rb.isKinematic = true;
        }
    }

    private void Update()
    {
        if (!IsOwner)
            return;

        if (!isHumanControlledKart)
            return;

        if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening)
            return;

        inputSendTimer += Time.deltaTime;

        if (inputSendTimer < 1f / inputSendRate)
            return;

        inputSendTimer = 0f;

        KartInputData input = ReadLocalInput();

        localInputSequence++;

        double clientSendTime = NetworkManager.Singleton.LocalTime.Time;

        SubmitInputRpc(
            input.throttle,
            input.steering,
            input.brake,
            localInputSequence,
            clientSendTime
        );
    }

    private void FixedUpdate()
    {
        if (!IsServer)
            return;

        FlushDelayedInputs();
        UpdateTakeoverState();
    }

    public void ServerConfigure(bool humanControlled, string playerDisplayName)
    {
        if (!IsServer)
            return;

        isHumanControlledKart = humanControlled;
        displayName.Value = playerDisplayName;
    }

    public void ServerConfigureNetworkConditions(
        bool badConnection,
        bool aiTakeover,
        float packetLoss,
        float minLatency,
        float maxLatency,
        float takeoverThreshold,
        float recoveryHold)
    {
        if (!IsServer)
            return;

        simulateBadConnection = badConnection;
        enableTakeover = aiTakeover;

        simulatedPacketLoss = packetLoss;
        minSimulatedLatency = minLatency;
        maxSimulatedLatency = maxLatency;

        takeoverAfterSeconds = takeoverThreshold;
        recoveryHoldSeconds = recoveryHold;

        configuredPacketLossPercent.Value = simulateBadConnection
            ? simulatedPacketLoss * 100f
            : 0f;

        if (!simulateBadConnection)
        {
            pendingInputs.Clear();

            lastFreshInputServerTime = NetworkManager.Singleton.ServerTime.Time;
            stableInputTimer = recoveryHoldSeconds;

            inputLatencyMs.Value = 0f;
            inputAgeSeconds.Value = 0f;
            takeoverActive.Value = false;

            if (inputUnlocked && isHumanControlledKart)
                router.EnableHuman();
        }

        Log(
            $"Network config applied | " +
            $"badConnection={simulateBadConnection}, " +
            $"enableTakeover={enableTakeover}, " +
            $"packetLoss={simulatedPacketLoss}, " +
            $"latency={minSimulatedLatency}-{maxSimulatedLatency}, " +
            $"threshold={takeoverAfterSeconds}, " +
            $"recovery={recoveryHoldSeconds}"
        );
    }

    public void ServerSetInputUnlocked(bool unlocked)
    {
        if (!IsServer)
            return;

        inputUnlocked = unlocked;

        if (!inputUnlocked)
        {
            router.DisableInput();
            takeoverActive.Value = false;
            inputAgeSeconds.Value = 0f;
            return;
        }

        ApplyCurrentControlSource();
    }

    [Rpc(SendTo.Server, Delivery = RpcDelivery.Unreliable, InvokePermission = RpcInvokePermission.Owner)]
    private void SubmitInputRpc(
        float throttle,
        float steering,
        bool brake,
        int inputSequence,
        double clientSendTime)
    {
        if (!isHumanControlledKart)
            return;

        KartInputData input = new KartInputData
        {
            throttle = Mathf.Clamp(throttle, -1f, 1f),
            steering = Mathf.Clamp(steering, -1f, 1f),
            brake = brake
        };

        simulatedPacketsReceived.Value++;

        if (!simulateBadConnection)
        {
            AcceptHumanInput(input, clientSendTime);
            return;
        }

        if (Random.value < simulatedPacketLoss)
        {
            simulatedPacketsDropped.Value++;
            return;
        }

        float latency = Random.Range(minSimulatedLatency, maxSimulatedLatency);

        pendingInputs.Enqueue(new PendingInput
        {
            input = input,
            clientSendTime = clientSendTime,
            releaseTime = NetworkManager.Singleton.ServerTime.Time + latency
        });
    }

    private void FlushDelayedInputs()
    {
        double now = NetworkManager.Singleton.ServerTime.Time;

        while (pendingInputs.Count > 0 && pendingInputs.Peek().releaseTime <= now)
        {
            PendingInput pending = pendingInputs.Dequeue();
            AcceptHumanInput(pending.input, pending.clientSendTime);
        }
    }

    private void AcceptHumanInput(KartInputData input, double clientSendTime)
    {
        double now = NetworkManager.Singleton.ServerTime.Time;

        router.SetHumanInput(input);

        lastFreshInputServerTime = now;

        float latencySeconds = Mathf.Max(0f, (float)(now - clientSendTime));
        inputLatencyMs.Value = latencySeconds * 1000f;
    }

    private void UpdateTakeoverState()
    {
        if (!inputUnlocked)
            return;

        if (!isHumanControlledKart)
        {
            router.EnableAI();
            takeoverActive.Value = false;
            inputAgeSeconds.Value = 0f;
            return;
        }

        float age = (float)(NetworkManager.Singleton.ServerTime.Time - lastFreshInputServerTime);
        inputAgeSeconds.Value = age;

        float latencySeconds = inputLatencyMs.Value / 1000f;
        float effectiveInputStaleness = Mathf.Max(age, latencySeconds);

        if (!enableTakeover)
        {
            takeoverActive.Value = false;
            router.EnableHuman();
            return;
        }

        bool degraded = effectiveInputStaleness > takeoverAfterSeconds;

        if (degraded)
        {
            stableInputTimer = 0f;
            takeoverActive.Value = true;
            router.EnableAI();
            return;
        }

        stableInputTimer += Time.fixedDeltaTime;

        if (stableInputTimer >= recoveryHoldSeconds)
        {
            takeoverActive.Value = false;
            router.EnableHuman();
        }
    }

    private void ApplyCurrentControlSource()
    {
        if (!inputUnlocked)
        {
            router.DisableInput();
            return;
        }

        if (!isHumanControlledKart)
        {
            router.EnableAI();
            takeoverActive.Value = false;
            return;
        }

        if (takeoverActive.Value)
            router.EnableAI();
        else
            router.EnableHuman();
    }

    private KartInputData ReadLocalInput()
    {
        float throttle = 0f;
        float steering = 0f;
        bool brake = false;

        Keyboard keyboard = Keyboard.current;

        if (keyboard != null)
        {
            if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed)
                throttle += 1f;

            if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed)
                throttle -= 1f;

            if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed)
                steering -= 1f;

            if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed)
                steering += 1f;

            brake = keyboard.spaceKey.isPressed;
        }

        Gamepad gamepad = Gamepad.current;

        if (gamepad != null)
        {
            Vector2 stick = gamepad.leftStick.ReadValue();

            steering += stick.x;
            throttle += gamepad.rightTrigger.ReadValue();
            throttle -= gamepad.leftTrigger.ReadValue();

            brake = brake || gamepad.buttonSouth.isPressed;
        }

        return new KartInputData
        {
            throttle = Mathf.Clamp(throttle, -1f, 1f),
            steering = Mathf.Clamp(steering, -1f, 1f),
            brake = brake
        };
    }

    public bool IsConnectionCurrentlyDegraded
    {
        get { return configuredPacketLossPercent.Value > 0.01f; }
    }

    private void Log(string message)
    {
        if (!verboseLogs)
            return;

        Debug.Log($"[NetworkFootballKartAuthority] {name} | {message}");
    }
}