using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Exact-BoneId based control-point cursor with clutch and two operation modes.
/// 
/// Skeleton reading follows OVRBodyExactJointVisualizer style:
/// - LateUpdate()
/// - bodySkeleton.IsInitialized check
/// - bodySkeleton.Bones null/count check
/// - foreach bodySkeleton.Bones
/// - if (bone.Id == targetId) return bone.Transform
/// 
/// Operation modes:
/// 1) RealCursor
///    - Moves the actual cursorRect.
///    - Use this when you want the cursor to select UI directly.
/// 
/// 2) CloneComparison
///    - Instantiates separate UI cursors for each control-point mode.
///    - Use this when you want to compare Palm/MCP/Wrist/etc. visually.
/// 
/// Clutch:
/// - When clutch is active, cursor(s) move.
/// - When clutch is released, cursor(s) stop.
/// - On the next clutch start, current control point is used as the new reference,
///   so the cursor does not jump.
/// 
/// No keyboard input.
/// Public methods for XR/UI/gesture events:
/// - SetOperationModeRealCursor()
/// - SetOperationModeCloneComparison()
/// - SetExternalClutchActive(bool)
/// - ResetCursorState()
/// - ClearAllTrails()
/// - SetRealCursorMode(...)
/// </summary>
public class PlaneCursor : MonoBehaviour
{
    public enum BodySide
    {
        Left,
        Right
    }

    public enum OperationMode
    {
        RealCursor,
        CloneComparison
    }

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

    public enum MovementPlaneMode
    {
        CameraHorizontal,
        SurfaceTransform,
        ArmPoseOnClutchStart
    }

    public enum ArmPosePlaneForwardSource
    {
        WristToMcp,
        WristToPalm,
        CustomStartToEnd
    }

    private class CursorState
    {
        public ControlPointMode mode;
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

    [Tooltip("MouseManager.Instance.Cursor / TargetWindow를 자동으로 읽어옵니다.")]
    public bool useMouseManagerReferences = true;

    [Header("Operation Mode")]
    public OperationMode operationMode = OperationMode.RealCursor;

    [Tooltip("RealCursor mode에서 실제 cursorRect가 어떤 control point로 움직일지 선택")]
    public ControlPointMode realCursorMode = ControlPointMode.PalmOnly;

    [Tooltip("CloneComparison mode에서도 실제 cursorRect를 같이 움직일지. 보통 false 추천.")]
    public bool moveRealCursorAlsoInCloneMode = false;

    [Header("Which Hand")]
    public BodySide side = BodySide.Right;

    [Header("Clutch")]
    [Tooltip("true면 clutch gesture가 active일 때만 cursor movement가 발생합니다.")]
    public bool useClutchGesture = true;

    [Tooltip("테스트용. true면 손 모양과 무관하게 clutch active.")]
    public bool debugForceClutchActive = false;

    [Tooltip("외부 XR input / gesture event에서 clutch를 직접 제어할 때 사용")]
    public bool externalClutchActive = false;

    [Tooltip("true면 distance 기반 grab-like gesture와 externalClutchActive 둘 중 하나만 active여도 clutch active.")]
    public bool combineExternalAndGestureClutch = true;

    [Range(0f, 1f)] public float clutchEnterScore = 0.55f;
    [Range(0f, 1f)] public float clutchExitScore = 0.35f;

    public float perFingerClosedDistance = 0.070f;
    public float fingerOpenDistance = 0.120f;

    [Range(1, 4)]
    public int minClosedFingersForClutch = 2;

    [Tooltip("T2I tap과 충돌하면 false 추천")]
    public bool includeIndexInClutch = false;
    public bool includeMiddleInClutch = true;
    public bool includeRingInClutch = true;
    public bool includeLittleInClutch = true;

    [Header("Control Point")]
    [Tooltip("true 추천. Metacarpal은 wrist 쪽에 몰릴 수 있어서 실제 knuckle/MCP 위치에 가까운 Proximal bone 사용")]
    public bool useProximalBonesAsMcp = true;

    public float palmWeight = 0.35f;
    public float mcpCenterWeight = 0.45f;
    public float wristWeight = 0.20f;

    [Header("Clone Modes To Show")]
    public bool showAllModes = true;
    public bool showPalmOnly = true;
    public bool showMcpOnly = true;
    public bool showWristOnly = true;
    public bool showPalmMcp = true;
    public bool showPalmWrist = true;
    public bool showMcpWrist = true;
    public bool showPalmMcpWrist = true;

