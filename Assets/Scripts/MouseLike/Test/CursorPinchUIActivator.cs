using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// OVRHand.GetFingerIsPinching() 기반으로,
/// mouse-like cursor 아래의 Toggle/Button을 Meta hand pinch로 실행하는 통합 activator.
///
/// 사용 방식:
/// - ElbowMouseController 또는 MouseManager가 cursorRect를 움직임.
/// - 이 스크립트는 cursorRect 위치에서 UI를 찾음.
/// - OVRHand.GetFingerIsPinching(Index)가 true로 처음 들어온 순간에만 1회 실행.
/// - release는 pinch false가 stableReleaseDelay 이상 유지될 때만 인정.
/// 
/// 즉:
/// Idle
/// → index pinch 시작
/// → 현재 cursor 아래 Toggle/Button 1회 실행
/// → pinch 유지 중 추가 실행 없음
/// → pinch release가 안정적으로 유지되면 다시 입력 가능
/// </summary>
public class CursorPinchUIActivator : MonoBehaviour
{
    [Header("Required")]
    public RectTransform cursorRect;

    [Tooltip("RightHandAnchor/LeftHandAnchor 등에 붙은 OVRHand")]
    public OVRHand ovrHand;

    [Tooltip("World Space Canvas의 GraphicRaycaster들. 비워두면 자동 탐색합니다.")]
    public List<GraphicRaycaster> graphicRaycasters = new List<GraphicRaycaster>();

    [Tooltip("World Space Canvas용 event camera. 비워두면 Camera.main 사용.")]
    public Camera eventCamera;

    [Header("Pinch Detection")]
    public bool requireTracked = true;
    public bool requireDataValid = true;
    public bool requireHighConfidence = false;

    [Tooltip("기본은 Index pinch. 필요하면 Middle 등으로 바꿀 수 있습니다.")]
    public OVRHand.HandFinger pinchFinger = OVRHand.HandFinger.Index;

    [Tooltip("true면 GetFingerPinchStrength threshold로 pinch를 판정합니다. false면 GetFingerIsPinching()을 사용합니다.")]
    public bool usePinchStrengthThreshold = false;

    [Tooltip("strength 방식 사용 시 pinch 시작 임계값")]
    [Range(0f, 1f)]
    public float pinchEnterThreshold = 0.70f;

    [Tooltip("strength 방식 사용 시 pinch 해제 임계값. enter보다 낮게 두어 hysteresis를 줍니다.")]
    [Range(0f, 1f)]
    public float pinchExitThreshold = 0.45f;

    [Tooltip("true면 pinch가 시작되는 순간에만 1회 실행합니다.")]
    public bool activateOnlyOnPinchStart = true;

    [Tooltip("pinch false가 이 시간 이상 유지되어야 release로 인정합니다. 1프레임 튐으로 double click 나는 걸 막습니다.")]
    public float stableReleaseDelay = 0.15f;

    [Tooltip("연속 실행 방지용 전역 cooldown")]
    public float activationCooldown = 0.25f;

    [Header("UI Activation")]
    public bool activateOnPinch = true;

    [Tooltip("true면 Toggle.isOn = !isOn. false면 Toggle.isOn = true.")]
    public bool toggleInsteadOfSetOn = true;

    [Tooltip("Toggle이 ToggleGroup 안에 있고 off가 바로 다시 on되는 경우 true로 켜서 Allow Switch Off를 강제로 켭니다.")]
    public bool forceToggleGroupAllowSwitchOff = false;

    [Tooltip("Button이면 onClick.Invoke() 호출")]
    public bool invokeButtonOnPinch = true;

    [Header("Canvas")]
    [Tooltip("true면 Canvas.worldCamera를 eventCamera로 자동 지정합니다.")]
    public bool forceCanvasWorldCamera = true;

    [Header("Keyboard Test")]
    public bool allowKeyboardTest = true;
    public KeyCode keyboardTestKey = KeyCode.Space;

