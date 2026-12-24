using UnityEngine;
using UnityEngine.AI;

// =====================================================================
// BearMovement - moves the bear with the NavMeshAgent: where to go,
// how fast, turning in place. States call it and never touch the
// agent directly.
//
// 14.11: the Animator moved to BearAnimator (one job per script).
// This script only says HOW the bear moves (speed, sneak); BearAnimator
// turns that into clips.
// =====================================================================
public class BearMovement : MonoBehaviour
{
    private NavMeshAgent agent;
    private float baseSpeed;          // agent speed from the Inspector

    public bool IsMoving => agent != null && agent.velocity.magnitude > 0.1f;

    // Real speed right now, m/s - not the target speed: it grows and
    // falls with the agent's Acceleration. BearAnimator picks clips by it.
    public float CurrentSpeed => agent != null ? agent.velocity.magnitude : 0f;

    // A state asked for a crouched walk (stalking). BearAnimator shows
    // it only while the bear is slow enough.
    public bool Sneaking { get; private set; }

    private void Awake()
    {
        agent = GetComponent<NavMeshAgent>();

        if (agent != null)
            baseSpeed = agent.speed;
    }

    public void MoveTo(Vector3 position)
    {
        if (agent == null)
            return;

        if (!agent.isOnNavMesh)
            return;

        agent.isStopped = false;
        agent.SetDestination(position);
    }

    public void Stop()
    {
        if (agent == null)
            return;

        agent.isStopped = true;
        agent.ResetPath();
    }

    // ---------------------------------------------------------------
    // Pause (10.12, BearCalmLife): the bear stands but keeps its route -
    // the state still thinks it is on its way (HasReachedDestination
    // stays false). Resume walks on. A state's MoveTo or Stop ends it too.
    // hard = no braking (it already stands: the hind legs).
    // ---------------------------------------------------------------
    public bool IsPaused => agent != null && agent.isOnNavMesh && agent.isStopped;

    public void Pause(bool hard = false)
    {
        if (agent == null || !agent.isOnNavMesh)
            return;

        agent.isStopped = true;
        if (hard)
            agent.velocity = Vector3.zero;
    }

    public void Resume()
    {
        if (agent == null || !agent.isOnNavMesh)
            return;

        agent.isStopped = false;
    }

    // ---------------------------------------------------------------
    // Hold (24.12, BearThreatAnimator): on its hind legs the bear does not
    // walk, whatever the state asks. Called every LateUpdate - after the
    // state's MoveTo of this frame; the route is kept. ReleaseHold walks on,
    // if the state still wants to go.
    // ---------------------------------------------------------------
    private bool heldRoute;

    public void HoldStill()
    {
        if (agent == null || !agent.isOnNavMesh)
            return;

        if (!agent.isStopped)
        {
            heldRoute = true;
            agent.isStopped = true;
        }
        else if (!agent.hasPath && !agent.pathPending)
            heldRoute = false;                              // the state stopped it itself
    }

    public void ReleaseHold()
    {
        if (heldRoute && agent != null && agent.isOnNavMesh)
            agent.isStopped = false;
        heldRoute = false;
    }

    public bool HasReachedDestination()
    {
        if (agent == null)
            return false;

        if (agent.pathPending)
            return false;

        return agent.remainingDistance <= agent.stoppingDistance + 0.1f;
    }

    // ---------------------------------------------------------------
    // Speed: 1 = normal (Inspector value), 0.5 = slow walk.
    // States that slow the bear down reset it to 1 when they end.
    // ---------------------------------------------------------------
    public void SetSpeedMultiplier(float multiplier)
    {
        if (agent == null)
            return;

        agent.speed = baseSpeed * multiplier;
    }

    // ---------------------------------------------------------------
    // Braking (25.11): not faster than maxSpeed right now - the agent's
    // own Acceleration (8) would brake too late, so the velocity is cut
    // here, frame by frame, by the caller's braking curve.
    // ---------------------------------------------------------------
    public void LimitSpeed(float maxSpeed)
    {
        if (agent == null)
            return;

        agent.speed = maxSpeed;
        Vector3 velocity = agent.velocity;
        if (velocity.magnitude > maxSpeed)
            agent.velocity = velocity.normalized * maxSpeed;
    }

    // Exact speed in m/s (chase). SetSpeedMultiplier(1) returns to normal.
    public void SetSpeed(float metersPerSecond)
    {
        if (agent == null)
            return;

        agent.speed = metersPerSecond;
    }

    // ---------------------------------------------------------------
    // Sneak (14.11): a state turns it on when it starts and off when
    // it ends - like SetSpeedMultiplier. Only the look changes; the
    // speed is still set by the state.
    // ---------------------------------------------------------------
    public void SetSneak(bool sneak)
    {
        Sneaking = sneak;
    }

    // ---------------------------------------------------------------
    // Turning in place. NavMeshAgent turns the bear only while walking,
    // so standing reactions (stare, after retreat) use these.
    // ---------------------------------------------------------------
    public void FaceTowards(Vector3 point, float degreesPerSecond)
    {
        Vector3 direction = point - transform.position;
        direction.y = 0f;

        if (direction.sqrMagnitude < 0.01f)
            return;

        Quaternion targetRotation = Quaternion.LookRotation(direction);
        transform.rotation = Quaternion.RotateTowards(
            transform.rotation,
            targetRotation,
            degreesPerSecond * Time.deltaTime
        );
    }

    public bool IsFacing(Vector3 point, float maxAngle)
    {
        Vector3 direction = point - transform.position;
        direction.y = 0f;

        if (direction.sqrMagnitude < 0.01f)
            return true;

        return Vector3.Angle(transform.forward, direction) <= maxAngle;
    }
}