    [Header("Movement Plane")]
    [Tooltip("기본: Camera 기준 수평 평면. SurfaceTransform: 지정 Transform 평면. ArmPoseOnClutchStart: clutch 시작 순간의 팔/손 방향을 Y축으로 사용하는 기울어진 평면.")]
    public MovementPlaneMode movementPlaneMode = MovementPlaneMode.CameraHorizontal;

    [Tooltip("movementPlaneMode = SurfaceTransform일 때 사용")]
    public Transform surfacePlaneTransform;

    [Tooltip("SurfaceTransform 모드에서 바닥/책상 평면이면 false 추천. 수직 보드면 true.")]
    public bool useSurfaceLocalYForCursorUp = false;

    [Tooltip("ArmPoseOnClutchStart 모드에서 평면의 Y축 방향을 어디서 가져올지 선택")]
    public ArmPosePlaneForwardSource armPoseForwardSource = ArmPosePlaneForwardSource.WristToMcp;

    [Tooltip("armPoseForwardSource = CustomStartToEnd일 때 시작 Transform")]
    public Transform customArmPlaneStart;

    [Tooltip("armPoseForwardSource = CustomStartToEnd일 때 끝 Transform")]
    public Transform customArmPlaneEnd;

    [Tooltip("true면 팔/손 방향 Y축이 카메라 forward와 반대로 향할 때 자동으로 뒤집습니다.")]
    public bool alignArmPoseYWithCameraForward = true;

    [Tooltip("true면 X축은 카메라 right를 팔/손 Y축에 직교 투영해서 만듭니다. false면 world up과 Y축의 cross로 만듭니다.")]
    public bool useCameraRightForArmPlaneX = true;

    [Tooltip("true면 clutch 시작/reset 시점의 axis를 고정합니다. false면 매 frame axis를 다시 계산합니다.")]
    public bool freezeAxesOnClutchStart = true;

    public bool invertX = false;
    public bool invertY = false;

    [Header("Mouse Movement")]
    public float pixelsPerMeterX = 7500f;
    public float pixelsPerMeterY = 7500f;

    [Tooltip("원 궤적/raw 비교는 0~0.00005 추천")]
    public float radialDeadzoneMeters = 0.00005f;

    public bool useSoftDeadzone = true;
    public float softDeadzoneFeatherMeters = 0.00020f;

    [Tooltip("너무 큰 순간 이동 제거. 0이면 사용 안 함.")]
    public float maxDeltaMetersPerFrame = 0.04f;

    public float controlPointSmoothing = 35f;
    public float cursorSmoothing = 100f;

    [Header("Cursor Visual - Clone Mode")]
    public bool copyVisualFromCursorRect = false;
    public Vector2 fallbackCursorSize = new Vector2(34f, 34f);
    public bool offsetCloneCursorsAtStart = true;
    public float startOffsetStepPixels = 60f;
    public bool showLabels = true;
    public int labelFontSize = 14;

    [Header("Trails")]
    public bool showTrails = true;
    public Vector2 trailDotSize = new Vector2(5f, 5f);
    public float trailSampleInterval = 0.05f;
    public int maxTrailDotsPerCursor = 80;
    [Range(0f, 1f)] public float trailAlpha = 0.35f;

    [Header("World Markers")]
    public bool showWorldMarkers = true;
    public float sphereScale = 0.025f;
    public bool showPalmSphere = true;
    public bool showMcpSphere = true;
    public bool showWristSphere = true;
    public bool showRealControlPointSphere = true;

    [Header("Debug")]
    public bool logStatus = true;
    public float logInterval = 1.0f;
    public bool logMovement = false;

    private readonly List<CursorState> cloneCursors = new List<CursorState>();
    private readonly Dictionary<string, GameObject> worldMarkers = new Dictionary<string, GameObject>();

    private CursorState realCursorState = new CursorState();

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

    private Vector3 palmPos;
    private Vector3 wristPos;
    private Vector3 mcpCenter;
    private int availableMcpCount;

    private Vector3 axisX;
    private Vector3 axisY;
    private Vector3 axisNormal;

    private bool cloneCursorsCreated = false;
    private bool initialized = false;

    private bool isClutchActive = false;
    private bool gestureClutchActive = false;
    private bool clutchDownThisFrame = false;
    private bool clutchUpThisFrame = false;

    private float clutchScore = 0f;
    private int closedFingerCount = 0;
    private int availableFingerCount = 0;

    private float indexDistance = -1f;
    private float middleDistance = -1f;
    private float ringDistance = -1f;
    private float littleDistance = -1f;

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
        InitializeRealCursorState();

        if (targetWindow != null)
        {
            CreateCloneCursorsIfNeeded();
            LayoutCloneCursorsAtStartPositions();
        }
        else
        {
            LogEverySecond("targetWindow is NULL. Waiting for MouseManager or Inspector assignment.");
        }
    }

