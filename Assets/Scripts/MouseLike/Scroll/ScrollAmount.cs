using System;
using TMPro;
using UnityEngine;

/// <summary>
/// Meta microgesture의 2D 방향 개념에 맞춘 PIP 기준 scroll rail.
///
/// Hand-local axes:
///   X = Index MCP -> DIP       (Meta left/right 계열)
///   Z = hand plane normal
///   Y = cross(Z, X)            (Meta forward/backward 계열)
///
/// Thumb Tip은 hand-local XY plane에 투영되며 Z 성분은 버립니다.
/// Scroll coordinate는 local Y 값만 사용합니다.
///
/// OVRHand는 사용하지 않으며, 기존 OVRSkeleton 자동 검색과 joint marker 구조를 유지합니다.
/// </summary>
[DefaultExecutionOrder(120)]
public class T2IPipRailDebugger : MonoBehaviour
{
    public enum HandSide
    {
        Left,
        Right
    }

    [Header("Automatic Hand Selection")]
    [SerializeField] private HandSide handSide = HandSide.Right;

    [Tooltip("이름/경로에 Detached가 포함된 skeleton을 자동 선택에서 제외합니다.")]
    [SerializeField] private bool excludeDetachedSkeleton = true;

    [Tooltip("자동 선택된 skeleton. 직접 넣지 않아도 됩니다.")]
    [SerializeField] private OVRSkeleton selectedSkeleton;

    [Header("Forward / Backward Scroll Rail")]
    [Tooltip("PIP 기준 backward 쪽 길이")]
    [SerializeField] private float railBackwardLength = 0.045f;

    [Tooltip("PIP 기준 forward 쪽 길이")]
    [SerializeField] private float railForwardLength = 0.045f;

    [Min(0f)]
    [SerializeField] private float directionSmoothing = 20f;

    [Min(0f)]
    [SerializeField] private float coordinateSmoothing = 35f;

    [Tooltip("Forward / Backward 방향을 반대로 뒤집습니다.")]
    [SerializeField] private bool invertForwardBackward;

    [Header("Amount Preview")]
    [Tooltip("Y축으로 이 거리만큼 움직이면 Preview Amount가 1입니다.")]
    [Min(0.001f)]
    [SerializeField] private float fullSwipeDistance = 0.025f;

    [Header("Visualization")]
    [SerializeField] private bool createVisualsAutomatically = true;

    [Min(0.0005f)]
    [SerializeField] private float railWidth = 0.0035f;

    [Min(0.0002f)]
    [SerializeField] private float helperLineWidth = 0.0012f;

    [Min(0.002f)]
    [SerializeField] private float jointMarkerScale = 0.012f;

    [Min(0.002f)]
    [SerializeField] private float thumbMarkerScale = 0.014f;

    [SerializeField] private Color forwardBackwardRailColor = Color.red;
    [SerializeField] private Color leftRightAxisColor = Color.blue;
    [SerializeField] private Color mcpColor = Color.green;
    [SerializeField] private Color pipColor = Color.yellow;
    [SerializeField] private Color dipColor = new Color(1f, 0.5f, 0f, 1f);
    [SerializeField] private Color planeAnchorColor = Color.white;
    [SerializeField] private Color thumbTipColor = Color.cyan;
    [SerializeField] private Color railProjectionColor = Color.magenta;
    [SerializeField] private Color projectionLineColor = Color.white;

    [Header("Debug")]
    [SerializeField] private TextMeshProUGUI debugText;
    [SerializeField] private bool logResolvedSkeleton = true;

    [Min(0.1f)]
    [SerializeField] private float retryInterval = 0.5f;

    private Transform indexMcp;
    private Transform indexPip;
    private Transform indexDip;
    private Transform thumbTip;

    // Hand-local XY plane을 정의하기 위한 추가 기준점.
    // Legacy에서는 Thumb CMC, XRHand에서는 Thumb Metacarpal/Palm을 우선 사용합니다.
    private Transform planeAnchor;

