using System.Text;
using TMPro;
using UnityEngine;

/// <summary>
/// Meta OVRSkeleton 기반 palm mouse controller.
/// - Palm position delta를 SurfacePlane에 투영해서 cursor를 mouse-like로 이동.
/// - tap 순간에는 elbow-relative stabilization 적용 가능:
///   correctedDelta = elbowDelta + relativeGain * palmRelativeToElbowDelta
/// - clutch / control frame enum / tap detector 의존성 없음.
/// </summary>
public class ElbowMouseController : MonoBehaviour
{
    public enum BodySide
    {
        Left,
        Right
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

    [Header("Movement Plane")]
    [Tooltip("비워두면 Camera 기준 수평 평면을 사용합니다. 기존 Galaxy XR SurfacePlane fallback과 동일한 방식입니다.")]
    public Transform surfacePlaneTransform;

    [Tooltip("바닥/책상 평면이면 false 추천. 수직 보드면 true.")]
    public bool useSurfaceLocalYForCursorUp = false;

    public bool invertX = false;
    public bool invertY = false;

    [Header("Mouse Movement")]
    public float pixelsPerMeterX = 10000f;
    public float pixelsPerMeterY = 10000f;

    [Tooltip("2D radial deadzone. 0.00005 = 0.05mm")]
    public float radialDeadzoneMeters = 0.00005f;

    [Tooltip("너무 빠른 순간 이동 제거. 0이면 사용 안 함")]
    public float maxDeltaMetersPerFrame = 0.04f;

    [Tooltip("Palm / elbow position smoothing. 값이 클수록 반응 빠름")]
    public float pointSmoothing = 45f;

    [Tooltip("Cursor smoothing. 마우스 느낌이면 높게")]
    public float cursorSmoothing = 120f;

    [Tooltip("true면 cursor를 window 중앙에서 시작")]
    public bool startAtCenter = true;

    [Header("Elbow-relative Stabilization")]
    public bool useElbowRelativeStabilization = true;

    [Tooltip("평소 palm-relative gain. 1이면 기존 palmDelta와 동일")]
    [Range(0f, 1.5f)]
    public float normalRelativeGain = 1.0f;

    [Tooltip("tap 안정화 중 palm-relative gain. 낮을수록 tap jitter가 줄어듦")]
    [Range(0f, 1f)]
    public float tapRelativeGain = 0.20f;

    [Tooltip("NotifyTapDown() 호출 후 안정화 유지 시간")]
    public float tapStabilizationDuration = 0.15f;

    [Tooltip("테스트용. 체크하면 계속 tap 안정화 상태처럼 동작")]
    public bool debugForceTapStabilizing = false;

    [Tooltip("true면 tap 안정화 중 deadzone도 키움")]
    public bool increaseDeadzoneDuringTap = true;

    public float tapDeadzoneMultiplier = 3.0f;

    [Header("Clamp")]
    public bool clampCursorInsideWindow = true;

    [Header("Debug Visual")]
    public bool showPalmMarker = true;
    public bool showElbowMarker = true;
    public float palmMarkerScale = 0.025f;
    public float elbowMarkerScale = 0.025f;

    [Header("Debug")]
    [SerializeField] private TMP_Text debugText;
    [SerializeField] private bool showDebug = true;

    private Transform palmTransform;
    private Transform elbowTransform;

    private string palmBoneName = "NULL";
    private string elbowBoneName = "NULL";

    private bool isControlling = false;
    private bool hasFilteredPalm = false;
    private bool hasFilteredElbow = false;
    private bool hasPreviousPoints = false;

    private Vector3 filteredPalm;
    private Vector3 filteredElbow;

    private Vector3 previousPalm;
    private Vector3 previousElbow;

    private Vector2 currentCursorPos;
    private Vector2 targetCursorPos;

    private Vector3 controlAxisX;
    private Vector3 controlAxisY;
    private Vector3 controlNormal;

    private Vector3 lastPalmWorldDelta;
    private Vector3 lastElbowWorldDelta;
    private Vector3 lastRelativeWorldDelta;
    private Vector3 lastCorrectedWorldDelta;

    private Vector2 lastDeltaMeters;
    private Vector2 lastDeltaPixels;

    private float tapStabilizingUntil = -999f;
    private bool isTapStabilizing = false;
    private float currentRelativeGain = 1.0f;

