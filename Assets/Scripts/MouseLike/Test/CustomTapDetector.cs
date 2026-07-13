using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Meta built-in microgesture를 쓰지 않고,
/// ThumbTip이 Index finger capsule 주변에 들어오면 tap/contact로 판정해서
/// cursor 아래 Toggle/Button을 실행하는 custom activator.
///
/// 핵심:
/// - OVRHand.GetMicrogestureType() 사용 안 함.
/// - ThumbTip ↔ IndexTip 단순 거리만 보지 않음.
/// - ThumbTip ↔ Index1-Index2-Index3-IndexTip polyline/capsule 거리로 판정.
/// - optional follower collider/visual sphere 생성 가능.
/// - keyboard test 없음.
/// </summary>
public class CursorCustomThumbIndexContactUIActivator : MonoBehaviour
{
    public enum BodySide { Left, Right }

    public enum ContactGeometry
    {
        IndexTipOnly,
        IndexFingerCapsule
    }

    [Header("Required")]
    public RectTransform cursorRect;

    [Tooltip("RightHandAnchor / LeftHandAnchor 등에 붙은 OVRHand")]
    public OVRHand ovrHand;

    [Tooltip("OVRHand와 같은 object 또는 child/parent에 있는 OVRSkeleton")]
    public OVRSkeleton handSkeleton;

    public BodySide side = BodySide.Right;

    [Tooltip("World Space Canvas의 GraphicRaycaster들. 비워두면 자동 탐색합니다.")]
    public List<GraphicRaycaster> graphicRaycasters = new List<GraphicRaycaster>();

    [Tooltip("World Space Canvas용 event camera. 비워두면 Camera.main 사용.")]
    public Camera eventCamera;

    [Tooltip("MouseManager.Instance.Cursor를 자동으로 읽어옵니다.")]
    public bool useMouseManagerCursor = true;

    [Header("Custom Contact Detection")]
    public ContactGeometry contactGeometry = ContactGeometry.IndexFingerCapsule;

    [Tooltip("ThumbTip이 검지 capsule에서 이 거리 이하로 들어오면 contact 시작. Quest 3 기준 0.012~0.022 추천.")]
    public float contactEnterDistance = 0.018f;

    [Tooltip("이 거리 이상으로 멀어져야 release. enter보다 크게 두세요. 0.026~0.040 추천.")]
    public float contactExitDistance = 0.032f;

    [Tooltip("거리 smoothing. 값이 클수록 반응 빠름. 60~120 추천.")]
    public float distanceSmoothing = 90f;

    [Tooltip("너무 순간적으로 스치기만 한 contact를 막기 위한 최소 유지 시간.")]
    public float minimumContactHoldTime = 0.025f;

    [Tooltip("매 frame bone을 다시 찾습니다. 초기 skeleton 생성이 늦는 경우 true 권장.")]
    public bool resolveBonesEveryFrame = true;

    [Tooltip("OVRHand가 tracked/data valid 상태일 때만 contact를 인정합니다.")]
    public bool requireHandTracked = true;

    [Tooltip("OVRHand data valid일 때만 contact를 인정합니다.")]
    public bool requireDataValid = true;

    [Header("Tap Trigger / Rearm")]
    [Tooltip("contact가 시작되면 1회만 실행하고, release가 안정적으로 된 뒤 재무장합니다.")]
    public bool activateOnlyOnContactStart = true;

    [Tooltip("contact가 끊긴 뒤 이 시간 이상 유지되어야 release로 인정합니다.")]
    public float stableReleaseDelay = 0.12f;

    [Tooltip("연속 실행 방지용 cooldown")]
    public float activationCooldown = 0.18f;

    [Header("UI Activation")]
    public bool activateOnContact = true;

    [Tooltip("true면 Toggle.isOn = !isOn. false면 Toggle.isOn = true.")]
    public bool toggleInsteadOfSetOn = true;

    [Tooltip("ToggleGroup 안에서 off가 바로 다시 on되는 경우 true로 켭니다.")]
    public bool forceToggleGroupAllowSwitchOff = false;

    [Tooltip("Button이면 onClick.Invoke() 호출")]
    public bool invokeButtonOnContact = true;