    private string selectedSkeletonType = "None";
    private string selectedSkeletonPath = "None";
    private string mcpBoneName = "None";
    private string pipBoneName = "None";
    private string dipBoneName = "None";
    private string thumbTipBoneName = "None";
    private string planeAnchorBoneName = "None";

    private bool jointsResolved;
    private bool hasAxes;
    private bool hasCoordinate;
    private bool hasBaseline;

    private Vector3 localXAxis;
    private Vector3 localYAxis;
    private Vector3 localZAxis;

    private Vector3 filteredXAxis;
    private Vector3 filteredYAxis;
    private Vector3 filteredZAxis;

    private Vector3 railProjectedThumbPoint;

    private float localThumbX;
    private float localThumbY;
    private float localThumbZ;

    private float filteredCoordinate;
    private float previousCoordinate;
    private float baselineCoordinate;
    private float deltaMeters;
    private float displacementMeters;
    private float previewAmount;

    private float nextRetryTime;

    private LineRenderer forwardBackwardRailLine;
    private LineRenderer leftRightAxisLine;
    private LineRenderer projectionLine;

    private GameObject mcpMarker;
    private GameObject pipMarker;
    private GameObject dipMarker;
    private GameObject planeAnchorMarker;
    private GameObject thumbTipMarker;
    private GameObject railProjectionMarker;

    public Vector3 ForwardBackwardDirection => filteredYAxis;
    public float RailCoordinateMeters => filteredCoordinate;
    public float RailDeltaMeters => deltaMeters;
    public float RailDisplacementMeters => displacementMeters;
    public float PreviewAmount => previewAmount;

    private void Awake()
    {
        EnsureVisualObjectsCreated();
    }

    private void OnEnable()
    {
        nextRetryTime = 0f;
        EnsureVisualObjectsCreated();
    }

    private void OnDisable()
    {
        SetAllVisualsActive(false);
        ResetSignal();
    }

    private void LateUpdate()
    {
        EnsureVisualObjectsCreated();

        if (!EnsureCorrectSkeletonAndJoints())
        {
            SetAllVisualsActive(false);
            UpdateDebugText("Waiting for correct hand skeleton");
            return;
        }

        // Joint marker는 rail 계산 성공 여부와 무관하게 계속 표시합니다.
        UpdateJointMarkers();
        SetJointMarkersActive(true);

        if (!TryCalculateForwardBackwardRail())
        {
            SetRailVisualsActive(false);
            UpdateDebugText("Joint OK / Hand-local axes invalid");
            return;
        }

        UpdateRailVisuals();
        SetRailVisualsActive(true);
        UpdateDebugText("Tracking");
    }

    /// <summary>
    /// 현재 Thumb 위치를 displacement = 0 기준으로 다시 설정합니다.
    /// UI Button 또는 XR event에서 호출할 수 있습니다.
    /// </summary>
    public void Rebase()
    {
        if (!hasCoordinate)
            return;

        baselineCoordinate = filteredCoordinate;
        hasBaseline = true;
        displacementMeters = 0f;
        previewAmount = 0f;
    }

    public void RefreshHandSkeleton()
    {
        selectedSkeleton = null;
        ClearResolvedJoints();
        nextRetryTime = 0f;
    }

    private bool EnsureCorrectSkeletonAndJoints()
    {
        if (selectedSkeleton != null)
        {
            string currentType =
                selectedSkeleton.GetSkeletonType().ToString();

            if (!IsRequestedHandType(currentType) ||
                ShouldRejectPath(
                    GetHierarchyPath(selectedSkeleton.transform)
                ))
            {
                selectedSkeleton = null;
                ClearResolvedJoints();
            }
        }

        if (selectedSkeleton == null)
        {
            if (Time.time < nextRetryTime)
                return false;

            nextRetryTime = Time.time + retryInterval;
            selectedSkeleton = FindBestHandSkeleton();

            if (selectedSkeleton == null)
                return false;

            ClearResolvedJoints();
        }

        if (!selectedSkeleton.IsInitialized ||
            selectedSkeleton.Bones == null ||
            selectedSkeleton.Bones.Count == 0)
        {
            return false;
        }

        if (jointsResolved &&
            indexMcp != null &&
            indexPip != null &&
            indexDip != null &&
            thumbTip != null &&
            planeAnchor != null)
        {
            return true;
        }

        return ResolveJointsForSelectedSkeleton();
    }