    [Header("Debug")]
    public TMP_Text debugText;
    public bool showDebug = true;
    public bool logActivation = true;

    private GameObject currentResolvedObject;
    private Toggle currentToggle;
    private Button currentButton;

    private string rawHitName = "None";
    private string resolvedName = "None";
    private string toggleName = "None";
    private string buttonName = "None";
    private string lastAction = "None";
    private string status = "Init";

    private bool isDetectionReady = false;

    private bool currentPinching = false;
    private bool previousPinching = false;
    private bool pinchLocked = false;
    private bool waitingForStableRelease = false;

    private float currentPinchStrength = 0f;
    private float noPinchStartTime = -999f;

    private float lastActivationTime = -999f;
    private int activationCount = 0;

    private readonly List<RaycastResult> results = new List<RaycastResult>();

    private void Awake()
    {
        ResolveEventCamera();

        if (graphicRaycasters == null)
            graphicRaycasters = new List<GraphicRaycaster>();

        if (graphicRaycasters.Count == 0)
            graphicRaycasters.AddRange(FindObjectsOfType<GraphicRaycaster>());

        EnsureEventSystem();

        if (debugText != null)
        {
            debugText.enableWordWrapping = false;
            debugText.overflowMode = TextOverflowModes.Overflow;
        }
    }

    private void Start()
    {
        if (MouseManager.Instance != null && MouseManager.Instance.Cursor != null)
        {
            cursorRect = MouseManager.Instance.Cursor;
        }
    }

    private void Update()
    {
        ResetFrameState();

        ResolveEventCamera();

        if (cursorRect == null)
        {
            status = "cursorRect is NULL.";
            UpdateDebugText();
            return;
        }

        if (eventCamera == null)
        {
            status = "eventCamera is NULL.";
            UpdateDebugText();
            return;
        }

        if (graphicRaycasters == null || graphicRaycasters.Count == 0)
        {
            graphicRaycasters = new List<GraphicRaycaster>();
            graphicRaycasters.AddRange(FindObjectsOfType<GraphicRaycaster>());
        }

        Vector2 cursorScreenPoint = RectTransformUtility.WorldToScreenPoint(
            eventCamera,
            cursorRect.position
        );

        TryResolveUIAtCursor(cursorScreenPoint);

        UpdatePinchState();

        if (allowKeyboardTest && Input.GetKeyDown(keyboardTestKey))
        {
            ActivateCurrentTarget("Keyboard");
        }

        UpdateDebugText();

        previousPinching = currentPinching;
    }

    private void ResetFrameState()
    {
        currentResolvedObject = null;
        currentToggle = null;
        currentButton = null;

        rawHitName = "None";
        resolvedName = "None";
        toggleName = "None";
        buttonName = "None";
        status = "No UI hit.";
    }

    private void UpdatePinchState()
    {
        if (!activateOnPinch)
            return;

        if (ovrHand == null)
        {
            status += "\nOVRHand is NULL.";
            return;
        }

        bool tracked = ovrHand.IsTracked;
        bool dataValid = ovrHand.IsDataValid;
        bool highConfidence = ovrHand.IsDataHighConfidence;

        isDetectionReady =
            (!requireTracked || tracked) &&
            (!requireDataValid || dataValid) &&
            (!requireHighConfidence || highConfidence);

        currentPinchStrength = ovrHand.GetFingerPinchStrength(pinchFinger);
        currentPinching = ReadPinchState();

        if (!isDetectionReady)
        {
            HandlePinchInactive("Detection not ready");
            return;
        }

        if (currentPinching)
        {
            HandlePinchActive();
        }
        else
        {
            HandlePinchInactive("No pinch");
        }
    }

    private bool ReadPinchState()
    {
        if (ovrHand == null)
            return false;

        if (!usePinchStrengthThreshold)
        {
            return ovrHand.GetFingerIsPinching(pinchFinger);
        }

        // Strength 방식: enter/exit threshold를 나눠서 튐을 줄임.
        if (previousPinching || pinchLocked)
        {
            return currentPinchStrength >= pinchExitThreshold;
        }

        return currentPinchStrength >= pinchEnterThreshold;
    }