    private void LateUpdate()
    {
        clutchDownThisFrame = false;
        clutchUpThisFrame = false;

        TryReadMouseManagerReferences();

        if (targetWindow == null)
        {
            LogEverySecond("targetWindow is NULL.");
            return;
        }

        if (cursorRect == null)
        {
            LogEverySecond("cursorRect is NULL.");
            return;
        }

        CreateCloneCursorsIfNeeded();
        EnsureRealCursorReference();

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
            UpdateWorldMarkers(false);
            LogEverySecond("Palm missing. Exact Body_* BoneId not found in this bodySkeleton.");
            return;
        }

        ComputeBasePoints();
        UpdateClutchState();
        UpdateWorldMarkers(true);

        ApplyOperationModeVisibility();

        if (!initialized)
            ResetCursorState();

        if (!initialized)
            return;

        if (!isClutchActive)
        {
            EndAllCursorMovement();

            if (logStatus && Time.time >= nextLogTime)
            {
                Debug.Log(BuildStatus("waiting for clutch / mouse lifted"));
                nextLogTime = Time.time + Mathf.Max(0.01f, logInterval);
            }

            return;
        }

        if (clutchDownThisFrame)
        {
            BeginAllCursorMovement();
        }

        if (!freezeAxesOnClutchStart)
            SetAxes();

        if (operationMode == OperationMode.RealCursor || moveRealCursorAlsoInCloneMode)
            UpdateRealCursor();

        if (operationMode == OperationMode.CloneComparison)
            UpdateAllCloneCursors();

