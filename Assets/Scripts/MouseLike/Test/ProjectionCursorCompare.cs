using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Compare projection-axis strategies using the same physical hand/control-point movement.
/// 
/// Same control point -> multiple real UI cursors:
/// - CameraDynamic: X/Y axes follow HMD/camera every frame.
/// - CameraFrozen: X/Y axes are captured from HMD/camera at ResetComparison().
/// - WindowFixed: X/Y axes come from targetWindow transform.
/// - SurfaceFixed: X/Y axes come from surfacePlaneTransform.
/// - WorldFixed: X/Y axes are world right/forward.
/// 
/// Skeleton reading follows OVRBodyExactJointVisualizer style:
/// - LateUpdate()
/// - bodySkeleton.IsInitialized check
/// - bodySkeleton.Bones null/count check
/// - foreach bodySkeleton.Bones
/// - if (bone.Id == targetId) return bone.Transform
/// 
/// No keyboard input.
/// Use public methods from XR events / UI buttons:
/// - ResetComparison()
/// - ClearAllTrails()
/// - SetShowAllProjectionModes(bool)
/// - SetProjectionModeVisible(ProjectionMode, bool)
/// </summary>
public class OVRProjectionModeComparisonController : MonoBehaviour
{
    public enum BodySide
    {
        Left,
        Right
    }

    public enum ControlPointMode
    {
        PalmOnly,
        KnuckleOnly,
        WristOnly,
        PalmKnuckle,
        PalmWrist,
        KnuckleWrist,
        PalmKnuckleWrist
    }

    public enum ProjectionMode
    {
        CameraDynamic,
        CameraFrozen,
        WindowFixed,
        SurfaceFixed,
        WorldFixed
    }

    private class ProjectionCursor
    {
        public ProjectionMode mode;
        public string label;
        public Color color;

        public RectTransform rect;
        public Image image;
        public Text labelText;

        public Vector2 currentCursorPos;
        public Vector2 targetCursorPos;

        public Vector3 rawControlPoint;
        public Vector3 filteredControlPoint;
        public Vector3 previousFilteredControlPoint;

        public Vector3 frozenAxisX;
        public Vector3 frozenAxisY;
        public Vector3 frozenNormal;

        public bool hasFrozenAxes;
        public bool hasFilteredControlPoint;
        public bool hasPreviousControlPoint;

        public float nextTrailTime;
        public readonly List<GameObject> trailDots = new List<GameObject>();
    }

    [Header("Required")]
    public OVRSkeleton bodySkeleton;

    [Header("Target UI")]
    public RectTransform targetWindow;
    public RectTransform cursorRect;

    [Tooltip("Start/LateUpdate에서 MouseManager.Instance.Cursor / TargetWindow를 자동으로 읽어옵니다.")]
    public bool useMouseManagerReferences = true;

    [Header("Which Hand")]
    public BodySide side = BodySide.Right;

    [Header("Control Point")]
    public ControlPointMode controlPointMode = ControlPointMode.PalmOnly;

    [Tooltip("true 추천. Metacarpal은 wrist 쪽에 몰려 보일 수 있어서 실제 knuckle에 가까운 Proximal bone을 씁니다.")]
    public bool useProximalBonesAsKnuckle = true;

    public float palmWeight = 0.35f;
    public float knuckleWeight = 0.45f;
    public float wristWeight = 0.20f;

    [Header("Projection Modes To Show")]
    public bool showAllProjectionModes = true;

    public bool showCameraDynamic = true;
    public bool showCameraFrozen = true;
    public bool showWindowFixed = true;
    public bool showSurfaceFixed = true;
    public bool showWorldFixed = true;

    [Header("Projection Axis Options")]
    [Tooltip("WindowFixed에서 Y축으로 targetWindow.up을 쓸지. 일반 2D window는 true 추천.")]
    public bool useWindowUpForCursorY = true;

    [Tooltip("SurfaceFixed에서 Y축으로 surfacePlaneTransform.up을 쓸지. 바닥/책상 plane이면 false, 수직 보드면 true.")]
    public bool useSurfaceLocalYForCursorUp = false;

    [Tooltip("WorldFixed에서 Y축을 Vector3.forward로 쓸지. false면 Vector3.up을 씁니다.")]
    public bool useWorldForwardForCursorY = true;

    public Transform surfacePlaneTransform;

    public bool invertX = false;
    public bool invertY = false;

    [Header("Mouse Movement")]
    public float pixelsPerMeterX = 7500f;
    public float pixelsPerMeterY = 7500f;

