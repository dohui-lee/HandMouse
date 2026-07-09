using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Exact-BoneId based multi-cursor comparison.
/// 
/// Same skeleton reading style as OVRBodyExactJointVisualizer:
/// - LateUpdate()
/// - bodySkeleton.IsInitialized check
/// - bodySkeleton.Bones null/count check
/// - foreach bodySkeleton.Bones
/// - if (bone.Id == targetId) return bone.Transform
/// 
/// This version:
/// - No keyboard input.
/// - Uses MouseManager.Instance.Cursor / TargetWindow when available.
/// - Uses LegacyRuntime.ttf instead of Arial.ttf.
/// - Creates world-space spheres for Palm, MCP center, Wrist, and combined control points.
/// - Creates multiple real UI cursors under targetWindow and moves them simultaneously.
/// 
/// Public methods:
/// - ResetComparison()
/// - ClearAllTrails()
/// - SetShowAllModes(bool)
/// - SetModeVisible(CursorMode, bool)
/// 
/// Dynamic axis default:
/// - freezeAxesOnReset = false
/// - axisX/axisY are recalculated every LateUpdate before cursor update.
/// </summary>
public class OVRExactBoneMultiCursorController_DynamicAxes : MonoBehaviour
{
    public enum BodySide
    {
        Left,
        Right
    }

    public enum CursorMode
    {
        PalmOnly,
        McpOnly,
        WristOnly,
        PalmMcp,
        PalmWrist,
        McpWrist,
        PalmMcpWrist
    }

    private class ModeCursor
    {
        public CursorMode mode;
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

    [Tooltip("Start/LateUpdate에서 MouseManager.Instance.Cursor / TargetWindow를 자동으로 읽어옵니다.")]
    public bool useMouseManagerReferences = true;

    [Header("Which Hand")]
    public BodySide side = BodySide.Right;

    [Header("Modes To Show")]
    [Tooltip("true면 아래 개별 toggle과 상관없이 모든 mode cursor를 생성/표시합니다.")]
    public bool showAllModes = true;

    public bool showPalmOnly = true;
    public bool showMcpOnly = true;
    public bool showWristOnly = true;
    public bool showPalmMcp = true;
    public bool showPalmWrist = true;
    public bool showMcpWrist = true;
    public bool showPalmMcpWrist = true;

    [Header("Weights")]
    public float palmWeight = 0.35f;
    public float mcpCenterWeight = 0.45f;
    public float wristWeight = 0.20f;

    [Header("Movement Plane")]
    [Tooltip("비워두면 Camera 기준 수평 평면 사용")]
    public Transform surfacePlaneTransform;

    [Tooltip("바닥/책상 평면이면 false 추천. 수직 보드면 true.")]
    public bool useSurfaceLocalYForCursorUp = false;

    [Tooltip("false 기본값. Dynamic axis 비교용: 매 frame axis를 다시 계산합니다. true면 reset 시점 axis를 고정합니다.")]
    public bool freezeAxesOnReset = false;

    public bool invertX = false;
    public bool invertY = false;

    [Header("Mouse Movement")]
    public float pixelsPerMeterX = 7500f;
    public float pixelsPerMeterY = 7500f;

    [Tooltip("비교용이면 낮게. 0~0.0001 추천.")]
    public float radialDeadzoneMeters = 0.00005f;

    public bool useSoftDeadzone = true;
    public float softDeadzoneFeatherMeters = 0.00020f;

    [Tooltip("너무 큰 순간 이동 제거. 0이면 사용 안 함.")]
    public float maxDeltaMetersPerFrame = 0.04f;

    public float controlPointSmoothing = 35f;
    public float cursorSmoothing = 100f;

    [Header("Cursor Visual")]
    [Tooltip("기존 cursorRect의 sprite/type/size를 복사합니다. 색 차이를 확실히 보려면 false 추천.")]
    public bool copyVisualFromCursorRect = false;

    public Vector2 fallbackCursorSize = new Vector2(34f, 34f);

    [Tooltip("처음 cursor들을 가로로 벌려놓습니다.")]
    public bool offsetCursorsAtStart = true;

