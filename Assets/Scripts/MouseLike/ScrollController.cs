using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// OVRBuiltInMicrogestureEvent의 MicrogestureDetected(string)을 받아서
/// Forward/Backward swipe를 Mouse Wheel처럼 부드럽게 ScrollRect에 적용하는 controller.
///
/// 기존 OVRMicrogestureEventScrollController는 event가 들어오는 순간
/// verticalNormalizedPosition을 바로 바꿔서 뚝뚝 끊기는 느낌이 날 수 있음.
/// 이 버전은 gesture event가 들어오면 target scroll position만 갱신하고,
/// Update에서 SmoothDamp로 천천히 따라가게 만든다.
///
/// 기본 매핑:
/// - Backward -> Scroll Down
/// - Forward  -> Scroll Up
///
/// 방향이 반대면 invertDirection을 켜거나 pattern을 바꾸면 됨.
/// </summary>
public class ScrollerController : MonoBehaviour
{
    public enum SmoothMode
    {
        SmoothTarget,
        WheelImpulse
    }

    [Header("Required")]
    [SerializeField] private OVRBuiltInMicrogestureEvent microgestureDetector;
    [SerializeField] private ScrollRect targetScrollRect;

    [Header("Gesture Name Match")]
    [Tooltip("이 문자열이 gesture 이름에 포함되면 아래로 스크롤합니다. 예: Backward, SwipeBackward, Down")]
    [SerializeField] private string scrollDownNameContains = "Backward";

    [Tooltip("이 문자열이 gesture 이름에 포함되면 위로 스크롤합니다. 예: Forward, SwipeForward, Up")]
    [SerializeField] private string scrollUpNameContains = "Forward";

    [SerializeField] private bool ignoreCase = true;

    [Tooltip("방향이 반대로 느껴지면 켜세요.")]
    [SerializeField] private bool invertDirection = false;

    [Header("Smooth Scroll")]
    [Tooltip("SmoothTarget: 목표 위치를 SmoothDamp로 따라감. WheelImpulse: 속도 impulse를 넣고 감속.")]
    [SerializeField] private SmoothMode smoothMode = SmoothMode.SmoothTarget;

    [Tooltip("gesture 1회당 normalized scroll 목표 변화량. 1=top, 0=bottom.")]
    [SerializeField] private float scrollStep = 0.16f;

    [Tooltip("SmoothTarget 모드에서 목표 위치까지 따라가는 시간. 작을수록 빠름.")]
    [SerializeField] private float smoothTime = 0.16f;

    [Tooltip("SmoothTarget 모드에서 최대 normalized scroll 속도.")]
    [SerializeField] private float maxSmoothSpeed = 3.5f;

    [Tooltip("WheelImpulse 모드에서 event 1회당 추가되는 속도.")]
    [SerializeField] private float wheelImpulse = 1.5f;

    [Tooltip("WheelImpulse 모드에서 속도 감쇠. 클수록 빨리 멈춤.")]
    [SerializeField] private float wheelDamping = 8.0f;

    [Tooltip("이 값보다 속도가 작아지면 0으로 처리.")]
    [SerializeField] private float velocityStopThreshold = 0.001f;

    [Header("Event Handling")]
    [Tooltip("detector event가 너무 자주 들어오는 경우 여기서 한 번 더 제한.")]
    [SerializeField] private bool useLocalCooldown = false;

    [SerializeField] private float localCooldown = 0.04f;

    [Tooltip("gesture가 끝났을 때 wheel impulse 속도를 바로 멈출지 여부. 보통 false가 자연스러움.")]
    [SerializeField] private bool stopVelocityOnGestureEnd = false;

    [Header("Debug")]
    [SerializeField] private TMP_Text debugText;
    [SerializeField] private bool logDebug = true;

    private float targetY = 1f;
    private float smoothVelocity = 0f;
    private float wheelVelocity = 0f;

    private float lastEventTime = -999f;

    private int detectedCount = 0;
    private int scrollDownCount = 0;
    private int scrollUpCount = 0;

    private string lastGesture = "None";
    private string lastAction = "None";