    [Tooltip("비교용이면 0~0.00005 추천.")]
    public float radialDeadzoneMeters = 0.00000f;

    public bool useSoftDeadzone = false;
    public float softDeadzoneFeatherMeters = 0.00020f;

    [Tooltip("너무 큰 순간 이동 제거. 0이면 사용 안 함.")]
    public float maxDeltaMetersPerFrame = 0.04f;

    [Tooltip("원 궤적/raw 비교는 500~1000 추천. 안정화 비교는 30~80 정도.")]
    public float controlPointSmoothing = 1000f;

    [Tooltip("원 궤적/raw 비교는 500~1000 추천. 안정화 비교는 80~150 정도.")]
    public float cursorSmoothing = 1000f;

    [Header("Cursor Visual")]
    public bool copyVisualFromCursorRect = false;
    public Vector2 fallbackCursorSize = new Vector2(34f, 34f);

    public bool offsetCursorsAtStart = true;
    public float startOffsetStepPixels = 75f;

    public bool showLabels = true;
    public int labelFontSize = 14;

    [Header("Trails")]
    public bool showTrails = true;
    public Vector2 trailDotSize = new Vector2(5f, 5f);
    public float trailSampleInterval = 0.05f;
    public int maxTrailDotsPerCursor = 100;
    [Range(0f, 1f)] public float trailAlpha = 0.35f;

    [Header("World Markers")]
    public bool showControlPointMarkers = true;
    public float sphereScale = 0.025f;

    public bool showPalmSphere = true;
    public bool showKnuckleSphere = true;
    public bool showWristSphere = true;
    public bool showCurrentControlPointSphere = true;

    [Header("Debug")]
    public bool logStatus = true;
    public float logInterval = 1.0f;
    public bool logMovement = false;

    private readonly List<ProjectionCursor> projectionCursors = new List<ProjectionCursor>();
    private readonly Dictionary<string, GameObject> worldMarkers = new Dictionary<string, GameObject>();

    private Transform palmTransform;
    private Transform wristTransform;

    private Transform indexKnuckleTransform;
    private Transform middleKnuckleTransform;
    private Transform ringKnuckleTransform;
    private Transform littleKnuckleTransform;

    private string palmBoneName = "NULL";
    private string wristBoneName = "NULL";
    private string indexKnuckleBoneName = "NULL";
    private string middleKnuckleBoneName = "NULL";
    private string ringKnuckleBoneName = "NULL";
    private string littleKnuckleBoneName = "NULL";

    private Vector3 palmPos;
    private Vector3 wristPos;
    private Vector3 knuckleCenter;
    private int availableKnuckleCount;

    private Vector3 currentControlPoint;

    private bool cursorsCreated = false;
    private bool initialized = false;
    private float nextLogTime = 0f;

    private Font cachedBuiltinFont;

    private void Awake()
    {
        if (bodySkeleton == null)
            bodySkeleton = GetComponent<OVRSkeleton>();
    }

    private void Start()
    {
        TryReadMouseManagerReferences();

        if (targetWindow != null)
        {
            CreateProjectionCursorsIfNeeded();
            LayoutCursorsAtStartPositions();
        }
        else
        {
            LogEverySecond("targetWindow is NULL. Waiting for MouseManager or Inspector assignment.");
        }
    }

    private void LateUpdate()
    {
        TryReadMouseManagerReferences();

        if (targetWindow == null)
        {
            LogEverySecond("targetWindow is NULL.");
            return;
        }

        CreateProjectionCursorsIfNeeded();

        if (bodySkeleton == null)
        {
            LogEverySecond("bodySkeleton is NULL.");
            return;
        }

        if (!bodySkeleton.IsInitialized)
        {
            LogEverySecond("OVRSkeleton is NOT initialized yet.");
            return;
        }

        if (bodySkeleton.Bones == null || bodySkeleton.Bones.Count == 0)
        {
            LogEverySecond("OVRSkeleton.Bones is null or empty.");
            return;
        }

        ResolveJointsExact();

        if (palmTransform == null)
        {
            initialized = false;
            SetAllWorldMarkersActive(false);
            LogEverySecond("Palm missing. Exact Body_* BoneId not found in this bodySkeleton.");
            return;
        }

        ComputeBasePoints();
        currentControlPoint = ComputeControlPoint(controlPointMode);
        UpdateWorldMarkers(true);

        if (!initialized)
            ResetComparison();

        if (!initialized)
            return;

        UpdateAllProjectionCursors();

        if (logStatus && Time.time >= nextLogTime)
        {
            Debug.Log(BuildStatus("moving / projection comparison"));
            nextLogTime = Time.time + Mathf.Max(0.01f, logInterval);
        }
    }

