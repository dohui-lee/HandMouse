using System.Text;
using UnityEngine;

/// <summary>
/// Frozen-axis relative mouse cursor with exact OVRSkeleton.BoneId lookup.
/// This version adds wrist-based control point modes so you can directly compare:
/// PalmOnly, McpOnly, WristOnly, PalmMcp, PalmWrist, McpWrist, PalmMcpWrist.
/// 
/// Recommended:
/// - bodySkeleton: same OVRSkeleton used by your working OVRBodyExactJointVisualizer.
/// - Start with Control Point Mode = PalmMcpWrist, weights P/M/W = 0.35/0.45/0.20.
/// - If wrist is unstable, compare with PalmMcp.
/// </summary>
public class OVRStablePointRelativeMouse_FrozenAxes_ExactBoneId_WristModes : MonoBehaviour
{
    public enum BodySide { Left, Right }

    public enum ControlPointMode
    {
        PalmOnly,
        McpOnly,
        WristOnly,
        PalmMcp,
        PalmWrist,
        McpWrist,
        PalmMcpWrist
    }

    [Header("Required")]
    public OVRSkeleton bodySkeleton;

    [Header("Target UI")]
    public RectTransform targetWindow;
    public RectTransform cursorRect;
    public bool autoParentCursorToWindow = true;
    public bool forceCursorCenterAnchor = true;

    [Header("Which Hand")]
    public BodySide side = BodySide.Right;

    [Header("Activation")]
    public bool alwaysActive = true;
    public bool externalActive = false;

    [Header("Grab Gesture Activation")]
    public bool useGrabGestureActivation = true;
    public bool debugForceGrabActive = false;

    [Range(0f, 1f)] public float grabEnterScore = 0.55f;
    [Range(0f, 1f)] public float grabExitScore = 0.35f;
    public float perFingerClosedDistance = 0.070f;
    public float fingerOpenDistance = 0.120f;
    [Range(1, 4)] public int minClosedFingersForGrab = 2;

    [Tooltip("T2I tap과 충돌하면 false 추천.")]
    public bool includeIndexInGrab = true;
    public bool includeMiddleInGrab = true;
    public bool includeRingInGrab = true;
    public bool includeLittleInGrab = true;

    [Header("Control Point Mode")]
    public ControlPointMode controlPointMode = ControlPointMode.PalmMcpWrist;

    [Tooltip("PalmMcp / PalmWrist / McpWrist / PalmMcpWrist 모드에서 사용")]
    public float palmWeight = 0.35f;

    [Tooltip("PalmMcp / McpWrist / PalmMcpWrist 모드에서 사용")]
    public float mcpCenterWeight = 0.45f;

    [Tooltip("PalmWrist / McpWrist / PalmMcpWrist 모드에서 사용")]
    public float wristWeight = 0.20f;

    [Tooltip("MCP가 하나도 안 잡히면 palm으로 fallback")]
    public bool fallbackToPalmWhenMcpMissing = true;

    [Tooltip("wrist가 안 잡히면 palm으로 fallback")]
    public bool fallbackToPalmWhenWristMissing = true;

    [Header("Movement Plane")]
    [Tooltip("비워두면 Camera 기준 수평 평면을 사용")]
    public Transform surfacePlaneTransform;

    [Tooltip("바닥/책상 평면이면 false 추천. 수직 보드면 true.")]
    public bool useSurfaceLocalYForCursorUp = false;

    public bool invertX = false;
    public bool invertY = false;

    [Header("Mouse Movement")]
    public float pixelsPerMeterX = 7500f;
    public float pixelsPerMeterY = 7500f;

    [Tooltip("stable point를 쓰면 0.00005~0.00015 추천")]
    public float radialDeadzoneMeters = 0.00010f;

    public bool useSoftDeadzone = true;
    public float softDeadzoneFeatherMeters = 0.00025f;

    [Tooltip("너무 빠른 순간 이동 제거. 0이면 사용 안 함.")]
    public float maxDeltaMetersPerFrame = 0.04f;

