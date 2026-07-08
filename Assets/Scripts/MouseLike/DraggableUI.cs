using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Meta/OVR용 cursor-follow draggable UI V3.
/// 
/// V2와 차이:
/// - hold 시작을 pinch strength threshold로 보지 않고,
///   OVRHand.GetFingerIsPinching(holdFinger) bool 값만 사용.
/// 
/// 기본 흐름:
/// - cursor가 이 UI 위에 있음
/// - Index finger pinch detected == true가 stable하게 들어옴
/// - hold 시작
/// - hold 중 cursor를 따라 UI가 이동
/// - hold 중 Backward/Forward microgesture가 들어오면 payload 이동을 잠깐 freeze하고 ScrollRect를 smooth scroll
/// - ToggleOnPinchStart 모드에서는 다음 pinch detected rising edge에서 release
/// - PressHoldUntilPinchRelease 모드에서는 pinch가 false로 돌아가면 release
/// </summary>
[RequireComponent(typeof(RectTransform))]
public class OVRSimpleCursorDraggableUIV3 : MonoBehaviour
{
    public enum PinchHoldMode
    {
        ToggleOnPinchStart,
        PressHoldUntilPinchRelease
    }

    [Header("Direct OVR Pinch Detected Hold")]
    public bool directPinchDetectedHold = true;
    public OVRHand ovrHand;
    public OVRHand.HandFinger holdFinger = OVRHand.HandFinger.Index;

    [Tooltip("GetFingerIsPinching true가 이 시간 이상 유지되어야 pinch start로 인정")]
    public float pinchEnterStableTime = 0.025f;

    [Tooltip("GetFingerIsPinching false가 이 시간 이상 유지되어야 release/re-arm")]
    public float pinchExitStableTime = 0.060f;

    [Tooltip("연속 pinch start 방지")]
    public float pinchStartCooldown = 0.12f;

    [Tooltip("ToggleOnPinchStart: pinch detected 시작 때 hold/release 토글. PressHoldUntilPinchRelease: pinching 동안만 hold.")]
    public PinchHoldMode pinchHoldMode = PinchHoldMode.ToggleOnPinchStart;

    public bool requireTracked = true;
    public bool requireDataValid = true;

    [Tooltip("테스트 중에는 false 추천")]
    public bool requireHighConfidence = false;

    [Header("Built-in Microgesture Event")]
    [Tooltip("Backward/Forward scroll을 받기 위한 기존 OVRBuiltInMicrogestureEvent")]
    public OVRBuiltInMicrogestureEvent microgestureDetector;

    [Tooltip("built-in Tap도 hold 시작으로 쓸지 여부. index pinch detected만 쓰려면 false")]
    public bool useBuiltInGrabGesture = false;

    [Tooltip("잡기/놓기 built-in gesture 이름. 예: Tap")]
    public string grabGesturePatterns = "Tap";

    [Tooltip("아래로 scroll할 gesture 이름. Quest에서 Backward로 나온 경우 Backward")]
    public string scrollDownGesturePatterns = "Backward,Down";

    [Tooltip("위로 scroll할 gesture 이름. Quest에서 Forward로 나온 경우 Forward")]
    public string scrollUpGesturePatterns = "Forward,Up";

    public bool ignoreCase = true;

    [Header("Cursor / Drag")]
    public RectTransform cursorRect;
    public Camera eventCamera;

    [Tooltip("실제로 움직일 UI. 비워두면 자기 자신 RectTransform")]
    public RectTransform dragTarget;

    [Tooltip("dragTarget의 anchoredPosition 기준 부모. 비워두면 dragTarget.parent")]
    public RectTransform dragRoot;

    [Tooltip("테스트용. true면 cursor가 위에 없어도 pinch/H로 잡힘.")]
    public bool alwaysGrabbableForDebug = false;

    [Tooltip("cursor가 rect 경계에서 조금 벗어나도 잡히게 하는 padding. local unit")]
    public float hitPadding = 12f;

    [Tooltip("잡을 때 cursor와 item 사이의 초기 offset 유지")]
    public bool keepInitialGrabOffset = true;

    [Tooltip("hold 중 cursor 따라가기")]
    public bool followCursorWhileHeld = true;

