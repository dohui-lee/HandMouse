using System;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// Quantitatively compares multiple candidate control points from the same OVRSkeleton:
/// PalmOnly, McpOnly, WristOnly, PalmMcp, PalmWrist, McpWrist, PalmMcpWrist.
/// 
/// It does NOT move the cursor. It only records/logs metrics.
/// Use this to compare stability when holding still or while doing controlled motions.
/// 
/// Metrics:
/// - totalPathMeters: sum of frame-to-frame 2D projected delta magnitude.
/// - meanDeltaMeters: average projected delta magnitude per frame.
/// - rmsDeltaMeters: RMS of projected delta magnitude.
/// - projectedStdMeters: 2D standard deviation of projected position during the trial.
/// - meanJerkMeters: average change of delta vector, useful for "chunky/jittery" feel.
/// 
/// Basic use:
/// 1. Attach to same FullBody OVRSkeleton.
/// 2. Press R to start/stop recording.
/// 3. Hold still for 5~10s or perform the same movement.
/// 4. Check Console summary and CSV at Application.persistentDataPath.
/// </summary>
public class OVRControlPointQuantLogger : MonoBehaviour
{
    public enum BodySide { Left, Right }

    private enum Candidate
    {
        PalmOnly,
        McpOnly,
        WristOnly,
        PalmMcp,
        PalmWrist,
        McpWrist,
        PalmMcpWrist
    }

    private class Stats
    {
        public string name;
        public int count;
        public bool hasPrev;
        public Vector2 prevPos;
        public Vector2 prevDelta;
        public float sumX;
        public float sumY;
        public float sumX2;
        public float sumY2;
        public float totalPath;
        public float sumDelta;
        public float sumDelta2;
        public float maxDelta;
        public float sumJerk;

        public Stats(string name)
        {
            this.name = name;
        }

        public void Reset()
        {
            count = 0;
            hasPrev = false;
            prevPos = Vector2.zero;
            prevDelta = Vector2.zero;
            sumX = sumY = sumX2 = sumY2 = 0f;
            totalPath = sumDelta = sumDelta2 = maxDelta = sumJerk = 0f;
        }

        public void Add(Vector2 pos)
        {
            count++;
            sumX += pos.x;
            sumY += pos.y;
            sumX2 += pos.x * pos.x;
            sumY2 += pos.y * pos.y;

            if (!hasPrev)
            {
                prevPos = pos;
                prevDelta = Vector2.zero;
                hasPrev = true;
                return;
            }

            Vector2 d = pos - prevPos;
            float mag = d.magnitude;

            totalPath += mag;
            sumDelta += mag;
            sumDelta2 += mag * mag;
            if (mag > maxDelta) maxDelta = mag;

            sumJerk += (d - prevDelta).magnitude;

            prevPos = pos;
            prevDelta = d;
        }

        public string Summary(float duration)
        {
            float n = Mathf.Max(1, count);
            float meanX = sumX / n;
            float meanY = sumY / n;
            float varX = Mathf.Max(0f, sumX2 / n - meanX * meanX);
            float varY = Mathf.Max(0f, sumY2 / n - meanY * meanY);
            float projectedStd = Mathf.Sqrt(varX + varY);

            float meanDelta = sumDelta / n;
            float rmsDelta = Mathf.Sqrt(sumDelta2 / n);
            float meanJerk = sumJerk / n;
            float pathPerSec = duration > 0f ? totalPath / duration : 0f;

            return $"{name}, count={count}, path={totalPath:F6}m, path/s={pathPerSec:F6}m/s, meanDelta={meanDelta:F7}m, rmsDelta={rmsDelta:F7}m, maxDelta={maxDelta:F7}m, std={projectedStd:F7}m, meanJerk={meanJerk:F7}m";
        }

        public string CsvSummary(float duration)
        {
            float n = Mathf.Max(1, count);
            float meanX = sumX / n;
            float meanY = sumY / n;
            float varX = Mathf.Max(0f, sumX2 / n - meanX * meanX);
            float varY = Mathf.Max(0f, sumY2 / n - meanY * meanY);
            float projectedStd = Mathf.Sqrt(varX + varY);

            float meanDelta = sumDelta / n;
            float rmsDelta = Mathf.Sqrt(sumDelta2 / n);
            float meanJerk = sumJerk / n;
            float pathPerSec = duration > 0f ? totalPath / duration : 0f;

            return $"{name},{count},{duration:F4},{totalPath:F8},{pathPerSec:F8},{meanDelta:F8},{rmsDelta:F8},{maxDelta:F8},{projectedStd:F8},{meanJerk:F8}";
        }
    }

    [Header("Required")]
    public OVRSkeleton bodySkeleton;

    [Header("Which Hand")]
    public BodySide side = BodySide.Right;

    [Header("Weights")]
    public float palmWeight = 0.35f;
    public float mcpWeight = 0.45f;
    public float wristWeight = 0.20f;