    [Tooltip("Control point smoothing. 값이 클수록 반응 빠름.")]
    public float controlPointSmoothing = 35f;

    [Tooltip("Cursor smoothing. 값이 클수록 반응 빠름.")]
    public float cursorSmoothing = 100f;

    public bool startAtCenter = true;

    [Header("Clamp")]
    public bool clampCursorInsideWindow = true;

    [Header("Console Debug")]
    public bool logStatus = true;
    public float logInterval = 1.0f;
    public bool logMovementWhileMoving = false;

    private float nextLogTime = 0f;

    private Transform palmTransform;
    private Transform wristTransform;
    private Transform indexMcpTransform;
    private Transform middleMcpTransform;
    private Transform ringMcpTransform;
    private Transform littleMcpTransform;
    private Transform indexTipTransform;
    private Transform middleTipTransform;
    private Transform ringTipTransform;
    private Transform littleTipTransform;

    private string palmBoneName = "NULL";
    private string wristBoneName = "NULL";
    private string indexMcpBoneName = "NULL";
    private string middleMcpBoneName = "NULL";
    private string ringMcpBoneName = "NULL";
    private string littleMcpBoneName = "NULL";
    private string indexTipBoneName = "NULL";
    private string middleTipBoneName = "NULL";
    private string ringTipBoneName = "NULL";
    private string littleTipBoneName = "NULL";

    private bool isControlling = false;
    private bool hasFilteredControlPoint = false;
    private bool hasPreviousControlPoint = false;

    private Vector3 rawControlPoint;
    private Vector3 filteredControlPoint;
    private Vector3 previousFilteredControlPoint;
    private Vector3 palmPos;
    private Vector3 wristPos;
    private Vector3 mcpCenter;
    private int availableMcpCount = 0;

    private Vector2 currentCursorPos;
    private Vector2 targetCursorPos;
    private Vector3 frozenAxisX;
    private Vector3 frozenAxisY;
    private Vector3 frozenNormal;
    private Vector2 deltaMeters;
    private Vector2 deltaPixels;

    private bool isGrabActive = false;
    private bool grabDownThisFrame = false;
    private bool grabUpThisFrame = false;
    private float grabScore = 0f;
    private int closedFingerCount = 0;
    private int availableFingerCount = 0;

    private float indexDistance = -1f;
    private float middleDistance = -1f;
    private float ringDistance = -1f;
    private float littleDistance = -1f;

    private readonly StringBuilder sb = new StringBuilder();

    private void Awake()
    {
        if (bodySkeleton == null)
            bodySkeleton = GetComponent<OVRSkeleton>();
    }

    private void Start()
    {
        if (MouseManager.Instance.Cursor != null && MouseManager.Instance.TargetWindow != null)
        {
            cursorRect = MouseManager.Instance.Cursor;
            targetWindow = MouseManager.Instance.TargetWindow;
        }


        SetupCursorRect();

        currentCursorPos = startAtCenter ? Vector2.zero : cursorRect.anchoredPosition;

        if (clampCursorInsideWindow)
            currentCursorPos = ClampToWindow(currentCursorPos, targetWindow, cursorRect);

        targetCursorPos = currentCursorPos;
        cursorRect.anchoredPosition = currentCursorPos;
    }