    [Tooltip("cursor 따라갈 때 smoothing. 0이면 즉시 이동")]
    public float followSmoothTime = 0.02f;

    [Tooltip("hold 시작 시 sibling 맨 앞으로")]
    public bool bringToFrontOnHold = true;

    [Tooltip("dragRoot 내부로 위치 제한")]
    public bool clampToRoot = false;

    [Header("Scroll While Held")]
    public ScrollRect targetScrollRect;

    [Tooltip("hold 중 Backward/Forward가 들어오면 scroll하고 payload 이동을 잠깐 freeze")]
    public bool enableScrollWhileHeld = true;

    public float freezeFollowAfterScroll = 0.25f;
    public float scrollStep = 0.14f;
    public float scrollSmoothTime = 0.16f;
    public float scrollMaxSmoothSpeed = 3.5f;
    public bool invertScrollDirection = false;

    [Header("Release")]
    [Tooltip("ToggleOnPinchStart 모드에서 이미 held인 상태로 pinch start가 들어오면 release")]
    public bool releaseOnSecondPinch = true;

    [Tooltip("built-in gesture end에서 release하면 Tap 직후 바로 풀릴 수 있어 기본 false 추천")]
    public bool releaseOnMicrogestureEnded = false;

    [Header("Visual")]
    public CanvasGroup canvasGroup;
    public bool changeAlphaOnHold = true;
    [Range(0f, 1f)] public float heldAlpha = 0.85f;
    [Range(0f, 1f)] public float normalAlpha = 1f;

    public bool setSelectedWhileHeld = true;

    [Header("Optional Disable")]
    [Tooltip("hold 중 기존 tap/click activator를 꺼서 충돌 방지")]
    public MonoBehaviour tapActivatorToDisableWhileHeld;

    [Header("Debug")]
    public TMP_Text debugText;
    public bool logDebug = true;

    [Header("Keyboard Test")]
    public bool allowKeyboardTest = true;
    public KeyCode grabReleaseKey = KeyCode.H;
    public KeyCode scrollDownKey = KeyCode.DownArrow;
    public KeyCode scrollUpKey = KeyCode.UpArrow;

    public bool IsHeld { get; private set; }
    public bool CursorInside { get; private set; }


    public bool RawPinchDetected { get; private set; }
    public bool StablePinchActive { get; private set; }
    public bool HandReady { get; private set; }

    public bool ShouldKeepHolding
    {
        get { return IsHeld; }
    }

    private Vector2 grabOffset;
    private Vector2 followVelocity;

    private float freezeFollowUntil = -999f;

    private float scrollTargetY = 1f;
    private float scrollVelocity;

    private float pinchTrueTimer;
    private float pinchFalseTimer;
    private float lastPinchStartTime = -999f;

    private bool originalTapActivatorEnabled = true;

    private string lastGesture = "None";
    private string lastAction = "None";

    private int holdCount;
    private int releaseCount;
    private int pinchStartCount;
    private int pinchEndCount;
    private int moveFrameCount;
    private int scrollDownCount;
    private int scrollUpCount;

    private void Reset()
    {
        dragTarget = GetComponent<RectTransform>();
        canvasGroup = GetComponent<CanvasGroup>();

        if (canvasGroup == null)
            canvasGroup = gameObject.AddComponent<CanvasGroup>();

        microgestureDetector = FindObjectOfType<OVRBuiltInMicrogestureEvent>();
        targetScrollRect = GetComponentInParent<ScrollRect>();

        if (microgestureDetector != null)
            ovrHand = microgestureDetector.ovrHand;

        if (Camera.main != null)
            eventCamera = Camera.main;
    }

