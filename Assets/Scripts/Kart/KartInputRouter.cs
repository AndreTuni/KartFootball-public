using UnityEngine;

[RequireComponent(typeof(KartController))]
public class KartInputRouter : MonoBehaviour
{
    public enum ControlSource
    {
        Human,
        AI,
        Disabled
    }

    [Header("Runtime Control Source")]
    public ControlSource source = ControlSource.AI;

    [Header("Debug")]
    public bool verboseRouterLogs = false;
    public float debugInterval = 0.5f;

    private KartController kart;

    private KartInputData humanInput;
    private KartInputData aiInput;
    private KartInputData lastAppliedInput;

    private float nextDebugTime;

    private void Awake()
    {
        kart = GetComponent<KartController>();
    }

    private void FixedUpdate()
    {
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
                $"[KartInputRouter][APPLY] {name} | " +
                $"source={source}, " +
                $"humanThrottle={humanInput.throttle:F2}, humanSteering={humanInput.steering:F2}, humanBrake={humanInput.brake}, " +
                $"aiThrottle={aiInput.throttle:F2}, aiSteering={aiInput.steering:F2}, aiBrake={aiInput.brake}, " +
                $"appliedThrottle={lastAppliedInput.throttle:F2}, appliedSteering={lastAppliedInput.steering:F2}, appliedBrake={lastAppliedInput.brake}"
            );
        }
    }

    public void SetHumanInput(KartInputData input)
    {
        humanInput = Sanitize(input);
    }

    public void SetAIInput(KartInputData input)
    {
        aiInput = Sanitize(input);
    }

    public void EnableHuman()
    {
        source = ControlSource.Human;

        if (verboseRouterLogs)
            Debug.Log($"[KartInputRouter] {name} switched to HUMAN.");
    }

    public void EnableAI()
    {
        source = ControlSource.AI;

        if (verboseRouterLogs)
            Debug.Log($"[KartInputRouter] {name} switched to AI.");
    }

    public void DisableInput()
    {
        source = ControlSource.Disabled;

        if (verboseRouterLogs)
            Debug.Log($"[KartInputRouter] {name} input DISABLED.");
    }

    public KartInputData GetLastAppliedInput()
    {
        return lastAppliedInput;
    }

    private KartInputData Sanitize(KartInputData input)
    {
        input.throttle = Mathf.Clamp(input.throttle, -1f, 1f);
        input.steering = Mathf.Clamp(input.steering, -1f, 1f);
        return input;
    }
}