    [Header("Projection Axes")]
    public Transform surfacePlaneTransform;
    public bool useSurfaceLocalYForCursorUp = false;
    public bool freezeAxesAtRecordStart = true;

    [Header("Recording")]
    public KeyCode toggleRecordKey = KeyCode.R;
    public bool autoRecordOnStart = false;
    public float autoStopAfterSeconds = 0f;

    [Header("CSV")]
    public bool writeCsv = true;
    public string csvPrefix = "control_point_quant";

    [Header("Console")]
    public bool logFrameAvailability = false;

    private Transform palmTransform;
    private Transform wristTransform;
    private Transform indexMcpTransform;
    private Transform middleMcpTransform;
    private Transform ringMcpTransform;
    private Transform littleMcpTransform;

    private Vector3 axisX;
    private Vector3 axisY;
    private Vector3 normal;

    private bool isRecording;
    private float recordStartTime;
    private string csvPath;
    private StreamWriter writer;

    private readonly Stats[] stats = new Stats[]
    {
        new Stats("PalmOnly"),
        new Stats("McpOnly"),
        new Stats("WristOnly"),
        new Stats("PalmMcp"),
        new Stats("PalmWrist"),
        new Stats("McpWrist"),
        new Stats("PalmMcpWrist")
    };

    private void Awake()
    {
        if (bodySkeleton == null)
            bodySkeleton = GetComponent<OVRSkeleton>();
    }

    private void Start()
    {
        if (autoRecordOnStart)
            StartRecording();
    }

    private void Update()
    {
        if (Input.GetKeyDown(toggleRecordKey))
        {
            if (isRecording) StopRecording();
            else StartRecording();
        }

        if (!isRecording)
            return;

        if (autoStopAfterSeconds > 0f && Time.time - recordStartTime >= autoStopAfterSeconds)
        {
            StopRecording();
            return;
        }

        if (!IsSkeletonReady())
            return;

        ResolveJoints();

        if (palmTransform == null)
            return;

        if (!freezeAxesAtRecordStart)
            SetAxes();

        Vector3 palm = palmTransform.position;
        Vector3 wrist = wristTransform != null ? wristTransform.position : palm;
        Vector3 mcp = ComputeMcpCenter(out int mcpCount);

        Vector3 palmMcp = WeightedAverage(palm, palmWeight, mcp, mcpWeight);
        Vector3 palmWrist = WeightedAverage(palm, palmWeight, wrist, wristWeight);
        Vector3 mcpWrist = WeightedAverage(mcp, mcpWeight, wrist, wristWeight);
        Vector3 palmMcpWrist = WeightedAverage3(palm, palmWeight, mcp, mcpWeight, wrist, wristWeight);

        AddSample((int)Candidate.PalmOnly, palm);
        AddSample((int)Candidate.McpOnly, mcp);
        AddSample((int)Candidate.WristOnly, wrist);
        AddSample((int)Candidate.PalmMcp, palmMcp);
        AddSample((int)Candidate.PalmWrist, palmWrist);
        AddSample((int)Candidate.McpWrist, mcpWrist);
        AddSample((int)Candidate.PalmMcpWrist, palmMcpWrist);

        if (writeCsv && writer != null)
        {
            float t = Time.time - recordStartTime;
            writer.WriteLine($"{t:F6},{palm.x:F6},{palm.y:F6},{palm.z:F6},{mcp.x:F6},{mcp.y:F6},{mcp.z:F6},{wrist.x:F6},{wrist.y:F6},{wrist.z:F6},{mcpCount}");
        }

        if (logFrameAvailability)
        {
            Debug.Log($"[OVRControlPointQuantLogger] palm={palmTransform != null}, wrist={wristTransform != null}, mcpCount={mcpCount}");
        }
    }

    [ContextMenu("Start Recording")]
    public void StartRecording()
    {
        if (!IsSkeletonReady())
        {
            Debug.LogWarning("[OVRControlPointQuantLogger] Skeleton not ready.");
            return;
        }

        ResolveJoints();
        SetAxes();

        for (int i = 0; i < stats.Length; i++)
            stats[i].Reset();

        recordStartTime = Time.time;
        isRecording = true;

        if (writeCsv)
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            csvPath = Path.Combine(Application.persistentDataPath, $"{csvPrefix}_{stamp}.csv");
            writer = new StreamWriter(csvPath, false, Encoding.UTF8);
            writer.WriteLine("time,palm_x,palm_y,palm_z,mcp_x,mcp_y,mcp_z,wrist_x,wrist_y,wrist_z,mcp_count");
        }