    public float startOffsetStepPixels = 60f;

    public bool showLabels = true;
    public int labelFontSize = 14;

    [Header("Trails")]
    public bool showTrails = true;
    public Vector2 trailDotSize = new Vector2(5f, 5f);
    public float trailSampleInterval = 0.05f;
    public int maxTrailDotsPerCursor = 80;
    [Range(0f, 1f)] public float trailAlpha = 0.35f;

    [Header("Knuckle Source")]
    [Tooltip("true 추천. Metacarpal은 wrist 쪽에 몰려 보일 수 있어서, 실제 손가락 knuckle/MCP 위치에 가까운 Proximal bone을 사용합니다.")]
    public bool useProximalBonesAsMcp = true;

    [Header("World Markers")]
    public bool showWorldMarkers = true;

    [Tooltip("Bone visualizer처럼 실제 palm/wrist/MCP/control point 위치에 sphere 생성")]
    public float sphereScale = 0.025f;

    public bool showPalmSphere = true;
    public bool showMcpSphere = true;
    public bool showWristSphere = true;
    public bool showPalmMcpSphere = true;
    public bool showPalmWristSphere = true;
    public bool showMcpWristSphere = true;
    public bool showPalmMcpWristSphere = true;

    [Header("Debug")]
    public bool logStatus = true;
    public float logInterval = 1.0f;
    public bool logMovement = false;

    private readonly List<ModeCursor> modeCursors = new List<ModeCursor>();
    private readonly Dictionary<string, GameObject> worldMarkers = new Dictionary<string, GameObject>();

    private Transform palmTransform;
    private Transform wristTransform;

    private Transform indexMcpTransform;
    private Transform middleMcpTransform;
    private Transform ringMcpTransform;
    private Transform littleMcpTransform;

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
            CreateModeCursorsIfNeeded();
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

        CreateModeCursorsIfNeeded();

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
        UpdateWorldMarkers(true);

        if (!initialized)
            ResetComparison();

        if (!initialized)
            return;

        if (!freezeAxesOnReset)
            SetAxes();

        UpdateAllModeCursors();