    private GameObject palmMarker;
    private GameObject elbowMarker;

    private readonly StringBuilder sb = new StringBuilder();

    private void Start()
    {
        if (bodySkeleton == null)
            bodySkeleton = GetComponent<OVRSkeleton>();

        if (targetWindow == null || cursorRect == null)
        {
            Debug.LogError("[OVRPalmSurfaceMouseCursorController] targetWindow / cursorRect 연결 필요");
            enabled = false;
            return;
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
        ResetFrameDebugValues();

        if (!IsSkeletonReady())
        {
            ResetTrackingState();
            EndControl();
            UpdateDebug("Skeleton not ready");
            return;
        }

        ResolveJoints();

        if (palmTransform == null)
        {
            ResetTrackingState();
            EndControl();
            UpdateDebug("Palm missing");
            return;
        }

        Vector3 rawPalm = palmTransform.position;
        Vector3 rawElbow = elbowTransform != null ? elbowTransform.position : rawPalm;

        UpdateFilteredPoint(ref filteredPalm, ref hasFilteredPalm, rawPalm);
        UpdateFilteredPoint(ref filteredElbow, ref hasFilteredElbow, rawElbow);

        UpdatePalmMarker(rawPalm);
        UpdateElbowMarker(rawElbow);

        bool desiredActive = alwaysActive || externalActive;

        if (!desiredActive)
        {
            EndControl();
            UpdateDebug("Inactive", rawPalm);
            return;
        }

        UpdateTapStabilizingState();

        if (!isControlling)
        {
            BeginControl();
            UpdateDebug("Mouse start", rawPalm);
            return;
        }

        UpdateCursorLikeMouse(rawPalm);
    }

    public void SetControlActive(bool active)
    {
        if (externalActive == active)
            return;

        externalActive = active;

        if (active)
        {
            isControlling = false;
            hasPreviousPoints = false;
        }
        else
        {
            EndControl();
        }
    }

    public void Recenter()
    {
        isControlling = false;
        hasPreviousPoints = false;

        currentCursorPos = Vector2.zero;

        if (clampCursorInsideWindow)
            currentCursorPos = ClampToWindow(currentCursorPos, targetWindow, cursorRect);

        targetCursorPos = currentCursorPos;
        cursorRect.anchoredPosition = currentCursorPos;
    }

    /// <summary>
    /// 외부 microgesture detector에서 tapDown 순간에 호출.
    /// 예: palmMouseController.NotifyTapDown();
    /// </summary>
    public void NotifyTapDown()
    {
        tapStabilizingUntil = Time.time + tapStabilizationDuration;
    }

    /// <summary>
    /// 외부 detector에서 안정화 상태를 강제로 걸고 싶을 때 사용.
    /// </summary>
    public void SetTapStabilizing(bool active)
    {
        tapStabilizingUntil = active ? Time.time + tapStabilizationDuration : -999f;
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
            palmTransform = GetBoneById(OVRSkeleton.BoneId.Body_RightHandPalm, out palmBoneName);
            elbowTransform = GetBoneById(OVRSkeleton.BoneId.Body_RightArmLower, out elbowBoneName);
        }
        else
        {
            palmTransform = GetBoneById(OVRSkeleton.BoneId.Body_LeftHandPalm, out palmBoneName);
            elbowTransform = GetBoneById(OVRSkeleton.BoneId.Body_LeftArmLower, out elbowBoneName);
        }
    }

    private Transform GetBoneById(OVRSkeleton.BoneId targetId, out string boneName)
    {
        foreach (var bone in bodySkeleton.Bones)
        {
            if (bone == null || bone.Transform == null)
                continue;

            if (bone.Id == targetId)
            {
                boneName = bone.Id.ToString();
                return bone.Transform;
            }
        }

        boneName = "NULL";
        return null;
    }

    private void SetupCursorRect()
    {
        if (autoParentCursorToWindow && cursorRect.parent != targetWindow)
        {
            cursorRect.SetParent(targetWindow, false);
        }

        if (forceCursorCenterAnchor)
        {
            cursorRect.anchorMin = new Vector2(0.5f, 0.5f);
            cursorRect.anchorMax = new Vector2(0.5f, 0.5f);
            cursorRect.pivot = new Vector2(0.5f, 0.5f);
        }
    }

