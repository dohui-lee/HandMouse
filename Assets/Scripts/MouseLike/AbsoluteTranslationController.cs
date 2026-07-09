using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// True absolute palm touchpad-style cursor controller for Meta OVRSkeleton.
/// 
/// - Fixed origin 기준 palm projected position을 window position으로 직접 매핑.
/// - Grab gesture는 cursor update gate로만 사용.
/// - Grab inactive 상태에서는 실제 cursor는 멈추고, preview cursor가 "grab하면 이동할 위치"를 보여줌.
/// </summary>
public class OVRAbsolutePalmTouchpadCursorController : MonoBehaviour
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

    [Header("Preview Cursor")]
    [Tooltip("Grab이 풀려 있을 때, 현재 palm 위치로 grab하면 cursor가 갈 위치를 보여주는 ghost cursor.")]
    public RectTransform previewCursorRect;

    [Tooltip("previewCursorRect가 비어 있으면 cursorRect를 복제해서 ghost cursor를 자동 생성.")]
    public bool autoCreatePreviewCursor = true;

    [Tooltip("grab inactive일 때 preview cursor 표시.")]
    public bool showPreviewWhenNotGrabbed = true;

    [Tooltip("grab active일 때 preview cursor 숨김.")]
    public bool hidePreviewWhileGrabbed = true;

    [Range(0f, 1f)]
    public float previewAlpha = 0.35f;

    [Tooltip("자동 생성한 preview cursor 크기 배율.")]
    public float previewScale = 1.15f;

    [Header("Which Hand")]
    public BodySide side = BodySide.Right;

    [Header("Activation")]
    [Tooltip("true면 system 자체는 항상 armed. Grab activation을 켜면 grab 중에만 cursor 위치가 업데이트됩니다.")]
    public bool alwaysActive = true;

    [Tooltip("외부에서 SetControlActive로 켜고 끌 수 있는 armed flag.")]
    public bool externalActive = false;

    [Header("Grab Gesture Gate")]
    [Tooltip("켜면 grab-like gesture 중에만 absolute cursor position을 업데이트합니다. 끄면 기존처럼 alwaysActive/externalActive만 보고 업데이트합니다.")]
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

    public bool includeMiddleInGrab = true;
    public bool includeRingInGrab = true;
    public bool includeLittleInGrab = true;

    [Header("Movement Plane")]
    [Tooltip("비워두면 Camera 기준 수평 평면을 사용. palm mouse 코드와 같은 fallback.")]
    public Transform surfacePlaneTransform;

    [Tooltip("바닥/책상 평면이면 false 추천. 수직 보드면 true.")]
    public bool useSurfaceLocalYForCursorUp = false;

    public bool invertX = false;
    public bool invertY = false;

    [Header("Absolute Mapping Range")]
    [Tooltip("Palm이 origin 기준 좌우로 이 범위만큼 움직이면 window width 전체를 커버. 예: 0.25~0.35")]
    public float planeWidthMeters = 0.30f;

    [Tooltip("Palm이 origin 기준 앞뒤/상하로 이 범위만큼 움직이면 window height 전체를 커버. 예: 0.18~0.25")]
    public float planeHeightMeters = 0.20f;

    [Tooltip("grab 시작 시 현재 absolute palm 위치로 cursor를 즉시 snap. true가 touchpad/tablet 느낌에 가까움.")]
    public bool snapToAbsolutePositionOnGrabStart = true;

    [Header("Filtering")]
    [Tooltip("Palm position smoothing. 값이 클수록 반응 빠름.")]
    public float palmSmoothing = 45f;

    [Tooltip("Cursor smoothing. 값이 클수록 반응 빠름. snapToAbsolutePositionOnGrabStart=true여도 이후 움직임에는 적용됨.")]
    public float cursorSmoothing = 120f;

    [Header("Calibration")]
    [Tooltip("첫 palm tracking이 잡히면 자동으로 현재 palm 위치를 surface center(origin)로 잡음.")]
    public bool autoRecenterOnFirstTracking = true;

    [Tooltip("현재 palm 위치를 surface center(origin)로 다시 설정하는 key.")]
    public KeyCode recenterKey = KeyCode.R;

    [Tooltip("Recenter 시 cursor를 중앙으로 강제 이동.")]
    public bool centerCursorOnRecenter = true;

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

    private bool hasFilteredPoint = false;
    private Vector3 filteredPoint;

    private bool isControlling = false;
    private bool hasOrigin = false;

    private Vector2 originProjectedOnPlane;
    private Vector2 currentProjectedOnPlane;
    private Vector2 offsetMeters;
    private Vector2 currentUV;

    private Vector2 currentCursorPos;
    private Vector2 targetCursorPos;
    private bool hasCursor = false;

    private Vector2 previewCursorPos;
    private Vector2 previewUV;
    private bool hasPreviewPosition = false;
    private CanvasGroup previewCanvasGroup;

    private Vector3 controlAxisX;
    private Vector3 controlAxisY;
    private Vector3 controlNormal;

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

    private void Start()
    {
        if (bodySkeleton == null)
            bodySkeleton = GetComponent<OVRSkeleton>();

        if (targetWindow == null || cursorRect == null)
        {
            Debug.LogError("[OVRAbsolutePalmTouchpadCursorController] targetWindow / cursorRect 연결 필요");
            enabled = false;
            return;
        }

        if (MouseManager.Instance.Cursor != null && MouseManager.Instance.TargetWindow != null)
        {
            cursorRect = MouseManager.Instance.Cursor;
            targetWindow = MouseManager.Instance.TargetWindow;
        }

        SetupCursorRect();
        SetupPreviewCursor();

        currentCursorPos = Vector2.zero;

        if (clampCursorInsideWindow)
            currentCursorPos = ClampToWindow(currentCursorPos, targetWindow, cursorRect);

        targetCursorPos = currentCursorPos;
        cursorRect.anchoredPosition = currentCursorPos;
        hasCursor = true;

        if (cursorRect != null)
            cursorRect.gameObject.SetActive(true);

        SetPreviewVisible(false);
    }

    private void Update()
    {
        grabDownThisFrame = false;
        grabUpThisFrame = false;

        if (cursorRect != null && !cursorRect.gameObject.activeSelf)
            cursorRect.gameObject.SetActive(true);

        if (!IsSkeletonReady())
        {
            hasFilteredPoint = false;
            EndControl();
            SetPreviewVisible(false);
            UpdateDebug("Skeleton not ready");
            return;
        }

        ResolveJoints();

        if (palmTransform == null)
        {
            hasFilteredPoint = false;
            EndControl();
            SetPreviewVisible(false);
            UpdateDebug("Palm missing");
            return;
        }

        Vector3 rawPoint = palmTransform.position;
        UpdateFilteredPoint(rawPoint);

        SetControlAxes();
        currentProjectedOnPlane = ProjectPointToControlPlane(filteredPoint);

        if (Input.GetKeyDown(recenterKey))
            Recenter();

        if (!hasOrigin && autoRecenterOnFirstTracking)
            Recenter();

        UpdateGrabGestureState();

        bool baseActive = alwaysActive || externalActive;
        bool gestureAllowsMotion = !useGrabGestureActivation || isGrabActive;
        bool desiredActive = baseActive && gestureAllowsMotion;

        // 실제 cursor를 움직이지 않더라도, fixed origin이 있으면 "잡으면 갈 위치"를 항상 계산해 둔다.
        if (hasOrigin)
            UpdatePreviewPositionFromCurrentPalm();

        UpdatePreviewVisibility(baseActive, desiredActive);

        if (!baseActive)
        {
            EndControl();
            UpdateDebug("Inactive", rawPoint);
            return;
        }

        if (!hasOrigin)
        {
            UpdateDebug("No origin. Press recenter key.", rawPoint);
            return;
        }

        if (!desiredActive)
        {
            // True absolute touchpad에서 grab은 update gate일 뿐.
            // release해도 origin은 유지됨. cursor도 현재 위치에서 멈춤.
            EndControl();
            UpdateDebug(useGrabGestureActivation ? "Waiting for grab / previewing absolute target" : "Inactive", rawPoint);
            return;
        }

        if (!isControlling)
        {
            BeginControl();

            if (snapToAbsolutePositionOnGrabStart)
            {
                // touchpad처럼 현재 palm 위치가 곧 cursor 위치가 되게 즉시 반영
                UpdateAbsoluteCursor(rawPoint, true);
                UpdateDebug(grabDownThisFrame ? "Grab down / snap to preview position" : "Absolute session start", rawPoint);
                return;
            }

            UpdateDebug(grabDownThisFrame ? "Grab down / absolute session start" : "Absolute session start", rawPoint);
            return;
        }

        UpdateAbsoluteCursor(rawPoint, false);
    }

    public void SetControlActive(bool active)
    {
        if (externalActive == active)
            return;

        externalActive = active;

        if (!active)
            EndControl();
    }

    public void SetUseGrabGestureActivation(bool enabled)
    {
        useGrabGestureActivation = enabled;
        EndControl();
    }

    public void Recenter()
    {
        SetControlAxes();
        currentProjectedOnPlane = ProjectPointToControlPlane(filteredPoint);

        // True absolute mapping에서 origin은 fixed surface center.
        // release/grab에 따라 매번 바꾸지 않음.
        originProjectedOnPlane = currentProjectedOnPlane;
        hasOrigin = true;

        if (centerCursorOnRecenter)
        {
            currentCursorPos = Vector2.zero;
            targetCursorPos = Vector2.zero;

            if (clampCursorInsideWindow)
                currentCursorPos = ClampToWindow(currentCursorPos, targetWindow, cursorRect);

            targetCursorPos = currentCursorPos;
            cursorRect.anchoredPosition = currentCursorPos;
            hasCursor = true;
        }

        UpdatePreviewPositionFromCurrentPalm();

        Debug.Log("[OVRAbsolutePalmTouchpadCursorController] Recentered. Current palm position is fixed surface origin.");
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
            EndControl();
        }
        else
        {
            // True absolute mode:
            // origin은 바꾸지 않고, 다음 Update에서 현재 palm 위치에 대응되는 cursor 위치로 이동.
            isControlling = false;
        }
    }

    private void BeginControl()
    {
        isControlling = true;

        SetControlAxes();
        currentProjectedOnPlane = ProjectPointToControlPlane(filteredPoint);

        if (!hasOrigin)
        {
            Recenter();
        }

        if (!hasCursor)
        {
            currentCursorPos = Vector2.zero;
            targetCursorPos = Vector2.zero;
            hasCursor = true;
        }
    }

    private void EndControl()
    {
        isControlling = false;

        // 중요:
        // True absolute touchpad에서는 release해도 origin을 지우면 안 됨.
        // origin은 surface calibration이고, grab은 update gate일 뿐.
        // hasOrigin = false;  // 금지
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

    private void SetupPreviewCursor()
    {
        if (previewCursorRect == null && autoCreatePreviewCursor && cursorRect != null)
        {
            GameObject previewObj = Instantiate(cursorRect.gameObject, targetWindow);
            previewObj.name = cursorRect.gameObject.name + "_AbsolutePreview";

            previewCursorRect = previewObj.GetComponent<RectTransform>();

            if (previewCursorRect != null)
            {
                previewCursorRect.SetParent(targetWindow, false);
                previewCursorRect.anchorMin = new Vector2(0.5f, 0.5f);
                previewCursorRect.anchorMax = new Vector2(0.5f, 0.5f);
                previewCursorRect.pivot = new Vector2(0.5f, 0.5f);
                previewCursorRect.localScale = cursorRect.localScale * previewScale;

                // 실제 cursor보다 뒤쪽에 놓고 싶으면 첫 sibling으로.
                previewCursorRect.SetAsFirstSibling();
            }
        }

        if (previewCursorRect != null)
        {
            if (autoParentCursorToWindow && previewCursorRect.parent != targetWindow)
                previewCursorRect.SetParent(targetWindow, false);

            previewCursorRect.anchorMin = new Vector2(0.5f, 0.5f);
            previewCursorRect.anchorMax = new Vector2(0.5f, 0.5f);
            previewCursorRect.pivot = new Vector2(0.5f, 0.5f);

            previewCanvasGroup = previewCursorRect.GetComponent<CanvasGroup>();
            if (previewCanvasGroup == null)
                previewCanvasGroup = previewCursorRect.gameObject.AddComponent<CanvasGroup>();

            previewCanvasGroup.alpha = previewAlpha;
            previewCanvasGroup.blocksRaycasts = false;
            previewCanvasGroup.interactable = false;
        }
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

    private Vector2 ProjectPointToControlPlane(Vector3 pointWorldPos)
    {
        float x = Vector3.Dot(pointWorldPos, controlAxisX);
        float y = Vector3.Dot(pointWorldPos, controlAxisY);

        return new Vector2(x, y);
    }

    private Vector2 ComputeAbsoluteTargetPosition(out Vector2 uv)
    {
        currentProjectedOnPlane = ProjectPointToControlPlane(filteredPoint);

        offsetMeters = currentProjectedOnPlane - originProjectedOnPlane;

        float u = 0.5f + offsetMeters.x / Mathf.Max(0.0001f, planeWidthMeters);
        float v = 0.5f + offsetMeters.y / Mathf.Max(0.0001f, planeHeightMeters);

        if (clampCursorInsideWindow)
        {
            u = Mathf.Clamp01(u);
            v = Mathf.Clamp01(v);
        }

        uv = new Vector2(u, v);
        return UVToWindowAnchoredPosition(uv);
    }

    private void UpdatePreviewPositionFromCurrentPalm()
    {
        if (previewCursorRect == null || !hasOrigin)
            return;

        previewCursorPos = ComputeAbsoluteTargetPosition(out previewUV);
        hasPreviewPosition = true;

        if (clampCursorInsideWindow)
            previewCursorPos = ClampToWindow(previewCursorPos, targetWindow, previewCursorRect);

        previewCursorRect.anchoredPosition = previewCursorPos;
        previewCursorRect.ForceUpdateRectTransforms();
    }

    private void UpdatePreviewVisibility(bool baseActive, bool desiredActive)
    {
        bool shouldShow =
            previewCursorRect != null &&
            showPreviewWhenNotGrabbed &&
            hasOrigin &&
            hasPreviewPosition &&
            baseActive;

        if (hidePreviewWhileGrabbed && desiredActive)
            shouldShow = false;

        SetPreviewVisible(shouldShow);
    }

    private void SetPreviewVisible(bool visible)
    {
        if (previewCursorRect == null)
            return;

        if (previewCursorRect.gameObject.activeSelf != visible)
            previewCursorRect.gameObject.SetActive(visible);

        if (previewCanvasGroup != null)
            previewCanvasGroup.alpha = previewAlpha;
    }

    private void UpdateAbsoluteCursor(Vector3 rawPoint, bool forceSnap)
    {
        SetControlAxes();

        if (!hasOrigin)
            Recenter();

        targetCursorPos = ComputeAbsoluteTargetPosition(out currentUV);

        if (!hasCursor || forceSnap || cursorSmoothing <= 0f)
        {
            currentCursorPos = targetCursorPos;
            hasCursor = true;
        }
        else
        {
            float t = 1f - Mathf.Exp(-cursorSmoothing * Time.deltaTime);
            currentCursorPos = Vector2.Lerp(currentCursorPos, targetCursorPos, t);
        }

        if (clampCursorInsideWindow)
            currentCursorPos = ClampToWindow(currentCursorPos, targetWindow, cursorRect);

        cursorRect.anchoredPosition = currentCursorPos;
        cursorRect.ForceUpdateRectTransforms();

        UpdateDebug(forceSnap ? "Absolute snap to preview position" : "Absolute palm touchpad cursor", rawPoint);
    }

    private Vector2 UVToWindowAnchoredPosition(Vector2 uv)
    {
        Rect rect = targetWindow.rect;

        float x = Mathf.Lerp(rect.xMin, rect.xMax, uv.x);
        float y = Mathf.Lerp(rect.yMin, rect.yMax, uv.y);

        return new Vector2(x, y);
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

    private void UpdateDebug(string state, Vector3 rawPoint = default)
    {
        if (!showDebug || debugText == null)
            return;

        sb.Clear();

        sb.AppendLine("<b>OVR Absolute Palm Touchpad Cursor</b>");
        sb.AppendLine($"State: {state}");
        sb.AppendLine($"Side: {side}");
        sb.AppendLine($"Palm Bone: {palmBoneName}");
        sb.AppendLine($"Skeleton Ready: {IsSkeletonReady()}");
        sb.AppendLine($"Is Controlling: {isControlling}");
        sb.AppendLine($"Has Fixed Origin: {hasOrigin}");
        sb.AppendLine();

        sb.AppendLine("<b>Grab Gate</b>");
        sb.AppendLine($"Use Grab Activation: {useGrabGestureActivation}");
        sb.AppendLine($"Debug Force Grab: {debugForceGrabActive}");
        sb.AppendLine($"Grab Active: {isGrabActive}");
        sb.AppendLine($"Grab Down This Frame: {grabDownThisFrame}");
        sb.AppendLine($"Grab Up This Frame: {grabUpThisFrame}");
        sb.AppendLine($"Grab Score: {grabScore:F2}");
        sb.AppendLine($"Closed Fingers: {closedFingerCount}/{availableFingerCount}");
        sb.AppendLine($"Enter / Exit: {grabEnterScore:F2} / {grabExitScore:F2}");
        sb.AppendLine();

        sb.AppendLine("<b>Preview</b>");
        sb.AppendLine($"Show Preview: {showPreviewWhenNotGrabbed}");
        sb.AppendLine($"Preview Exists: {previewCursorRect != null}");
        sb.AppendLine($"Preview Pos: {previewCursorPos.x:F1}, {previewCursorPos.y:F1}");
        sb.AppendLine($"Preview UV: {previewUV.x:F3}, {previewUV.y:F3}");
        sb.AppendLine();

        sb.AppendLine("<b>Finger Distances to Palm</b>");
        sb.AppendLine($"Index: {DistanceText(indexDistance)} | {indexTipBoneName}");
        sb.AppendLine($"Middle: {DistanceText(middleDistance)} | {middleTipBoneName}");
        sb.AppendLine($"Ring: {DistanceText(ringDistance)} | {ringTipBoneName}");
        sb.AppendLine($"Little: {DistanceText(littleDistance)} | {littleTipBoneName}");
        sb.AppendLine($"Closed Dist: {perFingerClosedDistance:F3}");
        sb.AppendLine($"Open Dist: {fingerOpenDistance:F3}");
        sb.AppendLine();

        sb.AppendLine("<b>Movement Plane</b>");
        sb.AppendLine($"Surface Plane: {(surfacePlaneTransform != null ? surfacePlaneTransform.name : "NULL / Camera horizontal fallback")}");
        sb.AppendLine($"Use Local Y For Cursor Up: {useSurfaceLocalYForCursorUp}");
        sb.AppendLine($"Axis X: {controlAxisX.x:F2}, {controlAxisX.y:F2}, {controlAxisX.z:F2}");
        sb.AppendLine($"Axis Y: {controlAxisY.x:F2}, {controlAxisY.y:F2}, {controlAxisY.z:F2}");
        sb.AppendLine($"Normal: {controlNormal.x:F2}, {controlNormal.y:F2}, {controlNormal.z:F2}");
        sb.AppendLine();

        sb.AppendLine("<b>Absolute Mapping</b>");
        sb.AppendLine("Mode: cursor = Map(projectedPalm - fixedOrigin)");
        sb.AppendLine($"Plane Width: {planeWidthMeters:F3} m");
        sb.AppendLine($"Plane Height: {planeHeightMeters:F3} m");
        sb.AppendLine($"Snap On Grab Start: {snapToAbsolutePositionOnGrabStart}");
        sb.AppendLine($"Raw Palm: {rawPoint.x:F3}, {rawPoint.y:F3}, {rawPoint.z:F3}");
        sb.AppendLine($"Filtered Palm: {filteredPoint.x:F3}, {filteredPoint.y:F3}, {filteredPoint.z:F3}");
        sb.AppendLine($"Current Projected: {currentProjectedOnPlane.x:F4}, {currentProjectedOnPlane.y:F4}");
        sb.AppendLine($"Origin Projected: {originProjectedOnPlane.x:F4}, {originProjectedOnPlane.y:F4}");
        sb.AppendLine($"Offset meters: {offsetMeters.x:F4}, {offsetMeters.y:F4}");
        sb.AppendLine($"UV: {currentUV.x:F3}, {currentUV.y:F3}");
        sb.AppendLine();

        sb.AppendLine("<b>Cursor</b>");
        sb.AppendLine($"Cursor Pos: {currentCursorPos.x:F1}, {currentCursorPos.y:F1}");
        sb.AppendLine($"Target Cursor Pos: {targetCursorPos.x:F1}, {targetCursorPos.y:F1}");
        sb.AppendLine($"Clamp: {clampCursorInsideWindow}");
        sb.AppendLine($"Recenter Key: {recenterKey}");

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