    [Header("Canvas")]
    public bool forceCanvasWorldCamera = true;

    [Header("Optional Collider / Visual Followers")]
    [Tooltip("ThumbTip, Index joints 위치에 follower sphere collider를 생성합니다. 판정 자체는 거리 기반입니다.")]
    public bool createFollowerColliders = true;

    public bool showFollowerVisuals = true;

    [Tooltip("생성되는 follower collider layer. 기본 0(Default). 필요하면 전용 layer로 바꾸세요.")]
    public int followerLayer = 0;

    public float thumbFollowerRadius = 0.010f;
    public float indexFollowerRadius = 0.012f;

    [Header("Debug")]
    public TMP_Text debugText;
    public bool showDebug = true;
    public bool logActivation = true;
    public bool dumpBoneNamesOnce = false;

    private Transform thumbTip;
    private Transform index1;
    private Transform index2;
    private Transform index3;
    private Transform indexTip;

    private string thumbTipName = "NULL";
    private string index1Name = "NULL";
    private string index2Name = "NULL";
    private string index3Name = "NULL";
    private string indexTipName = "NULL";

    private GameObject thumbFollower;
    private GameObject index1Follower;
    private GameObject index2Follower;
    private GameObject index3Follower;
    private GameObject indexTipFollower;

    private GameObject currentResolvedObject;
    private Toggle currentToggle;
    private Button currentButton;

    private string rawHitName = "None";
    private string resolvedName = "None";
    private string toggleName = "None";
    private string buttonName = "None";
    private string lastAction = "None";
    private string status = "Init";

    private bool bonesReady = false;
    private bool contactActive = false;
    private bool contactStartedThisFrame = false;
    private bool contactEndedThisFrame = false;

    private float contactStartTime = -999f;
    private float rawContactDistance = -1f;
    private float filteredContactDistance = -1f;
    private bool hasFilteredDistance = false;

    private bool tapLocked = false;
    private bool waitingForStableRelease = false;
    private float noContactStartTime = -999f;

    private float lastActivationTime = -999f;
    private int activationCount = 0;

    private bool didDumpBoneNames = false;

    private readonly List<RaycastResult> results = new List<RaycastResult>();

    private void Awake()
    {
        ResolveEventCamera();
        ResolveSkeletonReference();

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
        TryReadMouseManagerCursor();
        ResolveBones();
    }

    private void Update()
    {
        ResetFrameState();

        ResolveEventCamera();
        ResolveSkeletonReference();
        TryReadMouseManagerCursor();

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

        UpdateCustomContactState();

        UpdateDebugText();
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

        contactStartedThisFrame = false;
        contactEndedThisFrame = false;

        status = "No UI hit.";
    }

    private void TryReadMouseManagerCursor()
    {
        if (!useMouseManagerCursor)
            return;

        if (MouseManager.Instance != null && MouseManager.Instance.Cursor != null)
            cursorRect = MouseManager.Instance.Cursor;
    }

    private void ResolveSkeletonReference()
    {
        if (handSkeleton != null)
            return;

        if (ovrHand != null)
        {
            handSkeleton = ovrHand.GetComponent<OVRSkeleton>();

            if (handSkeleton == null)
                handSkeleton = ovrHand.GetComponentInChildren<OVRSkeleton>();

            if (handSkeleton == null)
                handSkeleton = ovrHand.GetComponentInParent<OVRSkeleton>();
        }

        if (handSkeleton == null)
            handSkeleton = GetComponent<OVRSkeleton>();

        if (handSkeleton == null)
            handSkeleton = GetComponentInChildren<OVRSkeleton>();

        if (handSkeleton == null)
            handSkeleton = GetComponentInParent<OVRSkeleton>();
    }