    private void Awake()
    {
        if (dragTarget == null)
            dragTarget = GetComponent<RectTransform>();

        if (dragRoot == null && dragTarget != null && dragTarget.parent != null)
            dragRoot = dragTarget.parent as RectTransform;

        if (eventCamera == null && Camera.main != null)
            eventCamera = Camera.main;

        if (canvasGroup == null && dragTarget != null)
            canvasGroup = dragTarget.GetComponent<CanvasGroup>();

        if (canvasGroup == null && dragTarget != null)
            canvasGroup = dragTarget.gameObject.AddComponent<CanvasGroup>();

        if (microgestureDetector != null && ovrHand == null)
            ovrHand = microgestureDetector.ovrHand;

        if (targetScrollRect != null)
            scrollTargetY = targetScrollRect.verticalNormalizedPosition;

        if (tapActivatorToDisableWhileHeld != null)
            originalTapActivatorEnabled = tapActivatorToDisableWhileHeld.enabled;

        EnsureEventSystem();

        if (debugText != null)
        {
            debugText.enableWordWrapping = false;
            debugText.overflowMode = TextOverflowModes.Overflow;
        }
    }

    private void OnEnable()
    {
        if (microgestureDetector != null)
        {
            microgestureDetector.MicrogestureDetected.AddListener(OnMicrogestureDetected);
            microgestureDetector.onMicrogestureEnded.AddListener(OnMicrogestureEnded);
        }
    }

    private void OnDisable()
    {
        if (microgestureDetector != null)
        {
            microgestureDetector.MicrogestureDetected.RemoveListener(OnMicrogestureDetected);
            microgestureDetector.onMicrogestureEnded.RemoveListener(OnMicrogestureEnded);
        }

        RestoreTapActivator();
    }

    private void Update()
    {
        CursorInside = IsCursorInsideThisRect();

        if (directPinchDetectedHold)
            UpdateDirectPinchDetectedHold();

        if (allowKeyboardTest)
            UpdateKeyboardTest();

        UpdateSmoothScroll();

        if (IsHeld && followCursorWhileHeld && Time.time >= freezeFollowUntil)
            FollowCursor();

        MaintainSelection();
        UpdateDebugText();
    }

    private void UpdateDirectPinchDetectedHold()
    {
        if (ovrHand == null)
        {
            HandReady = false;
            RawPinchDetected = false;
            return;
        }

        HandReady =
            (!requireTracked || ovrHand.IsTracked) &&
            (!requireDataValid || ovrHand.IsDataValid) &&
            (!requireHighConfidence || ovrHand.IsDataHighConfidence);

        if (!HandReady)
        {
            RawPinchDetected = false;
            pinchTrueTimer = 0f;
            pinchFalseTimer += Time.deltaTime;
            return;
        }

        RawPinchDetected = ovrHand.GetFingerIsPinching(holdFinger);

        if (RawPinchDetected)
        {
            pinchTrueTimer += Time.deltaTime;
            pinchFalseTimer = 0f;

            if (!StablePinchActive &&
                pinchTrueTimer >= pinchEnterStableTime &&
                Time.time - lastPinchStartTime >= pinchStartCooldown)
            {
                StablePinchActive = true;
                lastPinchStartTime = Time.time;
                pinchStartCount++;

                HandlePinchStart();
            }
        }
        else
        {
            pinchFalseTimer += Time.deltaTime;
            pinchTrueTimer = 0f;

            if (StablePinchActive && pinchFalseTimer >= pinchExitStableTime)
            {
                StablePinchActive = false;
                pinchEndCount++;

                if (pinchHoldMode == PinchHoldMode.PressHoldUntilPinchRelease && IsHeld)
                    EndHold("PinchDetectedFalse");
            }
        }
    }

    private void HandlePinchStart()
    {
        if (IsHeld)
        {
            if (pinchHoldMode == PinchHoldMode.ToggleOnPinchStart && releaseOnSecondPinch)
                EndHold("SecondPinchDetected");
            else
                SetAction("Pinch detected start ignored because already held");

            return;
        }

        if (alwaysGrabbableForDebug || CursorInside)
        {
            BeginHold("PinchDetectedStart");
        }
        else
        {
            SetAction("Pinch detected ignored. CursorInside=false");
        }
    }