    private OVRSkeleton FindBestHandSkeleton()
    {
        OVRSkeleton[] allSkeletons =
            FindObjectsOfType<OVRSkeleton>(true);

        OVRSkeleton best = null;
        int bestScore = int.MinValue;

        foreach (OVRSkeleton candidate in allSkeletons)
        {
            if (candidate == null)
                continue;

            string typeName =
                candidate.GetSkeletonType().ToString();

            if (!IsRequestedHandType(typeName))
                continue;

            string path =
                GetHierarchyPath(candidate.transform);

            if (ShouldRejectPath(path))
                continue;

            int score = 0;

            if (candidate.gameObject.activeInHierarchy)
                score += 30;

            if (candidate.enabled)
                score += 20;

            if (candidate.IsInitialized)
                score += 20;

            if (candidate.Bones != null &&
                candidate.Bones.Count > 0)
            {
                score += 10;
            }

            string expectedAnchor =
                handSide == HandSide.Right
                    ? "RightHandAnchor"
                    : "LeftHandAnchor";

            if (ContainsIgnoreCase(path, expectedAnchor))
                score += 50;

            if (ContainsIgnoreCase(path, "Detached"))
                score -= 100;

            if (score > bestScore)
            {
                best = candidate;
                bestScore = score;
            }
        }

        return best;
    }

    private bool ResolveJointsForSelectedSkeleton()
    {
        string typeName =
            selectedSkeleton.GetSkeletonType().ToString();

        bool isXrHand =
            typeName == "XRHandLeft" ||
            typeName == "XRHandRight";

        if (isXrHand)
        {
            mcpBoneName = "XRHand_IndexProximal";
            pipBoneName = "XRHand_IndexIntermediate";
            dipBoneName = "XRHand_IndexDistal";
            thumbTipBoneName = "XRHand_ThumbTip";
        }
        else
        {
            mcpBoneName = "Hand_Index1";
            pipBoneName = "Hand_Index2";
            dipBoneName = "Hand_Index3";
            thumbTipBoneName = "Hand_ThumbTip";
        }

        if (!TryResolveNamedBone(mcpBoneName, out indexMcp) ||
            !TryResolveNamedBone(pipBoneName, out indexPip) ||
            !TryResolveNamedBone(dipBoneName, out indexDip) ||
            !TryResolveNamedBone(thumbTipBoneName, out thumbTip))
        {
            Debug.LogError(
                "[T2IPipRailDebugger] Index 또는 Thumb Tip Bone을 찾지 못했습니다. " +
                $"SkeletonType={typeName}"
            );

            return false;
        }

        if (isXrHand)
        {
            planeAnchor = FindFirstAvailableBone(
                out planeAnchorBoneName,
                "XRHand_ThumbMetacarpal",
                "XRHand_Palm",
                "XRHand_Wrist"
            );
        }
        else
        {
            planeAnchor = FindFirstAvailableBone(
                out planeAnchorBoneName,
                "Hand_Thumb0",
                "Hand_Thumb1",
                "Hand_WristRoot"
            );
        }

        jointsResolved =
            indexMcp != null &&
            indexPip != null &&
            indexDip != null &&
            thumbTip != null &&
            planeAnchor != null;

        if (!jointsResolved)
        {
            Debug.LogError(
                "[T2IPipRailDebugger] Hand-local plane 기준 Bone을 찾지 못했습니다. " +
                $"SkeletonType={typeName}"
            );

            return false;
        }

        selectedSkeletonType = typeName;
        selectedSkeletonPath =
            GetHierarchyPath(selectedSkeleton.transform);

        ResetSignal();

        if (logResolvedSkeleton)
        {
            Debug.Log(
                "[T2IPipRailDebugger] Selected skeleton\n" +
                $"Type: {selectedSkeletonType}\n" +
                $"Path: {selectedSkeletonPath}\n" +
                $"X axis: {mcpBoneName} -> {dipBoneName}\n" +
                $"Plane anchor: {planeAnchorBoneName}\n" +
                $"Thumb Tip: {thumbTipBoneName}"
            );
        }

        return true;
    }

