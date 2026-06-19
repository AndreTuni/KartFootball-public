using UnityEngine;

public class FollowCamera : MonoBehaviour
{
    [Header("Target")]
    public Transform target;

    [Header("Follow")]
    public Vector3 offset = new Vector3(0f, 6f, -10f);
    public float followSpeed = 10f;
    public float rotationSpeed = 12f;

    [Header("Look")]
    public float lookHeight = 1.5f;

    [Header("Collision Avoidance")]
    public bool enableCollisionAvoidance = true;
    public LayerMask collisionMask;
    public float cameraRadius = 0.35f;
    public float minDistanceFromTarget = 3f;
    public float collisionPadding = 0.25f;

    [Header("Debug")]
    public bool drawDebug = true;

    private void Start()
    {
        if (target != null)
            SnapToTarget();
    }

    private void LateUpdate()
    {
        if (target == null)
            return;

        Vector3 lookTarget = target.position + Vector3.up * lookHeight;

        // Calcola la posizione desiderata basata sulla rotazione locale del target
        Vector3 desiredPosition = target.TransformPoint(offset);

        Vector3 finalPosition = enableCollisionAvoidance
            ? ResolveCameraCollision(lookTarget, desiredPosition)
            : desiredPosition;

        // DEBUG: Avvisa se la telecamera sta finendo sotto il pavimento (assumendo Y=0 come base dell'arena)
        if (drawDebug && finalPosition.y < 0f)
        {
            Debug.LogWarning($"[FollowCamera] ATTENZIONE: La camera è sotto l'asse Y (Altezza: {finalPosition.y}). Il target è capovolto o l'offset è sbagliato?");
        }

        transform.position = Vector3.Lerp(
            transform.position,
            finalPosition,
            followSpeed * Time.deltaTime
        );

        Quaternion desiredRotation = Quaternion.LookRotation(lookTarget - transform.position);

        transform.rotation = Quaternion.Slerp(
            transform.rotation,
            desiredRotation,
            rotationSpeed * Time.deltaTime
        );

        if (drawDebug)
        {
            // Giallo: Dove vorrebbe andare la camera senza collisioni
            Debug.DrawLine(lookTarget, desiredPosition, Color.yellow);
            // Verde: Dove sta effettivamente andando la camera
            Debug.DrawLine(lookTarget, finalPosition, Color.green);
            // Blu: La direzione in cui sta guardando
            Debug.DrawRay(transform.position, transform.forward * 5f, Color.cyan);
        }
    }

    private Vector3 ResolveCameraCollision(Vector3 lookTarget, Vector3 desiredPosition)
    {
        Vector3 direction = desiredPosition - lookTarget;
        float desiredDistance = direction.magnitude;

        if (desiredDistance <= 0.01f)
            return desiredPosition;

        direction /= desiredDistance;

        if (Physics.SphereCast(
                lookTarget,
                cameraRadius,
                direction,
                out RaycastHit hit,
                desiredDistance,
                collisionMask,
                QueryTriggerInteraction.Ignore))
        {
            float correctedDistance = Mathf.Max(
                minDistanceFromTarget,
                hit.distance - collisionPadding
            );

            Vector3 correctedPosition = lookTarget + direction * correctedDistance;

            if (drawDebug)
            {
                // DEBUG SPECIFICO: Cosa stiamo colpendo?
                Debug.Log($"[FollowCamera] Collisione rilevata con: {hit.collider.name} (Layer: {LayerMask.LayerToName(hit.collider.gameObject.layer)}). Distanza hit: {hit.distance}");

                // Rosso: Il punto esatto e la normale della collisione
                Debug.DrawRay(hit.point, hit.normal * 2f, Color.red);
                Debug.DrawLine(lookTarget, hit.point, Color.magenta);
            }

            return correctedPosition;
        }

        return desiredPosition;
    }

    public void SetTarget(Transform newTarget, bool snapImmediately = true)
    {
        target = newTarget;

        if (snapImmediately)
            SnapToTarget();
    }

    public void SnapToTarget()
    {
        if (target == null)
            return;

        Vector3 lookTarget = target.position + Vector3.up * lookHeight;
        Vector3 desiredPosition = target.TransformPoint(offset);

        transform.position = enableCollisionAvoidance
            ? ResolveCameraCollision(lookTarget, desiredPosition)
            : desiredPosition;

        transform.rotation = Quaternion.LookRotation(lookTarget - transform.position);
    }
}