    private void UpdateCustomContactState()
    {
        if (!activateOnContact)
            return;

        if (!IsHandStateReady())
        {
            ForceContactInactive("Hand not ready/tracked.");
            return;
        }

        if (handSkeleton == null)
        {
            ForceContactInactive("handSkeleton is NULL.");
            return;
        }

        if (!handSkeleton.IsInitialized || handSkeleton.Bones == null || handSkeleton.Bones.Count == 0)
        {
            ForceContactInactive("Skeleton not initialized.");
            return;
        }

        if (dumpBoneNamesOnce && !didDumpBoneNames)
        {
            DumpAllBoneNames();
            didDumpBoneNames = true;
        }

        if (resolveBonesEveryFrame || !bonesReady)
            ResolveBones();

        bonesReady = thumbTip != null && indexTip != null;

        if (contactGeometry == ContactGeometry.IndexFingerCapsule)
        {
            // capsule 방식은 중간 joint가 일부 없어도 tip fallback으로 동작하게 둔다.
            bonesReady = thumbTip != null && indexTip != null;
        }

        if (!bonesReady)
        {
            ForceContactInactive("Thumb/Index bones missing.");
            return;
        }

        UpdateFollowerObjects();

        rawContactDistance = ComputeContactDistance();

        if (rawContactDistance < 0f)
        {
            ForceContactInactive("Cannot compute contact distance.");
            return;
        }

        if (!hasFilteredDistance || filteredContactDistance < 0f)
        {
            filteredContactDistance = rawContactDistance;
            hasFilteredDistance = true;
        }
        else
        {
            float t = 1f - Mathf.Exp(-distanceSmoothing * Time.deltaTime);
            filteredContactDistance = Mathf.Lerp(filteredContactDistance, rawContactDistance, t);
        }

        bool previousContact = contactActive;

        if (!contactActive && filteredContactDistance <= contactEnterDistance)
        {
            contactActive = true;
            contactStartTime = Time.time;
        }
        else if (contactActive && filteredContactDistance >= contactExitDistance)
        {
            contactActive = false;
        }

        contactStartedThisFrame = !previousContact && contactActive;
        contactEndedThisFrame = previousContact && !contactActive;

        if (contactActive)
        {
            float heldTime = Time.time - contactStartTime;

            if (heldTime < minimumContactHoldTime)
            {
                status += $"\nContact candidate: {heldTime:F3}/{minimumContactHoldTime:F3}s";
                return;
            }

            HandleContactActive("CustomThumbIndexContact");
        }
        else
        {
            HandleContactInactive("No contact");
        }
    }

    private bool IsHandStateReady()
    {
        if (ovrHand == null)
            return true;

        bool tracked = ovrHand.IsTracked;
        bool dataValid = ovrHand.IsDataValid;

        if (requireHandTracked && !tracked)
            return false;

        if (requireDataValid && !dataValid)
            return false;

        return true;
    }

    private void ForceContactInactive(string reason)
    {
        contactActive = false;
        contactStartTime = -999f;
        rawContactDistance = -1f;
        filteredContactDistance = -1f;
        hasFilteredDistance = false;

        HandleContactInactive(reason);
    }

    private void HandleContactActive(string triggerName)
    {
        noContactStartTime = -999f;
        waitingForStableRelease = false;

        if (tapLocked)
        {
            status += $"\nTap locked. Holding: {triggerName}";
            return;
        }

        if (Time.time - lastActivationTime < activationCooldown)
        {
            status += $"\nTap blocked by cooldown: {triggerName}";
            return;
        }

        tapLocked = true;
        ActivateCurrentTarget(triggerName);
    }

    private void HandleContactInactive(string reason)
    {
        if (!tapLocked)
        {
            status += "\nIdle. " + reason;
            return;
        }

        if (noContactStartTime < 0f)
        {
            noContactStartTime = Time.time;
            waitingForStableRelease = true;
        }

        float elapsed = Time.time - noContactStartTime;

        if (elapsed < stableReleaseDelay)
        {
            status += $"\nWaiting stable release: {elapsed:F2}/{stableReleaseDelay:F2}";
            return;
        }

        tapLocked = false;
        waitingForStableRelease = false;
        noContactStartTime = -999f;

        status += "\nTap released / rearmed.";

        if (logActivation)
            Debug.Log("[CursorCustomThumbIndexContactUIActivator] Tap released / rearmed.");
    }