    private bool TryResolveNamedBone(
        string boneName,
        out Transform boneTransform)
    {
        boneTransform = null;

        if (!TryParseBoneId(
                boneName,
                out OVRSkeleton.BoneId boneId
            ))
        {
            return false;
        }

        boneTransform = FindBoneTransform(boneId);
        return boneTransform != null;
    }

    private Transform FindFirstAvailableBone(
        out string resolvedName,
        params string[] candidateNames)
    {
        foreach (string candidateName in candidateNames)
        {
            if (!TryParseBoneId(
                    candidateName,
                    out OVRSkeleton.BoneId boneId
                ))
            {
                continue;
            }

            Transform result =
                FindBoneTransform(boneId);

            if (result != null)
            {
                resolvedName = candidateName;
                return result;
            }
        }

        resolvedName = "None";
        return null;
    }

    private Transform FindBoneTransform(
        OVRSkeleton.BoneId targetId)
    {
        foreach (OVRBone bone in selectedSkeleton.Bones)
        {
            if (bone == null || bone.Transform == null)
                continue;

            if (bone.Id == targetId)
                return bone.Transform;
        }

        return null;
    }

    private bool TryCalculateForwardBackwardRail()
    {
        // X: Index의 길이 방향.
        // Meta left/right swipe가 주로 이 축을 따라 발생합니다.
        localXAxis =
            indexDip.position -
            indexMcp.position;

        if (localXAxis.sqrMagnitude < 1e-8f)
            return false;

        localXAxis.Normalize();

        // Plane anchor는 Thumb CMC/Palm/Wrist 후보입니다.
        Vector3 anchorDirection =
            planeAnchor.position -
            indexMcp.position;

        if (anchorDirection.sqrMagnitude < 1e-8f)
            return false;

        // Z: 손의 2D interaction plane에 수직인 축.
        localZAxis =
            Vector3.Cross(
                localXAxis,
                anchorDirection
            );

        if (localZAxis.sqrMagnitude < 1e-8f)
            return false;

        localZAxis.Normalize();

        // Y: 같은 XY plane 안에서 X에 수직인 forward/backward 축.
        localYAxis =
            Vector3.Cross(
                localZAxis,
                localXAxis
            );

        if (localYAxis.sqrMagnitude < 1e-8f)
            return false;

        localYAxis.Normalize();

        // +Y를 palm/thumb-base에서 멀어지는 쪽(Forward)으로 둡니다.
        Vector3 awayFromAnchor =
            indexMcp.position -
            planeAnchor.position;

        Vector3 awayFromAnchorInPlane =
            Vector3.ProjectOnPlane(
                awayFromAnchor,
                localXAxis
            );

        if (awayFromAnchorInPlane.sqrMagnitude > 1e-8f &&
            Vector3.Dot(
                localYAxis,
                awayFromAnchorInPlane
            ) < 0f)
        {
            localYAxis = -localYAxis;
            localZAxis = -localZAxis;
        }

        if (invertForwardBackward)
        {
            localYAxis = -localYAxis;
            localZAxis = -localZAxis;
        }

        if (!hasAxes)
        {
            filteredXAxis = localXAxis;
            filteredYAxis = localYAxis;
            filteredZAxis = localZAxis;
            hasAxes = true;
        }
        else
        {
            // 축이 프레임 사이 180도 뒤집히지 않도록 정리합니다.
            if (Vector3.Dot(filteredXAxis, localXAxis) < 0f)
                localXAxis = -localXAxis;

            if (Vector3.Dot(filteredYAxis, localYAxis) < 0f)
            {
                localYAxis = -localYAxis;
                localZAxis = -localZAxis;
            }

            float directionAlpha =
                ExpAlpha(
                    directionSmoothing,
                    Time.deltaTime
                );

            filteredXAxis =
                Vector3.Slerp(
                    filteredXAxis,
                    localXAxis,
                    directionAlpha
                ).normalized;

            filteredYAxis =
                Vector3.Slerp(
                    filteredYAxis,
                    localYAxis,
                    directionAlpha
                ).normalized;

            // 직교성을 다시 맞춥니다.
            filteredZAxis =
                Vector3.Cross(
                    filteredXAxis,
                    filteredYAxis
                ).normalized;

            filteredYAxis =
                Vector3.Cross(
                    filteredZAxis,
                    filteredXAxis
                ).normalized;
        }

        Vector3 thumbFromPip =
            thumbTip.position -
            indexPip.position;

        // Hand-local XY 좌표. Z는 측정만 하고 scroll에서는 사용하지 않습니다.
        localThumbX =
            Vector3.Dot(
                thumbFromPip,
                filteredXAxis
            );

        localThumbY =
            Vector3.Dot(
                thumbFromPip,
                filteredYAxis
            );

        localThumbZ =
            Vector3.Dot(
                thumbFromPip,
                filteredZAxis
            );

        if (!hasCoordinate)
        {
            filteredCoordinate = localThumbY;
            previousCoordinate = filteredCoordinate;
            hasCoordinate = true;
        }
        else
        {
            float coordinateAlpha =
                ExpAlpha(
                    coordinateSmoothing,
                    Time.deltaTime
                );

            filteredCoordinate =
                Mathf.Lerp(
                    filteredCoordinate,
                    localThumbY,
                    coordinateAlpha
                );
        }

        deltaMeters =
            filteredCoordinate -
            previousCoordinate;

        previousCoordinate =
            filteredCoordinate;

        if (!hasBaseline)
        {
            baselineCoordinate = filteredCoordinate;
            hasBaseline = true;
        }

        displacementMeters =
            filteredCoordinate -
            baselineCoordinate;

        previewAmount =
            displacementMeters /
            fullSwipeDistance;

        // X와 Z는 무시하고 Y rail 위의 위치만 표시합니다.
        railProjectedThumbPoint =
            indexPip.position +
            filteredYAxis *
            localThumbY;

        return true;
    }