    private void UpdateFilteredPoint(ref Vector3 filtered, ref bool hasFiltered, Vector3 raw)
    {
        if (!hasFiltered)
        {
            filtered = raw;
            hasFiltered = true;
            return;
        }

        float t = 1f - Mathf.Exp(-pointSmoothing * Time.deltaTime);
        filtered = Vector3.Lerp(filtered, raw, t);
    }

    private void ResetTrackingState()
    {
        hasFilteredPalm = false;
        hasFilteredElbow = false;
        hasPreviousPoints = false;
    }

    private void BeginControl()
    {
        isControlling = true;
        hasPreviousPoints = false;

        SetControlAxes();

        previousPalm = filteredPalm;
        previousElbow = filteredElbow;
        hasPreviousPoints = true;

        targetCursorPos = currentCursorPos;
    }

    private void EndControl()
    {
        isControlling = false;
        hasPreviousPoints = false;
    }

    private void SetControlAxes()
    {
        Transform cam = Camera.main != null ? Camera.main.transform : null;

        if (surfacePlaneTransform != null)
        {
            controlAxisX = surfacePlaneTransform.right;

            if (useSurfaceLocalYForCursorUp)
            {
                controlAxisY = surfacePlaneTransform.up;
                controlNormal = surfacePlaneTransform.forward;
            }
            else
            {
                controlAxisY = surfacePlaneTransform.forward;
                controlNormal = surfacePlaneTransform.up;
            }
        }
        else if (cam != null)
        {
            controlAxisX = Vector3.ProjectOnPlane(cam.right, Vector3.up).normalized;
            controlAxisY = Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized;
            controlNormal = Vector3.up;
        }
        else
        {
            controlAxisX = Vector3.right;
            controlAxisY = Vector3.forward;
            controlNormal = Vector3.up;
        }

        controlAxisX = SafeNormalize(controlAxisX, Vector3.right);

        controlAxisY = Vector3.ProjectOnPlane(controlAxisY, controlAxisX);
        controlAxisY = SafeNormalize(controlAxisY, Vector3.forward);

        controlNormal = Vector3.Cross(controlAxisX, controlAxisY);
        controlNormal = SafeNormalize(controlNormal, Vector3.up);

        if (invertX) controlAxisX = -controlAxisX;
        if (invertY) controlAxisY = -controlAxisY;
    }

    private void UpdateTapStabilizingState()
    {
        isTapStabilizing = debugForceTapStabilizing || Time.time <= tapStabilizingUntil;

        if (!useElbowRelativeStabilization)
        {
            currentRelativeGain = 1.0f;
            return;
        }

        currentRelativeGain = isTapStabilizing ? tapRelativeGain : normalRelativeGain;
    }

    private void UpdateCursorLikeMouse(Vector3 rawPalm)
    {
        if (!hasPreviousPoints)
        {
            previousPalm = filteredPalm;
            previousElbow = filteredElbow;
            hasPreviousPoints = true;
            return;
        }

        Vector3 correctedWorldDelta = ComputeCorrectedWorldDelta();

        previousPalm = filteredPalm;
        previousElbow = filteredElbow;

        Vector2 deltaMeters = ProjectWorldDeltaToControlPlane(correctedWorldDelta);

        float effectiveDeadzone = radialDeadzoneMeters;

        if (isTapStabilizing && increaseDeadzoneDuringTap)
            effectiveDeadzone *= Mathf.Max(1f, tapDeadzoneMultiplier);

        deltaMeters = ApplyRadialDeadzone(deltaMeters, effectiveDeadzone);

        if (maxDeltaMetersPerFrame > 0f && deltaMeters.magnitude > maxDeltaMetersPerFrame)
        {
            deltaMeters = deltaMeters.normalized * maxDeltaMetersPerFrame;
        }

        Vector2 deltaPixels = new Vector2(
            deltaMeters.x * pixelsPerMeterX,
            deltaMeters.y * pixelsPerMeterY
        );

        targetCursorPos += deltaPixels;

        if (clampCursorInsideWindow)
            targetCursorPos = ClampToWindow(targetCursorPos, targetWindow, cursorRect);

        float t = 1f - Mathf.Exp(-cursorSmoothing * Time.deltaTime);
        currentCursorPos = Vector2.Lerp(currentCursorPos, targetCursorPos, t);

        if (clampCursorInsideWindow)
            currentCursorPos = ClampToWindow(currentCursorPos, targetWindow, cursorRect);

        cursorRect.anchoredPosition = currentCursorPos;
        cursorRect.ForceUpdateRectTransforms();

        lastDeltaMeters = deltaMeters;
        lastDeltaPixels = deltaPixels;

        UpdateDebug("Moving with elbow-relative stabilization", rawPalm, deltaMeters, deltaPixels);
    }