        if (logStatus && Time.time >= nextLogTime)
        {
            Debug.Log(BuildStatus("moving / clutch active"));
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

    private void InitializeRealCursorState()
    {
        realCursorState.mode = realCursorMode;
        realCursorState.label = "RealCursor";
        realCursorState.color = new Color(1f, 1f, 1f, 1f);
        realCursorState.rect = cursorRect;

        if (cursorRect != null)
        {
            realCursorState.currentCursorPos = cursorRect.anchoredPosition;
            realCursorState.targetCursorPos = realCursorState.currentCursorPos;
        }
    }

    private void EnsureRealCursorReference()
    {
        if (realCursorState.rect != cursorRect)
        {
            realCursorState.rect = cursorRect;
            realCursorState.currentCursorPos = cursorRect != null ? cursorRect.anchoredPosition : Vector2.zero;
            realCursorState.targetCursorPos = realCursorState.currentCursorPos;
            realCursorState.hasFilteredControlPoint = false;
            realCursorState.hasPreviousControlPoint = false;
        }

        realCursorState.mode = realCursorMode;
    }

    public void SetOperationModeRealCursor()
    {
        operationMode = OperationMode.RealCursor;
        ResetCursorState();
        ApplyOperationModeVisibility();
    }

    public void SetOperationModeCloneComparison()
    {
        operationMode = OperationMode.CloneComparison;
        ResetCursorState();
        ApplyOperationModeVisibility();
    }

    public void SetExternalClutchActive(bool active)
    {
        externalClutchActive = active;
    }

    public void SetRealCursorMode(ControlPointMode mode)
    {
        realCursorMode = mode;
        ResetCursorState();
    }

    public void SetRealCursorModePalmOnly()
    {
        SetRealCursorMode(ControlPointMode.PalmOnly);
    }

    public void SetRealCursorModePalmMcp()
    {
        SetRealCursorMode(ControlPointMode.PalmMcp);
    }

    public void SetRealCursorModePalmMcpWrist()
    {
        SetRealCursorMode(ControlPointMode.PalmMcpWrist);
    }

    public void ResetCursorState()
    {
        if (targetWindow == null || cursorRect == null)
        {
            LogEverySecond("Cannot reset: targetWindow or cursorRect is NULL.");
            return;
        }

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
        SetAxes();

        InitializeRealCursorForCurrentPosition();
        ResetCloneCursorStates();

        initialized = true;

        if (logStatus)
            Debug.Log(BuildStatus("reset / initialized"));
    }

    public void ClearAllTrails()
    {
        ClearTrail(realCursorState);

        for (int i = 0; i < cloneCursors.Count; i++)
            ClearTrail(cloneCursors[i]);
    }

    public void SetShowAllModes(bool value)
    {
        showAllModes = value;
        ApplyOperationModeVisibility();
    }

    public void SetModeVisible(ControlPointMode mode, bool visible)
    {
        switch (mode)
        {
            case ControlPointMode.PalmOnly:
                showPalmOnly = visible;
                break;

            case ControlPointMode.McpOnly:
                showMcpOnly = visible;
                break;

            case ControlPointMode.WristOnly:
                showWristOnly = visible;
                break;

            case ControlPointMode.PalmMcp:
                showPalmMcp = visible;
                break;

            case ControlPointMode.PalmWrist:
                showPalmWrist = visible;
                break;

            case ControlPointMode.McpWrist:
                showMcpWrist = visible;
                break;

            case ControlPointMode.PalmMcpWrist:
                showPalmMcpWrist = visible;
                break;
        }

        ApplyOperationModeVisibility();
    }

    private void InitializeRealCursorForCurrentPosition()
    {
        EnsureRealCursorReference();

        realCursorState.currentCursorPos = cursorRect.anchoredPosition;
        realCursorState.targetCursorPos = realCursorState.currentCursorPos;

        realCursorState.rawControlPoint = ComputeControlPoint(realCursorMode);
        realCursorState.filteredControlPoint = realCursorState.rawControlPoint;
        realCursorState.previousFilteredControlPoint = realCursorState.filteredControlPoint;

        realCursorState.hasFilteredControlPoint = true;
        realCursorState.hasPreviousControlPoint = true;
    }

    private void ResetCloneCursorStates()
    {
        CreateCloneCursorsIfNeeded();

        for (int i = 0; i < cloneCursors.Count; i++)
        {
            CursorState c = cloneCursors[i];
            bool visible = operationMode == OperationMode.CloneComparison && IsModeVisible(c.mode);

            if (c.rect != null)
                c.rect.gameObject.SetActive(visible);

            if (c.labelText != null)
                c.labelText.gameObject.SetActive(visible && showLabels);

            c.currentCursorPos = GetStartPosition(c.mode);
            c.targetCursorPos = c.currentCursorPos;

            c.rawControlPoint = ComputeControlPoint(c.mode);
            c.filteredControlPoint = c.rawControlPoint;
            c.previousFilteredControlPoint = c.filteredControlPoint;
            c.hasFilteredControlPoint = true;
            c.hasPreviousControlPoint = true;

            if (c.rect != null)
            {
                c.rect.anchoredPosition = c.currentCursorPos;
                c.rect.SetAsLastSibling();
            }

            ClearTrail(c);

            if (visible && showTrails)
                AddTrailDot(c);
        }
    }

    private void BeginAllCursorMovement()
    {
        SetAxes();

        InitializeRealCursorForCurrentPosition();

        for (int i = 0; i < cloneCursors.Count; i++)
        {
            CursorState c = cloneCursors[i];

            c.rawControlPoint = ComputeControlPoint(c.mode);
            c.filteredControlPoint = c.rawControlPoint;
            c.previousFilteredControlPoint = c.filteredControlPoint;

            c.hasFilteredControlPoint = true;
            c.hasPreviousControlPoint = true;

            if (c.rect != null)
            {
                c.currentCursorPos = c.rect.anchoredPosition;
                c.targetCursorPos = c.currentCursorPos;
            }
        }
    }

    private void EndAllCursorMovement()
    {
        realCursorState.hasPreviousControlPoint = false;

        for (int i = 0; i < cloneCursors.Count; i++)
            cloneCursors[i].hasPreviousControlPoint = false;
    }

    private void ApplyOperationModeVisibility()
    {
        bool showClone = operationMode == OperationMode.CloneComparison;

        for (int i = 0; i < cloneCursors.Count; i++)
        {
            CursorState c = cloneCursors[i];
            bool visible = showClone && IsModeVisible(c.mode);

            if (c.rect != null && c.rect.gameObject.activeSelf != visible)
                c.rect.gameObject.SetActive(visible);

            if (c.labelText != null && c.labelText.gameObject.activeSelf != (visible && showLabels))
                c.labelText.gameObject.SetActive(visible && showLabels);
        }

        if (cursorRect != null)
        {
            // Real cursor should remain available because UI selection systems may depend on it.
            cursorRect.gameObject.SetActive(true);
            cursorRect.SetAsLastSibling();
        }
    }

    private void ResolveJointsExact()
    {
        if (side == BodySide.Right)
        {
            palmTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandPalm, out palmBoneName);
            wristTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandWristTwist, out wristBoneName);

            if (useProximalBonesAsMcp)
            {
                indexMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandIndexProximal, out indexMcpBoneName);
                middleMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandMiddleProximal, out middleMcpBoneName);
                ringMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandRingProximal, out ringMcpBoneName);
                littleMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandLittleProximal, out littleMcpBoneName);
            }
            else
            {
                indexMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandIndexMetacarpal, out indexMcpBoneName);
                middleMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandMiddleMetacarpal, out middleMcpBoneName);
                ringMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandRingMetacarpal, out ringMcpBoneName);
                littleMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandLittleMetacarpal, out littleMcpBoneName);
            }

            indexTipTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandIndexTip, out _);
            middleTipTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandMiddleTip, out _);
            ringTipTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandRingTip, out _);
            littleTipTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_RightHandLittleTip, out _);
        }
        else
        {
            palmTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandPalm, out palmBoneName);
            wristTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandWristTwist, out wristBoneName);

            if (useProximalBonesAsMcp)
            {
                indexMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandIndexProximal, out indexMcpBoneName);
                middleMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandMiddleProximal, out middleMcpBoneName);
                ringMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandRingProximal, out ringMcpBoneName);
                littleMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandLittleProximal, out littleMcpBoneName);
            }
            else
            {
                indexMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandIndexMetacarpal, out indexMcpBoneName);
                middleMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandMiddleMetacarpal, out middleMcpBoneName);
                ringMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandRingMetacarpal, out ringMcpBoneName);
                littleMcpTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandLittleMetacarpal, out littleMcpBoneName);
            }

            indexTipTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandIndexTip, out _);
            middleTipTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandMiddleTip, out _);
            ringTipTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandRingTip, out _);
            littleTipTransform = FindBoneTransform(OVRSkeleton.BoneId.Body_LeftHandLittleTip, out _);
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
        mcpCenter = ComputeMcpCenter(out availableMcpCount);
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
        if (t == null)
            return;

        sum += t.position;
        count++;
    }

    private Vector3 ComputeControlPoint(ControlPointMode mode)
    {
        bool hasMcp = availableMcpCount > 0;
        bool hasWrist = wristTransform != null;

        Vector3 mcp = hasMcp ? mcpCenter : palmPos;
        Vector3 wrist = hasWrist ? wristPos : palmPos;

        switch (mode)
        {
            case ControlPointMode.PalmOnly:
                return palmPos;

            case ControlPointMode.McpOnly:
                return mcp;

            case ControlPointMode.WristOnly:
                return wrist;

            case ControlPointMode.PalmMcp:
                return WeightedAverage(palmPos, palmWeight, mcp, mcpCenterWeight);

            case ControlPointMode.PalmWrist:
                return WeightedAverage(palmPos, palmWeight, wrist, wristWeight);

            case ControlPointMode.McpWrist:
                return WeightedAverage(mcp, mcpCenterWeight, wrist, wristWeight);

            case ControlPointMode.PalmMcpWrist:
            default:
                return WeightedAverage3(palmPos, palmWeight, mcp, mcpCenterWeight, wrist, wristWeight);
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

    private void UpdateClutchState()
    {
        bool previous = isClutchActive;

        if (debugForceClutchActive)
        {
            gestureClutchActive = true;
            clutchScore = 1f;
            closedFingerCount = 4;
            availableFingerCount = 4;
        }
        else if (!useClutchGesture)
        {
            gestureClutchActive = true;
            clutchScore = 1f;
            closedFingerCount = 0;
            availableFingerCount = 0;
        }
        else
        {
            UpdateDistanceBasedClutchGesture();
        }

        if (combineExternalAndGestureClutch)
            isClutchActive = externalClutchActive || gestureClutchActive;
        else
            isClutchActive = externalClutchActive;

        clutchDownThisFrame = !previous && isClutchActive;
        clutchUpThisFrame = previous && !isClutchActive;
    }

    private void UpdateDistanceBasedClutchGesture()
    {
        availableFingerCount = 0;
        closedFingerCount = 0;
        clutchScore = 0f;

        float scoreSum = 0f;

        indexDistance = -1f;
        middleDistance = -1f;
        ringDistance = -1f;
        littleDistance = -1f;

        if (includeIndexInClutch)
            AccumulateFingerScore(indexTipTransform, ref indexDistance, ref scoreSum);

        if (includeMiddleInClutch)
            AccumulateFingerScore(middleTipTransform, ref middleDistance, ref scoreSum);

        if (includeRingInClutch)
            AccumulateFingerScore(ringTipTransform, ref ringDistance, ref scoreSum);

        if (includeLittleInClutch)
            AccumulateFingerScore(littleTipTransform, ref littleDistance, ref scoreSum);

        clutchScore = availableFingerCount > 0 ? scoreSum / availableFingerCount : 0f;

        bool shouldEnter =
            !gestureClutchActive &&
            clutchScore >= clutchEnterScore &&
            closedFingerCount >= minClosedFingersForClutch;

        bool shouldExit =
            gestureClutchActive &&
            (clutchScore <= clutchExitScore || closedFingerCount < minClosedFingersForClutch);

        if (shouldEnter)
            gestureClutchActive = true;
        else if (shouldExit)
            gestureClutchActive = false;
    }

    private void AccumulateFingerScore(Transform fingerTip, ref float distanceStorage, ref float scoreSum)
    {
        if (palmTransform == null || fingerTip == null)
            return;

        float distance = Vector3.Distance(fingerTip.position, palmTransform.position);
        distanceStorage = distance;

        availableFingerCount++;

        float denom = Mathf.Max(0.00001f, fingerOpenDistance - perFingerClosedDistance);
        float fingerScore = Mathf.Clamp01((fingerOpenDistance - distance) / denom);

        scoreSum += fingerScore;

        if (distance <= perFingerClosedDistance)
            closedFingerCount++;
    }

    private void SetAxes()
    {
        Transform cam = Camera.main != null ? Camera.main.transform : null;

        switch (movementPlaneMode)
        {
            case MovementPlaneMode.SurfaceTransform:
                SetSurfaceTransformAxes();
                break;

            case MovementPlaneMode.ArmPoseOnClutchStart:
                SetArmPosePlaneAxes(cam);
                break;

            case MovementPlaneMode.CameraHorizontal:
            default:
                SetCameraHorizontalAxes(cam);
                break;
        }

        axisX = SafeNormalize(axisX, Vector3.right);
        axisY = Vector3.ProjectOnPlane(axisY, axisX);
        axisY = SafeNormalize(axisY, Vector3.forward);
        axisNormal = Vector3.Cross(axisX, axisY);
        axisNormal = SafeNormalize(axisNormal, Vector3.up);

        if (invertX)
            axisX = -axisX;

        if (invertY)
            axisY = -axisY;
    }

    private void SetSurfaceTransformAxes()
    {
        if (surfacePlaneTransform != null)
        {
            axisX = surfacePlaneTransform.right;

            if (useSurfaceLocalYForCursorUp)
            {
                axisY = surfacePlaneTransform.up;
                axisNormal = surfacePlaneTransform.forward;
            }
            else
            {
                axisY = surfacePlaneTransform.forward;
                axisNormal = surfacePlaneTransform.up;
            }

            return;
        }

        Transform cam = Camera.main != null ? Camera.main.transform : null;
        SetCameraHorizontalAxes(cam);
    }

    private void SetCameraHorizontalAxes(Transform cam)
    {
        if (cam != null)
        {
            axisX = Vector3.ProjectOnPlane(cam.right, Vector3.up).normalized;
            axisY = Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized;
            axisNormal = Vector3.up;
        }
        else
        {
            axisX = Vector3.right;
            axisY = Vector3.forward;
            axisNormal = Vector3.up;
        }
    }

    private void SetArmPosePlaneAxes(Transform cam)
    {
        Vector3 yCandidate = GetArmPosePlaneYCandidate(cam);

        axisY = SafeNormalize(yCandidate, cam != null ? cam.forward : Vector3.forward);

        if (alignArmPoseYWithCameraForward && cam != null)
        {
            if (Vector3.Dot(axisY, cam.forward) < 0f)
                axisY = -axisY;
        }

        if (useCameraRightForArmPlaneX && cam != null)
        {
            axisX = Vector3.ProjectOnPlane(cam.right, axisY);
        }
        else
        {
            axisX = Vector3.Cross(Vector3.up, axisY);

            if (axisX.sqrMagnitude < 0.000001f && cam != null)
                axisX = Vector3.ProjectOnPlane(cam.right, axisY);
        }

        axisX = SafeNormalize(axisX, cam != null ? cam.right : Vector3.right);

        // Make Y exactly perpendicular to X while keeping it close to the arm/hand direction.
        axisY = Vector3.ProjectOnPlane(axisY, axisX);
        axisY = SafeNormalize(axisY, cam != null ? cam.forward : Vector3.forward);

        axisNormal = Vector3.Cross(axisX, axisY);
        axisNormal = SafeNormalize(axisNormal, Vector3.up);
    }

    private Vector3 GetArmPosePlaneYCandidate(Transform cam)
    {
        switch (armPoseForwardSource)
        {
            case ArmPosePlaneForwardSource.CustomStartToEnd:
                if (customArmPlaneStart != null && customArmPlaneEnd != null)
                    return customArmPlaneEnd.position - customArmPlaneStart.position;
                break;

            case ArmPosePlaneForwardSource.WristToPalm:
                if (wristTransform != null && palmTransform != null)
                    return palmTransform.position - wristTransform.position;
                break;

            case ArmPosePlaneForwardSource.WristToMcp:
            default:
                if (wristTransform != null && availableMcpCount > 0)
                    return mcpCenter - wristTransform.position;

                if (wristTransform != null && palmTransform != null)
                    return palmTransform.position - wristTransform.position;
                break;
        }

        if (cam != null)
            return Vector3.ProjectOnPlane(cam.forward, Vector3.up);

        return Vector3.forward;
    }

    private void UpdateRealCursor()
    {
        if (realCursorState.rect == null)
            return;

        realCursorState.mode = realCursorMode;
        UpdateSingleCursor(realCursorState, true);
        realCursorState.rect.SetAsLastSibling();
    }

    private void UpdateAllCloneCursors()
    {
        for (int i = 0; i < cloneCursors.Count; i++)
        {
            CursorState c = cloneCursors[i];

            bool visible = IsModeVisible(c.mode);

            if (c.rect != null && c.rect.gameObject.activeSelf != visible)
                c.rect.gameObject.SetActive(visible);

            if (c.labelText != null && c.labelText.gameObject.activeSelf != (visible && showLabels))
                c.labelText.gameObject.SetActive(visible && showLabels);

            if (!visible)
                continue;

            UpdateSingleCursor(c, false);
        }
    }

    private void UpdateSingleCursor(CursorState c, bool isRealCursor)
    {
        c.rawControlPoint = ComputeControlPoint(c.mode);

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
            Debug.Log($"[OVRControlPointCursorWithClutchModes] {(isRealCursor ? "REAL" : c.label)} deltaPixels={deltaPixels} pos={c.currentCursorPos}");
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

    private void CreateCloneCursorsIfNeeded()
    {
        if (cloneCursorsCreated)
            return;

        if (targetWindow == null)
            return;

        cloneCursors.Clear();

        AddCloneCursor(ControlPointMode.PalmOnly, "Palm", new Color(1f, 0.1f, 1f, 0.95f));
        AddCloneCursor(ControlPointMode.McpOnly, "MCP", new Color(0.1f, 0.9f, 1f, 0.95f));
        AddCloneCursor(ControlPointMode.WristOnly, "Wrist", new Color(0.2f, 1f, 0.2f, 0.95f));
        AddCloneCursor(ControlPointMode.PalmMcp, "Palm+MCP", new Color(1f, 0.8f, 0.1f, 0.95f));
        AddCloneCursor(ControlPointMode.PalmWrist, "Palm+Wrist", new Color(0.7f, 0.5f, 1f, 0.95f));
        AddCloneCursor(ControlPointMode.McpWrist, "MCP+Wrist", new Color(0.4f, 1f, 0.7f, 0.95f));
        AddCloneCursor(ControlPointMode.PalmMcpWrist, "P+M+W", new Color(1f, 0.35f, 0.1f, 0.95f));

        cloneCursorsCreated = true;

        if (logStatus)
            Debug.Log($"[OVRControlPointCursorWithClutchModes] Created clone cursors: {cloneCursors.Count}");
    }

    private void AddCloneCursor(ControlPointMode mode, string label, Color color)
    {
        GameObject obj = new GameObject("CLUTCH_MODE_CURSOR_" + label);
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

        CursorState c = new CursorState();
        c.mode = mode;
        c.label = label;
        c.color = color;
        c.rect = rect;
        c.image = image;
        c.labelText = labelText;

        bool visible = operationMode == OperationMode.CloneComparison && IsModeVisible(mode);
        obj.SetActive(visible);
        obj.transform.SetAsLastSibling();

        cloneCursors.Add(c);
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
        rect.sizeDelta = new Vector2(140f, 24f);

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

    private void LayoutCloneCursorsAtStartPositions()
    {
        for (int i = 0; i < cloneCursors.Count; i++)
        {
            CursorState c = cloneCursors[i];

            bool visible = operationMode == OperationMode.CloneComparison && IsModeVisible(c.mode);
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

    private Vector2 GetStartPosition(ControlPointMode mode)
    {
        if (!offsetCloneCursorsAtStart)
            return Vector2.zero;

        ControlPointMode[] order =
        {
            ControlPointMode.PalmOnly,
            ControlPointMode.McpOnly,
            ControlPointMode.WristOnly,
            ControlPointMode.PalmMcp,
            ControlPointMode.PalmWrist,
            ControlPointMode.McpWrist,
            ControlPointMode.PalmMcpWrist
        };

        int visibleIndex = 0;
        int targetIndex = 0;

        for (int i = 0; i < order.Length; i++)
        {
            if (!IsModeVisible(order[i]))
                continue;

            if (order[i] == mode)
                targetIndex = visibleIndex;

            visibleIndex++;
        }

        int count = Mathf.Max(1, visibleIndex);
        float centered = targetIndex - (count - 1) * 0.5f;

        return new Vector2(centered * startOffsetStepPixels, 0f);
    }

    private bool IsModeVisible(ControlPointMode mode)
    {
        if (showAllModes)
            return true;

        switch (mode)
        {
            case ControlPointMode.PalmOnly:
                return showPalmOnly;

            case ControlPointMode.McpOnly:
                return showMcpOnly;

            case ControlPointMode.WristOnly:
                return showWristOnly;

            case ControlPointMode.PalmMcp:
                return showPalmMcp;

            case ControlPointMode.PalmWrist:
                return showPalmWrist;

            case ControlPointMode.McpWrist:
                return showMcpWrist;

            case ControlPointMode.PalmMcpWrist:
                return showPalmMcpWrist;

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

    private void AddTrailDot(CursorState c)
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

        if (cursorRect != null)
            cursorRect.SetAsLastSibling();
    }

    private void ClearTrail(CursorState c)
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
        if (!showWorldMarkers || !hasPalm)
        {
            SetAllWorldMarkersActive(false);
            return;
        }

        UpdateWorldMarker("Palm", palmPos, new Color(1f, 0.1f, 1f, 1f), showPalmSphere && palmTransform != null);
        UpdateWorldMarker(useProximalBonesAsMcp ? "Knuckle_Center" : "Metacarpal_Center", mcpCenter, new Color(0.1f, 0.9f, 1f, 1f), showMcpSphere && availableMcpCount > 0);
        UpdateWorldMarker("Wrist", wristPos, new Color(0.2f, 1f, 0.2f, 1f), showWristSphere && wristTransform != null);
        UpdateWorldMarker("Real_Control_Point", ComputeControlPoint(realCursorMode), new Color(1f, 0.8f, 0.1f, 1f), showRealControlPointSphere);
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
        marker.name = "CLUTCH_CONTROL_POINT_MARKER_" + key;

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

    private string BuildStatus(string header)
    {
        return "[OVRControlPointCursorWithClutchModes]\n"
            + $"State: {header}\n"
            + $"OperationMode: {operationMode}\n"
            + $"RealCursorMode: {realCursorMode}\n"
            + $"bodySkeleton: {(bodySkeleton != null ? bodySkeleton.gameObject.name : "NULL")}\n"
            + $"Skeleton initialized: {(bodySkeleton != null && bodySkeleton.IsInitialized)}\n"
            + $"Bone count: {(bodySkeleton != null && bodySkeleton.Bones != null ? bodySkeleton.Bones.Count : 0)}\n"
            + $"Palm: {palmBoneName}\n"
            + $"Wrist: {wristBoneName}\n"
            + "MCP source: " + (useProximalBonesAsMcp ? "Proximal/knuckle" : "Metacarpal/wrist-side") + "\n"
            + $"MCP bones: {indexMcpBoneName} | {middleMcpBoneName} | {ringMcpBoneName} | {littleMcpBoneName}\n"
            + $"Available MCP: {availableMcpCount}\n"
            + $"Clutch Active: {isClutchActive} / gesture={gestureClutchActive} / external={externalClutchActive}\n"
            + $"Clutch Score: {clutchScore:F2}, closed={closedFingerCount}/{availableFingerCount}\n"
            + $"Finger Dist I/M/R/L: {DistanceText(indexDistance)} / {DistanceText(middleDistance)} / {DistanceText(ringDistance)} / {DistanceText(littleDistance)}\n"
            + $"TargetWindow: {(targetWindow != null ? targetWindow.name : "NULL")}\n"
            + $"MovementPlaneMode: {movementPlaneMode}, ArmForwardSource: {armPoseForwardSource}\n"
            + $"AxisX: {axisX}, AxisY: {axisY}, AxisNormal: {axisNormal}\n"
            + $"Clone cursor count: {cloneCursors.Count}\n"
            + $"Initialized: {initialized}\n";
    }

    private void LogEverySecond(string msg)
    {
        if (!logStatus)
            return;

        if (Time.time >= nextLogTime)
        {
            Debug.LogWarning("[OVRControlPointCursorWithClutchModes] " + msg + "\n" + BuildStatus("status"));
            nextLogTime = Time.time + Mathf.Max(0.01f, logInterval);
        }
    }

    private string DistanceText(float d)
    {
        return d < 0f ? "NULL" : $"{d:F3}m";
    }

    private Vector3 SafeNormalize(Vector3 v, Vector3 fallback)
    {
        if (v.sqrMagnitude < 0.000001f)
            return fallback.normalized;

        return v.normalized;
    }
}
