using Unity.Netcode;
using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
public class NetworkKartController : NetworkBehaviour
{
    [Header("Movement")]
    public float acceleration = 35f;
    public float maxSpeed = 28f;
    public float reverseSpeed = 10f;
    public float turnSpeed = 140f;
    public float brakeForce = 55f;
    public float coastDeceleration = 8f;
    public float lateralGrip = 25f;

    [Header("Grounding")]
    public float groundRayLength = 1.1f;
    public float extraGravity = 1f;
    public LayerMask groundMask = ~0;

    [Header("External Track Effects")]
    public float externalSpeedMultiplier = 1f;

    [Header("Debug")]
    public bool verboseMovementLogs = true;
    public float debugInterval = 0.5f;
    public bool drawGroundRay = true;

    private Rigidbody rb;
    private KartInputData currentInput;
    private float nextDebugTime;

    public float ForwardSpeed { get; private set; }
    public bool IsGrounded { get; private set; }

    private void Awake()
    {
        rb = GetComponent<Rigidbody>();

        rb.mass = 1f;
        rb.linearDamping = 0f;
        rb.angularDamping = 4f;

        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        rb.constraints =
            RigidbodyConstraints.FreezeRotationX |
            RigidbodyConstraints.FreezeRotationZ;

        rb.centerOfMass = new Vector3(0f, -0.5f, 0f);
    }

    public override void OnNetworkSpawn()
    {
        /* Debug.Log(
            $"[KartController] OnNetworkSpawn on {name} | "
                + $"IsServer={IsServer}, IsClient={IsClient}, IsOwner={IsOwner}, "
                + $"rb.isKinematic={rb.isKinematic}, constraints={rb.constraints}"
        ); */
    }

    public void SetInput(KartInputData input)
    {
        currentInput.throttle = Mathf.Clamp(input.throttle, -1f, 1f);
        currentInput.steering = Mathf.Clamp(input.steering, -1f, 1f);
        currentInput.brake = input.brake;
    }

    private void FixedUpdate()
    {
        bool networkActive =
            NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening;

        if (networkActive && !IsServer)
        {
            return;
        }

        Vector3 velocityBefore = rb.linearVelocity;

        CheckGrounded();

        Vector3 localVelocity = transform.InverseTransformDirection(rb.linearVelocity);
        ForwardSpeed = localVelocity.z;

        bool shouldMove = IsGrounded;

        if (shouldMove)
        {
            ApplyArcadeMovement(ref localVelocity);
            ApplySteering(localVelocity.z);
        }

        rb.AddForce(Vector3.down * extraGravity, ForceMode.Acceleration);

        Vector3 velocityAfter = rb.linearVelocity;

        if (verboseMovementLogs && Time.time >= nextDebugTime)
        {
            nextDebugTime = Time.time + debugInterval;

            /* Debug.Log(
                $"[KartController][MOVE DEBUG] {name}\n"
                    + $"- networkActive={networkActive}, IsServer={IsServer}, IsOwner={IsOwner}\n"
                    + $"- input throttle={currentInput.throttle:F2}, steering={currentInput.steering:F2}, brake={currentInput.brake}\n"
                    + $"- IsGrounded={IsGrounded}, shouldMove={shouldMove}, groundMask={groundMask.value}\n"
                    + $"- rb.isKinematic={rb.isKinematic}, useGravity={rb.useGravity}, constraints={rb.constraints}\n"
                    + $"- localVelocity BEFORE x={localVelocity.x:F2}, z={ForwardSpeed:F2}\n"
                    + $"- velocity BEFORE={velocityBefore}\n"
                    + $"- velocity AFTER ={velocityAfter}\n"
                    + $"- position={transform.position}"
            ); */
        }
    }