    private Vector3 ComputeCorrectedWorldDelta()
    {
        Vector3 palmDelta = filteredPalm - previousPalm;

        if (!useElbowRelativeStabilization || elbowTransform == null)
        {
            lastPalmWorldDelta = palmDelta;
            lastElbowWorldDelta = Vector3.zero;
            lastRelativeWorldDelta = palmDelta;
            lastCorrectedWorldDelta = palmDelta;
            return palmDelta;
        }

        Vector3 elbowDelta = filteredElbow - previousElbow;

        Vector3 currentRelative = filteredPalm - filteredElbow;
        Vector3 previousRelative = previousPalm - previousElbow;
        Vector3 relativeDelta = currentRelative - previousRelative;

        Vector3 corrected = elbowDelta + currentRelativeGain * relativeDelta;

        lastPalmWorldDelta = palmDelta;
        lastElbowWorldDelta = elbowDelta;
        lastRelativeWorldDelta = relativeDelta;
        lastCorrectedWorldDelta = corrected;

        return corrected;
    }

    private Vector2 ProjectWorldDeltaToControlPlane(Vector3 worldDelta)
    {
        float x = Vector3.Dot(worldDelta, controlAxisX);
        float y = Vector3.Dot(worldDelta, controlAxisY);

        return new Vector2(x, y);
    }