    private float ComputeContactDistance()
    {
        if (thumbTip == null || indexTip == null)
            return -1f;

        Vector3 p = thumbTip.position;

        if (contactGeometry == ContactGeometry.IndexTipOnly)
            return Vector3.Distance(p, indexTip.position);

        float best = Vector3.Distance(p, indexTip.position);

        // 검지 손가락 polyline: Index1 -> Index2 -> Index3 -> IndexTip
        // 일부 bone이 null이어도 가능한 segment만 사용.
        TryMinSegmentDistance(ref best, p, index1, index2);
        TryMinSegmentDistance(ref best, p, index2, index3);
        TryMinSegmentDistance(ref best, p, index3, indexTip);

        // bone이 중간에 하나씩만 잡히는 SDK/rig도 있어서 point distance fallback도 추가.
        TryMinPointDistance(ref best, p, index1);
        TryMinPointDistance(ref best, p, index2);
        TryMinPointDistance(ref best, p, index3);

        return best;
    }

    private void TryMinSegmentDistance(ref float best, Vector3 p, Transform a, Transform b)
    {
        if (a == null || b == null)
            return;

        float d = DistancePointToSegment(p, a.position, b.position);

        if (d < best)
            best = d;
    }

    private void TryMinPointDistance(ref float best, Vector3 p, Transform t)
    {
        if (t == null)
            return;

        float d = Vector3.Distance(p, t.position);

        if (d < best)
            best = d;
    }

    private float DistancePointToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float denom = Vector3.Dot(ab, ab);

        if (denom < 0.000001f)
            return Vector3.Distance(p, a);

