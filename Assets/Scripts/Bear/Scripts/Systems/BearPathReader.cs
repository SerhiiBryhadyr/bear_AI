using System.Collections.Generic;
using UnityEngine;

// =====================================================================
// BearPathReader - how the bear reads where he is going (10_Bear_Hunt
// p. 5.2, 27.12). Not a component: BearHuntState owns one and gives it
// his position while the bear SEES him.
//
//   straightness = how far he got / how long he walked, last ~3 s:
//     a straight walk ~1, a zigzag 0.5-0.8 (the general direction is
//     still clear), circles < 0.5 (cannot be read).
//   turn = his course changed by more than turnAngle.
//
// Readable -> the bear bursts out ahead of him; not -> from the flank.
// =====================================================================
public class BearPathReader
{
    public const float Window = 3f;             // s
    private const float SampleEvery = 0.25f;    // s
    private const float TurnAngle = 45f;        // deg
    private const float MinReadable = 0.5f;

    private struct Sample { public float time; public Vector3 point; }

    private readonly List<Sample> samples = new List<Sample>();
    private readonly List<Vector3> turns = new List<Vector3>();
    private float nextSample;
    private Vector3 course;                     // the last steady course

    public float Straightness { get; private set; } = 1f;
    public Vector3 Direction { get; private set; }      // general direction of the last seconds (zero = he stood)
    public float Pace { get; private set; }             // m/s, average of the last ~3 s (28.12)
    public bool Readable => Direction.sqrMagnitude > 0.01f && Straightness >= MinReadable;
    public int Turns { get; private set; }

    public void Clear()
    {
        samples.Clear();
        turns.Clear();
        nextSample = 0f;
        course = Vector3.zero;
        Straightness = 1f;
        Direction = Vector3.zero;
        Turns = 0;
        Pace = 0f;
    }

    // Every frame while the bear sees him.
    public void Add(Vector3 point, Vector3 velocity)
    {
        if (Time.time < nextSample)
            return;
        nextSample = Time.time + SampleEvery;

        point.y = 0f;
        velocity.y = 0f;
        samples.Add(new Sample { time = Time.time, point = point });
        while (samples.Count > 0 && Time.time - samples[0].time > Window)
            samples.RemoveAt(0);

        // A turning point.
        if (velocity.magnitude > 1f)
        {
            if (course.sqrMagnitude < 0.01f)
                course = velocity.normalized;
            float angle = Vector3.SignedAngle(course, velocity, Vector3.up);
            if (Mathf.Abs(angle) > TurnAngle)
            {
                Turns++;
                turns.Add(point);
                if (turns.Count > 12)
                    turns.RemoveAt(0);
                course = velocity.normalized;
                Debug.Log("[Hunt] turn #" + Turns + " " + angle.ToString("+0;-0") + " deg");
            }
        }

        // Path and net way.
        float path = 0f;
        for (int i = 1; i < samples.Count; i++)
            path += Vector3.Distance(samples[i - 1].point, samples[i].point);
        Vector3 net = samples[samples.Count - 1].point - samples[0].point;
        float time = samples[samples.Count - 1].time - samples[0].time;
        Pace = time > 0.2f ? path / time : velocity.magnitude;
        if (path < 1.5f)
        {
            Direction = Vector3.zero;                       // he stands
            Straightness = 1f;
            return;
        }
        Straightness = net.magnitude / path;
        Direction = net.magnitude > 0.5f ? net.normalized : Vector3.zero;
    }

    public string Describe()
    {
        return "read: straightness " + Straightness.ToString("F2") + ", " + Turns + " turns -> " + (Readable ? "readable (ahead of him)" : "not readable (flank)");
    }

    public void DrawGizmos(float height)
    {
        Gizmos.color = Color.magenta;
        foreach (Vector3 turn in turns)
            Gizmos.DrawWireSphere(new Vector3(turn.x, height, turn.z), 0.4f);
    }
}