        Debug.Log($"[OVRControlPointQuantLogger] Recording START. freezeAxes={freezeAxesAtRecordStart}, csv={csvPath}");
    }

    [ContextMenu("Stop Recording")]
    public void StopRecording()
    {
        if (!isRecording)
            return;

        isRecording = false;
        float duration = Mathf.Max(0.0001f, Time.time - recordStartTime);

        if (writer != null)
        {
            writer.Flush();
            writer.Close();
            writer = null;
        }

        StringBuilder sb = new StringBuilder();
        sb.AppendLine("[OVRControlPointQuantLogger] Recording STOP");
        sb.AppendLine($"Duration: {duration:F3}s");
        sb.AppendLine($"Weights P/M/W: {palmWeight:F2}, {mcpWeight:F2}, {wristWeight:F2}");
        sb.AppendLine($"CSV raw path: {csvPath}");
        sb.AppendLine();
        sb.AppendLine("candidate,count,duration,totalPath,pathPerSec,meanDelta,rmsDelta,maxDelta,projectedStd,meanJerk");

        for (int i = 0; i < stats.Length; i++)
            sb.AppendLine(stats[i].CsvSummary(duration));

        sb.AppendLine();
        sb.AppendLine("Readable summary:");
        for (int i = 0; i < stats.Length; i++)
            sb.AppendLine(stats[i].Summary(duration));

        Debug.Log(sb.ToString());
    }

    private void AddSample(int index, Vector3 worldPoint)
    {
        Vector2 projected = new Vector2(
            Vector3.Dot(worldPoint, axisX),
            Vector3.Dot(worldPoint, axisY)
        );

        stats[index].Add(projected);
    }

    private bool IsSkeletonReady()
    {
        return bodySkeleton != null &&
               bodySkeleton.IsInitialized &&
               bodySkeleton.Bones != null &&
               bodySkeleton.Bones.Count > 0;
    }

    private void ResolveJoints()
    {
        if (side == BodySide.Right)
        {
            palmTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandPalm);
            wristTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandWristTwist);
            indexMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandIndexMetacarpal);
            middleMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandMiddleMetacarpal);
            ringMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandRingMetacarpal);
            littleMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandLittleMetacarpal);
        }
        else
        {
            palmTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandPalm);
            wristTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandWristTwist);
            indexMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandIndexMetacarpal);
            middleMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandMiddleMetacarpal);
            ringMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandRingMetacarpal);
            littleMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandLittleMetacarpal);
        }
    }

    private Transform FindBoneTransform(OVRSkeleton.BoneId targetId)
    {
        foreach (var bone in bodySkeleton.Bones)
        {
            if (bone == null || bone.Transform == null)
                continue;

            if (bone.Id == targetId)
                return bone.Transform;
        }

        return null;
    }

    private Vector3 ComputeMcpCenter(out int count)
    {
        Vector3 sum = Vector3.zero;
        count = 0;

        AddPointIfValid(indexMcpTransform, ref sum, ref count);
        AddPointIfValid(middleMcpTransform, ref sum, ref count);
        AddPointIfValid(ringMcpTransform, ref sum, ref count);
        AddPointIfValid(littleMcpTransform, ref sum, ref count);

        if (count <= 0)
            return palmTransform != null ? palmTransform.position : Vector3.zero;

        return sum / count;
    }

    private void AddPointIfValid(Transform t, ref Vector3 sum, ref int count)
    {
        if (t == null) return;
        sum += t.position;
        count++;
    }

    private Vector3 WeightedAverage(Vector3 a, float aw, Vector3 b, float bw)
    {
        float total = Mathf.Max(0.00001f, aw + bw);
        return (a * aw + b * bw) / total;
    }

    private Vector3 WeightedAverage3(Vector3 a, float aw, Vector3 b, float bw, Vector3 c, float cw)
    {
        float total = Mathf.Max(0.00001f, aw + bw + cw);
        return (a * aw + b * bw + c * cw) / total;
    }

    private void SetAxes()
    {
        Transform cam = Camera.main != null ? Camera.main.transform : null;

        if (surfacePlaneTransform != null)
        {
            axisX = surfacePlaneTransform.right;

            if (useSurfaceLocalYForCursorUp)
            {
                axisY = surfacePlaneTransform.up;
                normal = surfacePlaneTransform.forward;
            }
            else
            {
                axisY = surfacePlaneTransform.forward;
                normal = surfacePlaneTransform.up;
            }
        }
        else if (cam != null)
        {
            axisX = Vector3.ProjectOnPlane(cam.right, Vector3.up).normalized;
            axisY = Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized;
            normal = Vector3.up;
        }
        else
        {
            axisX = Vector3.right;
            axisY = Vector3.forward;
            normal = Vector3.up;
        }

        axisX = SafeNormalize(axisX, Vector3.right);
        axisY = Vector3.ProjectOnPlane(axisY, axisX);
        axisY = SafeNormalize(axisY, Vector3.forward);
        normal = Vector3.Cross(axisX, axisY);
        normal = SafeNormalize(normal, Vector3.up);
    }

    private Vector3 SafeNormalize(Vector3 v, Vector3 fallback)
    {
        if (v.sqrMagnitude < 0.000001f)
            return fallback.normalized;

        return v.normalized;
    }

    private void OnDestroy()
    {
        if (writer != null)
        {
            writer.Flush();
            writer.Close();
            writer = null;
        }
    }
}