    private void HandlePinchActive()
    {
        noPinchStartTime = -999f;
        waitingForStableRelease = false;

        if (pinchLocked)
        {
            status += $"\nPinch locked. Holding: {pinchFinger}, strength={currentPinchStrength:F2}";
            return;
        }

        if (Time.time - lastActivationTime < activationCooldown)
        {
            status += $"\nPinch blocked by cooldown. strength={currentPinchStrength:F2}";
            return;
        }

        if (activateOnlyOnPinchStart)
        {
            pinchLocked = true;
            ActivateCurrentTarget($"{pinchFinger} Pinch");
        }
        else
        {
            bool pinchStartedThisFrame = currentPinching && !previousPinching;

            if (pinchStartedThisFrame)
            {
                pinchLocked = true;
                ActivateCurrentTarget($"{pinchFinger} Pinch");
            }
        }
    }

    private void HandlePinchInactive(string reason)
    {
        if (!pinchLocked)
        {
            status += "\nIdle. " + reason;
            return;
        }

        if (noPinchStartTime < 0f)
        {
            noPinchStartTime = Time.time;
            waitingForStableRelease = true;
        }

        float elapsed = Time.time - noPinchStartTime;

        if (elapsed < stableReleaseDelay)
        {
            status += $"\nWaiting stable pinch release: {elapsed:F2}/{stableReleaseDelay:F2}";
            return;
        }

        pinchLocked = false;
        waitingForStableRelease = false;
        noPinchStartTime = -999f;

        status += "\nPinch released / rearmed.";

        if (logActivation)
            Debug.Log("[CursorPinchUIActivator] Pinch released / rearmed.");
    }

    private void TryResolveUIAtCursor(Vector2 screenPoint)
    {
        if (EventSystem.current == null)
        {
            status = "No EventSystem.";
            return;
        }

        PointerEventData pointerData = new PointerEventData(EventSystem.current)
        {
            position = screenPoint,
            pressPosition = screenPoint,
            button = PointerEventData.InputButton.Left
        };

        foreach (GraphicRaycaster raycaster in graphicRaycasters)
        {
            if (raycaster == null || !raycaster.isActiveAndEnabled)
                continue;

            Canvas canvas = raycaster.GetComponent<Canvas>();

            if (canvas != null && forceCanvasWorldCamera)
                canvas.worldCamera = eventCamera;

            results.Clear();
            raycaster.Raycast(pointerData, results);

            if (results.Count == 0)
                continue;

            ResolveHit(results);
            return;
        }
    }

    private void ResolveHit(List<RaycastResult> raycastResults)
    {
        GameObject rawObject = null;

        for (int i = 0; i < raycastResults.Count; i++)
        {
            GameObject candidate = raycastResults[i].gameObject;

            if (candidate == null)
                continue;

            if (rawObject == null)
                rawObject = candidate;

            Toggle toggle = candidate.GetComponentInParent<Toggle>();

            if (toggle != null && toggle.IsActive() && toggle.IsInteractable())
            {
                currentResolvedObject = toggle.gameObject;
                currentToggle = toggle;

                rawHitName = rawObject.name;
                resolvedName = currentResolvedObject.name;
                toggleName = toggle.name;
                status = $"Resolved Toggle: {toggle.name}, isOn={toggle.isOn}";
                return;
            }

            Button button = candidate.GetComponentInParent<Button>();

            if (button != null && button.IsActive() && button.IsInteractable())
            {
                currentResolvedObject = button.gameObject;
                currentButton = button;

                rawHitName = rawObject.name;
                resolvedName = currentResolvedObject.name;
                buttonName = button.name;
                status = $"Resolved Button: {button.name}";
                return;
            }
        }

        if (rawObject != null)
        {
            rawHitName = rawObject.name;
            status = $"Raw UI hit, but no interactable Toggle/Button: {rawObject.name}";
        }
    }