    private void OnMicrogestureDetected(string gestureName)
    {
        lastGesture = gestureName;

        bool isGrab = useBuiltInGrabGesture && MatchesAnyPattern(gestureName, grabGesturePatterns);
        bool isDown = MatchesAnyPattern(gestureName, scrollDownGesturePatterns);
        bool isUp = MatchesAnyPattern(gestureName, scrollUpGesturePatterns);

        if (isGrab)
        {
            HandleBuiltInGrab(gestureName);
            return;
        }

        if (IsHeld && enableScrollWhileHeld && (isDown || isUp))
        {
            if (isDown)
            {
                if (!invertScrollDirection)
                    ScrollDown("Gesture:" + gestureName);
                else
                    ScrollUp("Gesture:" + gestureName);
            }
            else
            {
                if (!invertScrollDirection)
                    ScrollUp("Gesture:" + gestureName);
                else
                    ScrollDown("Gesture:" + gestureName);
            }

            return;
        }

        SetAction("Gesture ignored: " + gestureName);
    }

    private void HandleBuiltInGrab(string gestureName)
    {
        if (IsHeld)
        {
            if (releaseOnSecondPinch)
                EndHold("BuiltInSecondGrab:" + gestureName);
            else
                SetAction("Already held. Built-in grab ignored: " + gestureName);

            return;
        }

        if (alwaysGrabbableForDebug || CursorInside)
            BeginHold("BuiltInGrab:" + gestureName);
        else
            SetAction("Built-in grab ignored. CursorInside=false. Gesture=" + gestureName);
    }

    private void OnMicrogestureEnded()
    {
        if (releaseOnMicrogestureEnded && IsHeld)
        {
            EndHold("BuiltInGestureEnded");
            return;
        }

        SetAction("Built-in microgesture ended");
    }

    public void BeginHold(string reason)
    {
        if (IsHeld)
            return;

        if (dragTarget == null || dragRoot == null)
        {
            SetAction("BeginHold failed: dragTarget or dragRoot is NULL");
            return;
        }

        CacheGrabOffset();

        IsHeld = true;
        holdCount++;

        if (bringToFrontOnHold)
            dragTarget.SetAsLastSibling();

        if (changeAlphaOnHold && canvasGroup != null)
            canvasGroup.alpha = heldAlpha;

        if (tapActivatorToDisableWhileHeld != null)
            tapActivatorToDisableWhileHeld.enabled = false;

        MaintainSelection();

        SetAction("Hold started: " + reason);
    }

    public void EndHold(string reason)
    {
        if (!IsHeld)
            return;

        IsHeld = false;
        releaseCount++;
        followVelocity = Vector2.zero;

        if (changeAlphaOnHold && canvasGroup != null)
            canvasGroup.alpha = normalAlpha;

        RestoreTapActivator();

        SetAction("Hold ended: " + reason);
    }

    private void CacheGrabOffset()
    {
        grabOffset = Vector2.zero;

        if (!keepInitialGrabOffset)
            return;

        if (!TryGetCursorLocalInDragRoot(out Vector2 cursorLocal))
            return;

        grabOffset = dragTarget.anchoredPosition - cursorLocal;
    }

    private void FollowCursor()
    {
        if (dragTarget == null || dragRoot == null)
            return;

        if (!TryGetCursorLocalInDragRoot(out Vector2 cursorLocal))
        {
            SetAction("Follow failed: cannot convert cursor to local");
            return;
        }

        Vector2 desired = cursorLocal + grabOffset;

        if (clampToRoot)
            desired = ClampToRoot(desired);

        if (followSmoothTime <= 0f)
        {
            dragTarget.anchoredPosition = desired;
        }
        else
        {
            dragTarget.anchoredPosition = Vector2.SmoothDamp(
                dragTarget.anchoredPosition,
                desired,
                ref followVelocity,
                followSmoothTime
            );
        }

        moveFrameCount++;
    }

    private bool TryGetCursorLocalInDragRoot(out Vector2 local)
    {
        local = Vector2.zero;

        if (cursorRect == null || dragRoot == null)
            return false;

        Camera cam = eventCamera != null ? eventCamera : Camera.main;

        Vector2 screenPoint = RectTransformUtility.WorldToScreenPoint(cam, cursorRect.position);

        return RectTransformUtility.ScreenPointToLocalPointInRectangle(
            dragRoot,
            screenPoint,
            cam,
            out local
        );
    }

