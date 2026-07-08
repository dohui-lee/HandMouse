using System;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Events;


//TODO: 누르는 순간만 판단하게끔? Tap
public class OVRBuiltInMicrogestureEvent : MonoBehaviour
{
    public UnityEvent<string> MicrogestureDetected = new UnityEvent<string>();

    [Header("Required")]
    public OVRHand ovrHand;

    [Header("Detection Filter")]
    public bool requireTracked = true;
    public bool requireDataValid = true;
    public bool requireHighConfidence = false;

    [Tooltip("같은 gesture가 유지되는 동안 매 프레임 event를 쏠지 여부. 보통 false 추천.")]
    public bool fireWhileGestureHeld = false;

    [Tooltip("연속 gesture event 방지용 cooldown")]
    public float eventCooldown = 0.10f;

    [Tooltip("gesture가 NoGesture로 돌아갈 때 호출")]
    public UnityEvent onMicrogestureEnded;

    [Header("Debug")]
    public TMP_Text debugText;
    public bool showDebug = true;
    public bool logDetectedGesture = true;

    private OVRHand.MicrogestureType previousGesture = OVRHand.MicrogestureType.Invalid;
    private OVRHand.MicrogestureType lastRecognizedGesture = OVRHand.MicrogestureType.NoGesture;

    private float lastGestureTime = -999f;
    private float lastEventTime = -999f;

    private bool wasGestureActive = false;

    private readonly StringBuilder sb = new StringBuilder();

    private void Update()
    {
        if (ovrHand == null)
        {
            UpdateText("OVRHand is NULL");
            return;
        }

        bool isTracked = ovrHand.IsTracked;
        bool isDataValid = ovrHand.IsDataValid;
        bool highConfidence = ovrHand.IsDataHighConfidence;

        OVRHand.MicrogestureType currentGesture = ovrHand.GetMicrogestureType();

        bool detectionReady =
            (!requireTracked || isTracked) &&
            (!requireDataValid || isDataValid) &&
            (!requireHighConfidence || highConfidence);

        bool isValidGesture = IsValidGesture(currentGesture);
        bool gestureChanged = currentGesture != previousGesture;

        if (!detectionReady)
        {
            HandleGestureEndIfNeeded();
            previousGesture = currentGesture;
            UpdateDebugText(isTracked, isDataValid, highConfidence, currentGesture, "Not ready");
            return;
        }

        if (isValidGesture)
        {
            bool shouldFire = false;

            if (fireWhileGestureHeld)
            {
                shouldFire = Time.time - lastEventTime >= eventCooldown;
            }
            else
            {
                shouldFire =
                    gestureChanged &&
                    Time.time - lastEventTime >= eventCooldown;
            }

            if (shouldFire)
            {
                FireMicrogestureEvent(currentGesture);
            }

            wasGestureActive = true;
        }
        else
        {
            HandleGestureEndIfNeeded();
        }

        previousGesture = currentGesture;

        UpdateDebugText(isTracked, isDataValid, highConfidence, currentGesture, detectionReady ? "Ready" : "Not ready");
    }

    private bool IsValidGesture(OVRHand.MicrogestureType gesture)
    {
        return gesture != OVRHand.MicrogestureType.NoGesture &&
               gesture != OVRHand.MicrogestureType.Invalid;
    }

    private void FireMicrogestureEvent(OVRHand.MicrogestureType gesture)
    {
        lastRecognizedGesture = gesture;
        lastGestureTime = Time.time;
        lastEventTime = Time.time;

        if (logDetectedGesture)
            Debug.Log("[OVRBuiltInMicrogestureEvent] Detected: " + gesture);

        MicrogestureDetected?.Invoke(gesture.ToString());
    }

    private void HandleGestureEndIfNeeded()
    {
        if (!wasGestureActive)
            return;

        wasGestureActive = false;

        if (logDetectedGesture)
            Debug.Log("[OVRBuiltInMicrogestureEvent] Gesture ended");

        onMicrogestureEnded?.Invoke();
    }

    private void UpdateDebugText(
        bool isTracked,
        bool isDataValid,
        bool highConfidence,
        OVRHand.MicrogestureType currentGesture,
        string state
    )
    {
        if (!showDebug || debugText == null)
            return;

        sb.Clear();

        sb.AppendLine("<b>OVR Built-in Microgesture Event</b>");
        sb.AppendLine($"State: {state}");
        sb.AppendLine();

        sb.AppendLine($"Tracked: {isTracked}");
        sb.AppendLine($"Data Valid: {isDataValid}");
        sb.AppendLine($"High Confidence: {highConfidence}");
        sb.AppendLine();

        sb.AppendLine($"Current Microgesture: {currentGesture}");
        sb.AppendLine($"Previous Gesture: {previousGesture}");
        sb.AppendLine($"Last Recognized: {lastRecognizedGesture}");
        sb.AppendLine($"Last Gesture Time: {(Time.time - lastGestureTime):F2}s ago");
        sb.AppendLine($"Last Event Time: {(Time.time - lastEventTime):F2}s ago");
        sb.AppendLine();

        sb.AppendLine($"Gesture Active: {wasGestureActive}");
        sb.AppendLine($"Fire While Held: {fireWhileGestureHeld}");
        sb.AppendLine($"Cooldown: {eventCooldown:F2}s");
        sb.AppendLine();

        sb.AppendLine($"Index Pinch: {ovrHand.GetFingerIsPinching(OVRHand.HandFinger.Index)}");
        sb.AppendLine($"Index Pinch Strength: {ovrHand.GetFingerPinchStrength(OVRHand.HandFinger.Index):F2}");
        sb.AppendLine();

        sb.AppendLine($"System Gesture: {ovrHand.IsSystemGestureInProgress}");

        UpdateText(sb.ToString());
    }

    private void UpdateText(string text)
    {
        if (debugText != null)
            debugText.text = text;
    }
}