    private void CheckGrounded()
    {
        Vector3 origin = transform.position + Vector3.up * 0.35f;

        IsGrounded = false;

        RaycastHit[] hits = Physics.RaycastAll(
            origin,
            Vector3.down,
            groundRayLength,
            groundMask,
            QueryTriggerInteraction.Ignore
        );

        float closestDistance = float.MaxValue;
        RaycastHit bestHit = default;

        foreach (RaycastHit hit in hits)
        {
            if (hit.collider.transform.IsChildOf(transform))
                continue;

            if (hit.distance < closestDistance)
            {
                closestDistance = hit.distance;
                bestHit = hit;
                IsGrounded = true;
            }
        }

        if (drawGroundRay)
        {
            Debug.DrawRay(
                origin,
                Vector3.down * groundRayLength,
                IsGrounded ? Color.green : Color.red
            );
        }

        if (verboseMovementLogs && Time.time >= nextDebugTime)
        {
            if (IsGrounded)
            {
                /* Debug.Log(
                    $"[KartController][GROUND] {name} hit={bestHit.collider.name}, "
                        + $"layer={LayerMask.LayerToName(bestHit.collider.gameObject.layer)}, "
                        + $"distance={bestHit.distance:F2}"
                ); */
            }
            else
            {
                /* Debug.Log(
                    $"[KartController][GROUND] {name} NOT GROUNDED. "
                        + $"RayLength={groundRayLength}, position={transform.position}"
                ); */
            }
        }
    }

    private void ApplyArcadeMovement(ref Vector3 localVelocity)
    {
        float speedMultiplier = Mathf.Clamp(externalSpeedMultiplier, 0.25f, 2.0f);

        float effectiveMaxSpeed = maxSpeed * speedMultiplier;
        float effectiveAcceleration = acceleration * speedMultiplier;

        float targetForwardSpeed = 0f;
        float forwardAcceleration;

        if (currentInput.brake)
        {
            targetForwardSpeed = 0f;
            forwardAcceleration = brakeForce;
        }
        else if (Mathf.Abs(currentInput.throttle) > 0.01f)
        {
            if (currentInput.throttle > 0f)
                targetForwardSpeed = currentInput.throttle * effectiveMaxSpeed;
            else
                targetForwardSpeed = currentInput.throttle * reverseSpeed;

            forwardAcceleration = effectiveAcceleration;
        }
        else
        {
            targetForwardSpeed = 0f;
            forwardAcceleration = coastDeceleration;
        }

        float previousLocalZ = localVelocity.z;

        localVelocity.z = Mathf.MoveTowards(
            localVelocity.z,
            targetForwardSpeed,
            forwardAcceleration * Time.fixedDeltaTime
        );

        localVelocity.x = Mathf.MoveTowards(localVelocity.x, 0f, lateralGrip * Time.fixedDeltaTime);

        Vector3 worldVelocity = transform.TransformDirection(localVelocity);
        worldVelocity.y = rb.linearVelocity.y;

        rb.linearVelocity = worldVelocity;

        if (verboseMovementLogs && Time.time >= nextDebugTime)
        {
            /* Debug.Log(
                $"[KartController][ARCADE] {name}\n"
                    + $"- targetForwardSpeed={targetForwardSpeed:F2}\n"
                    + $"- forwardAcceleration={forwardAcceleration:F2}\n"
                    + $"- previousLocalZ={previousLocalZ:F2}\n"
                    + $"- newLocalZ={localVelocity.z:F2}\n"
                    + $"- assignedWorldVelocity={worldVelocity}"
            ); */
        }
    }

    private void ApplySteering(float forwardSpeed)
    {
        if (Mathf.Abs(forwardSpeed) < 0.2f)
            return;

        float speedFactor = Mathf.Clamp01(Mathf.Abs(forwardSpeed) / 6f);
        float directionFactor = forwardSpeed >= 0f ? 1f : -1f;

        float turnAmount =
            currentInput.steering * turnSpeed * speedFactor * directionFactor * Time.fixedDeltaTime;

        Quaternion turnRotation = Quaternion.Euler(0f, turnAmount, 0f);
        rb.MoveRotation(rb.rotation * turnRotation);
    }

    public void ResetKart(Vector3 position, Quaternion rotation)
    {
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;

        rb.position = position;
        rb.rotation = rotation;

        transform.SetPositionAndRotation(position, rotation);

        /* Debug.Log(
            $"[KartController] ResetKart {name} to pos={position}, rot={rotation.eulerAngles}"
        ); */
    }
}