    private bool IsCursorInsideThisRect()
    {
        if (cursorRect == null || dragTarget == null)
            return false;

        Camera cam = eventCamera != null ? eventCamera : Camera.main;
        Vector2 screenPoint = RectTransformUtility.WorldToScreenPoint(cam, cursorRect.position);

        Vector2 local;
        bool ok = RectTransformUtility.ScreenPointToLocalPointInRectangle(
            dragTarget,
            screenPoint,
            cam,
            out local
        );

        if (!ok)
            return false;

        Rect r = dragTarget.rect;
        r.xMin -= hitPadding;
        r.xMax += hitPadding;
        r.yMin -= hitPadding;
        r.yMax += hitPadding;

        return r.Contains(local);
    }

    private Vector2 ClampToRoot(Vector2 desired)
    {
        if (dragRoot == null || dragTarget == null)
            return desired;

        Rect rootRect = dragRoot.rect;
        Rect selfRect = dragTarget.rect;

        float halfW = selfRect.width * Mathf.Abs(dragTarget.localScale.x) * 0.5f;
        float halfH = selfRect.height * Mathf.Abs(dragTarget.localScale.y) * 0.5f;

        float minX = rootRect.xMin + halfW;
        float maxX = rootRect.xMax - halfW;
        float minY = rootRect.yMin + halfH;
        float maxY = rootRect.yMax - halfH;

        if (minX <= maxX)
            desired.x = Mathf.Clamp(desired.x, minX, maxX);

        if (minY <= maxY)
            desired.y = Mathf.Clamp(desired.y, minY, maxY);

        return desired;
    }

    private void ScrollDown(string reason)
    {
        if (targetScrollRect == null)
        {
            SetAction("ScrollDown failed: targetScrollRect NULL");
            return;
        }

        freezeFollowUntil = Time.time + freezeFollowAfterScroll;
        scrollTargetY = Mathf.Clamp01(scrollTargetY - Mathf.Abs(scrollStep));
        scrollDownCount++;

        SetAction($"ScrollDown targetY={scrollTargetY:F3}, {reason}");
    }

    private void ScrollUp(string reason)
    {
        if (targetScrollRect == null)
        {
            SetAction("ScrollUp failed: targetScrollRect NULL");
            return;
        }

        freezeFollowUntil = Time.time + freezeFollowAfterScroll;
        scrollTargetY = Mathf.Clamp01(scrollTargetY + Mathf.Abs(scrollStep));
        scrollUpCount++;

        SetAction($"ScrollUp targetY={scrollTargetY:F3}, {reason}");
    }

    private void UpdateSmoothScroll()
    {
        if (targetScrollRect == null)
            return;

        float current = targetScrollRect.verticalNormalizedPosition;

        if (Mathf.Abs(current - scrollTargetY) < 0.0001f)
        {
            targetScrollRect.verticalNormalizedPosition = scrollTargetY;
            scrollVelocity = 0f;
            return;
        }

        float next = Mathf.SmoothDamp(
            current,
            scrollTargetY,
            ref scrollVelocity,
            Mathf.Max(0.001f, scrollSmoothTime),
            Mathf.Max(0.001f, scrollMaxSmoothSpeed),
            Time.deltaTime
        );

        targetScrollRect.verticalNormalizedPosition = Mathf.Clamp01(next);
    }

    private void MaintainSelection()
    {
        if (!IsHeld || !setSelectedWhileHeld || EventSystem.current == null)
            return;

        if (EventSystem.current.currentSelectedGameObject != gameObject)
            EventSystem.current.SetSelectedGameObject(gameObject);
    }