        float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / denom);
        Vector3 closest = a + t * ab;

        return Vector3.Distance(p, closest);
    }

    private void ResolveBones()
    {
        if (handSkeleton == null || handSkeleton.Bones == null)
            return;

        thumbTip = FindBone(out thumbTipName,
            "Hand_ThumbTip",
            "ThumbTip",
            "RightHandThumbTip",
            "LeftHandThumbTip",
            "Body_RightHandThumbTip",
            "Body_LeftHandThumbTip",
            "FullBody_RightHandThumbTip",
            "FullBody_LeftHandThumbTip"
        );

        index1 = FindBone(out index1Name,
            "Hand_Index1",
            "Index1",
            "IndexProximal",
            "IndexProximalPhalanx",
            "RightHandIndex1",
            "LeftHandIndex1",
            "Body_RightHandIndex1",
            "Body_LeftHandIndex1"
        );

        index2 = FindBone(out index2Name,
            "Hand_Index2",
            "Index2",
            "IndexIntermediate",
            "IndexMiddle",
            "IndexIntermediatePhalanx",
            "RightHandIndex2",
            "LeftHandIndex2",
            "Body_RightHandIndex2",
            "Body_LeftHandIndex2"
        );

        index3 = FindBone(out index3Name,
            "Hand_Index3",
            "Index3",
            "IndexDistal",
            "IndexDistalPhalanx",
            "RightHandIndex3",
            "LeftHandIndex3",
            "Body_RightHandIndex3",
            "Body_LeftHandIndex3"
        );

        indexTip = FindBone(out indexTipName,
            "Hand_IndexTip",
            "IndexTip",
            "RightHandIndexTip",
            "LeftHandIndexTip",
            "Body_RightHandIndexTip",
            "Body_LeftHandIndexTip",
            "FullBody_RightHandIndexTip",
            "FullBody_LeftHandIndexTip"
        );

        bonesReady = thumbTip != null && indexTip != null;
    }

    private Transform FindBone(out string foundName, params string[] candidates)
    {
        foundName = "NULL";

        // 1차: side가 있는 이름은 side까지 맞춰서 exact/suffix 우선 탐색
        foreach (var bone in handSkeleton.Bones)
        {
            if (bone == null || bone.Transform == null)
                continue;

            string idName = bone.Id.ToString();
            string transformName = bone.Transform.name;

            if (!SideMatches(idName) || !SideMatches(transformName))
                continue;

            for (int i = 0; i < candidates.Length; i++)
            {
                string c = candidates[i];

                if (NameMatches(idName, c) || NameMatches(transformName, c))
                {
                    foundName = idName;
                    return bone.Transform;
                }
            }
        }

        // 2차: Hand_IndexTip처럼 side가 없는 skeleton fallback
        foreach (var bone in handSkeleton.Bones)
        {
            if (bone == null || bone.Transform == null)
                continue;

            string idName = bone.Id.ToString();
            string transformName = bone.Transform.name;

            for (int i = 0; i < candidates.Length; i++)
            {
                string c = candidates[i];

                if (NameMatches(idName, c) || NameMatches(transformName, c))
                {
                    foundName = idName;
                    return bone.Transform;
                }
            }
        }

        return null;
    }

    private bool NameMatches(string name, string candidate)
    {
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(candidate))
            return false;

        if (name == candidate)
            return true;

        if (name.EndsWith(candidate))
            return true;

        if (name.Contains(candidate))
            return true;

        return false;
    }

    private bool SideMatches(string name)
    {
        if (string.IsNullOrEmpty(name))
            return true;

        bool hasRight = name.Contains("Right");
        bool hasLeft = name.Contains("Left");

        if (!hasRight && !hasLeft)
            return true;

        if (side == BodySide.Right)
            return hasRight;

        return hasLeft;
    }

    private void DumpAllBoneNames()
    {
        if (handSkeleton == null || handSkeleton.Bones == null)
            return;

        Debug.Log("========== OVR Skeleton Bone Names ==========");

        foreach (var bone in handSkeleton.Bones)
        {
            if (bone == null)
                continue;

            string transformName = bone.Transform != null ? bone.Transform.name : "NULL";
            Debug.Log($"Bone ID: {bone.Id}, Transform: {transformName}");
        }

        Debug.Log("=============================================");
    }

    private void UpdateFollowerObjects()
    {
        if (!createFollowerColliders)
            return;

        UpdateFollower(ref thumbFollower, "CustomTap_ThumbTip", thumbTip, thumbFollowerRadius);
        UpdateFollower(ref index1Follower, "CustomTap_Index1", index1, indexFollowerRadius);
        UpdateFollower(ref index2Follower, "CustomTap_Index2", index2, indexFollowerRadius);
        UpdateFollower(ref index3Follower, "CustomTap_Index3", index3, indexFollowerRadius);
        UpdateFollower(ref indexTipFollower, "CustomTap_IndexTip", indexTip, indexFollowerRadius);
    }

    private void UpdateFollower(ref GameObject follower, string name, Transform target, float radius)
    {
        if (target == null)
        {
            if (follower != null)
                follower.SetActive(false);

            return;
        }

        if (follower == null)
            follower = CreateFollower(name, radius);

        follower.SetActive(true);
        follower.transform.position = target.position;
        follower.transform.rotation = target.rotation;
        follower.transform.localScale = Vector3.one * radius * 2f;

        MeshRenderer renderer = follower.GetComponent<MeshRenderer>();
        if (renderer != null)
            renderer.enabled = showFollowerVisuals;
    }

    private GameObject CreateFollower(string name, float radius)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = name;
        go.layer = followerLayer;

        SphereCollider col = go.GetComponent<SphereCollider>();
        if (col != null)
        {
            col.isTrigger = true;
            col.radius = 0.5f;
        }

        Rigidbody rb = go.AddComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.useGravity = false;

        go.transform.localScale = Vector3.one * radius * 2f;

        MeshRenderer renderer = go.GetComponent<MeshRenderer>();
        if (renderer != null)
            renderer.enabled = showFollowerVisuals;

        return go;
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
                Debug.Log("[CursorCustomThumbIndexContactUIActivator] " + lastAction);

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
                Debug.Log("[CursorCustomThumbIndexContactUIActivator] " + lastAction);

            return;
        }

        if (currentButton != null)
        {
            if (invokeButtonOnContact)
                currentButton.onClick.Invoke();

            currentButton.Select();

            activationCount++;
            lastActivationTime = Time.time;

            lastAction = $"Button clicked: {currentButton.name}, trigger={triggerName}";
            status = lastAction;

            if (logActivation)
                Debug.Log("[CursorCustomThumbIndexContactUIActivator] " + lastAction);

            return;
        }

        lastAction = $"Cursor hit {currentResolvedObject.name}, but no Toggle/Button.";
        status = lastAction;

        if (logActivation)
            Debug.Log("[CursorCustomThumbIndexContactUIActivator] " + lastAction);
    }

    public void ForceRearmTap()
    {
        tapLocked = false;
        waitingForStableRelease = false;
        noContactStartTime = -999f;
        contactStartTime = -999f;

        contactActive = false;
        contactStartedThisFrame = false;
        contactEndedThisFrame = false;

        hasFilteredDistance = false;
        rawContactDistance = -1f;
        filteredContactDistance = -1f;

        if (logActivation)
            Debug.Log("[CursorCustomThumbIndexContactUIActivator] Force rearmed.");
    }

    public void SetContactThresholds(float enterDistanceMeters, float exitDistanceMeters)
    {
        contactEnterDistance = Mathf.Max(0.001f, enterDistanceMeters);
        contactExitDistance = Mathf.Max(contactEnterDistance + 0.001f, exitDistanceMeters);
        ForceRearmTap();
    }

    public bool IsContactActive()
    {
        return contactActive;
    }

    public float GetFilteredContactDistance()
    {
        return filteredContactDistance;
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
            "<b>Custom Thumb-Index Contact UI Activator</b>\n\n" +

            $"Cursor: {(cursorRect != null ? cursorRect.name : "NULL")}\n" +
            $"Screen Point: {screenPoint}\n" +
            $"Event Camera: {(eventCamera != null ? eventCamera.name : "NULL")}\n" +
            $"GraphicRaycasters: {(graphicRaycasters != null ? graphicRaycasters.Count : 0)}\n\n" +

            "<b>Hand / Skeleton</b>\n" +
            $"OVRHand: {(ovrHand != null ? ovrHand.name : "NULL")}\n" +
            $"Tracked: {(ovrHand != null ? ovrHand.IsTracked.ToString() : "No OVRHand")}\n" +
            $"Data Valid: {(ovrHand != null ? ovrHand.IsDataValid.ToString() : "No OVRHand")}\n" +
            $"Hand Skeleton: {(handSkeleton != null ? handSkeleton.name : "NULL")}\n" +
            $"Skeleton Initialized: {(handSkeleton != null ? handSkeleton.IsInitialized.ToString() : "NULL")}\n\n" +

            "<b>Bones</b>\n" +
            $"Bones Ready: {bonesReady}\n" +
            $"ThumbTip: {thumbTipName}\n" +
            $"Index1: {index1Name}\n" +
            $"Index2: {index2Name}\n" +
            $"Index3: {index3Name}\n" +
            $"IndexTip: {indexTipName}\n\n" +

            "<b>Contact</b>\n" +
            $"Geometry: {contactGeometry}\n" +
            $"Raw Distance: {DistanceText(rawContactDistance)}\n" +
            $"Filtered Distance: {DistanceText(filteredContactDistance)}\n" +
            $"Enter / Exit: {contactEnterDistance:F3} / {contactExitDistance:F3} m\n" +
            $"Contact Active: {contactActive}\n" +
            $"Started This Frame: {contactStartedThisFrame}\n" +
            $"Ended This Frame: {contactEndedThisFrame}\n" +
            $"Contact Held: {(contactStartTime > 0f ? (Time.time - contactStartTime).ToString("F3") : "-")} s\n\n" +

            "<b>Lock / Rearm</b>\n" +
            $"Tap Locked: {tapLocked}\n" +
            $"Waiting Stable Release: {waitingForStableRelease}\n" +
            $"Stable Release Delay: {stableReleaseDelay:F2}\n" +
            $"No Contact Duration: {(noContactStartTime > 0f ? (Time.time - noContactStartTime).ToString("F2") : "-")}\n\n" +

            "<b>UI Hit</b>\n" +
            $"Raw Hit: {rawHitName}\n" +
            $"Resolved: {resolvedName}\n" +
            $"Toggle: {toggleName}\n" +
            $"Button: {buttonName}\n\n" +

            $"Activation Cooldown: {activationCooldown:F2}\n" +
            $"Activation Count: {activationCount}\n\n" +
            $"Last Action: {lastAction}\n\n" +
            $"Status: {status}";
    }

    private string DistanceText(float d)
    {
        return d < 0f ? "NULL" : $"{d:F3} m";
    }
}