    private bool IsRequestedHandType(string typeName)
    {
        if (handSide == HandSide.Right)
        {
            return typeName == "HandRight" ||
                   typeName == "XRHandRight";
        }

        return typeName == "HandLeft" ||
               typeName == "XRHandLeft";
    }

    private bool ShouldRejectPath(string path)
    {
        return excludeDetachedSkeleton &&
               ContainsIgnoreCase(path, "Detached");
    }

    private static bool TryParseBoneId(
        string name,
        out OVRSkeleton.BoneId id)
    {
        return Enum.TryParse(name, true, out id);
    }

    private static bool ContainsIgnoreCase(
        string source,
        string value)
    {
        if (string.IsNullOrEmpty(source) ||
            string.IsNullOrEmpty(value))
        {
            return false;
        }

        return source.IndexOf(
                   value,
                   StringComparison.OrdinalIgnoreCase
               ) >= 0;
    }

    private static string GetHierarchyPath(
        Transform target)
    {
        if (target == null)
            return "NULL";

        string path = target.name;
        Transform current = target.parent;

        while (current != null)
        {
            path = current.name + "/" + path;
            current = current.parent;
        }

        return path;
    }

    private static float ExpAlpha(
        float speed,
        float deltaTime)
    {
        if (speed <= 0f)
            return 1f;

        return 1f -
               Mathf.Exp(
                   -speed *
                   Mathf.Max(0f, deltaTime)
               );
    }

    private void ClearResolvedJoints()
    {
        indexMcp = null;
        indexPip = null;
        indexDip = null;
        thumbTip = null;
        planeAnchor = null;

        jointsResolved = false;
        selectedSkeletonType = "None";
        selectedSkeletonPath = "None";

        ResetSignal();
    }

