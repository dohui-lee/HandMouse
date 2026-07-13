using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class OVRRestfulRaycastMicrogestureClickV4 : MonoBehaviour
{
    public enum RayMode
    {
        UpperArmPalm = 0,
        OffsetUpperArmPalm = 1,
        WristPalm = 2,
        JointAmplified = 3
    }

    public enum BodySide
    {
        Left,
        Right
    }

    [Header("Required")]
    public OVRSkeleton bodySkeleton;

    [Header("OVR Pinch Click")]
    public bool activateWithOVRPinch = true;

    [Tooltip("RightHandAnchor / LeftHandAnchor 등에 붙은 OVRHand")]
    public OVRHand ovrHand;

    public bool requirePinchTracked = true;
    public bool requirePinchDataValid = true;
    public bool requirePinchHighConfidence = false;

    public OVRHand.HandFinger pinchFinger = OVRHand.HandFinger.Index;

    [Tooltip("true면 GetFingerPinchStrength threshold로 pinch 판정, false면 GetFingerIsPinching 사용")]
    public bool usePinchStrengthThreshold = false;

    [Range(0f, 1f)]
    public float pinchEnterThreshold = 0.70f;

    [Range(0f, 1f)]
    public float pinchExitThreshold = 0.45f;

    [Tooltip("pinch false가 이 시간 이상 유지되어야 다음 입력 가능")]
    public float stablePinchReleaseDelay = 0.15f;

    [Tooltip("pinch click 연속 실행 방지")]
    public float pinchActivationCooldown = 0.25f;

    [Header("Microgesture Event Source")]
    [Tooltip("OVRBuiltInMicrogestureEvent 컴포넌트. 비워두면 자동으로 찾습니다.")]
    public OVRBuiltInMicrogestureEvent microgestureEvent;

    [Tooltip("켜면 microgestureEvent.MicrogestureDetected에 자동으로 listener를 등록합니다.")]
    public bool autoSubscribeMicrogestureEvent = false;

    [Tooltip("microgestureEvent가 비어 있으면 scene에서 자동으로 찾습니다.")]
    public bool autoFindMicrogestureEvent = true;

    [Tooltip("특정 gesture 이름만 click으로 인정하고 싶으면 예: Tap. 비워두면 모든 valid gesture를 click으로 처리합니다.")]
    public string requiredGestureNameContains = "";

    [Header("Mode")]
    public RayMode currentMode = RayMode.UpperArmPalm;
    public BodySide side = BodySide.Right;

    [Header("Reference")]
    [Tooltip("CenterEyeAnchor 또는 Main Camera")]
    public Transform hmdOrCamera;

    [Tooltip("JAR 기준 forward. 비워두면 hmdOrCamera.forward 사용")]
    public Transform forwardReference;

    [Header("Ray Visual")]
    public float rayLength = 6.0f;
    public float rayStartOffset = 0.03f;

    public float finalRayWidth = 0.0025f;
    public float helperLineWidth = 0.0012f;

    public bool showHelperLines = true;

    [Tooltip("UI에 닿으면 ray를 UI hit 지점까지만 그림")]
    public bool stopRayAtUIHit = true;

    [Header("JAR Gains")]
    public float armGain = 0.8f;
    public float wristGain = 0.2f;

    [Header("Offset UpperArm-Palm")]
    public bool autoCalibrateOffsetOnStart = false;

    [Header("Smoothing")]
    [Range(0f, 0.95f)]
    public float originSmoothing = 0.1f;

    [Range(0f, 0.95f)]
    public float directionSmoothing = 0.1f;

    [Header("Role Marker Visual")]
    public bool showRoleMarkers = true;
    public float markerScale = 0.025f;

    [Header("UI Raycast")]
    [Tooltip("World Space Canvas의 GraphicRaycaster들. 비워두면 자동으로 찾습니다.")]
    public List<GraphicRaycaster> graphicRaycasters = new List<GraphicRaycaster>();

    [Tooltip("UI Raycast에 사용할 카메라. 비워두면 Camera.main 또는 hmdOrCamera의 Camera를 사용합니다.")]
    public Camera eventCamera;

    [Tooltip("Ray가 UI에 닿은 지점을 표시할 마커. 없어도 됩니다.")]
    public Transform uiHitMarker;

    public bool autoFindGraphicRaycasters = true;

    [Tooltip("Canvas worldCamera를 eventCamera로 매 프레임 강제 지정합니다.")]
    public bool forceCanvasWorldCamera = true;

    [Header("Click")]
    [Tooltip("Ray click 연속 입력 방지")]
    public float clickCooldown = 0.15f;

    [Tooltip("Study1 Toggle target이면 true. active toggle을 true에서 false로 바꿔야 다음 target으로 넘어감.")]
    public bool toggleInsteadOfSetOn = true;

    [Header("Hover Behavior")]
    [Tooltip("켜면 hit된 UI에 pointerEnter / pointerExit event를 보냅니다. 디버깅 중 헷갈리면 false.")]
    public bool sendUIHoverEvents = false;

    [Header("Debug")]
    public bool logStatus = true;
    public float logInterval = 1.0f;
    public TMP_Text debugText;

    private Transform armUpper;
    private Transform armLower;
    private Transform wristTwist;
    private Transform palm;

    private string armUpperName = "NULL";
    private string armLowerName = "NULL";
    private string wristTwistName = "NULL";
    private string palmName = "NULL";

    private LineRenderer finalRayLine;
    private LineRenderer upperArmPalmLine;
    private LineRenderer armLowerWristLine;
    private LineRenderer wristPalmLine;
    private LineRenderer referenceForwardLine;

    private readonly Dictionary<string, GameObject> roleMarkers = new Dictionary<string, GameObject>();

    private Quaternion upperArmPalmOffset = Quaternion.identity;
    private bool offsetCalibrated = false;

    private bool hasSmoothedValue = false;
    private Vector3 smoothedOrigin;
    private Vector3 smoothedDirection;

    private float nextLogTime = 0f;

    private readonly Color finalRayColor = new Color(1f, 0.45f, 0f, 1f);
    private readonly Color armUpperColor = new Color(1f, 0.5f, 0f, 1f);
    private readonly Color armLowerColor = Color.cyan;
    private readonly Color wristColor = Color.green;
    private readonly Color palmColor = Color.magenta;

    private Vector3 currentRayStart;
    private Vector3 currentRayEnd;
    private Vector3 currentRayOrigin;
    private Vector3 currentRayDirection;
    private bool hasCurrentRay = false;

    private bool hitCanvasPlane = false;
    private bool insideCanvasRect = false;
    private bool hitUIGraphic = false;

    private string hitCanvasName = "None";
    private string rawHitUIName = "None";
    private string resolvedHitUIName = "None";
    private string hitToggleName = "None";
    private string hitButtonName = "None";
    private string hitScrollRectName = "None";
    private string lastClickResult = "None";
    private string lastGestureName = "None";
    private string status = "Init";

    private Vector3 canvasWorldHitPoint;
    private Vector2 screenPoint;
    private float canvasDistance;

    private GameObject currentRawHitUIObject;
    private GameObject currentResolvedHitUIObject;
    private Toggle currentResolvedToggle;
    private Button currentResolvedButton;
    private ScrollRect currentResolvedScrollRect;

    private GameObject hoveredUIObject;

    private PointerEventData currentPointerData;
    private bool hasCurrentPointerData;

    private float lastClickTime = -999f;
    private int clickCount = 0;

    private bool clickRequested = false;
    private string requestedGestureName = "";

    private bool microgestureListenerBound = false;

    private bool pinchDetectionReady = false;
    private bool currentPinching = false;
    private bool previousPinching = false;
    private bool pinchLocked = false;
    private bool waitingForStablePinchRelease = false;

    private float currentPinchStrength = 0f;
    private float noPinchStartTime = -999f;
    private float lastPinchActivationTime = -999f;

    private readonly List<RaycastResult> uiRaycastResults = new List<RaycastResult>();

    private void Awake()
    {
        if (bodySkeleton == null)
            bodySkeleton = GetComponent<OVRSkeleton>();

        if (hmdOrCamera == null && Camera.main != null)
            hmdOrCamera = Camera.main.transform;

        if (microgestureEvent == null && autoFindMicrogestureEvent)
            microgestureEvent = FindObjectOfType<OVRBuiltInMicrogestureEvent>();

        ResolveEventCamera();
        CreateLines();
        EnsureEventSystem();

        if (autoFindGraphicRaycasters && graphicRaycasters.Count == 0)
            graphicRaycasters.AddRange(FindObjectsOfType<GraphicRaycaster>());

        if (debugText != null)
        {
            debugText.enableWordWrapping = false;
            debugText.overflowMode = TextOverflowModes.Overflow;
        }
    }

    private void OnEnable()
    {
        TryBindMicrogestureEvent();
    }

    private void OnDisable()
    {
        UnbindMicrogestureEvent();

        SendPointerExitToCurrentHover();
        ClearUIState();
        clickRequested = false;
        ForceRearmPinch();
    }

    private void Start()
    {
        TryBindMicrogestureEvent();
    }

    private void LateUpdate()
    {
        ResetUIFrameState();

        if (!IsSkeletonReady())
        {
            status = "Skeleton not ready.";
            HideAllLines();
            HideRoleMarkers();
            hasCurrentRay = false;
            ConsumeClickRequestIfAny();
            UpdateDebugText();
            return;
        }

        ResolveExactRoleBones();
        UpdateRoleMarkers();

        if (autoCalibrateOffsetOnStart && !offsetCalibrated)
            CalibrateOffsetUpperArmPalmToForward();

        if (!HasRequiredJointsForCurrentMode())
        {
            status =
                $"Missing joints for {currentMode}. " +
                $"armUpper={armUpperName}, armLower={armLowerName}, " +
                $"wristTwist={wristTwistName}, palm={palmName}";

            LogEverySecond(status);
            HideAllLines();
            SendPointerExitToCurrentHover();
            hasCurrentRay = false;
            ConsumeClickRequestIfAny();
            UpdateDebugText();
            return;
        }

        if (!TryComputeRay(out Vector3 origin, out Vector3 direction))
        {
            status =
                $"Failed to compute ray for {currentMode}. " +
                $"UPDist={DistanceText(armUpper, palm)}, " +
                $"EWDist={DistanceText(armLower, wristTwist)}, " +
                $"WPDist={DistanceText(wristTwist, palm)}";

            LogEverySecond(status);
            HideAllLines();
            SendPointerExitToCurrentHover();
            hasCurrentRay = false;
            ConsumeClickRequestIfAny();
            UpdateDebugText();
            return;
        }

        ApplySmoothing(ref origin, ref direction);

        currentRayOrigin = origin;
        currentRayDirection = direction.normalized;
        currentRayStart = origin + currentRayDirection * rayStartOffset;
        currentRayEnd = currentRayStart + currentRayDirection * rayLength;
        hasCurrentRay = true;

        TryUIRaycast(new Ray(currentRayStart, currentRayDirection));

        UpdateUIHover();

        Vector3 visualEnd = currentRayEnd;

        if (stopRayAtUIHit && hitUIGraphic)
            visualEnd = canvasWorldHitPoint;

        DrawMainAndHelperLines(currentRayStart, visualEnd);

        UpdateOVRPinchClick();

        if (clickRequested)
        {
            ClickCurrentHitUI(requestedGestureName);
            clickRequested = false;
        }

        if (logStatus && Time.time >= nextLogTime)
        {
            Debug.Log(
                "[OVRRestfulRaycastMicrogestureClickV4] status\n" +
                $"side       = {side}\n" +
                $"mode       = {currentMode}\n" +
                $"eventSrc   = {(microgestureEvent != null ? microgestureEvent.name : "NULL")}\n" +
                $"bound      = {microgestureListenerBound}\n" +
                $"palm       = {palmName} | pos={PosText(palm)}\n" +
                $"canvasHit  = {hitCanvasPlane}, inside={insideCanvasRect}, ui={hitUIGraphic}\n" +
                $"rawUI      = {rawHitUIName}\n" +
                $"resolvedUI = {resolvedHitUIName}\n" +
                $"toggle     = {hitToggleName}\n" +
                $"button     = {hitButtonName}\n" +
                $"pinch      = {currentPinching}, locked={pinchLocked}, ready={pinchDetectionReady}, strength={currentPinchStrength:F2}\n" +
                $"lastClick  = {lastClickResult}"
            );

            nextLogTime = Time.time + logInterval;
        }

        UpdateDebugText();
    }

    private void UpdateOVRPinchClick()
    {
        if (!activateWithOVRPinch)
            return;

        if (ovrHand == null)
        {
            status += "\nOVRHand is NULL for pinch click.";
            previousPinching = currentPinching;
            return;
        }

        bool tracked = ovrHand.IsTracked;
        bool dataValid = ovrHand.IsDataValid;
        bool highConfidence = ovrHand.IsDataHighConfidence;

        pinchDetectionReady =
            (!requirePinchTracked || tracked) &&
            (!requirePinchDataValid || dataValid) &&
            (!requirePinchHighConfidence || highConfidence);

        currentPinchStrength = ovrHand.GetFingerPinchStrength(pinchFinger);
        currentPinching = ReadOVRPinchState();

        if (!pinchDetectionReady)
        {
            HandleOVRPinchInactive("Pinch detection not ready");
            previousPinching = currentPinching;
            return;
        }

        if (currentPinching)
            HandleOVRPinchActive();
        else
            HandleOVRPinchInactive("No pinch");

        previousPinching = currentPinching;
    }

    private bool ReadOVRPinchState()
    {
        if (ovrHand == null)
            return false;

        if (!usePinchStrengthThreshold)
            return ovrHand.GetFingerIsPinching(pinchFinger);

        if (previousPinching || pinchLocked)
            return currentPinchStrength >= pinchExitThreshold;

        return currentPinchStrength >= pinchEnterThreshold;
    }

    private void HandleOVRPinchActive()
    {
        noPinchStartTime = -999f;
        waitingForStablePinchRelease = false;

        if (pinchLocked)
        {
            status += $"\nPinch locked. Holding {pinchFinger}, strength={currentPinchStrength:F2}";
            return;
        }

        if (Time.time - lastPinchActivationTime < pinchActivationCooldown)
        {
            status += $"\nPinch blocked by cooldown. strength={currentPinchStrength:F2}";
            return;
        }

        bool pinchStartedThisFrame = currentPinching && !previousPinching;

        if (!pinchStartedThisFrame)
            return;

        pinchLocked = true;
        lastPinchActivationTime = Time.time;

        ClickCurrentHitUI($"{pinchFinger} Pinch");
    }

    private void HandleOVRPinchInactive(string reason)
    {
        if (!pinchLocked)
        {
            status += "\nPinch idle. " + reason;
            return;
        }

        if (noPinchStartTime < 0f)
        {
            noPinchStartTime = Time.time;
            waitingForStablePinchRelease = true;
        }

        float elapsed = Time.time - noPinchStartTime;

        if (elapsed < stablePinchReleaseDelay)
        {
            status += $"\nWaiting stable pinch release: {elapsed:F2}/{stablePinchReleaseDelay:F2}";
            return;
        }

        pinchLocked = false;
        waitingForStablePinchRelease = false;
        noPinchStartTime = -999f;

        status += "\nPinch released / rearmed.";
    }

    public void ForceRearmPinch()
    {
        pinchLocked = false;
        waitingForStablePinchRelease = false;
        noPinchStartTime = -999f;
        currentPinching = false;
        previousPinching = false;
    }

    private void TryBindMicrogestureEvent()
    {
        if (!autoSubscribeMicrogestureEvent)
            return;

        if (microgestureListenerBound)
            return;

        if (microgestureEvent == null && autoFindMicrogestureEvent)
            microgestureEvent = FindObjectOfType<OVRBuiltInMicrogestureEvent>();

        if (microgestureEvent == null)
            return;

        microgestureEvent.MicrogestureDetected.AddListener(OnMicrogestureDetectedString);
        microgestureListenerBound = true;

        Debug.Log("[OVRRestfulRaycastMicrogestureClickV4] Bound to MicrogestureDetected on: " + microgestureEvent.name);
    }

    private void UnbindMicrogestureEvent()
    {
        if (!microgestureListenerBound)
            return;

        if (microgestureEvent != null)
            microgestureEvent.MicrogestureDetected.RemoveListener(OnMicrogestureDetectedString);

        microgestureListenerBound = false;
    }

    public void OnMicrogestureDetectedString(string gestureName)
    {
        if (string.IsNullOrEmpty(gestureName))
            return;

        if (gestureName == "NoGesture" || gestureName == "Invalid")
            return;

        if (!string.IsNullOrEmpty(requiredGestureNameContains) &&
            !gestureName.Contains(requiredGestureNameContains))
        {
            Debug.Log("[OVRRestfulRaycastMicrogestureClickV4] Gesture ignored by filter: " + gestureName);
            return;
        }

        RegisterMicrogestureClick(gestureName);
    }

    private void RegisterMicrogestureClick(string gestureName)
    {
        requestedGestureName = gestureName;
        lastGestureName = gestureName;
        clickRequested = true;

        Debug.Log("[OVRRestfulRaycastMicrogestureClickV4] Click requested by gesture: " + gestureName);
    }

    private void ConsumeClickRequestIfAny()
    {
        if (!clickRequested)
            return;

        lastClickResult = "Click request consumed, but ray/skeleton was not ready.";
        status = lastClickResult;
        clickRequested = false;

        Debug.Log("[OVRRestfulRaycastMicrogestureClickV4] " + lastClickResult);
    }

    private void ResetUIFrameState()
    {
        hitCanvasPlane = false;
        insideCanvasRect = false;
        hitUIGraphic = false;

        hitCanvasName = "None";
        rawHitUIName = "None";
        resolvedHitUIName = "None";
        hitToggleName = "None";
        hitButtonName = "None";
        hitScrollRectName = "None";
        status = "No hit.";

        canvasWorldHitPoint = Vector3.zero;
        screenPoint = Vector2.zero;
        canvasDistance = 0f;

        currentRawHitUIObject = null;
        currentResolvedHitUIObject = null;
        currentResolvedToggle = null;
        currentResolvedButton = null;
        currentResolvedScrollRect = null;

        currentPointerData = null;
        hasCurrentPointerData = false;

        uiRaycastResults.Clear();

        if (uiHitMarker != null)
            uiHitMarker.gameObject.SetActive(false);
    }

    private void ClearUIState()
    {
        ResetUIFrameState();
        hoveredUIObject = null;
    }

    private void TryUIRaycast(Ray ray)
    {
        if (EventSystem.current == null)
        {
            status = "No EventSystem in scene.";
            return;
        }

        ResolveEventCamera();

        if (eventCamera == null)
        {
            status = "Event camera is NULL.";
            return;
        }

        if (autoFindGraphicRaycasters && graphicRaycasters.Count == 0)
            graphicRaycasters.AddRange(FindObjectsOfType<GraphicRaycaster>());

        if (graphicRaycasters == null || graphicRaycasters.Count == 0)
        {
            status = "No GraphicRaycaster assigned/found.";
            return;
        }

        foreach (GraphicRaycaster raycaster in graphicRaycasters)
        {
            if (raycaster == null || !raycaster.isActiveAndEnabled)
                continue;

            Canvas canvas = raycaster.GetComponent<Canvas>();

            if (canvas == null)
                continue;

            if (forceCanvasWorldCamera)
                canvas.worldCamera = eventCamera;

            RectTransform canvasRect = canvas.transform as RectTransform;

            if (canvasRect == null)
                continue;

            Plane canvasPlane = new Plane(canvas.transform.forward, canvas.transform.position);

            if (!canvasPlane.Raycast(ray, out float enter))
                continue;

            if (enter < 0f || enter > rayLength)
                continue;

            hitCanvasPlane = true;
            hitCanvasName = canvas.name;
            canvasDistance = enter;
            canvasWorldHitPoint = ray.GetPoint(enter);

            if (uiHitMarker != null)
            {
                uiHitMarker.gameObject.SetActive(true);
                uiHitMarker.position = canvasWorldHitPoint;
                uiHitMarker.rotation = Quaternion.LookRotation(canvas.transform.forward);
            }

            screenPoint = RectTransformUtility.WorldToScreenPoint(eventCamera, canvasWorldHitPoint);

            insideCanvasRect = RectTransformUtility.RectangleContainsScreenPoint(
                canvasRect,
                screenPoint,
                eventCamera
            );

            if (!insideCanvasRect)
            {
                status = $"Ray hit canvas plane [{canvas.name}], but outside canvas rect.";
                continue;
            }

            PointerEventData pointerData = new PointerEventData(EventSystem.current)
            {
                position = screenPoint,
                pressPosition = screenPoint,
                button = PointerEventData.InputButton.Left
            };

            uiRaycastResults.Clear();
            raycaster.Raycast(pointerData, uiRaycastResults);

            if (uiRaycastResults.Count == 0)
            {
                status = $"Ray hit canvas [{canvas.name}], inside rect, but no UI Graphic hit.";
                continue;
            }

            hitUIGraphic = true;

            RaycastResult firstResult = uiRaycastResults[0];

            pointerData.pointerCurrentRaycast = firstResult;
            pointerData.pointerPressRaycast = firstResult;

            currentPointerData = pointerData;
            hasCurrentPointerData = true;

            ResolveUIHit(uiRaycastResults);

            return;
        }

        if (!hitCanvasPlane)
            status = "Ray did not hit any World Space Canvas plane.";
    }

    private void ResolveUIHit(List<RaycastResult> results)
    {
        GameObject rawHitObject = null;
        GameObject resolvedHitObject = null;

        Toggle resolvedToggle = null;
        Button resolvedButton = null;
        ScrollRect resolvedScrollRect = null;
        GameObject scrollRectObject = null;

        for (int i = 0; i < results.Count; i++)
        {
            GameObject candidate = results[i].gameObject;

            if (candidate == null)
                continue;

            if (rawHitObject == null)
                rawHitObject = candidate;

            Toggle toggle = candidate.GetComponentInParent<Toggle>();

            if (toggle != null && toggle.IsActive() && toggle.IsInteractable())
            {
                resolvedHitObject = toggle.gameObject;
                resolvedToggle = toggle;
                break;
            }

            Button button = candidate.GetComponentInParent<Button>();

            if (button != null && button.IsActive() && button.IsInteractable())
            {
                resolvedHitObject = button.gameObject;
                resolvedButton = button;
                break;
            }

            if (resolvedScrollRect == null)
            {
                ScrollRect scrollRect = candidate.GetComponentInParent<ScrollRect>();

                if (scrollRect != null && scrollRect.IsActive())
                {
                    resolvedScrollRect = scrollRect;
                    scrollRectObject = scrollRect.gameObject;
                }
            }
        }

        if (resolvedHitObject == null && resolvedScrollRect != null)
            resolvedHitObject = scrollRectObject;

        if (resolvedHitObject == null)
            resolvedHitObject = rawHitObject;

        currentRawHitUIObject = rawHitObject;
        currentResolvedHitUIObject = resolvedHitObject;
        currentResolvedToggle = resolvedToggle;
        currentResolvedButton = resolvedButton;
        currentResolvedScrollRect = resolvedScrollRect;

        rawHitUIName = rawHitObject != null ? rawHitObject.name : "NULL";
        resolvedHitUIName = resolvedHitObject != null ? resolvedHitObject.name : "NULL";

        hitToggleName = resolvedToggle != null ? resolvedToggle.name : "None";
        hitButtonName = resolvedButton != null ? resolvedButton.name : "None";
        hitScrollRectName = resolvedScrollRect != null ? resolvedScrollRect.name : "None";

        if (resolvedToggle != null)
        {
            status =
                $"UI HIT resolved to Toggle: {resolvedToggle.name}, " +
                $"raw={rawHitUIName}, isOn={resolvedToggle.isOn}";
        }
        else if (resolvedButton != null)
        {
            status =
                $"UI HIT resolved to Button: {resolvedButton.name}, " +
                $"raw={rawHitUIName}";
        }
        else if (resolvedScrollRect != null)
        {
            status =
                $"UI HIT resolved to ScrollRect: {resolvedScrollRect.name}, " +
                $"raw={rawHitUIName}";
        }
        else
        {
            status = $"UI HIT raw={rawHitUIName}, but no Toggle/Button/ScrollRect parent.";
        }
    }

    private void UpdateUIHover()
    {
        if (!sendUIHoverEvents)
            return;

        if (EventSystem.current == null)
            return;

        GameObject newHoverObject = currentResolvedHitUIObject;

        if (newHoverObject == hoveredUIObject)
            return;

        SendPointerExitToCurrentHover();

        hoveredUIObject = newHoverObject;

        if (hoveredUIObject != null)
        {
            PointerEventData enterData = GetSafePointerData();

            if (enterData == null)
                return;

            ExecuteEvents.ExecuteHierarchy(
                hoveredUIObject,
                enterData,
                ExecuteEvents.pointerEnterHandler
            );

            status += $"\nHover enter: {hoveredUIObject.name}";
        }
    }

    private void SendPointerExitToCurrentHover()
    {
        if (hoveredUIObject == null)
            return;

        if (EventSystem.current == null)
            return;

        PointerEventData exitData = GetSafePointerData();

        if (exitData == null)
            return;

        ExecuteEvents.ExecuteHierarchy(
            hoveredUIObject,
            exitData,
            ExecuteEvents.pointerExitHandler
        );

        hoveredUIObject = null;
    }

    private PointerEventData GetSafePointerData()
    {
        if (hasCurrentPointerData && currentPointerData != null)
            return currentPointerData;

        if (EventSystem.current != null)
            return new PointerEventData(EventSystem.current);

        return null;
    }

    public void ClickCurrentHitUI(string gestureName = "Manual")
    {
        if (Time.time - lastClickTime < clickCooldown)
        {
            lastClickResult = "Click ignored by cooldown.";
            status = lastClickResult;
            Debug.Log("[OVRRestfulRaycastMicrogestureClickV4] " + lastClickResult);
            return;
        }

        if (currentResolvedHitUIObject == null)
        {
            lastClickResult = "Click detected, but no UI target.";
            status = lastClickResult;
            Debug.Log("[OVRRestfulRaycastMicrogestureClickV4] " + lastClickResult);
            return;
        }

        if (currentResolvedToggle != null &&
            currentResolvedToggle.IsActive() &&
            currentResolvedToggle.IsInteractable())
        {
            if (toggleInsteadOfSetOn)
                currentResolvedToggle.isOn = !currentResolvedToggle.isOn;
            else
                currentResolvedToggle.isOn = true;

            currentResolvedToggle.Select();

            clickCount++;
            lastClickTime = Time.time;

            lastClickResult =
                $"Toggle {(toggleInsteadOfSetOn ? "toggled" : "set ON")}: " +
                $"{currentResolvedToggle.name}, isOn={currentResolvedToggle.isOn}, gesture={gestureName}";

            status = lastClickResult;
            Debug.Log("[OVRRestfulRaycastMicrogestureClickV4] " + lastClickResult);
            return;
        }

        if (currentResolvedButton != null &&
            currentResolvedButton.IsActive() &&
            currentResolvedButton.IsInteractable())
        {
            currentResolvedButton.onClick.Invoke();
            currentResolvedButton.Select();

            clickCount++;
            lastClickTime = Time.time;

            lastClickResult = $"Button clicked: {currentResolvedButton.name}, gesture={gestureName}";

            status = lastClickResult;
            Debug.Log("[OVRRestfulRaycastMicrogestureClickV4] " + lastClickResult);
            return;
        }

        if (currentResolvedScrollRect != null)
        {
            lastClickResult =
                $"ScrollRect hit: {currentResolvedScrollRect.name}. Tap click ignored.";

            status = lastClickResult;
            Debug.Log("[OVRRestfulRaycastMicrogestureClickV4] " + lastClickResult);
            return;
        }

        lastClickResult =
            $"UI hit {currentResolvedHitUIObject.name}, but no interactable Toggle/Button.";

        status = lastClickResult;
        Debug.Log("[OVRRestfulRaycastMicrogestureClickV4] " + lastClickResult);
    }

    public void SetModeFromToggleIndex(int index)
    {
        if (index < 0 || index > 3)
        {
            Debug.LogWarning("[OVRRestfulRaycastMicrogestureClickV4] Invalid mode index: " + index);
            return;
        }

        currentMode = (RayMode)index;
        ResetSmoothing();

        Debug.Log("[OVRRestfulRaycastMicrogestureClickV4] Mode changed to: " + currentMode);
    }

    private bool IsSkeletonReady()
    {
        if (bodySkeleton == null)
        {
            LogEverySecond("bodySkeleton is NULL.");
            return false;
        }

        if (!bodySkeleton.IsInitialized)
        {
            LogEverySecond("OVRSkeleton is NOT initialized yet.");
            return false;
        }

        if (bodySkeleton.Bones == null || bodySkeleton.Bones.Count == 0)
        {
            LogEverySecond("OVRSkeleton.Bones is null or empty.");
            return false;
        }

        return true;
    }

    private void ResolveExactRoleBones()
    {
        if (side == BodySide.Left)
        {
            armUpper = GetBoneById(OVRSkeleton.BoneId.Body_LeftArmUpper, out armUpperName);
            armLower = GetBoneById(OVRSkeleton.BoneId.Body_LeftArmLower, out armLowerName);
            wristTwist = GetBoneById(OVRSkeleton.BoneId.Body_LeftHandWristTwist, out wristTwistName);
            palm = GetBoneById(OVRSkeleton.BoneId.Body_LeftHandPalm, out palmName);
        }
        else
        {
            armUpper = GetBoneById(OVRSkeleton.BoneId.Body_RightArmUpper, out armUpperName);
            armLower = GetBoneById(OVRSkeleton.BoneId.Body_RightArmLower, out armLowerName);
            wristTwist = GetBoneById(OVRSkeleton.BoneId.Body_RightHandWristTwist, out wristTwistName);
            palm = GetBoneById(OVRSkeleton.BoneId.Body_RightHandPalm, out palmName);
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

    private bool HasRequiredJointsForCurrentMode()
    {
        switch (currentMode)
        {
            case RayMode.UpperArmPalm:
            case RayMode.OffsetUpperArmPalm:
                return armUpper != null && palm != null;

            case RayMode.WristPalm:
                return wristTwist != null && palm != null;

            case RayMode.JointAmplified:
                return armLower != null && wristTwist != null && palm != null;

            default:
                return false;
        }
    }

    private bool TryComputeRay(out Vector3 origin, out Vector3 direction)
    {
        origin = Vector3.zero;
        direction = Vector3.forward;

        switch (currentMode)
        {
            case RayMode.UpperArmPalm:
                return TryComputeUpperArmPalm(out origin, out direction);

            case RayMode.OffsetUpperArmPalm:
                return TryComputeOffsetUpperArmPalm(out origin, out direction);

            case RayMode.WristPalm:
                return TryComputeWristPalm(out origin, out direction);

            case RayMode.JointAmplified:
                return TryComputeJointAmplified(out origin, out direction);

            default:
                return false;
        }
    }

    private bool TryComputeUpperArmPalm(out Vector3 origin, out Vector3 direction)
    {
        origin = Vector3.zero;
        direction = Vector3.forward;

        if (armUpper == null || palm == null)
            return false;

        Vector3 raw = palm.position - armUpper.position;

        if (raw.sqrMagnitude < 0.000001f)
            return false;

        origin = armUpper.position;
        direction = raw.normalized;
        return true;
    }

    private bool TryComputeOffsetUpperArmPalm(out Vector3 origin, out Vector3 direction)
    {
        if (!TryComputeUpperArmPalm(out origin, out direction))
            return false;

        if (offsetCalibrated)
            direction = (upperArmPalmOffset * direction).normalized;

        return true;
    }

    private bool TryComputeWristPalm(out Vector3 origin, out Vector3 direction)
    {
        origin = Vector3.zero;
        direction = Vector3.forward;

        if (wristTwist == null || palm == null)
            return false;

        Vector3 raw = palm.position - wristTwist.position;

        if (raw.sqrMagnitude < 0.000001f)
            return false;

        origin = wristTwist.position;
        direction = raw.normalized;
        return true;
    }

    private bool TryComputeJointAmplified(out Vector3 origin, out Vector3 direction)
    {
        origin = Vector3.zero;
        direction = Vector3.forward;

        if (armLower == null || wristTwist == null || palm == null)
            return false;

        Vector3 forearmDir = wristTwist.position - armLower.position;
        Vector3 handDir = palm.position - wristTwist.position;

        if (forearmDir.sqrMagnitude < 0.000001f || handDir.sqrMagnitude < 0.000001f)
            return false;

        forearmDir.Normalize();
        handDir.Normalize();

        Vector3 referenceForward = GetReferenceForward();

        if (referenceForward.sqrMagnitude < 0.000001f)
            return false;

        referenceForward.Normalize();

        Quaternion armRot = Quaternion.FromToRotation(referenceForward, forearmDir);
        Quaternion amplifiedArmRot = Quaternion.SlerpUnclamped(
            Quaternion.identity,
            armRot,
            armGain
        );

        Vector3 afterArm = amplifiedArmRot * referenceForward;

        Quaternion wristRot = Quaternion.FromToRotation(forearmDir, handDir);
        Quaternion amplifiedWristRot = Quaternion.SlerpUnclamped(
            Quaternion.identity,
            wristRot,
            wristGain
        );

        origin = armLower.position;
        direction = (amplifiedWristRot * afterArm).normalized;

        return true;
    }

    [ContextMenu("Calibrate Offset UpperArm-Palm To Forward")]
    public void CalibrateOffsetUpperArmPalmToForward()
    {
        if (!TryComputeUpperArmPalm(out Vector3 origin, out Vector3 upperArmPalmDirection))
        {
            Debug.LogWarning("[OVRRestfulRaycastMicrogestureClickV4] Offset calibration failed. UpperArm-Palm ray unavailable.");
            return;
        }

        Vector3 targetForward = GetReferenceForward();

        if (targetForward.sqrMagnitude < 0.000001f)
        {
            Debug.LogWarning("[OVRRestfulRaycastMicrogestureClickV4] Offset calibration failed. reference forward invalid.");
            return;
        }

        upperArmPalmOffset = Quaternion.FromToRotation(
            upperArmPalmDirection.normalized,
            targetForward.normalized
        );

        offsetCalibrated = true;

        Debug.Log("[OVRRestfulRaycastMicrogestureClickV4] Offset UpperArm-Palm calibrated.");
    }

    public void ClearOffsetCalibration()
    {
        upperArmPalmOffset = Quaternion.identity;
        offsetCalibrated = false;
    }

    private Vector3 GetReferenceForward()
    {
        if (forwardReference != null)
            return forwardReference.forward;

        if (hmdOrCamera != null)
            return hmdOrCamera.forward;

        if (Camera.main != null)
            return Camera.main.transform.forward;

        return Vector3.forward;
    }

    private void ApplySmoothing(ref Vector3 origin, ref Vector3 direction)
    {
        direction.Normalize();

        if (!hasSmoothedValue)
        {
            smoothedOrigin = origin;
            smoothedDirection = direction;
            hasSmoothedValue = true;
        }

        smoothedOrigin = Vector3.Lerp(origin, smoothedOrigin, originSmoothing);
        smoothedDirection = Vector3.Slerp(direction, smoothedDirection, directionSmoothing).normalized;

        origin = smoothedOrigin;
        direction = smoothedDirection;
    }

    private void ResetSmoothing()
    {
        hasSmoothedValue = false;
    }

    private void UpdateRoleMarkers()
    {
        if (!showRoleMarkers)
        {
            HideRoleMarkers();
            return;
        }

        SetRoleMarker("ROLE_ARM_UPPER_SP_ORIGIN", armUpper, armUpperColor);
        SetRoleMarker("ROLE_ARM_LOWER_JAR_ORIGIN", armLower, armLowerColor);
        SetRoleMarker("ROLE_WRIST_TWIST", wristTwist, wristColor);
        SetRoleMarker("ROLE_PALM", palm, palmColor);
    }

    private void SetRoleMarker(string markerName, Transform target, Color color)
    {
        GameObject marker = GetOrCreateMarker(markerName, color);

        if (target == null)
        {
            marker.SetActive(false);
            return;
        }

        marker.SetActive(true);
        marker.transform.position = target.position;
        marker.transform.rotation = target.rotation;
        marker.transform.localScale = Vector3.one * markerScale;
    }

    private GameObject GetOrCreateMarker(string markerName, Color color)
    {
        if (roleMarkers.TryGetValue(markerName, out GameObject existing) && existing != null)
            return existing;

        GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        marker.name = markerName;

        Collider col = marker.GetComponent<Collider>();

        if (col != null)
            Destroy(col);

        Renderer renderer = marker.GetComponent<Renderer>();

        if (renderer != null)
            renderer.material = CreateUnlitMaterial(color);

        roleMarkers[markerName] = marker;
        return marker;
    }

    private void HideRoleMarkers()
    {
        foreach (var kv in roleMarkers)
        {
            if (kv.Value != null)
                kv.Value.SetActive(false);
        }
    }

    private void CreateLines()
    {
        finalRayLine = CreateLine("FINAL_ORANGE_RAY", finalRayColor, finalRayWidth);
        upperArmPalmLine = CreateLine("HELPER_UPPERARM_PALM", armUpperColor, helperLineWidth);
        armLowerWristLine = CreateLine("HELPER_ARMLOWER_WRIST", armLowerColor, helperLineWidth);
        wristPalmLine = CreateLine("HELPER_WRIST_PALM", wristColor, helperLineWidth);
        referenceForwardLine = CreateLine("HELPER_REFERENCE_FORWARD", Color.gray, helperLineWidth);
    }

    private LineRenderer CreateLine(string lineName, Color color, float width)
    {
        GameObject go = new GameObject(lineName);
        go.transform.SetParent(transform, false);

        LineRenderer lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.positionCount = 2;
        lr.startWidth = width;
        lr.endWidth = width;
        lr.numCapVertices = 4;
        lr.numCornerVertices = 4;
        lr.alignment = LineAlignment.View;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;

        lr.material = CreateUnlitMaterial(color);
        lr.startColor = color;
        lr.endColor = color;
        lr.enabled = false;

        return lr;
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

    private void DrawMainAndHelperLines(Vector3 rayStart, Vector3 rayEnd)
    {
        DrawLine(finalRayLine, rayStart, rayEnd, true, finalRayWidth);

        if (!showHelperLines)
        {
            HideHelperLines();
            return;
        }

        bool isUpperArmPalm =
            currentMode == RayMode.UpperArmPalm ||
            currentMode == RayMode.OffsetUpperArmPalm;

        bool isWP = currentMode == RayMode.WristPalm;
        bool isJAR = currentMode == RayMode.JointAmplified;

        if (isUpperArmPalm && armUpper != null && palm != null)
            DrawLine(upperArmPalmLine, armUpper.position, palm.position, true, helperLineWidth);
        else
            DrawLine(upperArmPalmLine, Vector3.zero, Vector3.zero, false, helperLineWidth);

        if (isJAR && armLower != null && wristTwist != null)
            DrawLine(armLowerWristLine, armLower.position, wristTwist.position, true, helperLineWidth);
        else
            DrawLine(armLowerWristLine, Vector3.zero, Vector3.zero, false, helperLineWidth);

        if ((isWP || isJAR) && wristTwist != null && palm != null)
            DrawLine(wristPalmLine, wristTwist.position, palm.position, true, helperLineWidth);
        else
            DrawLine(wristPalmLine, Vector3.zero, Vector3.zero, false, helperLineWidth);

        if (isJAR && armLower != null)
        {
            Vector3 refStart = armLower.position;
            Vector3 refEnd = refStart + GetReferenceForward().normalized * 0.35f;
            DrawLine(referenceForwardLine, refStart, refEnd, true, helperLineWidth);
        }
        else
        {
            DrawLine(referenceForwardLine, Vector3.zero, Vector3.zero, false, helperLineWidth);
        }
    }

    private void DrawLine(LineRenderer lr, Vector3 a, Vector3 b, bool visible, float width)
    {
        if (lr == null)
            return;

        lr.enabled = visible;

        if (!visible)
            return;

        lr.startWidth = width;
        lr.endWidth = width;

        lr.SetPosition(0, a);
        lr.SetPosition(1, b);
    }

    private void HideHelperLines()
    {
        DrawLine(upperArmPalmLine, Vector3.zero, Vector3.zero, false, helperLineWidth);
        DrawLine(armLowerWristLine, Vector3.zero, Vector3.zero, false, helperLineWidth);
        DrawLine(wristPalmLine, Vector3.zero, Vector3.zero, false, helperLineWidth);
        DrawLine(referenceForwardLine, Vector3.zero, Vector3.zero, false, helperLineWidth);
    }

    private void HideAllLines()
    {
        DrawLine(finalRayLine, Vector3.zero, Vector3.zero, false, finalRayWidth);
        HideHelperLines();
    }

    private void ResolveEventCamera()
    {
        if (eventCamera != null)
            return;

        if (hmdOrCamera != null)
        {
            eventCamera = hmdOrCamera.GetComponent<Camera>();

            if (eventCamera != null)
                return;
        }

        if (Camera.main != null)
            eventCamera = Camera.main;
    }

    private void EnsureEventSystem()
    {
        if (EventSystem.current != null)
            return;

        GameObject go = new GameObject("EventSystem");
        go.AddComponent<EventSystem>();
        go.AddComponent<StandaloneInputModule>();
    }

    private void UpdateDebugText()
    {
        if (debugText == null)
            return;

        debugText.text =
            "[OVR Restful Raycast Microgesture Click V4]\n\n" +

            $"Mode: {currentMode}\n" +
            $"Side: {side}\n" +
            $"Skeleton Ready: {IsSkeletonReady()}\n\n" +

            $"OVRHand: {(ovrHand != null ? ovrHand.name : "NULL")}\n" +
            $"Activate With OVR Pinch: {activateWithOVRPinch}\n" +
            $"Pinch Ready: {pinchDetectionReady}\n" +
            $"Pinch Finger: {pinchFinger}\n" +
            $"Use Strength Threshold: {usePinchStrengthThreshold}\n" +
            $"Pinch Strength: {currentPinchStrength:F2}\n" +
            $"Current Pinching: {currentPinching}\n" +
            $"Previous Pinching: {previousPinching}\n" +
            $"Pinch Locked: {pinchLocked}\n" +
            $"Waiting Release: {waitingForStablePinchRelease}\n\n" +

            $"Microgesture Event: {(microgestureEvent != null ? microgestureEvent.name : "NULL")}\n" +
            $"Auto Subscribe: {autoSubscribeMicrogestureEvent}\n" +
            $"Listener Bound: {microgestureListenerBound}\n" +
            $"Required Gesture Contains: {(string.IsNullOrEmpty(requiredGestureNameContains) ? "ANY" : requiredGestureNameContains)}\n\n" +

            $"Ray Origin: {currentRayOrigin}\n" +
            $"Ray Dir: {currentRayDirection}\n" +
            $"Ray Start: {currentRayStart}\n\n" +

            $"Event Camera: {(eventCamera != null ? eventCamera.name : "NULL")}\n" +
            $"GraphicRaycasters: {(graphicRaycasters != null ? graphicRaycasters.Count : 0)}\n" +
            $"Force Canvas Camera: {forceCanvasWorldCamera}\n\n" +

            $"Hit Canvas Plane: {hitCanvasPlane}\n" +
            $"Canvas Name: {hitCanvasName}\n" +
            $"Inside Canvas Rect: {insideCanvasRect}\n" +
            $"Hit UI Graphic: {hitUIGraphic}\n\n" +

            $"Raw Hit UI: {rawHitUIName}\n" +
            $"Resolved Hit UI: {resolvedHitUIName}\n" +
            $"Resolved Toggle: {hitToggleName}\n" +
            $"Resolved Button: {hitButtonName}\n" +
            $"Resolved ScrollRect: {hitScrollRectName}\n\n" +

            $"Toggle Instead Of SetOn: {toggleInsteadOfSetOn}\n" +
            $"Canvas Distance: {canvasDistance:F3}\n" +
            $"Screen Point: {screenPoint}\n" +
            $"World Hit Point: {canvasWorldHitPoint}\n\n" +

            $"Click Requested: {clickRequested}\n" +
            $"Last Gesture: {lastGestureName}\n" +
            $"Click Count: {clickCount}\n" +
            $"Last Click: {lastClickResult}\n\n" +

            $"Status: {status}";
    }

    private string PosText(Transform t)
    {
        if (t == null)
            return "NULL";

        Vector3 p = t.position;
        return $"({p.x:F3}, {p.y:F3}, {p.z:F3})";
    }

    private string DistanceText(Transform a, Transform b)
    {
        if (a == null || b == null)
            return "NULL";

        return Vector3.Distance(a.position, b.position).ToString("F4");
    }

    private void LogEverySecond(string msg)
    {
        if (!logStatus)
            return;

        if (Time.time >= nextLogTime)
        {
            Debug.LogWarning("[OVRRestfulRaycastMicrogestureClickV4] " + msg);
            nextLogTime = Time.time + logInterval;
        }
    }
}