    private void TryReadMouseManagerReferences()
    {
        if (!useMouseManagerReferences)
            return;

        if (MouseManager.Instance != null &&
            MouseManager.Instance.Cursor != null &&
            MouseManager.Instance.TargetWindow != null)
        {
            cursorRect = MouseManager.Instance.Cursor;
            targetWindow = MouseManager.Instance.TargetWindow;
        }
    }

    public void ResetComparison()
    {
        if (targetWindow == null)
        {
            LogEverySecond("Cannot reset: targetWindow is NULL.");
            return;
        }

        CreateProjectionCursorsIfNeeded();

        if (bodySkeleton == null || !bodySkeleton.IsInitialized || bodySkeleton.Bones == null || bodySkeleton.Bones.Count == 0)
        {
            LogEverySecond("Cannot reset: bodySkeleton not ready.");
            return;
        }

        ResolveJointsExact();

        if (palmTransform == null)
        {
            LogEverySecond("Cannot reset: palm missing.");
            return;
        }

        ComputeBasePoints();
        currentControlPoint = ComputeControlPoint(controlPointMode);

        for (int i = 0; i < projectionCursors.Count; i++)
        {
            ProjectionCursor c = projectionCursors[i];
            bool visible = IsProjectionVisible(c.mode);

            if (c.rect != null)
                c.rect.gameObject.SetActive(visible);

            if (c.labelText != null)
                c.labelText.gameObject.SetActive(visible && showLabels);

            if (!visible)
                continue;

            c.currentCursorPos = GetStartPosition(c.mode);
            c.targetCursorPos = c.currentCursorPos;

            c.rawControlPoint = currentControlPoint;
            c.filteredControlPoint = c.rawControlPoint;
            c.previousFilteredControlPoint = c.filteredControlPoint;
            c.hasFilteredControlPoint = true;
            c.hasPreviousControlPoint = true;

            GetAxesForMode(c.mode, true, out c.frozenAxisX, out c.frozenAxisY, out c.frozenNormal);
            c.hasFrozenAxes = true;

            c.rect.anchoredPosition = c.currentCursorPos;
            c.rect.SetAsLastSibling();

            ClearTrail(c);

            if (showTrails)
                AddTrailDot(c);
        }

        initialized = true;

        if (logStatus)
            Debug.Log(BuildStatus("reset / initialized"));
    }

    public void ClearAllTrails()
    {
        for (int i = 0; i < projectionCursors.Count; i++)
            ClearTrail(projectionCursors[i]);
    }

    public void SetShowAllProjectionModes(bool value)
    {
        showAllProjectionModes = value;
        ApplyProjectionVisibility();
    }

    public void SetProjectionModeVisible(ProjectionMode mode, bool visible)
    {
        switch (mode)
        {
            case ProjectionMode.CameraDynamic:
                showCameraDynamic = visible;
                break;

            case ProjectionMode.CameraFrozen:
                showCameraFrozen = visible;
                break;

            case ProjectionMode.WindowFixed:
                showWindowFixed = visible;
                break;

            case ProjectionMode.SurfaceFixed:
                showSurfaceFixed = visible;
                break;

            case ProjectionMode.WorldFixed:
                showWorldFixed = visible;
                break;
        }

        ApplyProjectionVisibility();
    }

    public void SetControlPointModePalmOnly()
    {
        controlPointMode = ControlPointMode.PalmOnly;
        ResetComparison();
    }

    public void SetControlPointModePalmKnuckle()
    {
        controlPointMode = ControlPointMode.PalmKnuckle;
        ResetComparison();
    }

    public void SetControlPointModePalmKnuckleWrist()
    {
        controlPointMode = ControlPointMode.PalmKnuckleWrist;
        ResetComparison();
    }

    private void ApplyProjectionVisibility()
    {
        for (int i = 0; i < projectionCursors.Count; i++)
        {
            ProjectionCursor c = projectionCursors[i];
            bool visible = IsProjectionVisible(c.mode);

            if (c.rect != null)
                c.rect.gameObject.SetActive(visible);

            if (c.labelText != null)
                c.labelText.gameObject.SetActive(visible && showLabels);
        }
    }

    private void ResolveJointsExact()
    {
        if (side == BodySide.Right)
        {
            palmTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandPalm, out palmBoneName);
            wristTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandWristTwist, out wristBoneName);