    private void Reset()
    {
        microgestureDetector = FindObjectOfType<OVRBuiltInMicrogestureEvent>();
        targetScrollRect = FindObjectOfType<ScrollRect>();
    }

    private void Awake()
    {
        if (targetScrollRect != null)
            targetY = targetScrollRect.verticalNormalizedPosition;

        if (debugText != null)
        {
            debugText.enableWordWrapping = false;
            debugText.overflowMode = TMPro.TextOverflowModes.Overflow;
        }
    }

    private void OnEnable()
    {
        if (targetScrollRect != null)
            targetY = targetScrollRect.verticalNormalizedPosition;

        if (microgestureDetector != null)
        {
            microgestureDetector.MicrogestureDetected.AddListener(OnMicrogestureDetected);
            microgestureDetector.onMicrogestureEnded.AddListener(OnMicrogestureEnded);
        }

        UpdateDebugText();
    }

    private void OnDisable()
    {
        if (microgestureDetector != null)
        {
            microgestureDetector.MicrogestureDetected.RemoveListener(OnMicrogestureDetected);
            microgestureDetector.onMicrogestureEnded.RemoveListener(OnMicrogestureEnded);
        }
    }

    private void Update()
    {
        if (targetScrollRect == null)
        {
            UpdateDebugText();
            return;
        }

        if (smoothMode == SmoothMode.SmoothTarget)
        {
            UpdateSmoothTargetScroll();
        }
        else
        {
            UpdateWheelImpulseScroll();
        }

        UpdateDebugText();
    }

    private void OnMicrogestureDetected(string gestureName)
    {
        detectedCount++;
        lastGesture = gestureName;

        if (targetScrollRect == null)
        {
            lastAction = "Ignored: targetScrollRect is NULL";
            Log(lastAction);
            return;
        }

        if (useLocalCooldown && Time.time - lastEventTime < localCooldown)
        {
            lastAction = $"Ignored by local cooldown: {gestureName}";
            Log(lastAction);
            return;
        }

        bool isDown = ContainsName(gestureName, scrollDownNameContains);
        bool isUp = !string.IsNullOrEmpty(scrollUpNameContains) &&
                    ContainsName(gestureName, scrollUpNameContains);

        if (!isDown && !isUp)
        {
            lastAction = $"Detected but not scroll gesture: {gestureName}";
            Log(lastAction);
            return;
        }

        lastEventTime = Time.time;

        if (isDown)
        {
            if (!invertDirection)
                AddScrollDown(gestureName);
            else
                AddScrollUp(gestureName);

            return;
        }

        if (isUp)
        {
            if (!invertDirection)
                AddScrollUp(gestureName);
            else
                AddScrollDown(gestureName);

            return;
        }
    }

    private void OnMicrogestureEnded()
    {
        if (stopVelocityOnGestureEnd)
        {
            wheelVelocity = 0f;
            smoothVelocity = 0f;
        }

        lastAction = "Microgesture ended";
        Log(lastAction);
    }

    private void AddScrollDown(string triggerName)
    {
        scrollDownCount++;

        if (smoothMode == SmoothMode.SmoothTarget)
        {
            // ScrollRect: 1 = top, 0 = bottom. 아래로 내리기 = 감소.
            targetY = Mathf.Clamp01(targetY - Mathf.Abs(scrollStep));
            lastAction = $"Target ScrollDown -> {targetY:F3}, trigger={triggerName}";
        }
        else
        {
            // 아래로 내리기 = position 감소 = negative velocity.
            wheelVelocity -= Mathf.Abs(wheelImpulse);
            lastAction = $"Impulse ScrollDown, velocity={wheelVelocity:F3}, trigger={triggerName}";
        }

        Log(lastAction);
    }

    private void AddScrollUp(string triggerName)
    {
        scrollUpCount++;

        if (smoothMode == SmoothMode.SmoothTarget)
        {
            // 위로 올리기 = 증가.
            targetY = Mathf.Clamp01(targetY + Mathf.Abs(scrollStep));
            lastAction = $"Target ScrollUp -> {targetY:F3}, trigger={triggerName}";
        }
        else
        {
            // 위로 올리기 = position 증가 = positive velocity.
            wheelVelocity += Mathf.Abs(wheelImpulse);
            lastAction = $"Impulse ScrollUp, velocity={wheelVelocity:F3}, trigger={triggerName}";
        }

        Log(lastAction);
    }