    private Vector2 ApplyRadialDeadzone(Vector2 delta, float deadzoneMeters)
    {
        float mag = delta.magnitude;

        if (mag <= deadzoneMeters)
            return Vector2.zero;

        float adjustedMag = mag - deadzoneMeters;
        return delta.normalized * adjustedMag;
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

    private Vector3 SafeNormalize(Vector3 v, Vector3 fallback)
    {
        if (v.sqrMagnitude < 0.000001f)
            return fallback.normalized;

        return v.normalized;
    }

    private void ResetFrameDebugValues()
    {
        lastDeltaMeters = Vector2.zero;
        lastDeltaPixels = Vector2.zero;
    }

    private void UpdatePalmMarker(Vector3 palmPos)
    {
        if (!showPalmMarker)
        {
            if (palmMarker != null)
                palmMarker.SetActive(false);

            return;
        }

        if (palmMarker == null)
        {
            palmMarker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            palmMarker.name = "PALM_MOUSE_MARKER_" + side;

            Collider col = palmMarker.GetComponent<Collider>();
            if (col != null)
                Destroy(col);

            Renderer renderer = palmMarker.GetComponent<Renderer>();
            if (renderer != null)
                renderer.material = CreateUnlitMaterial(Color.magenta);
        }

        palmMarker.SetActive(true);
        palmMarker.transform.position = palmPos;
        palmMarker.transform.rotation = palmTransform != null ? palmTransform.rotation : Quaternion.identity;
        palmMarker.transform.localScale = Vector3.one * palmMarkerScale;
    }

    private void UpdateElbowMarker(Vector3 elbowPos)
    {
        if (!showElbowMarker || elbowTransform == null)
        {
            if (elbowMarker != null)
                elbowMarker.SetActive(false);

            return;
        }

        if (elbowMarker == null)
        {
            elbowMarker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            elbowMarker.name = "ELBOW_MOUSE_MARKER_" + side;

            Collider col = elbowMarker.GetComponent<Collider>();
            if (col != null)
                Destroy(col);

            Renderer renderer = elbowMarker.GetComponent<Renderer>();
            if (renderer != null)
                renderer.material = CreateUnlitMaterial(Color.cyan);
        }

        elbowMarker.SetActive(true);
        elbowMarker.transform.position = elbowPos;
        elbowMarker.transform.rotation = elbowTransform.rotation;
        elbowMarker.transform.localScale = Vector3.one * elbowMarkerScale;
    }

    private Material CreateUnlitMaterial(Color color)
    {
        Shader shader = Shader.Find("Sprites/Default");

        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Unlit");

        if (shader == null)
            shader = Shader.Find("Unlit/Color");

        Material mat = new Material(shader);

        if (mat.HasProperty("_Color"))
            mat.SetColor("_Color", color);

        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", color);

        return mat;
    }

    private void UpdateDebug(
        string state,
        Vector3 rawPalm = default,
        Vector2 deltaMeters = default,
        Vector2 deltaPixels = default
    )
    {
        if (!showDebug || debugText == null)
            return;

        sb.Clear();

        sb.AppendLine("<b>OVR Palm Surface Mouse Debug</b>");
        sb.AppendLine($"State: {state}");
        sb.AppendLine($"Side: {side}");
        sb.AppendLine($"Palm Bone: {palmBoneName}");
        sb.AppendLine($"Elbow Bone: {elbowBoneName}");
        sb.AppendLine($"Skeleton Ready: {IsSkeletonReady()}");
        sb.AppendLine($"Is Controlling: {isControlling}");
        sb.AppendLine();

        sb.AppendLine("<b>Tap / Stabilization</b>");
        sb.AppendLine($"Tap Stabilizing: {isTapStabilizing}");
        sb.AppendLine($"Use Elbow Relative: {useElbowRelativeStabilization}");
        sb.AppendLine($"Relative Gain: {currentRelativeGain:F2}");
        sb.AppendLine($"Normal Gain: {normalRelativeGain:F2}");
        sb.AppendLine($"Tap Gain: {tapRelativeGain:F2}");
        sb.AppendLine($"Tap Until: {tapStabilizingUntil:F2}");
        sb.AppendLine();

        sb.AppendLine("<b>Movement</b>");
        sb.AppendLine("Mode: elbowDelta + gain * palmRelativeToElbowDelta");
        sb.AppendLine($"Raw Palm: {rawPalm.x:F3}, {rawPalm.y:F3}, {rawPalm.z:F3}");
        sb.AppendLine($"Filtered Palm: {filteredPalm.x:F3}, {filteredPalm.y:F3}, {filteredPalm.z:F3}");
        sb.AppendLine($"Filtered Elbow: {filteredElbow.x:F3}, {filteredElbow.y:F3}, {filteredElbow.z:F3}");
        sb.AppendLine();

        sb.AppendLine($"Palm Delta: {VecText(lastPalmWorldDelta)}");
        sb.AppendLine($"Elbow Delta: {VecText(lastElbowWorldDelta)}");
        sb.AppendLine($"Relative Delta: {VecText(lastRelativeWorldDelta)}");
        sb.AppendLine($"Corrected Delta: {VecText(lastCorrectedWorldDelta)}");
        sb.AppendLine();

        sb.AppendLine($"Axis X: {controlAxisX.x:F2}, {controlAxisX.y:F2}, {controlAxisX.z:F2}");
        sb.AppendLine($"Axis Y: {controlAxisY.x:F2}, {controlAxisY.y:F2}, {controlAxisY.z:F2}");
        sb.AppendLine();

        sb.AppendLine($"Delta meters: {deltaMeters.x:F5}, {deltaMeters.y:F5}");
        sb.AppendLine($"Delta pixels: {deltaPixels.x:F2}, {deltaPixels.y:F2}");
        sb.AppendLine($"Base Deadzone: {radialDeadzoneMeters:F5}");
        sb.AppendLine($"Tap Deadzone Mult: {tapDeadzoneMultiplier:F1}");
        sb.AppendLine();

        sb.AppendLine("<b>Cursor</b>");
        sb.AppendLine($"Cursor Pos: {currentCursorPos.x:F1}, {currentCursorPos.y:F1}");
        sb.AppendLine($"Target Cursor Pos: {targetCursorPos.x:F1}, {targetCursorPos.y:F1}");
        sb.AppendLine($"Clamp: {clampCursorInsideWindow}");

        if (targetWindow != null)
        {
            Rect r = targetWindow.rect;
            sb.AppendLine($"Window X: {r.xMin:F0} ~ {r.xMax:F0}");
            sb.AppendLine($"Window Y: {r.yMin:F0} ~ {r.yMax:F0}");
            sb.AppendLine($"Window Size: {r.width:F0} x {r.height:F0}");
        }

        debugText.text = sb.ToString();
    }

    private string VecText(Vector3 v)
    {
        return $"{v.x:F4}, {v.y:F4}, {v.z:F4}";
    }
}