    private bool MatchesAnyPattern(string text, string commaSeparatedPatterns)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(commaSeparatedPatterns))
            return false;

        string[] patterns = commaSeparatedPatterns.Split(',');

        for (int i = 0; i < patterns.Length; i++)
        {
            string pattern = patterns[i].Trim();

            if (string.IsNullOrEmpty(pattern))
                continue;

            if (ignoreCase)
            {
                if (text.ToLowerInvariant().Contains(pattern.ToLowerInvariant()))
                    return true;
            }
            else
            {
                if (text.Contains(pattern))
                    return true;
            }
        }

        return false;
    }

    private void UpdateKeyboardTest()
    {
        if (Input.GetKeyDown(grabReleaseKey))
        {
            if (IsHeld)
                EndHold("Keyboard");
            else if (alwaysGrabbableForDebug || CursorInside)
                BeginHold("Keyboard");
            else
                SetAction("Keyboard grab ignored: CursorInside=false");
        }

        if (Input.GetKeyDown(scrollDownKey))
            ScrollDown("Keyboard");

        if (Input.GetKeyDown(scrollUpKey))
            ScrollUp("Keyboard");
    }

    private void RestoreTapActivator()
    {
        if (tapActivatorToDisableWhileHeld != null)
            tapActivatorToDisableWhileHeld.enabled = originalTapActivatorEnabled;
    }

    private void SetAction(string action)
    {
        lastAction = action;

        if (logDebug)
            Debug.Log("[OVRSimpleCursorDraggableUIV3] " + name + " | " + action);
    }

    private void UpdateDebugText()
    {
        if (debugText == null)
            return;

        string cursorLocal = "N/A";
        if (TryGetCursorLocalInDragRoot(out Vector2 local))
            cursorLocal = local.ToString("F1");

        string scrollY = targetScrollRect != null
            ? targetScrollRect.verticalNormalizedPosition.ToString("F3")
            : "NULL";

        debugText.text =
            "<b>OVR Simple Cursor Draggable UI V3</b>\n\n" +
            $"Object: {name}\n" +
            $"Held: {IsHeld}\n" +
            $"CursorInside: {CursorInside}\n" +
            $"AlwaysGrabDebug: {alwaysGrabbableForDebug}\n\n" +

            $"OVRHand: {(ovrHand != null ? ovrHand.name : "NULL")}\n" +
            $"HandReady: {HandReady}\n" +
            $"Tracked: {(ovrHand != null && ovrHand.IsTracked)}\n" +
            $"DataValid: {(ovrHand != null && ovrHand.IsDataValid)}\n" +
            $"HighConf: {(ovrHand != null && ovrHand.IsDataHighConfidence)}\n" +
            $"HoldFinger: {holdFinger}\n" +
            $"RawPinchDetected: {RawPinchDetected}\n" +
            $"StablePinchActive: {StablePinchActive}\n" +
            $"TrueTimer: {pinchTrueTimer:F2}\n" +
            $"FalseTimer: {pinchFalseTimer:F2}\n" +
            $"PinchMode: {pinchHoldMode}\n\n" +

            $"Detector: {(microgestureDetector != null ? microgestureDetector.name : "NULL")}\n" +
            $"Cursor: {(cursorRect != null ? cursorRect.name : "NULL")}\n" +
            $"EventCamera: {(eventCamera != null ? eventCamera.name : "NULL")}\n" +
            $"DragTarget: {(dragTarget != null ? dragTarget.name : "NULL")}\n" +
            $"DragRoot: {(dragRoot != null ? dragRoot.name : "NULL")}\n\n" +

            $"CursorLocalInRoot: {cursorLocal}\n" +
            $"TargetAnchored: {(dragTarget != null ? dragTarget.anchoredPosition.ToString("F1") : "NULL")}\n" +
            $"GrabOffset: {grabOffset.ToString("F1")}\n" +
            $"MoveFrames: {moveFrameCount}\n\n" +

            $"ScrollRect: {(targetScrollRect != null ? targetScrollRect.name : "NULL")}\n" +
            $"ScrollY: {scrollY}\n" +
            $"ScrollTargetY: {scrollTargetY:F3}\n" +
            $"FreezeFollow: {(Time.time < freezeFollowUntil)}\n\n" +

            $"UseBuiltInGrab: {useBuiltInGrabGesture}\n" +
            $"LastGesture: {lastGesture}\n" +
            $"PinchStartCount: {pinchStartCount}\n" +
            $"PinchEndCount: {pinchEndCount}\n" +
            $"HoldCount: {holdCount}\n" +
            $"ReleaseCount: {releaseCount}\n" +
            $"ScrollDownCount: {scrollDownCount}\n" +
            $"ScrollUpCount: {scrollUpCount}\n" +
            $"LastAction: {lastAction}";
    }

    private void EnsureEventSystem()
    {
        if (EventSystem.current != null)
            return;

        GameObject go = new GameObject("EventSystem");
        go.AddComponent<EventSystem>();
        go.AddComponent<StandaloneInputModule>();
    }
}