        if (logStatus && Time.time >= nextLogTime)
        {
            Debug.Log(BuildStatus("moving / exact-bone multi cursor"));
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

        CreateModeCursorsIfNeeded();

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

        for (int i = 0; i < modeCursors.Count; i++)
        {
            ModeCursor c = modeCursors[i];
            bool visible = IsModeVisible(c.mode);

            if (c.rect != null)
                c.rect.gameObject.SetActive(visible);

            if (c.labelText != null)
                c.labelText.gameObject.SetActive(visible && showLabels);

            if (!visible)
                continue;

            c.currentCursorPos = GetStartPosition(c.mode);
            c.targetCursorPos = c.currentCursorPos;

            c.rawControlPoint = ComputeControlPoint(c.mode);
            c.filteredControlPoint = c.rawControlPoint;
            c.previousFilteredControlPoint = c.filteredControlPoint;
            c.hasFilteredControlPoint = true;
            c.hasPreviousControlPoint = true;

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
        for (int i = 0; i < modeCursors.Count; i++)
            ClearTrail(modeCursors[i]);
    }

    public void SetShowAllModes(bool value)
    {
        showAllModes = value;
        ApplyModeVisibility();
    }

    public void SetModeVisible(CursorMode mode, bool visible)
    {
        switch (mode)
        {
            case CursorMode.PalmOnly:
                showPalmOnly = visible;
                break;

            case CursorMode.McpOnly:
                showMcpOnly = visible;
                break;

            case CursorMode.WristOnly:
                showWristOnly = visible;
                break;

            case CursorMode.PalmMcp:
                showPalmMcp = visible;
                break;

            case CursorMode.PalmWrist:
                showPalmWrist = visible;
                break;

            case CursorMode.McpWrist:
                showMcpWrist = visible;
                break;

            case CursorMode.PalmMcpWrist:
                showPalmMcpWrist = visible;
                break;
        }

        ApplyModeVisibility();
    }

    private void ApplyModeVisibility()
    {
        for (int i = 0; i < modeCursors.Count; i++)
        {
            ModeCursor c = modeCursors[i];
            bool visible = IsModeVisible(c.mode);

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

    private Vector3 ComputeControlPoint(CursorMode mode)
    {
        bool hasMcp = availableMcpCount > 0;
        bool hasWrist = wristTransform != null;

        Vector3 mcp = hasMcp ? mcpCenter : palmPos;
        Vector3 wrist = hasWrist ? wristPos : palmPos;

        switch (mode)
        {
            case CursorMode.PalmOnly:
                return palmPos;

            case CursorMode.McpOnly:
                return mcp;

            case CursorMode.WristOnly:
                return wrist;

            case CursorMode.PalmMcp:
                return WeightedAverage(palmPos, palmWeight, mcp, mcpCenterWeight);

            case CursorMode.PalmWrist:
                return WeightedAverage(palmPos, palmWeight, wrist, wristWeight);

            case CursorMode.McpWrist:
                return WeightedAverage(mcp, mcpCenterWeight, wrist, wristWeight);

            case CursorMode.PalmMcpWrist:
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

    private void SetAxes()
    {
        Transform cam = Camera.main != null ? Camera.main.transform : null;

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
        }
        else if (cam != null)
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

    private void UpdateAllModeCursors()
    {
        for (int i = 0; i < modeCursors.Count; i++)
        {
            ModeCursor c = modeCursors[i];
            bool visible = IsModeVisible(c.mode);

            if (c.rect != null && c.rect.gameObject.activeSelf != visible)
                c.rect.gameObject.SetActive(visible);

            if (c.labelText != null && c.labelText.gameObject.activeSelf != (visible && showLabels))
                c.labelText.gameObject.SetActive(visible && showLabels);

            if (!visible)
                continue;

            UpdateSingleModeCursor(c);
        }
    }

    private void UpdateSingleModeCursor(ModeCursor c)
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
            Debug.Log($"[OVRExactBoneMultiCursorController_DynamicAxes] {c.label} deltaPixels={deltaPixels} pos={c.currentCursorPos}");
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

    private void CreateModeCursorsIfNeeded()
    {
        if (cursorsCreated)
            return;

        if (targetWindow == null)
            return;

        modeCursors.Clear();

        AddModeCursor(CursorMode.PalmOnly, "Palm", new Color(1f, 0.1f, 1f, 0.95f));
        AddModeCursor(CursorMode.McpOnly, "MCP", new Color(0.1f, 0.9f, 1f, 0.95f));
        AddModeCursor(CursorMode.WristOnly, "Wrist", new Color(0.2f, 1f, 0.2f, 0.95f));
        AddModeCursor(CursorMode.PalmMcp, "Palm+MCP", new Color(1f, 0.8f, 0.1f, 0.95f));
        AddModeCursor(CursorMode.PalmWrist, "Palm+Wrist", new Color(0.7f, 0.5f, 1f, 0.95f));
        AddModeCursor(CursorMode.McpWrist, "MCP+Wrist", new Color(0.4f, 1f, 0.7f, 0.95f));
        AddModeCursor(CursorMode.PalmMcpWrist, "P+M+W", new Color(1f, 0.35f, 0.1f, 0.95f));

        cursorsCreated = true;

        if (logStatus)
            Debug.Log($"[OVRExactBoneMultiCursorController_DynamicAxes] Created mode cursors: {modeCursors.Count}");
    }

    private void AddModeCursor(CursorMode mode, string label, Color color)
    {
        GameObject obj = new GameObject("EXACT_MULTI_CURSOR_" + label);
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

        ModeCursor c = new ModeCursor();
        c.mode = mode;
        c.label = label;
        c.color = color;
        c.rect = rect;
        c.image = image;
        c.labelText = labelText;

        bool visible = IsModeVisible(mode);
        obj.SetActive(visible);
        obj.transform.SetAsLastSibling();

        modeCursors.Add(c);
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

    private void LayoutCursorsAtStartPositions()
    {
        for (int i = 0; i < modeCursors.Count; i++)
        {
            ModeCursor c = modeCursors[i];

            bool visible = IsModeVisible(c.mode);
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

    private Vector2 GetStartPosition(CursorMode mode)
    {
        if (!offsetCursorsAtStart)
            return Vector2.zero;

        CursorMode[] order =
        {
            CursorMode.PalmOnly,
            CursorMode.McpOnly,
            CursorMode.WristOnly,
            CursorMode.PalmMcp,
            CursorMode.PalmWrist,
            CursorMode.McpWrist,
            CursorMode.PalmMcpWrist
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

    private bool IsModeVisible(CursorMode mode)
    {
        if (showAllModes)
            return true;

        switch (mode)
        {
            case CursorMode.PalmOnly:
                return showPalmOnly;

            case CursorMode.McpOnly:
                return showMcpOnly;

            case CursorMode.WristOnly:
                return showWristOnly;

            case CursorMode.PalmMcp:
                return showPalmMcp;

            case CursorMode.PalmWrist:
                return showPalmWrist;

            case CursorMode.McpWrist:
                return showMcpWrist;

            case CursorMode.PalmMcpWrist:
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

    private void AddTrailDot(ModeCursor c)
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

    private void ClearTrail(ModeCursor c)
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

        UpdateWorldMarker("Palm_MCP", ComputeControlPoint(CursorMode.PalmMcp), new Color(1f, 0.8f, 0.1f, 1f), showPalmMcpSphere && availableMcpCount > 0);
        UpdateWorldMarker("Palm_Wrist", ComputeControlPoint(CursorMode.PalmWrist), new Color(0.7f, 0.5f, 1f, 1f), showPalmWristSphere && wristTransform != null);
        UpdateWorldMarker("MCP_Wrist", ComputeControlPoint(CursorMode.McpWrist), new Color(0.4f, 1f, 0.7f, 1f), showMcpWristSphere && availableMcpCount > 0 && wristTransform != null);
        UpdateWorldMarker("Palm_MCP_Wrist", ComputeControlPoint(CursorMode.PalmMcpWrist), new Color(1f, 0.35f, 0.1f, 1f), showPalmMcpWristSphere && availableMcpCount > 0 && wristTransform != null);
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
        marker.name = "EXACT_CONTROL_POINT_MARKER_" + key;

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
            Debug.LogWarning("[OVRExactBoneMultiCursorController_DynamicAxes] " + msg + "\n" + BuildStatus("status"));
            nextLogTime = Time.time + Mathf.Max(0.01f, logInterval);
        }
    }

    private string BuildStatus(string header)
    {
        return "[OVRExactBoneMultiCursorController_DynamicAxes]\n"
            + $"State: {header}\n"
            + $"bodySkeleton: {(bodySkeleton != null ? bodySkeleton.gameObject.name : "NULL")}\n"
            + $"Skeleton initialized: {(bodySkeleton != null && bodySkeleton.IsInitialized)}\n"
            + $"Bone count: {(bodySkeleton != null && bodySkeleton.Bones != null ? bodySkeleton.Bones.Count : 0)}\n"
            + $"Palm: {palmBoneName}\n"
            + $"Wrist: {wristBoneName}\n"
            + "MCP source: " + (useProximalBonesAsMcp ? "Proximal/knuckle" : "Metacarpal/wrist-side") + "\n"
            + $"MCP bones: {indexMcpBoneName} | {middleMcpBoneName} | {ringMcpBoneName} | {littleMcpBoneName}\n"
            + $"Available MCP: {availableMcpCount}\n"
            + $"TargetWindow: {(targetWindow != null ? targetWindow.name : "NULL")}\n"
            + $"Cursor count: {modeCursors.Count}\n"
            + $"Initialized: {initialized}\n";
    }

    private Vector3 SafeNormalize(Vector3 v, Vector3 fallback)
    {
        if (v.sqrMagnitude < 0.000001f)
            return fallback.normalized;

        return v.normalized;
    }
}