            if (useProximalBonesAsKnuckle)
            {
                indexKnuckleTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandIndexProximal, out indexKnuckleBoneName);
                middleKnuckleTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandMiddleProximal, out middleKnuckleBoneName);
                ringKnuckleTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandRingProximal, out ringKnuckleBoneName);
                littleKnuckleTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandLittleProximal, out littleKnuckleBoneName);
            }
            else
            {
                indexKnuckleTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandIndexMetacarpal, out indexKnuckleBoneName);
                middleKnuckleTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandMiddleMetacarpal, out middleKnuckleBoneName);
                ringKnuckleTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandRingMetacarpal, out ringKnuckleBoneName);
                littleKnuckleTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandLittleMetacarpal, out littleKnuckleBoneName);
            }
        }
        else
        {
            palmTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandPalm, out palmBoneName);
            wristTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandWristTwist, out wristBoneName);

            if (useProximalBonesAsKnuckle)
            {
                indexKnuckleTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandIndexProximal, out indexKnuckleBoneName);
                middleKnuckleTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandMiddleProximal, out middleKnuckleBoneName);
                ringKnuckleTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandRingProximal, out ringKnuckleBoneName);
                littleKnuckleTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandLittleProximal, out littleKnuckleBoneName);
            }
            else
            {
                indexKnuckleTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandIndexMetacarpal, out indexKnuckleBoneName);
                middleKnuckleTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandMiddleMetacarpal, out middleKnuckleBoneName);
                ringKnuckleTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandRingMetacarpal, out ringKnuckleBoneName);
                littleKnuckleTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandLittleMetacarpal, out littleKnuckleBoneName);
            }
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

    private void ComputeBasePoints()
    {
        palmPos = palmTransform.position;
        wristPos = wristTransform != null ? wristTransform.position : palmPos;
        knuckleCenter = ComputeKnuckleCenter(out availableKnuckleCount);
    }

    private Vector3 ComputeKnuckleCenter(out int count)
    {
        Vector3 sum = Vector3.zero;
        count = 0;

        AddPointIfValid(indexKnuckleTransform, ref sum, ref count);
        AddPointIfValid(middleKnuckleTransform, ref sum, ref count);
        AddPointIfValid(ringKnuckleTransform, ref sum, ref count);
        AddPointIfValid(littleKnuckleTransform, ref sum, ref count);

        if (count <= 0)
            return palmTransform != null ? palmTransform.position : Vector3.zero;

        return sum / count;
    }

    private void AddPointIfValid(Transform t, ref Vector3 sum, ref int count)
    {
        if (t == null)
            return;

        sum += t.position;
        count++;
    }

    private Vector3 ComputeControlPoint(ControlPointMode mode)
    {
        bool hasKnuckle = availableKnuckleCount > 0;
        bool hasWrist = wristTransform != null;

        Vector3 knuckle = hasKnuckle ? knuckleCenter : palmPos;
        Vector3 wrist = hasWrist ? wristPos : palmPos;

        switch (mode)
        {
            case ControlPointMode.PalmOnly:
                return palmPos;

            case ControlPointMode.KnuckleOnly:
                return knuckle;

            case ControlPointMode.WristOnly:
                return wrist;

            case ControlPointMode.PalmKnuckle:
                return WeightedAverage(palmPos, palmWeight, knuckle, knuckleWeight);

            case ControlPointMode.PalmWrist:
                return WeightedAverage(palmPos, palmWeight, wrist, wristWeight);

            case ControlPointMode.KnuckleWrist:
                return WeightedAverage(knuckle, knuckleWeight, wrist, wristWeight);

            case ControlPointMode.PalmKnuckleWrist:
            default:
                return WeightedAverage3(palmPos, palmWeight, knuckle, knuckleWeight, wrist, wristWeight);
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

    private void UpdateAllProjectionCursors()
    {
        for (int i = 0; i < projectionCursors.Count; i++)
        {
            ProjectionCursor c = projectionCursors[i];
            bool visible = IsProjectionVisible(c.mode);

            if (c.rect != null && c.rect.gameObject.activeSelf != visible)
                c.rect.gameObject.SetActive(visible);

            if (c.labelText != null && c.labelText.gameObject.activeSelf != (visible && showLabels))
                c.labelText.gameObject.SetActive(visible && showLabels);

            if (!visible)
                continue;

            UpdateSingleProjectionCursor(c);
        }
    }

    private void UpdateSingleProjectionCursor(ProjectionCursor c)
    {
        c.rawControlPoint = currentControlPoint;

        if (!c.hasFilteredControlPoint)
        {
            c.filteredControlPoint = c.rawControlPoint;
            c.previousFilteredControlPoint = c.filteredControlPoint;
            c.hasFilteredControlPoint = true;
            c.hasPreviousControlPoint = true;
            return;
        }

        float filterT = 1f - Mathf.Exp(-controlPointSmoothing * Time.deltaTime);
        c.filteredControlPoint = Vector3.Lerp(c.filteredControlPoint, c.rawControlPoint, filterT);

        if (!c.hasPreviousControlPoint)
        {
            c.previousFilteredControlPoint = c.filteredControlPoint;
            c.hasPreviousControlPoint = true;
            return;
        }

        Vector3 delta3D = c.filteredControlPoint - c.previousFilteredControlPoint;
        c.previousFilteredControlPoint = c.filteredControlPoint;

        Vector3 axisX;
        Vector3 axisY;
        Vector3 normal;

        if (c.mode == ProjectionMode.CameraFrozen)
        {
            if (!c.hasFrozenAxes)
            {
                GetAxesForMode(c.mode, true, out c.frozenAxisX, out c.frozenAxisY, out c.frozenNormal);
                c.hasFrozenAxes = true;
            }

            axisX = c.frozenAxisX;
            axisY = c.frozenAxisY;
            normal = c.frozenNormal;
        }
        else
        {
            GetAxesForMode(c.mode, false, out axisX, out axisY, out normal);
        }

        Vector2 deltaMeters = new Vector2(
            Vector3.Dot(delta3D, axisX),
            Vector3.Dot(delta3D, axisY)
        );

        deltaMeters = useSoftDeadzone
            ? ApplySoftDeadzone(deltaMeters, radialDeadzoneMeters, softDeadzoneFeatherMeters)
            : ApplyHardDeadzone(deltaMeters, radialDeadzoneMeters);

        if (maxDeltaMetersPerFrame > 0f && deltaMeters.magnitude > maxDeltaMetersPerFrame)
            deltaMeters = deltaMeters.normalized * maxDeltaMetersPerFrame;

        Vector2 deltaPixels = new Vector2(
            deltaMeters.x * pixelsPerMeterX,
            deltaMeters.y * pixelsPerMeterY
        );

        c.targetCursorPos += deltaPixels;
        c.targetCursorPos = ClampToWindow(c.targetCursorPos, targetWindow, c.rect);

        float cursorT = 1f - Mathf.Exp(-cursorSmoothing * Time.deltaTime);
        c.currentCursorPos = Vector2.Lerp(c.currentCursorPos, c.targetCursorPos, cursorT);
        c.currentCursorPos = ClampToWindow(c.currentCursorPos, targetWindow, c.rect);

        c.rect.anchoredPosition = c.currentCursorPos;

        if (showTrails && Time.time >= c.nextTrailTime)
        {
            c.nextTrailTime = Time.time + Mathf.Max(0.001f, trailSampleInterval);
            AddTrailDot(c);
        }

        if (logMovement)
        {
            Debug.Log($"[OVRProjectionModeComparisonController] {c.label} axisX={axisX} axisY={axisY} normal={normal} deltaPx={deltaPixels} pos={c.currentCursorPos}");
        }
    }

    private void GetAxesForMode(ProjectionMode mode, bool captureFrozen, out Vector3 axisX, out Vector3 axisY, out Vector3 normal)
    {
        Transform cam = Camera.main != null ? Camera.main.transform : null;

        switch (mode)
        {
            case ProjectionMode.CameraDynamic:
            case ProjectionMode.CameraFrozen:
                if (cam != null)
                {
                    axisX = Vector3.ProjectOnPlane(cam.right, Vector3.up);
                    axisY = Vector3.ProjectOnPlane(cam.forward, Vector3.up);
                    normal = Vector3.up;
                }
                else
                {
                    axisX = Vector3.right;
                    axisY = Vector3.forward;
                    normal = Vector3.up;
                }
                break;

            case ProjectionMode.WindowFixed:
                if (targetWindow != null)
                {
                    axisX = targetWindow.transform.right;
                    axisY = useWindowUpForCursorY ? targetWindow.transform.up : targetWindow.transform.forward;
                    normal = useWindowUpForCursorY ? targetWindow.transform.forward : targetWindow.transform.up;
                }
                else
                {
                    axisX = Vector3.right;
                    axisY = Vector3.up;
                    normal = Vector3.forward;
                }
                break;

            case ProjectionMode.SurfaceFixed:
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
                else
                {
                    // Fallback: if no explicit surface is assigned, use window-fixed axes.
                    if (targetWindow != null)
                    {
                        axisX = targetWindow.transform.right;
                        axisY = useWindowUpForCursorY ? targetWindow.transform.up : targetWindow.transform.forward;
                        normal = useWindowUpForCursorY ? targetWindow.transform.forward : targetWindow.transform.up;
                    }
                    else
                    {
                        axisX = Vector3.right;
                        axisY = Vector3.forward;
                        normal = Vector3.up;
                    }
                }
                break;

            case ProjectionMode.WorldFixed:
            default:
                axisX = Vector3.right;
                axisY = useWorldForwardForCursorY ? Vector3.forward : Vector3.up;
                normal = useWorldForwardForCursorY ? Vector3.up : Vector3.forward;
                break;
        }

        OrthonormalizeAxes(ref axisX, ref axisY, ref normal);

        if (invertX)
            axisX = -axisX;

        if (invertY)
            axisY = -axisY;
    }

    private void OrthonormalizeAxes(ref Vector3 axisX, ref Vector3 axisY, ref Vector3 normal)
    {
        axisX = SafeNormalize(axisX, Vector3.right);
        axisY = Vector3.ProjectOnPlane(axisY, axisX);
        axisY = SafeNormalize(axisY, Vector3.forward);
        normal = Vector3.Cross(axisX, axisY);
        normal = SafeNormalize(normal, Vector3.up);
    }

    private Vector2 ApplyHardDeadzone(Vector2 delta, float deadzoneMeters)
    {
        float mag = delta.magnitude;

        if (mag <= deadzoneMeters)
            return Vector2.zero;

        return delta.normalized * (mag - deadzoneMeters);
    }

    private Vector2 ApplySoftDeadzone(Vector2 delta, float deadzoneMeters, float featherMeters)
    {
        float mag = delta.magnitude;

        if (mag <= 0.0000001f)
            return Vector2.zero;

        if (deadzoneMeters <= 0f)
            return delta;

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

    private void CreateProjectionCursorsIfNeeded()
    {
        if (cursorsCreated)
            return;

        if (targetWindow == null)
            return;

        projectionCursors.Clear();

        AddProjectionCursor(ProjectionMode.CameraDynamic, "CamDyn", new Color(1f, 0.1f, 1f, 0.95f));
        AddProjectionCursor(ProjectionMode.CameraFrozen, "CamFrozen", new Color(0.1f, 0.9f, 1f, 0.95f));
        AddProjectionCursor(ProjectionMode.WindowFixed, "WindowFixed", new Color(1f, 0.8f, 0.1f, 0.95f));
        AddProjectionCursor(ProjectionMode.SurfaceFixed, "SurfaceFixed", new Color(0.2f, 1f, 0.2f, 0.95f));
        AddProjectionCursor(ProjectionMode.WorldFixed, "WorldFixed", new Color(1f, 0.35f, 0.1f, 0.95f));

        cursorsCreated = true;

        if (logStatus)
            Debug.Log($"[OVRProjectionModeComparisonController] Created projection cursors: {projectionCursors.Count}");
    }

    private void AddProjectionCursor(ProjectionMode mode, string label, Color color)
    {
        GameObject obj = new GameObject("PROJECTION_CURSOR_" + label);
        obj.transform.SetParent(targetWindow, false);

        RectTransform rect = obj.AddComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);

        Vector2 size = fallbackCursorSize;
        Sprite sprite = null;
        Image.Type imageType = Image.Type.Simple;
        bool preserveAspect = true;

        if (copyVisualFromCursorRect && cursorRect != null)
        {
            if (cursorRect.rect.width > 0f && cursorRect.rect.height > 0f)
                size = new Vector2(cursorRect.rect.width, cursorRect.rect.height);

            Image templateImage = cursorRect.GetComponent<Image>();

            if (templateImage != null)
            {
                sprite = templateImage.sprite;
                imageType = templateImage.type;
                preserveAspect = templateImage.preserveAspect;
            }
        }

        rect.sizeDelta = size;

        Image image = obj.AddComponent<Image>();
        image.color = color;
        image.sprite = sprite;
        image.type = imageType;
        image.preserveAspect = preserveAspect;
        image.raycastTarget = false;

        Text labelText = null;

        if (showLabels)
            labelText = CreateLabel(rect, label, color);

        ProjectionCursor c = new ProjectionCursor();
        c.mode = mode;
        c.label = label;
        c.color = color;
        c.rect = rect;
        c.image = image;
        c.labelText = labelText;

        bool visible = IsProjectionVisible(mode);
        obj.SetActive(visible);
        obj.transform.SetAsLastSibling();

        projectionCursors.Add(c);
    }

    private Text CreateLabel(RectTransform parent, string value, Color color)
    {
        GameObject obj = new GameObject("LABEL_" + value);
        obj.transform.SetParent(parent, false);

        RectTransform rect = obj.AddComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 1f);
        rect.anchorMax = new Vector2(0.5f, 1f);
        rect.pivot = new Vector2(0.5f, 0f);
        rect.anchoredPosition = new Vector2(0f, 4f);
        rect.sizeDelta = new Vector2(160f, 24f);

        Text text = obj.AddComponent<Text>();
        text.text = value;
        text.font = GetBuiltinFontSafe();
        text.fontSize = labelFontSize;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = color;
        text.raycastTarget = false;

        return text;
    }

    private Font GetBuiltinFontSafe()
    {
        if (cachedBuiltinFont != null)
            return cachedBuiltinFont;

        cachedBuiltinFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        return cachedBuiltinFont;
    }

    private void LayoutCursorsAtStartPositions()
    {
        for (int i = 0; i < projectionCursors.Count; i++)
        {
            ProjectionCursor c = projectionCursors[i];

            bool visible = IsProjectionVisible(c.mode);
            c.currentCursorPos = GetStartPosition(c.mode);
            c.targetCursorPos = c.currentCursorPos;

            if (c.rect != null)
            {
                c.rect.anchoredPosition = c.currentCursorPos;
                c.rect.gameObject.SetActive(visible);
            }

            if (c.labelText != null)
                c.labelText.gameObject.SetActive(visible && showLabels);
        }
    }

    private Vector2 GetStartPosition(ProjectionMode mode)
    {
        if (!offsetCursorsAtStart)
            return Vector2.zero;

        ProjectionMode[] order =
        {
            ProjectionMode.CameraDynamic,
            ProjectionMode.CameraFrozen,
            ProjectionMode.WindowFixed,
            ProjectionMode.SurfaceFixed,
            ProjectionMode.WorldFixed
        };

        int visibleIndex = 0;
        int targetIndex = 0;

        for (int i = 0; i < order.Length; i++)
        {
            if (!IsProjectionVisible(order[i]))
                continue;

            if (order[i] == mode)
                targetIndex = visibleIndex;

            visibleIndex++;
        }

        int count = Mathf.Max(1, visibleIndex);
        float centered = targetIndex - (count - 1) * 0.5f;

        return new Vector2(centered * startOffsetStepPixels, 0f);
    }

    private bool IsProjectionVisible(ProjectionMode mode)
    {
        if (showAllProjectionModes)
            return true;

        switch (mode)
        {
            case ProjectionMode.CameraDynamic:
                return showCameraDynamic;

            case ProjectionMode.CameraFrozen:
                return showCameraFrozen;

            case ProjectionMode.WindowFixed:
                return showWindowFixed;

            case ProjectionMode.SurfaceFixed:
                return showSurfaceFixed;

            case ProjectionMode.WorldFixed:
                return showWorldFixed;

            default:
                return false;
        }
    }

    private Vector2 ClampToWindow(Vector2 pos, RectTransform window, RectTransform cursor)
    {
        Rect rect = window.rect;

        float halfCursorW = cursor != null ? cursor.rect.width * 0.5f : 0f;
        float halfCursorH = cursor != null ? cursor.rect.height * 0.5f : 0f;

        float minX = rect.xMin + halfCursorW;
        float maxX = rect.xMax - halfCursorW;
        float minY = rect.yMin + halfCursorH;
        float maxY = rect.yMax - halfCursorH;

        if (minX > maxX)
        {
            minX = 0f;
            maxX = 0f;
        }

        if (minY > maxY)
        {
            minY = 0f;
            maxY = 0f;
        }

        pos.x = Mathf.Clamp(pos.x, minX, maxX);
        pos.y = Mathf.Clamp(pos.y, minY, maxY);

        return pos;
    }

    private void AddTrailDot(ProjectionCursor c)
    {
        if (!showTrails || c.rect == null)
            return;

        GameObject obj = new GameObject("TRAIL_" + c.label);
        obj.transform.SetParent(targetWindow, false);

        RectTransform rect = obj.AddComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = trailDotSize;
        rect.anchoredPosition = c.currentCursorPos;

        Image image = obj.AddComponent<Image>();
        Color trailColor = c.color;
        trailColor.a = trailAlpha;
        image.color = trailColor;
        image.raycastTarget = false;

        c.trailDots.Add(obj);

        while (c.trailDots.Count > maxTrailDotsPerCursor)
        {
            GameObject old = c.trailDots[0];
            c.trailDots.RemoveAt(0);

            if (old != null)
                Destroy(old);
        }

        if (c.rect != null)
            c.rect.SetAsLastSibling();
    }

    private void ClearTrail(ProjectionCursor c)
    {
        for (int i = 0; i < c.trailDots.Count; i++)
        {
            if (c.trailDots[i] != null)
                Destroy(c.trailDots[i]);
        }

        c.trailDots.Clear();
    }

    private void UpdateWorldMarkers(bool hasPalm)
    {
        if (!showControlPointMarkers || !hasPalm)
        {
            SetAllWorldMarkersActive(false);
            return;
        }

        UpdateWorldMarker("Palm", palmPos, new Color(1f, 0.1f, 1f, 1f), showPalmSphere && palmTransform != null);
        UpdateWorldMarker("Knuckle_Center", knuckleCenter, new Color(0.1f, 0.9f, 1f, 1f), showKnuckleSphere && availableKnuckleCount > 0);
        UpdateWorldMarker("Wrist", wristPos, new Color(0.2f, 1f, 0.2f, 1f), showWristSphere && wristTransform != null);
        UpdateWorldMarker("Current_Control_Point", currentControlPoint, new Color(1f, 0.8f, 0.1f, 1f), showCurrentControlPointSphere);
    }

    private void UpdateWorldMarker(string key, Vector3 position, Color color, bool active)
    {
        GameObject marker = GetOrCreateWorldMarker(key, color);

        marker.SetActive(active);

        if (!active)
            return;

        marker.transform.position = position;
        marker.transform.rotation = Quaternion.identity;
        marker.transform.localScale = Vector3.one * sphereScale;
    }

    private GameObject GetOrCreateWorldMarker(string key, Color color)
    {
        if (worldMarkers.TryGetValue(key, out GameObject existing) && existing != null)
            return existing;

        GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        marker.name = "PROJECTION_COMPARISON_MARKER_" + key;

        Collider col = marker.GetComponent<Collider>();
        if (col != null)
            Destroy(col);

        Renderer renderer = marker.GetComponent<Renderer>();
        if (renderer != null)
        {
            Shader shader = Shader.Find("Sprites/Default");

            if (shader == null)
                shader = Shader.Find("Universal Render Pipeline/Unlit");

            if (shader == null)
                shader = Shader.Find("Unlit/Color");

            renderer.material = new Material(shader);

            if (renderer.material.HasProperty("_Color"))
                renderer.material.SetColor("_Color", color);

            if (renderer.material.HasProperty("_BaseColor"))
                renderer.material.SetColor("_BaseColor", color);
        }

        worldMarkers[key] = marker;
        return marker;
    }

    private void SetAllWorldMarkersActive(bool active)
    {
        foreach (KeyValuePair<string, GameObject> kv in worldMarkers)
        {
            if (kv.Value != null)
                kv.Value.SetActive(active);
        }
    }

    private void LogEverySecond(string msg)
    {
        if (!logStatus)
            return;

        if (Time.time >= nextLogTime)
        {
            Debug.LogWarning("[OVRProjectionModeComparisonController] " + msg + "\n" + BuildStatus("status"));
            nextLogTime = Time.time + Mathf.Max(0.01f, logInterval);
        }
    }

    private string BuildStatus(string header)
    {
        return "[OVRProjectionModeComparisonController]\n"
            + $"State: {header}\n"
            + $"bodySkeleton: {(bodySkeleton != null ? bodySkeleton.gameObject.name : "NULL")}\n"
            + $"Skeleton initialized: {(bodySkeleton != null && bodySkeleton.IsInitialized)}\n"
            + $"Bone count: {(bodySkeleton != null && bodySkeleton.Bones != null ? bodySkeleton.Bones.Count : 0)}\n"
            + $"Palm: {palmBoneName}\n"
            + $"Wrist: {wristBoneName}\n"
            + "Knuckle source: " + (useProximalBonesAsKnuckle ? "Proximal/knuckle" : "Metacarpal/wrist-side") + "\n"
            + $"Knuckle bones: {indexKnuckleBoneName} | {middleKnuckleBoneName} | {ringKnuckleBoneName} | {littleKnuckleBoneName}\n"
            + $"Available Knuckle: {availableKnuckleCount}\n"
            + $"ControlPointMode: {controlPointMode}\n"
            + $"TargetWindow: {(targetWindow != null ? targetWindow.name : "NULL")}\n"
            + $"Projection cursor count: {projectionCursors.Count}\n"
            + $"Initialized: {initialized}\n";
    }

    private Vector3 SafeNormalize(Vector3 v, Vector3 fallback)
    {
        if (v.sqrMagnitude < 0.000001f)
            return fallback.normalized;

        return v.normalized;
    }
}