    private void Update()
    {
        grabDownThisFrame = false;
        grabUpThisFrame = false;
        deltaMeters = Vector2.zero;
        deltaPixels = Vector2.zero;

        if (!IsSkeletonReady())
        {
            hasFilteredControlPoint = false;
            hasPreviousControlPoint = false;
            EndControl();
            UpdateDebug("Skeleton not ready");
            return;
        }

        ResolveJoints();

        if (palmTransform == null)
        {
            hasFilteredControlPoint = false;
            hasPreviousControlPoint = false;
            EndControl();
            UpdateDebug("Palm missing");
            return;
        }

        rawControlPoint = ComputeControlPoint();
        UpdateFilteredControlPoint(rawControlPoint);
        UpdateGrabGestureState();

        bool baseActive = alwaysActive || externalActive;
        bool gestureAllowsMotion = !useGrabGestureActivation || isGrabActive;
        bool desiredActive = baseActive && gestureAllowsMotion;

        if (!baseActive)
        {
            EndControl();
            UpdateDebug("Inactive");
            return;
        }

        if (!desiredActive)
        {
            EndControl();
            UpdateDebug(useGrabGestureActivation ? "Waiting for grab / mouse lifted" : "Inactive");
            return;
        }

        if (!isControlling)
        {
            BeginControl();
            UpdateDebug(grabDownThisFrame ? "Grab down / frozen-axis stroke start" : "Frozen-axis stroke start");
            return;
        }

        UpdateCursorLikeMouse();
    }

    public void SetControlActive(bool active)
    {
        if (externalActive == active)
            return;

        externalActive = active;

        if (active)
        {
            isControlling = false;
            hasPreviousControlPoint = false;
        }
        else
        {
            EndControl();
        }
    }

