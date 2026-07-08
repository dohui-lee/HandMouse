using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;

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
    public bool alwaysActive = true;
    public bool externalActive = false;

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

    [Header("Debug Visual")]
    public bool showPalmMarker = true;
    public float palmMarkerScale = 0.025f;

    [Header("Debug")]
    [SerializeField] private TMP_Text debugText;
    [SerializeField] private bool showDebug = true;

    private Transform palmTransform;
    private string palmBoneName = "NULL";

    private bool isControlling = false;
    private bool hasFilteredPoint = false;
    private bool hasPreviousProjected = false;

    private Vector3 filteredPoint;

    private Vector2 previousProjectedOnPlane;
    private Vector2 currentCursorPos;
    private Vector2 targetCursorPos;

    private Vector3 controlAxisX;
    private Vector3 controlAxisY;
    private Vector3 controlNormal;

    private GameObject palmMarker;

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
        if (!IsSkeletonReady())
        {
            hasFilteredPoint = false;
            EndControl();
            UpdateDebug("Skeleton not ready");
            return;
        }

        palmTransform = GetPalmTransform(out palmBoneName);

        if (palmTransform == null)
        {
            hasFilteredPoint = false;
            EndControl();
            UpdateDebug("Palm missing");
            return;
        }

        Vector3 rawPoint = palmTransform.position;

        UpdatePalmMarker(rawPoint);
        UpdateFilteredPoint(rawPoint);

        bool desiredActive = alwaysActive || externalActive;

        if (!desiredActive)
        {
            EndControl();
            UpdateDebug("Inactive", rawPoint);
            return;
        }

        if (!isControlling)
        {
            BeginControl();
            UpdateDebug("Mouse start", rawPoint);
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

    private Transform GetPalmTransform(out string boneName)
    {
        OVRSkeleton.BoneId targetPalmId =
            side == BodySide.Right
                ? OVRSkeleton.BoneId.Body_RightHandPalm
                : OVRSkeleton.BoneId.Body_LeftHandPalm;

        foreach (var bone in bodySkeleton.Bones)
        {
            if (bone == null || bone.Transform == null)
                continue;

            if (bone.Id == targetPalmId)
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
            {
                Shader shader = Shader.Find("Sprites/Default");

                if (shader == null)
                    shader = Shader.Find("Universal Render Pipeline/Unlit");

                if (shader == null)
                    shader = Shader.Find("Unlit/Color");

                renderer.material = new Material(shader);

                if (renderer.material.HasProperty("_Color"))
                    renderer.material.SetColor("_Color", Color.magenta);

                if (renderer.material.HasProperty("_BaseColor"))
                    renderer.material.SetColor("_BaseColor", Color.magenta);
            }
        }

        palmMarker.SetActive(true);
        palmMarker.transform.position = palmPos;
        palmMarker.transform.rotation = palmTransform != null ? palmTransform.rotation : Quaternion.identity;
        palmMarker.transform.localScale = Vector3.one * palmMarkerScale;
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
}