    private void ResetSignal()
    {
        hasAxes = false;
        hasCoordinate = false;
        hasBaseline = false;

        localXAxis = Vector3.zero;
        localYAxis = Vector3.zero;
        localZAxis = Vector3.zero;

        filteredXAxis = Vector3.zero;
        filteredYAxis = Vector3.zero;
        filteredZAxis = Vector3.zero;

        railProjectedThumbPoint = Vector3.zero;

        localThumbX = 0f;
        localThumbY = 0f;
        localThumbZ = 0f;

        filteredCoordinate = 0f;
        previousCoordinate = 0f;
        baselineCoordinate = 0f;
        deltaMeters = 0f;
        displacementMeters = 0f;
        previewAmount = 0f;
    }

    private void EnsureVisualObjectsCreated()
    {
        if (!createVisualsAutomatically)
            return;

        if (forwardBackwardRailLine == null)
        {
            forwardBackwardRailLine =
                CreateLine(
                    "T2I_FORWARD_BACKWARD_RAIL_RED",
                    forwardBackwardRailColor,
                    railWidth
                );
        }

        if (leftRightAxisLine == null)
        {
            leftRightAxisLine =
                CreateLine(
                    "T2I_LEFT_RIGHT_AXIS_BLUE",
                    leftRightAxisColor,
                    helperLineWidth
                );
        }

        if (projectionLine == null)
        {
            projectionLine =
                CreateLine(
                    "T2I_THUMB_TO_Y_RAIL",
                    projectionLineColor,
                    helperLineWidth
                );
        }

        if (mcpMarker == null)
        {
            mcpMarker =
                CreateMarker(
                    "T2I_INDEX_MCP_GREEN",
                    mcpColor,
                    jointMarkerScale
                );
        }

        if (pipMarker == null)
        {
            pipMarker =
                CreateMarker(
                    "T2I_INDEX_PIP_YELLOW",
                    pipColor,
                    jointMarkerScale * 1.2f
                );
        }

        if (dipMarker == null)
        {
            dipMarker =
                CreateMarker(
                    "T2I_INDEX_DIP_ORANGE",
                    dipColor,
                    jointMarkerScale
                );
        }

        if (planeAnchorMarker == null)
        {
            planeAnchorMarker =
                CreateMarker(
                    "T2I_PLANE_ANCHOR_WHITE",
                    planeAnchorColor,
                    jointMarkerScale
                );
        }

        if (thumbTipMarker == null)
        {
            thumbTipMarker =
                CreateMarker(
                    "T2I_THUMB_TIP_CYAN",
                    thumbTipColor,
                    thumbMarkerScale
                );
        }

        if (railProjectionMarker == null)
        {
            railProjectionMarker =
                CreateMarker(
                    "T2I_Y_RAIL_PROJECTION_MAGENTA",
                    railProjectionColor,
                    jointMarkerScale
                );
        }
    }

    private LineRenderer CreateLine(
        string objectName,
        Color color,
        float width)
    {
        GameObject lineObject =
            new GameObject(objectName);

        lineObject.transform.SetParent(transform, false);

        LineRenderer line =
            lineObject.AddComponent<LineRenderer>();

        line.useWorldSpace = true;
        line.positionCount = 2;
        line.startWidth = width;
        line.endWidth = width;
        line.startColor = color;
        line.endColor = color;

        Material material =
            CreateUnlitMaterial(color);

        if (material != null)
            line.material = material;

        return line;
    }

    private GameObject CreateMarker(
        string objectName,
        Color color,
        float scale)
    {
        GameObject marker =
            GameObject.CreatePrimitive(
                PrimitiveType.Sphere
            );

        marker.name = objectName;
        marker.transform.SetParent(transform, false);
        marker.transform.localScale =
            Vector3.one * scale;

        Collider markerCollider =
            marker.GetComponent<Collider>();

        if (markerCollider != null)
            Destroy(markerCollider);

        Renderer markerRenderer =
            marker.GetComponent<Renderer>();

        if (markerRenderer != null)
        {
            Material material =
                CreateUnlitMaterial(color);

            if (material != null)
                markerRenderer.material = material;
        }

        return marker;
    }