    public void Recenter()
    {
        isControlling = false;
        hasPreviousControlPoint = false;
        currentCursorPos = Vector2.zero;

        if (clampCursorInsideWindow)
            currentCursorPos = ClampToWindow(currentCursorPos, targetWindow, cursorRect);

        targetCursorPos = currentCursorPos;
        cursorRect.anchoredPosition = currentCursorPos;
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
            palmTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandPalm, out palmBoneName);
            wristTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandWristTwist, out wristBoneName);

            indexMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandIndexMetacarpal, out indexMcpBoneName);
            middleMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandMiddleMetacarpal, out middleMcpBoneName);
            ringMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandRingMetacarpal, out ringMcpBoneName);
            littleMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandLittleMetacarpal, out littleMcpBoneName);

            indexTipTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandIndexTip, out indexTipBoneName);
            middleTipTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandMiddleTip, out middleTipBoneName);
            ringTipTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandRingTip, out ringTipBoneName);
            littleTipTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandLittleTip, out littleTipBoneName);
        }
        else
        {
            palmTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandPalm, out palmBoneName);
            wristTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandWristTwist, out wristBoneName);

            indexMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandIndexMetacarpal, out indexMcpBoneName);
            middleMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandMiddleMetacarpal, out middleMcpBoneName);
            ringMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandRingMetacarpal, out ringMcpBoneName);
            littleMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandLittleMetacarpal, out littleMcpBoneName);

            indexTipTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandIndexTip, out indexTipBoneName);
            middleTipTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandMiddleTip, out middleTipBoneName);
            ringTipTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandRingTip, out ringTipBoneName);
            littleTipTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandLittleTip, out littleTipBoneName);
        }
    }

    private Transform FindBoneTransform(OVRSkeleton.BoneId targetId, out string boneName)
    {
        foreach (var bone in bodySkeleton.Bones)
        {
            if (bone == null || bone.Transform == null)
                continue;

            if (bone.Id == targetId)
            {
                boneName = targetId.ToString();
                return bone.Transform;
            }
        }

        boneName = "NULL: " + targetId;
        return null;
    }

    private Vector3 ComputeControlPoint()
    {
        palmPos = palmTransform.position;
        wristPos = wristTransform != null ? wristTransform.position : palmPos;
        mcpCenter = ComputeMcpCenter(out availableMcpCount);

        bool hasMcp = availableMcpCount > 0;
        bool hasWrist = wristTransform != null;

        switch (controlPointMode)
        {
            case ControlPointMode.PalmOnly:
                return palmPos;

            case ControlPointMode.McpOnly:
                return hasMcp ? mcpCenter : palmPos;

            case ControlPointMode.WristOnly:
                return hasWrist ? wristPos : palmPos;

            case ControlPointMode.PalmMcp:
                return WeightedAverage(palmPos, palmWeight, hasMcp ? mcpCenter : palmPos, mcpCenterWeight);

            case ControlPointMode.PalmWrist:
                return WeightedAverage(palmPos, palmWeight, hasWrist ? wristPos : palmPos, wristWeight);

            case ControlPointMode.McpWrist:
                return WeightedAverage(hasMcp ? mcpCenter : palmPos, mcpCenterWeight, hasWrist ? wristPos : palmPos, wristWeight);

            case ControlPointMode.PalmMcpWrist:
            default:
                return WeightedAverage3(
                    palmPos, palmWeight,
                    hasMcp ? mcpCenter : palmPos, mcpCenterWeight,
                    hasWrist ? wristPos : palmPos, wristWeight
                );
        }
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

    private void UpdateFilteredControlPoint(Vector3 rawPoint)
    {
        if (!hasFilteredControlPoint)
        {
            filteredControlPoint = rawPoint;
            previousFilteredControlPoint = filteredControlPoint;
            hasFilteredControlPoint = true;
            hasPreviousControlPoint = false;
            return;
        }

        float t = 1f - Mathf.Exp(-controlPointSmoothing * Time.deltaTime);
        filteredControlPoint = Vector3.Lerp(filteredControlPoint, rawPoint, t);
    }

    private void BeginControl()
    {
        isControlling = true;
        hasPreviousControlPoint = false;
        SetFrozenAxes();
        previousFilteredControlPoint = filteredControlPoint;
        hasPreviousControlPoint = true;
        targetCursorPos = currentCursorPos;
    }

    private void EndControl()
    {
        isControlling = false;
        hasPreviousControlPoint = false;
    }

    private void SetFrozenAxes()
    {
        Transform cam = Camera.main != null ? Camera.main.transform : null;

        if (surfacePlaneTransform != null)
        {
            frozenAxisX = surfacePlaneTransform.right;

            if (useSurfaceLocalYForCursorUp)
            {
                frozenAxisY = surfacePlaneTransform.up;
                frozenNormal = surfacePlaneTransform.forward;
            }
            else
            {
                frozenAxisY = surfacePlaneTransform.forward;
                frozenNormal = surfacePlaneTransform.up;
            }
        }
        else if (cam != null)
        {
            frozenAxisX = Vector3.ProjectOnPlane(cam.right, Vector3.up).normalized;
            frozenAxisY = Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized;
            frozenNormal = Vector3.up;
        }
        else
        {
            frozenAxisX = Vector3.right;
            frozenAxisY = Vector3.forward;
            frozenNormal = Vector3.up;
        }

        frozenAxisX = SafeNormalize(frozenAxisX, Vector3.right);
        frozenAxisY = Vector3.ProjectOnPlane(frozenAxisY, frozenAxisX);
        frozenAxisY = SafeNormalize(frozenAxisY, Vector3.forward);
        frozenNormal = Vector3.Cross(frozenAxisX, frozenAxisY);
        frozenNormal = SafeNormalize(frozenNormal, Vector3.up);

        if (invertX) frozenAxisX = -frozenAxisX;
        if (invertY) frozenAxisY = -frozenAxisY;
    }

    private void UpdateCursorLikeMouse()
    {
        if (!hasPreviousControlPoint)
        {
            previousFilteredControlPoint = filteredControlPoint;
            hasPreviousControlPoint = true;
            return;
        }

        Vector3 delta3D = filteredControlPoint - previousFilteredControlPoint;
        previousFilteredControlPoint = filteredControlPoint;

        deltaMeters = new Vector2(
            Vector3.Dot(delta3D, frozenAxisX),
            Vector3.Dot(delta3D, frozenAxisY)
        );

        deltaMeters = useSoftDeadzone
            ? ApplySoftDeadzone(deltaMeters, radialDeadzoneMeters, softDeadzoneFeatherMeters)
            : ApplyHardRadialDeadzone(deltaMeters, radialDeadzoneMeters);

        if (maxDeltaMetersPerFrame > 0f && deltaMeters.magnitude > maxDeltaMetersPerFrame)
            deltaMeters = deltaMeters.normalized * maxDeltaMetersPerFrame;

        deltaPixels = new Vector2(deltaMeters.x * pixelsPerMeterX, deltaMeters.y * pixelsPerMeterY);

        targetCursorPos += deltaPixels;

        if (clampCursorInsideWindow)
            targetCursorPos = ClampToWindow(targetCursorPos, targetWindow, cursorRect);

        float t = 1f - Mathf.Exp(-cursorSmoothing * Time.deltaTime);
        currentCursorPos = Vector2.Lerp(currentCursorPos, targetCursorPos, t);

        if (clampCursorInsideWindow)
            currentCursorPos = ClampToWindow(currentCursorPos, targetWindow, cursorRect);

        cursorRect.anchoredPosition = currentCursorPos;
        cursorRect.ForceUpdateRectTransforms();

        UpdateDebug("Moving / frozen axes");
    }

    private Vector2 ApplyHardRadialDeadzone(Vector2 delta, float deadzoneMeters)
    {
        float mag = delta.magnitude;
        if (mag <= deadzoneMeters) return Vector2.zero;
        return delta.normalized * (mag - deadzoneMeters);
    }

    private Vector2 ApplySoftDeadzone(Vector2 delta, float deadzoneMeters, float featherMeters)
    {
        float mag = delta.magnitude;
        if (mag <= 0.0000001f) return Vector2.zero;
        if (deadzoneMeters <= 0f) return delta;

        if (mag <= deadzoneMeters)
        {
            float keep = Mathf.SmoothStep(0f, 0.25f, mag / Mathf.Max(0.0000001f, deadzoneMeters));
            return delta * keep;
        }

        float feather = Mathf.Max(0.0000001f, featherMeters);
        float x = Mathf.Clamp01((mag - deadzoneMeters) / feather);
        float scale = Mathf.Lerp(0.25f, 1f, Mathf.SmoothStep(0f, 1f, x));
        return delta * scale;
    }

    private void UpdateGrabGestureState()
    {
        if (debugForceGrabActive)
        {
            SetGrabState(true);
            grabScore = 1f;
            closedFingerCount = 4;
            availableFingerCount = 4;
            return;
        }

        if (!useGrabGestureActivation)
        {
            SetGrabState(false);
            grabScore = 0f;
            closedFingerCount = 0;
            availableFingerCount = 0;
            return;
        }

        availableFingerCount = 0;
        closedFingerCount = 0;
        float scoreSum = 0f;

        indexDistance = middleDistance = ringDistance = littleDistance = -1f;

        if (includeIndexInGrab) AccumulateFingerScore(indexTipTransform, ref indexDistance, ref scoreSum);
        if (includeMiddleInGrab) AccumulateFingerScore(middleTipTransform, ref middleDistance, ref scoreSum);
        if (includeRingInGrab) AccumulateFingerScore(ringTipTransform, ref ringDistance, ref scoreSum);
        if (includeLittleInGrab) AccumulateFingerScore(littleTipTransform, ref littleDistance, ref scoreSum);

        grabScore = availableFingerCount > 0 ? scoreSum / availableFingerCount : 0f;

        bool shouldEnter = !isGrabActive && grabScore >= grabEnterScore && closedFingerCount >= minClosedFingersForGrab;
        bool shouldExit = isGrabActive && (grabScore <= grabExitScore || closedFingerCount < minClosedFingersForGrab);

        if (shouldEnter) SetGrabState(true);
        else if (shouldExit) SetGrabState(false);
    }

    private void AccumulateFingerScore(Transform fingerTip, ref float distanceStorage, ref float scoreSum)
    {
        if (palmTransform == null || fingerTip == null) return;

        float distance = Vector3.Distance(fingerTip.position, palmTransform.position);
        distanceStorage = distance;
        availableFingerCount++;

        float denom = Mathf.Max(0.00001f, fingerOpenDistance - perFingerClosedDistance);
        float fingerScore = Mathf.Clamp01((fingerOpenDistance - distance) / denom);
        scoreSum += fingerScore;

        if (distance <= perFingerClosedDistance)
            closedFingerCount++;
    }

    private void SetGrabState(bool active)
    {
        if (isGrabActive == active) return;

        isGrabActive = active;
        grabDownThisFrame = active;
        grabUpThisFrame = !active;

        if (!active)
        {
            EndControl();
        }
        else
        {
            isControlling = false;
            hasPreviousControlPoint = false;
        }
    }

    private void SetupCursorRect()
    {
        if (autoParentCursorToWindow && cursorRect.parent != targetWindow)
            cursorRect.SetParent(targetWindow, false);

        if (forceCursorCenterAnchor)
        {
            cursorRect.anchorMin = new Vector2(0.5f, 0.5f);
            cursorRect.anchorMax = new Vector2(0.5f, 0.5f);
            cursorRect.pivot = new Vector2(0.5f, 0.5f);
        }
    }

    private Vector2 ClampToWindow(Vector2 pos, RectTransform window, RectTransform cursor)
    {
        Rect rect = window.rect;
        float halfCursorW = cursor.rect.width * 0.5f;
        float halfCursorH = cursor.rect.height * 0.5f;

        float minX = rect.xMin + halfCursorW;
        float maxX = rect.xMax - halfCursorW;
        float minY = rect.yMin + halfCursorH;
        float maxY = rect.yMax - halfCursorH;

        if (minX > maxX) { minX = 0f; maxX = 0f; }
        if (minY > maxY) { minY = 0f; maxY = 0f; }

        pos.x = Mathf.Clamp(pos.x, minX, maxX);
        pos.y = Mathf.Clamp(pos.y, minY, maxY);
        return pos;
    }

    private Vector3 SafeNormalize(Vector3 v, Vector3 fallback)
    {
        if (v.sqrMagnitude < 0.000001f)
            return fallback.normalized;
        return v.normalized;
    }

    private void UpdateDebug(string state)
    {
        if (!logStatus) return;

        bool isMoving = state.StartsWith("Moving");
        if (isMoving && !logMovementWhileMoving) return;
        if (Time.time < nextLogTime) return;
        nextLogTime = Time.time + Mathf.Max(0.01f, logInterval);

        sb.Clear();
        sb.AppendLine("[OVRStablePointRelativeMouse_FrozenAxes_ExactBoneId_WristModes]");
        sb.AppendLine($"State: {state}");
        sb.AppendLine($"Mode: {controlPointMode}");
        sb.AppendLine($"Skeleton Ready: {IsSkeletonReady()}");
        sb.AppendLine($"Palm: {palmBoneName}");
        sb.AppendLine($"Wrist: {wristBoneName}");
        sb.AppendLine($"MCP: {indexMcpBoneName} | {middleMcpBoneName} | {ringMcpBoneName} | {littleMcpBoneName}");
        sb.AppendLine($"Available MCP: {availableMcpCount}");
        sb.AppendLine($"Weights P/M/W: {palmWeight:F2}, {mcpCenterWeight:F2}, {wristWeight:F2}");
        sb.AppendLine($"Palm-Wrist dist: {(palmTransform != null && wristTransform != null ? Vector3.Distance(palmPos, wristPos) : -1f):F5}");
        sb.AppendLine($"Palm-MCP dist: {(availableMcpCount > 0 ? Vector3.Distance(palmPos, mcpCenter) : -1f):F5}");
        sb.AppendLine($"Control raw: {rawControlPoint.x:F3}, {rawControlPoint.y:F3}, {rawControlPoint.z:F3}");
        sb.AppendLine($"Delta meters: {deltaMeters.x:F5}, {deltaMeters.y:F5}");
        sb.AppendLine($"Delta pixels: {deltaPixels.x:F2}, {deltaPixels.y:F2}");
        sb.AppendLine($"Grab: {isGrabActive}, score={grabScore:F2}, closed={closedFingerCount}/{availableFingerCount}");
        sb.AppendLine($"Cursor: {currentCursorPos.x:F1}, {currentCursorPos.y:F1}");
        Debug.Log(sb.ToString());
    }
}
