using System.Collections.Generic;
using UnityEngine;

public class OVRBodyExactJointVisualizer : MonoBehaviour
{
    [Header("Required")]
    public OVRSkeleton bodySkeleton;

    [Header("Marker")]
    public float sphereScale = 0.025f;

    [Header("Debug")]
    public bool logStatus = true;
    public float logInterval = 1.0f;

    private readonly Dictionary<OVRSkeleton.BoneId, GameObject> markers = new();

    private float nextLogTime = 0f;

    private void Awake()
    {
        if (bodySkeleton == null)
            bodySkeleton = GetComponent<OVRSkeleton>();
    }

    private void LateUpdate()
    {
        if (bodySkeleton == null)
        {
            LogEverySecond("bodySkeleton is NULL.");
            return;
        }

        if (!bodySkeleton.IsInitialized)
        {
            LogEverySecond("OVRSkeleton is NOT initialized yet.");
            return;
        }

        if (bodySkeleton.Bones == null || bodySkeleton.Bones.Count == 0)
        {
            LogEverySecond("OVRSkeleton.Bones is null or empty.");
            return;
        }

        UpdateRoleMarker(OVRSkeleton.BoneId.Body_RightShoulder, Color.yellow);
        UpdateRoleMarker(OVRSkeleton.BoneId.Body_RightArmUpper, new Color(1f, 0.5f, 0f, 1f));
        UpdateRoleMarker(OVRSkeleton.BoneId.Body_RightArmLower, Color.cyan);
        UpdateRoleMarker(OVRSkeleton.BoneId.Body_RightHandWristTwist, Color.green);
        UpdateRoleMarker(OVRSkeleton.BoneId.Body_RightHandPalm, Color.magenta);

        if (logStatus && Time.time >= nextLogTime)
        {
            Debug.Log("[OVRBodyExactJointVisualizer] updated exact right-arm role markers.");
            nextLogTime = Time.time + logInterval;
        }
    }

    private void UpdateRoleMarker(OVRSkeleton.BoneId targetId, Color color)
    {
        Transform boneTransform = FindBoneTransform(targetId);

        if (boneTransform == null)
        {
            if (markers.TryGetValue(targetId, out GameObject missingMarker) && missingMarker != null)
                missingMarker.SetActive(false);

            return;
        }

        GameObject marker = GetOrCreateMarker(targetId, color);
        marker.SetActive(true);
        marker.transform.position = boneTransform.position;
        marker.transform.rotation = boneTransform.rotation;
        marker.transform.localScale = Vector3.one * sphereScale;
    }

    private Transform FindBoneTransform(OVRSkeleton.BoneId targetId)
    {
        foreach (var bone in bodySkeleton.Bones)
        {
            if (bone == null || bone.Transform == null)
                continue;

            if (bone.Id == targetId)
                return bone.Transform;
        }

        return null;
    }

    private GameObject GetOrCreateMarker(OVRSkeleton.BoneId targetId, Color color)
    {
        if (markers.TryGetValue(targetId, out GameObject existing) && existing != null)
            return existing;

        GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        marker.name = "EXACT_BODY_MARKER_" + targetId;

        Collider col = marker.GetComponent<Collider>();
        if (col != null)
            Destroy(col);

        Renderer renderer = marker.GetComponent<Renderer>();
        if (renderer != null)
        {
            Shader shader = Shader.Find("Sprites/Default");

            if (shader == null)
                shader = Shader.Find("Universal Render Pipeline/Unlit");

            if (shader == null)
                shader = Shader.Find("Unlit/Color");

            renderer.material = new Material(shader);

            if (renderer.material.HasProperty("_Color"))
                renderer.material.SetColor("_Color", color);

            if (renderer.material.HasProperty("_BaseColor"))
                renderer.material.SetColor("_BaseColor", color);
        }

        markers[targetId] = marker;
        return marker;
    }

    private void LogEverySecond(string msg)
    {
        if (!logStatus)
            return;

        if (Time.time >= nextLogTime)
        {
            Debug.LogWarning("[OVRBodyExactJointVisualizer] " + msg);
            nextLogTime = Time.time + logInterval;
        }
    }
}