using Unity.Netcode;
using UnityEngine;

[RequireComponent(typeof(NetworkKartController))]
public class NetworkKartInputRouter : NetworkBehaviour
{
    public enum ControlSource
    {
        Human,
        AI,
        Disabled,
    }

    [Header("Runtime Control Source")]
    public ControlSource source = ControlSource.Human;

    [Header("Debug")]
    public bool verboseRouterLogs = false;
    public float debugInterval = 0.5f;

    private NetworkKartController kart;

    private KartInputData humanInput;
    private KartInputData aiInput;
    private KartInputData lastAppliedInput;

    private float nextDebugTime;

    private void Awake()
    {
        kart = GetComponent<NetworkKartController>();
    }

    public void SetHumanInput(KartInputData input)
    {
        humanInput = Sanitize(input);
    }

    public void SetAIInput(KartInputData input)
    {
        aiInput = Sanitize(input);
    }

    private void FixedUpdate()
    {
        if (!IsServer)
            return;

        switch (source)
        {
            case ControlSource.Human:
                lastAppliedInput = humanInput;
                kart.SetInput(humanInput);
                break;

            case ControlSource.AI:
                lastAppliedInput = aiInput;
                kart.SetInput(aiInput);
                break;

            case ControlSource.Disabled:
                lastAppliedInput = default;
                kart.SetInput(default);
                break;
        }

        if (verboseRouterLogs && Time.time >= nextDebugTime)
        {
            nextDebugTime = Time.time + debugInterval;

            Debug.Log(
                $"[NetworkKartInputRouter] {name} | " +
                $"source={source}, " +
                $"appliedThrottle={lastAppliedInput.throttle:F2}, " +
                $"appliedSteering={lastAppliedInput.steering:F2}, " +
                $"appliedBrake={lastAppliedInput.brake}"
            );
        }
    }

    public void EnableHuman()
    {
        source = ControlSource.Human;
    }

    public void EnableAI()
    {
        source = ControlSource.AI;
    }

    public void DisableInput()
    {
        source = ControlSource.Disabled;
    }

    private KartInputData Sanitize(KartInputData input)
    {
        input.throttle = Mathf.Clamp(input.throttle, -1f, 1f);
        input.steering = Mathf.Clamp(input.steering, -1f, 1f);
        return input;
    }
}