using System.Text;
using TMPro;
using UnityEngine;

public class OVRAbsolutePalmSurfaceCursorController : MonoBehaviour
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
    [Tooltip("비워두면 Camera 기준 수평 평면을 사용. 기존 relative palm mouse 코드와 같은 fallback.")]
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

    [Header("Filtering")]
    [Tooltip("Palm position smoothing. 값이 클수록 반응 빠름.")]
    public float palmSmoothing = 45f;

    [Tooltip("Cursor smoothing. 값이 클수록 반응 빠름.")]
    public float cursorSmoothing = 120f;

    [Header("Calibration")]
    [Tooltip("첫 palm tracking이 잡히면 자동으로 현재 palm 위치를 cursor center로 잡음.")]
    public bool autoRecenterOnFirstTracking = true;

    public KeyCode recenterKey = KeyCode.R;

    [Tooltip("Recenter 시 cursor를 중앙으로 강제 이동.")]
    public bool centerCursorOnRecenter = true;

    [Header("Clamp")]
    public bool clampCursorInsideWindow = true;

    [Header("Debug Visual")]
    public bool showPalmMarker = true;
    public bool showOriginMarker = true;
    public float markerScale = 0.025f;

    [Header("Debug")]
    [SerializeField] private TMP_Text debugText;
    [SerializeField] private bool showDebug = true;

    private Transform palmTransform;
    private string palmBoneName = "NULL";

    private bool hasFilteredPoint = false;
    private Vector3 filteredPoint;

    private bool hasOrigin = false;
    private Vector2 originProjectedOnPlane;

    private Vector2 currentProjectedOnPlane;
    private Vector2 offsetMeters;

    private Vector2 currentCursorPos;
    private Vector2 targetCursorPos;
    private bool hasCursor = false;

    private Vector3 controlAxisX;
    private Vector3 controlAxisY;
    private Vector3 controlNormal;

    private GameObject palmMarker;
    private GameObject originMarker;

    private Vector3 originWorldApprox;

    private readonly StringBuilder sb = new StringBuilder();

    private void Start()
    {
        if (bodySkeleton == null)
            bodySkeleton = GetComponent<OVRSkeleton>();

        if (targetWindow == null || cursorRect == null)
        {
            Debug.LogError("[OVRAbsolutePalmSurfaceCursorController] targetWindow / cursorRect 연결 필요");
            enabled = false;
            return;
        }

        SetupCursorRect();

        currentCursorPos = Vector2.zero;
        targetCursorPos = currentCursorPos;
        cursorRect.anchoredPosition = currentCursorPos;
        cursorRect.gameObject.SetActive(true);
    }

    private void Update()
    {
        if (cursorRect != null && !cursorRect.gameObject.activeSelf)
            cursorRect.gameObject.SetActive(true);

        if (!IsSkeletonReady())
        {
            hasFilteredPoint = false;
            UpdateDebug("Skeleton not ready");
            return;
        }

        palmTransform = GetPalmTransform(out palmBoneName);

        if (palmTransform == null)
        {
            hasFilteredPoint = false;
            UpdateDebug("Palm missing");
            return;
        }

        Vector3 rawPoint = palmTransform.position;

        UpdatePalmMarker(rawPoint);
        UpdateFilteredPoint(rawPoint);

        bool desiredActive = alwaysActive || externalActive;

        if (!desiredActive)
        {
            UpdateDebug("Inactive", rawPoint);
            return;
        }

        SetControlAxes();

        currentProjectedOnPlane = ProjectPointToControlPlane(filteredPoint);

        if (Input.GetKeyDown(recenterKey))
            Recenter();

        if (!hasOrigin && autoRecenterOnFirstTracking)
            Recenter();

        if (!hasOrigin)
        {
            UpdateDebug("No origin. Press R.", rawPoint);
            return;
        }

        UpdateAbsoluteCursor(rawPoint);
    }

    public void SetControlActive(bool active)
    {
        if (externalActive == active)
            return;

        externalActive = active;

        if (active)
        {
            hasFilteredPoint = false;
            hasCursor = false;
        }
    }

    public void Recenter()
    {
        SetControlAxes();

        currentProjectedOnPlane = ProjectPointToControlPlane(filteredPoint);
        originProjectedOnPlane = currentProjectedOnPlane;
        hasOrigin = true;

        originWorldApprox = filteredPoint;

        if (centerCursorOnRecenter)
        {
            currentCursorPos = Vector2.zero;
            targetCursorPos = Vector2.zero;

            if (clampCursorInsideWindow)
                currentCursorPos = ClampToWindow(currentCursorPos, targetWindow, cursorRect);

            cursorRect.anchoredPosition = currentCursorPos;
            hasCursor = true;
        }
        else
        {
            hasCursor = false;
        }

        Debug.Log("[OVRAbsolutePalmSurfaceCursorController] Recentered. Current palm is origin.");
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
            cursorRect.SetParent(targetWindow, false);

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

    private void SetControlAxes()
    {
        Transform cam = Camera.main != null ? Camera.main.transform : null;

        if (surfacePlaneTransform != null)
        {
            controlAxisX = surfacePlaneTransform.right;

            if (useSurfaceLocalYForCursorUp)
            {
                // 수직 보드/window:
                // X = local right, Y = local up
                controlAxisY = surfacePlaneTransform.up;
                controlNormal = surfacePlaneTransform.forward;
            }
            else
            {
                // 바닥/책상:
                // X = local right, Y(cursor up) = local forward
                controlAxisY = surfacePlaneTransform.forward;
                controlNormal = surfacePlaneTransform.up;
            }
        }
        else if (cam != null)
        {
            // 기존 relative 코드와 같은 fallback.
            // 손 좌우 = camera right를 수평면에 투영
            // cursor vertical = camera forward를 수평면에 투영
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

    private void UpdateAbsoluteCursor(Vector3 rawPoint)
    {
        currentProjectedOnPlane = ProjectPointToControlPlane(filteredPoint);

        // 핵심: relative처럼 previous frame과 비교하지 않음.
        // origin 기준 현재 palm의 절대 offset.
        offsetMeters = currentProjectedOnPlane - originProjectedOnPlane;

        float xMeters = offsetMeters.x;
        float yMeters = offsetMeters.y;

        float u = 0.5f + xMeters / Mathf.Max(0.0001f, planeWidthMeters);
        float v = 0.5f + yMeters / Mathf.Max(0.0001f, planeHeightMeters);

        if (clampCursorInsideWindow)
        {
            u = Mathf.Clamp01(u);
            v = Mathf.Clamp01(v);
        }

        targetCursorPos = UVToWindowAnchoredPosition(new Vector2(u, v));

        if (!hasCursor || cursorSmoothing <= 0f)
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

        UpdateOriginMarker(originWorldApprox);
        UpdateDebug("Absolute palm surface cursor", rawPoint);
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
            palmMarker.name = "ABS_PALM_MARKER_" + side;

            Collider col = palmMarker.GetComponent<Collider>();
            if (col != null)
                Destroy(col);

            Renderer renderer = palmMarker.GetComponent<Renderer>();

            if (renderer != null)
            {
                renderer.material = CreateUnlitMaterial(Color.magenta);
            }
        }

        palmMarker.SetActive(true);
        palmMarker.transform.position = palmPos;
        palmMarker.transform.rotation = palmTransform != null ? palmTransform.rotation : Quaternion.identity;
        palmMarker.transform.localScale = Vector3.one * markerScale;
    }

    private void UpdateOriginMarker(Vector3 originPos)
    {
        if (!showOriginMarker || !hasOrigin)
        {
            if (originMarker != null)
                originMarker.SetActive(false);

            return;
        }

        if (originMarker == null)
        {
            originMarker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            originMarker.name = "ABS_ORIGIN_MARKER_" + side;

            Collider col = originMarker.GetComponent<Collider>();
            if (col != null)
                Destroy(col);

            Renderer renderer = originMarker.GetComponent<Renderer>();

            if (renderer != null)
            {
                renderer.material = CreateUnlitMaterial(Color.cyan);
            }
        }

        originMarker.SetActive(true);
        originMarker.transform.position = originPos;
        originMarker.transform.localScale = Vector3.one * markerScale * 0.8f;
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

    private void UpdateDebug(string state, Vector3 rawPoint = default)
    {
        if (!showDebug || debugText == null)
            return;

        sb.Clear();

        sb.AppendLine("<b>OVR Absolute Palm Surface Cursor</b>");
        sb.AppendLine($"State: {state}");
        sb.AppendLine($"Side: {side}");
        sb.AppendLine($"Palm Bone: {palmBoneName}");
        sb.AppendLine($"Skeleton Ready: {IsSkeletonReady()}");
        sb.AppendLine($"Has Origin: {hasOrigin}");
        sb.AppendLine();

        sb.AppendLine("<b>Movement Plane</b>");
        sb.AppendLine($"Surface Plane: {(surfacePlaneTransform != null ? surfacePlaneTransform.name : "NULL / Camera horizontal fallback")}");
        sb.AppendLine($"Use Local Y For Cursor Up: {useSurfaceLocalYForCursorUp}");
        sb.AppendLine($"Axis X: {controlAxisX.x:F2}, {controlAxisX.y:F2}, {controlAxisX.z:F2}");
        sb.AppendLine($"Axis Y: {controlAxisY.x:F2}, {controlAxisY.y:F2}, {controlAxisY.z:F2}");
        sb.AppendLine($"Normal: {controlNormal.x:F2}, {controlNormal.y:F2}, {controlNormal.z:F2}");
        sb.AppendLine();

        sb.AppendLine("<b>Absolute Mapping</b>");
        sb.AppendLine("Mode: projectedPalm - originProjectedPalm");
        sb.AppendLine($"Plane Width: {planeWidthMeters:F3} m");
        sb.AppendLine($"Plane Height: {planeHeightMeters:F3} m");
        sb.AppendLine($"Raw Palm: {rawPoint.x:F3}, {rawPoint.y:F3}, {rawPoint.z:F3}");
        sb.AppendLine($"Filtered Palm: {filteredPoint.x:F3}, {filteredPoint.y:F3}, {filteredPoint.z:F3}");
        sb.AppendLine($"Current Projected: {currentProjectedOnPlane.x:F4}, {currentProjectedOnPlane.y:F4}");
        sb.AppendLine($"Origin Projected: {originProjectedOnPlane.x:F4}, {originProjectedOnPlane.y:F4}");
        sb.AppendLine($"Offset meters: {offsetMeters.x:F4}, {offsetMeters.y:F4}");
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
}