    private static Material CreateUnlitMaterial(Color color)
    {
        Shader shader = Shader.Find("Sprites/Default");

        if (shader == null)
            shader =
                Shader.Find("Universal Render Pipeline/Unlit");

        if (shader == null)
            shader = Shader.Find("Unlit/Color");

        if (shader == null)
            return null;

        Material material = new Material(shader);

        if (material.HasProperty("_Color"))
            material.SetColor("_Color", color);

        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", color);

        return material;
    }

    private void UpdateJointMarkers()
    {
        SetMarker(
            mcpMarker,
            indexMcp.position,
            jointMarkerScale
        );

        SetMarker(
            pipMarker,
            indexPip.position,
            jointMarkerScale * 1.2f
        );

        SetMarker(
            dipMarker,
            indexDip.position,
            jointMarkerScale
        );

        SetMarker(
            planeAnchorMarker,
            planeAnchor.position,
            jointMarkerScale
        );

        SetMarker(
            thumbTipMarker,
            thumbTip.position,
            thumbMarkerScale
        );
    }

    private void UpdateRailVisuals()
    {
        // 빨간색 Y축: Meta forward/backward 계열 scroll rail.
        forwardBackwardRailLine.SetPosition(
            0,
            indexPip.position -
            filteredYAxis *
            railBackwardLength
        );

        forwardBackwardRailLine.SetPosition(
            1,
            indexPip.position +
            filteredYAxis *
            railForwardLength
        );

        // 파란색 X축: Meta left/right 계열.
        leftRightAxisLine.SetPosition(
            0,
            indexPip.position -
            filteredXAxis * 0.035f
        );

        leftRightAxisLine.SetPosition(
            1,
            indexPip.position +
            filteredXAxis * 0.035f
        );

        projectionLine.SetPosition(
            0,
            thumbTip.position
        );

        projectionLine.SetPosition(
            1,
            railProjectedThumbPoint
        );

        SetMarker(
            railProjectionMarker,
            railProjectedThumbPoint,
            jointMarkerScale
        );
    }

    private static void SetMarker(
        GameObject marker,
        Vector3 position,
        float worldScale)
    {
        if (marker == null)
            return;

        marker.transform.position = position;
        marker.transform.localScale =
            Vector3.one * worldScale;
    }

    private void SetJointMarkersActive(bool active)
    {
        if (mcpMarker != null)
            mcpMarker.SetActive(active);

        if (pipMarker != null)
            pipMarker.SetActive(active);

        if (dipMarker != null)
            dipMarker.SetActive(active);

        if (planeAnchorMarker != null)
            planeAnchorMarker.SetActive(active);

        if (thumbTipMarker != null)
            thumbTipMarker.SetActive(active);
    }

    private void SetRailVisualsActive(bool active)
    {
        if (forwardBackwardRailLine != null)
            forwardBackwardRailLine.enabled = active;

        if (leftRightAxisLine != null)
            leftRightAxisLine.enabled = active;

        if (projectionLine != null)
            projectionLine.enabled = active;

        if (railProjectionMarker != null)
            railProjectionMarker.SetActive(active);
    }

    private void SetAllVisualsActive(bool active)
    {
        SetJointMarkersActive(active);
        SetRailVisualsActive(active);
    }

    private void UpdateDebugText(string state)
    {
        if (debugText == null)
            return;

        debugText.text =
            "=== T2I Forward / Backward Rail ===\n" +
            $"State: {state}\n" +
            $"Requested: {handSide}\n" +
            $"Skeleton Type: {selectedSkeletonType}\n" +
            $"Plane Anchor: {planeAnchorBoneName}\n" +
            $"Thumb Local X: {localThumbX * 1000f:F2} mm\n" +
            $"Thumb Local Y: {localThumbY * 1000f:F2} mm\n" +
            $"Thumb Local Z (ignored): {localThumbZ * 1000f:F2} mm\n" +
            $"Y Displacement: {displacementMeters * 1000f:F2} mm\n" +
            $"Y Frame Delta: {deltaMeters * 1000f:F3} mm\n" +
            $"Preview Amount: {previewAmount:F3}";
    }
}
