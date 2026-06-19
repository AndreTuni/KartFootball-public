using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(KartInputRouter))]
public class PlayerKartInput : NetworkBehaviour
{
    [Header("Debug")]
    public bool verboseInputLogs = true;
    public float debugInterval = 0.5f;

    private KartInputRouter inputRouter;
    private float nextClientDebugTime;
    private float nextServerDebugTime;
    private bool loggedNotOwner;

    private void Awake()
    {
        inputRouter = GetComponent<KartInputRouter>();
    }

    public override void OnNetworkSpawn()
    {
        /* Debug.Log(
            $"[PlayerKartInput] OnNetworkSpawn on {name} | "
                + $"IsOwner={IsOwner}, IsServer={IsServer}, IsClient={IsClient}, "
                + $"OwnerClientId={OwnerClientId}, LocalClientId={NetworkManager.Singleton.LocalClientId}"
        ); */
    }

    private void Update()
    {
        if (!IsOwner)
        {
            if (!loggedNotOwner)
            {
                loggedNotOwner = true;
                /* Debug.Log(
                    $"[PlayerKartInput] {name} is not owner on this instance. "
                        + $"Input will not be read here. OwnerClientId={OwnerClientId}"
                ); */
            }

            return;
        }

        KartInputData input = ReadInput();

        if (verboseInputLogs && Time.time >= nextClientDebugTime)
        {
            nextClientDebugTime = Time.time + debugInterval;

            /* Debug.Log(
                $"[PlayerKartInput][CLIENT READ] {name} | "
                    + $"throttle={input.throttle:F2}, steering={input.steering:F2}, brake={input.brake}"
            ); */
        }

        SubmitInputServerRpc(input);
    }

    [ServerRpc(Delivery = RpcDelivery.Unreliable)]
    private void SubmitInputServerRpc(KartInputData input)
    {
        if (inputRouter == null)
            inputRouter = GetComponent<KartInputRouter>();

        inputRouter.SetHumanInput(input);

        if (verboseInputLogs && Time.time >= nextServerDebugTime)
        {
            nextServerDebugTime = Time.time + debugInterval;

            /* Debug.Log(
                $"[PlayerKartInput][SERVER RECEIVE] {name} | "
                    + $"throttle={input.throttle:F2}, steering={input.steering:F2}, brake={input.brake}"
            ); */
        }
    }

    private KartInputData ReadInput()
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

            if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed)
                steering += 1f;

            if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed)
                steering -= 1f;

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
            brake = brake,
        };
    }
}