    private void UpdateSmoothTargetScroll()
    {
        float current = targetScrollRect.verticalNormalizedPosition;

        if (Mathf.Abs(current - targetY) < 0.0001f)
        {
            targetScrollRect.verticalNormalizedPosition = targetY;
            smoothVelocity = 0f;
            return;
        }

        float next = Mathf.SmoothDamp(
            current,
            targetY,
            ref smoothVelocity,
            Mathf.Max(0.001f, smoothTime),
            Mathf.Max(0.001f, maxSmoothSpeed),
            Time.deltaTime
        );

        targetScrollRect.verticalNormalizedPosition = Mathf.Clamp01(next);
    }

    private void UpdateWheelImpulseScroll()
    {
        if (Mathf.Abs(wheelVelocity) <= velocityStopThreshold)
        {
            wheelVelocity = 0f;
            return;
        }

        float current = targetScrollRect.verticalNormalizedPosition;
        float next = Mathf.Clamp01(current + wheelVelocity * Time.deltaTime);

        targetScrollRect.verticalNormalizedPosition = next;

        // 경계에 닿으면 속도 제거
        if (next <= 0f || next >= 1f)
        {
            wheelVelocity = 0f;
            return;
        }

        // exponential damping
        float dampingFactor = Mathf.Exp(-wheelDamping * Time.deltaTime);
        wheelVelocity *= dampingFactor;
    }

    private bool ContainsName(string text, string pattern)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(pattern))
            return false;

        if (ignoreCase)
            return text.ToLowerInvariant().Contains(pattern.ToLowerInvariant());

        return text.Contains(pattern);
    }

    public void SetTargetScrollRect(ScrollRect scrollRect)
    {
        targetScrollRect = scrollRect;

        if (targetScrollRect != null)
            targetY = targetScrollRect.verticalNormalizedPosition;

        lastAction = scrollRect != null
            ? $"Target ScrollRect set: {scrollRect.name}"
            : "Target ScrollRect cleared";
    }

    public void ForceStop()
    {
        if (targetScrollRect != null)
            targetY = targetScrollRect.verticalNormalizedPosition;

        smoothVelocity = 0f;
        wheelVelocity = 0f;
        lastAction = "ForceStop";
    }

    private void Log(string message)
    {
        if (logDebug)
            Debug.Log("[OVRMicrogestureEventSmoothScrollController] " + message);
    }

    private void UpdateDebugText()
    {
        if (debugText == null)
            return;

        string y =
            targetScrollRect != null
                ? targetScrollRect.verticalNormalizedPosition.ToString("F3")
                : "NULL";

        debugText.text =
            "<b>OVR Microgesture Smooth Scroll</b>\n\n" +

            $"Detector: {(microgestureDetector != null ? microgestureDetector.name : "NULL")}\n" +
            $"ScrollRect: {(targetScrollRect != null ? targetScrollRect.name : "NULL")}\n" +
            $"Scroll Y: {y}\n" +
            $"Target Y: {targetY:F3}\n\n" +

            $"Down Pattern: {scrollDownNameContains}\n" +
            $"Up Pattern: {scrollUpNameContains}\n" +
            $"Invert Direction: {invertDirection}\n\n" +

            $"Mode: {smoothMode}\n" +
            $"Scroll Step: {scrollStep:F3}\n" +
            $"Smooth Time: {smoothTime:F3}\n" +
            $"Smooth Velocity: {smoothVelocity:F3}\n" +
            $"Wheel Velocity: {wheelVelocity:F3}\n\n" +

            $"Last Gesture: {lastGesture}\n" +
            $"Detected Count: {detectedCount}\n" +
            $"Scroll Down Count: {scrollDownCount}\n" +
            $"Scroll Up Count: {scrollUpCount}\n\n" +

            $"Last Action: {lastAction}";
    }
}