    private void ActivateCurrentTarget(string triggerName)
    {
        if (currentResolvedObject == null)
        {
            lastAction = $"Trigger {triggerName}, but cursor is not on Toggle/Button.";
            status = lastAction;

            if (logActivation)
                Debug.Log("[CursorPinchUIActivator] " + lastAction);

            return;
        }

        if (currentToggle != null)
        {
            if (forceToggleGroupAllowSwitchOff && currentToggle.group != null)
                currentToggle.group.allowSwitchOff = true;

            if (toggleInsteadOfSetOn)
                currentToggle.isOn = !currentToggle.isOn;
            else
                currentToggle.isOn = true;

            currentToggle.Select();

            activationCount++;
            lastActivationTime = Time.time;

            lastAction =
                $"Toggle {(toggleInsteadOfSetOn ? "toggled" : "set ON")}: " +
                $"{currentToggle.name}, isOn={currentToggle.isOn}, trigger={triggerName}";

            status = lastAction;

            if (logActivation)
                Debug.Log("[CursorPinchUIActivator] " + lastAction);

            return;
        }

        if (currentButton != null)
        {
            if (invokeButtonOnPinch)
                currentButton.onClick.Invoke();

            currentButton.Select();

            activationCount++;
            lastActivationTime = Time.time;

            lastAction = $"Button clicked: {currentButton.name}, trigger={triggerName}";
            status = lastAction;

            if (logActivation)
                Debug.Log("[CursorPinchUIActivator] " + lastAction);

            return;
        }

        lastAction = $"Cursor hit {currentResolvedObject.name}, but no Toggle/Button.";
        status = lastAction;

        if (logActivation)
            Debug.Log("[CursorPinchUIActivator] " + lastAction);
    }

    private void ResolveEventCamera()
    {
        if (eventCamera != null)
            return;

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
        if (!showDebug || debugText == null)
            return;

        Vector2 screenPoint = Vector2.zero;

        if (cursorRect != null && eventCamera != null)
            screenPoint = RectTransformUtility.WorldToScreenPoint(eventCamera, cursorRect.position);

        debugText.text =
            "<b>Cursor Pinch UI Activator</b>\n\n" +

            $"Cursor: {(cursorRect != null ? cursorRect.name : "NULL")}\n" +
            $"Screen Point: {screenPoint}\n" +
            $"Event Camera: {(eventCamera != null ? eventCamera.name : "NULL")}\n" +
            $"GraphicRaycasters: {(graphicRaycasters != null ? graphicRaycasters.Count : 0)}\n\n" +

            $"OVRHand: {(ovrHand != null ? ovrHand.name : "NULL")}\n" +
            $"Detection Ready: {isDetectionReady}\n" +
            $"Pinch Finger: {pinchFinger}\n" +
            $"Use Strength Threshold: {usePinchStrengthThreshold}\n" +
            $"Pinch Strength: {currentPinchStrength:F2}\n" +
            $"Current Pinching: {currentPinching}\n" +
            $"Previous Pinching: {previousPinching}\n\n" +

            $"Pinch Locked: {pinchLocked}\n" +
            $"Waiting Stable Release: {waitingForStableRelease}\n" +
            $"Stable Release Delay: {stableReleaseDelay:F2}\n" +
            $"NoPinch Duration: {(noPinchStartTime > 0f ? (Time.time - noPinchStartTime).ToString("F2") : "-")}\n\n" +

            $"Raw Hit: {rawHitName}\n" +
            $"Resolved: {resolvedName}\n" +
            $"Toggle: {toggleName}\n" +
            $"Button: {buttonName}\n\n" +

            $"Toggle Instead Of SetOn: {toggleInsteadOfSetOn}\n" +
            $"Force ToggleGroup Allow Switch Off: {forceToggleGroupAllowSwitchOff}\n" +
            $"Activation Cooldown: {activationCooldown:F2}\n" +
            $"Activation Count: {activationCount}\n\n" +

            $"Last Action: {lastAction}\n\n" +
            $"Status: {status}";
    }
}