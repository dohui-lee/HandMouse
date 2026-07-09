using System.Text;
using TMPro;
using UnityEngine;

/// <summary>
/// Meta OVRSkeleton 기반 palm mouse controller.
/// - 기존 Galaxy XR 코드의 SurfacePlane 방식 유지.
/// - Palm projected delta로 cursor 이동.
/// - Optional: grab-like gesture가 켜져 있을 때만 cursor 이동.
/// - Grab release 시 EndControl()되어 마우스를 놓은 것처럼 cursor는 멈추고,
///   다음 grab 시작 시 현재 palm 위치를 새 기준으로 잡아 jump를 방지.
/// </summary>
public class OVRPalmSurfaceMouseCursorController : MonoBehaviour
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
    [Tooltip("true면 system 자체는 항상 armed. Grab activation을 켜면 grab 중에만 실제 cursor 이동.")]
    public bool alwaysActive = true;

    [Tooltip("외부에서 SetControlActive로 켜고 끌 수 있는 armed flag.")]
    public bool externalActive = false;

    [Header("Grab Gesture Activation")]
    [Tooltip("켜면 grab-like gesture 중에만 cursor가 움직임. 끄면 기존처럼 alwaysActive/externalActive만 보고 움직임.")]
    public bool useGrabGestureActivation = true;

    [Tooltip("테스트용. true면 실제 손 모양과 무관하게 grab active로 취급.")]
    public bool debugForceGrabActive = false;

    [Tooltip("grab score가 이 값 이상이면 grab 시작")]
    [Range(0f, 1f)]
    public float grabEnterScore = 0.55f;

    [Tooltip("grab score가 이 값 이하이면 grab 해제. enter보다 낮게 두어 hysteresis 적용.")]
    [Range(0f, 1f)]
    public float grabExitScore = 0.35f;

    [Tooltip("손가락 tip-palm 거리가 이 값 이하이면 해당 finger를 closed로 봄")]
    public float perFingerClosedDistance = 0.070f;

    [Tooltip("finger distance가 이 값 이상이면 score 0에 가까움. open hand 기준")]
    public float fingerOpenDistance = 0.120f;

    [Tooltip("grab 인식에 필요한 closed finger 최소 개수. index/middle/ring/little 중 count")]
    [Range(1, 4)]
    public int minClosedFingersForGrab = 2;

    [Tooltip("Index finger를 grab score에 포함할지. T2I tap과 충돌하면 false도 테스트.")]
    public bool includeIndexInGrab = true;

    [Tooltip("Middle finger를 grab score에 포함할지")]
    public bool includeMiddleInGrab = true;

    [Tooltip("Ring finger를 grab score에 포함할지")]
    public bool includeRingInGrab = true;

    [Tooltip("Little/Pinky finger를 grab score에 포함할지")]
    public bool includeLittleInGrab = true;

    [Header("Movement Plane")]
    [Tooltip("비워두면 Camera 기준 수평 평면을 사용. 원래 Galaxy XR 코드의 SurfacePlane fallback과 동일한 방식.")]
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

    [Tooltip("Palm position smoothing. 값이 클수록 반응 빠름")]
    public float palmSmoothing = 45f;

    [Tooltip("Cursor smoothing. 마우스 느낌이면 높게")]
    public float cursorSmoothing = 120f;

    [Tooltip("true면 cursor를 window 중앙에서 시작")]
    public bool startAtCenter = true;

    [Header("Clamp")]
    public bool clampCursorInsideWindow = true;

    [Header("Debug")]
    [SerializeField] private TMP_Text debugText;
    [SerializeField] private bool showDebug = true;

    private Transform palmTransform;

    private Transform indexTipTransform;
    private Transform middleTipTransform;
    private Transform ringTipTransform;
    private Transform littleTipTransform;

    private string palmBoneName = "NULL";
    private string indexTipBoneName = "NULL";
    private string middleTipBoneName = "NULL";
    private string ringTipBoneName = "NULL";
    private string littleTipBoneName = "NULL";

    private bool isControlling = false;
    private bool hasFilteredPoint = false;
    private bool hasPreviousProjected = false;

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

    private Vector3 filteredPoint;

    private Vector2 previousProjectedOnPlane;
    private Vector2 currentCursorPos;
    private Vector2 targetCursorPos;

    private Vector3 controlAxisX;
    private Vector3 controlAxisY;
    private Vector3 controlNormal;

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

        if (!IsSkeletonReady())
        {
            hasFilteredPoint = false;
            EndControl();
            UpdateDebug("Skeleton not ready");
            return;
        }

        ResolveJoints();

        if (palmTransform == null)
        {
            hasFilteredPoint = false;
            EndControl();
            UpdateDebug("Palm missing");
            return;
        }

        Vector3 rawPoint = palmTransform.position;

        UpdateFilteredPoint(rawPoint);
        UpdateGrabGestureState();

        bool baseActive = alwaysActive || externalActive;
        bool gestureAllowsMotion = !useGrabGestureActivation || isGrabActive;
        bool desiredActive = baseActive && gestureAllowsMotion;

        if (!baseActive)
        {
            EndControl();
            UpdateDebug("Inactive", rawPoint);
            return;
        }

        if (!desiredActive)
        {
            // Grab이 풀린 상태. 마우스를 들어올린 것처럼 cursor는 멈춤.
            // 다음 grabDown 시 BeginControl에서 현재 palm 위치를 새 기준으로 잡으므로 jump 방지.
            EndControl();
            UpdateDebug(useGrabGestureActivation ? "Waiting for grab / mouse lifted" : "Inactive", rawPoint);
            return;
        }

        if (!isControlling)
        {
            BeginControl();
            UpdateDebug(grabDownThisFrame ? "Grab down / mouse start" : "Mouse start", rawPoint);
            return;
        }

        UpdateCursorLikeMouse(rawPoint);
    }

    public void SetControlActive(bool active)
    {
        if (externalActive == active)
            return;

        externalActive = active;

        if (active)
        {
            isControlling = false;
            hasPreviousProjected = false;
        }
        else
        {
            EndControl();
        }
    }

    public void SetUseGrabGestureActivation(bool enabled)
    {
        useGrabGestureActivation = enabled;
        EndControl();
    }

    public void Recenter()
    {
        isControlling = false;
        hasPreviousProjected = false;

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
            palmTransform = GetBoneByExactIdName(out palmBoneName,
                "Body_RightHandPalm",
                "FullBody_RightHandPalm"
            );

            indexTipTransform = GetBoneByExactIdName(out indexTipBoneName,
                "Body_RightHandIndexTip",
                "FullBody_RightHandIndexTip"
            );

            middleTipTransform = GetBoneByExactIdName(out middleTipBoneName,
                "Body_RightHandMiddleTip",
                "FullBody_RightHandMiddleTip"
            );

            ringTipTransform = GetBoneByExactIdName(out ringTipBoneName,
                "Body_RightHandRingTip",
                "FullBody_RightHandRingTip"
            );

            littleTipTransform = GetBoneByExactIdName(out littleTipBoneName,
                "Body_RightHandLittleTip",
                "Body_RightHandPinkyTip",
                "FullBody_RightHandLittleTip",
                "FullBody_RightHandPinkyTip"
            );
        }
        else
        {
            palmTransform = GetBoneByExactIdName(out palmBoneName,
                "Body_LeftHandPalm",
                "FullBody_LeftHandPalm"
            );

            indexTipTransform = GetBoneByExactIdName(out indexTipBoneName,
                "Body_LeftHandIndexTip",
                "FullBody_LeftHandIndexTip"
            );

            middleTipTransform = GetBoneByExactIdName(out middleTipBoneName,
                "Body_LeftHandMiddleTip",
                "FullBody_LeftHandMiddleTip"
            );

            ringTipTransform = GetBoneByExactIdName(out ringTipBoneName,
                "Body_LeftHandRingTip",
                "FullBody_LeftHandRingTip"
            );

            littleTipTransform = GetBoneByExactIdName(out littleTipBoneName,
                "Body_LeftHandLittleTip",
                "Body_LeftHandPinkyTip",
                "FullBody_LeftHandLittleTip",
                "FullBody_LeftHandPinkyTip"
            );
        }
    }

    /// <summary>
    /// string.Contains가 아니라 bone.Id.ToString() exact match만 사용.
    /// SDK에서 Little/Pinky처럼 이름이 다른 경우를 대비해 후보 문자열 여러 개를 받음.
    /// </summary>
    private Transform GetBoneByExactIdName(out string boneName, params string[] exactIdNames)
    {
        foreach (var bone in bodySkeleton.Bones)
        {
            if (bone == null || bone.Transform == null)
                continue;

            string currentName = bone.Id.ToString();

            for (int i = 0; i < exactIdNames.Length; i++)
            {
                if (currentName == exactIdNames[i])
                {
                    boneName = currentName;
                    return bone.Transform;
                }
            }
        }

        boneName = "NULL";
        return null;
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

        indexDistance = -1f;
        middleDistance = -1f;
        ringDistance = -1f;
        littleDistance = -1f;

        if (includeIndexInGrab)
            AccumulateFingerScore(indexTipTransform, ref indexDistance, ref scoreSum);

        if (includeMiddleInGrab)
            AccumulateFingerScore(middleTipTransform, ref middleDistance, ref scoreSum);

        if (includeRingInGrab)
            AccumulateFingerScore(ringTipTransform, ref ringDistance, ref scoreSum);

        if (includeLittleInGrab)
            AccumulateFingerScore(littleTipTransform, ref littleDistance, ref scoreSum);

        grabScore = availableFingerCount > 0 ? scoreSum / availableFingerCount : 0f;

        bool shouldEnter =
            !isGrabActive &&
            grabScore >= grabEnterScore &&
            closedFingerCount >= minClosedFingersForGrab;

        bool shouldExit =
            isGrabActive &&
            (grabScore <= grabExitScore || closedFingerCount < minClosedFingersForGrab);

        if (shouldEnter)
            SetGrabState(true);
        else if (shouldExit)
            SetGrabState(false);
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

    private void SetGrabState(bool active)
    {
        if (isGrabActive == active)
            return;

        isGrabActive = active;
        grabDownThisFrame = active;
        grabUpThisFrame = !active;

        if (!active)
        {
            // release 순간 바로 mouse-lift처럼 멈추게 함.
            EndControl();
        }
        else
        {
            // next Update flow에서 BeginControl이 현재 palm을 기준점으로 잡음.
            isControlling = false;
            hasPreviousProjected = false;
        }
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

    private void UpdateFilteredPoint(Vector3 rawPoint)
    {
        if (!hasFilteredPoint)
        {
            filteredPoint = rawPoint;
            hasFilteredPoint = true;
            return;
        }

        float t = 1f - Mathf.Exp(-palmSmoothing * Time.deltaTime);
        filteredPoint = Vector3.Lerp(filteredPoint, rawPoint, t);
    }

    private void BeginControl()
    {
        isControlling = true;
        hasPreviousProjected = false;

        SetControlAxes();

        Vector2 projected = ProjectPointToControlPlane(filteredPoint);
        previousProjectedOnPlane = projected;
        hasPreviousProjected = true;

        targetCursorPos = currentCursorPos;
    }

    private void EndControl()
    {
        isControlling = false;
        hasPreviousProjected = false;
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
            // 원본 Galaxy XR 코드의 SurfacePlane fallback과 같은 방식.
            // 손의 좌우 이동 = 카메라 right를 수평면에 투영.
            // 손의 앞뒤 이동 = 카메라 forward를 수평면에 투영.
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

    private Vector2 ProjectPointToControlPlane(Vector3 pointWorldPos)
    {
        float x = Vector3.Dot(pointWorldPos, controlAxisX);
        float y = Vector3.Dot(pointWorldPos, controlAxisY);

        return new Vector2(x, y);
    }

    private void UpdateCursorLikeMouse(Vector3 rawPoint)
    {
        Vector2 projected = ProjectPointToControlPlane(filteredPoint);

        if (!hasPreviousProjected)
        {
            previousProjectedOnPlane = projected;
            hasPreviousProjected = true;
            return;
        }

        // 핵심: absolute mapping 아님.
        // 현재 palm projected position - 이전 palm projected position.
        // 즉 palm relative delta 기반 mouse movement.
        Vector2 deltaMeters = projected - previousProjectedOnPlane;
        previousProjectedOnPlane = projected;

        deltaMeters = ApplyRadialDeadzone(deltaMeters, radialDeadzoneMeters);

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

        UpdateDebug("Moving like mouse", rawPoint, deltaMeters, deltaPixels);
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

    private void UpdateDebug(
        string state,
        Vector3 rawPoint = default,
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
        sb.AppendLine($"Skeleton Ready: {IsSkeletonReady()}");
        sb.AppendLine($"Is Controlling: {isControlling}");
        sb.AppendLine();

        sb.AppendLine("<b>Grab Activation</b>");
        sb.AppendLine($"Use Grab Activation: {useGrabGestureActivation}");
        sb.AppendLine($"Debug Force Grab: {debugForceGrabActive}");
        sb.AppendLine($"Grab Active: {isGrabActive}");
        sb.AppendLine($"Grab Down This Frame: {grabDownThisFrame}");
        sb.AppendLine($"Grab Up This Frame: {grabUpThisFrame}");
        sb.AppendLine($"Grab Score: {grabScore:F2}");
        sb.AppendLine($"Closed Fingers: {closedFingerCount}/{availableFingerCount}");
        sb.AppendLine($"Enter / Exit: {grabEnterScore:F2} / {grabExitScore:F2}");
        sb.AppendLine();

        sb.AppendLine("<b>Finger Distances to Palm</b>");
        sb.AppendLine($"Index: {DistanceText(indexDistance)} | {indexTipBoneName}");
        sb.AppendLine($"Middle: {DistanceText(middleDistance)} | {middleTipBoneName}");
        sb.AppendLine($"Ring: {DistanceText(ringDistance)} | {ringTipBoneName}");
        sb.AppendLine($"Little: {DistanceText(littleDistance)} | {littleTipBoneName}");
        sb.AppendLine($"Closed Dist: {perFingerClosedDistance:F3}");
        sb.AppendLine($"Open Dist: {fingerOpenDistance:F3}");
        sb.AppendLine();

        sb.AppendLine("<b>Movement</b>");
        sb.AppendLine("Mode: palm projected delta per frame");
        sb.AppendLine($"Raw Point: {rawPoint.x:F3}, {rawPoint.y:F3}, {rawPoint.z:F3}");
        sb.AppendLine($"Filtered Point: {filteredPoint.x:F3}, {filteredPoint.y:F3}, {filteredPoint.z:F3}");
        sb.AppendLine();

        sb.AppendLine($"Axis X: {controlAxisX.x:F2}, {controlAxisX.y:F2}, {controlAxisX.z:F2}");
        sb.AppendLine($"Axis Y: {controlAxisY.x:F2}, {controlAxisY.y:F2}, {controlAxisY.z:F2}");
        sb.AppendLine($"Normal: {controlNormal.x:F2}, {controlNormal.y:F2}, {controlNormal.z:F2}");
        sb.AppendLine();

        sb.AppendLine($"Delta meters: {deltaMeters.x:F5}, {deltaMeters.y:F5}");
        sb.AppendLine($"Delta pixels: {deltaPixels.x:F2}, {deltaPixels.y:F2}");
        sb.AppendLine($"Deadzone: {radialDeadzoneMeters:F5}");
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

    private string DistanceText(float d)
    {
        return d < 0f ? "NULL" : $"{d:F3}m";
    }
}
