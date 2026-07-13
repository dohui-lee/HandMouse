using System.Collections.Generic;
using UnityEngine;

public class FittsLayoutGenerator : MonoBehaviour
{
    [Header("UI")]
    public RectTransform targetWindow;
    public RectTransform targetPrefab;

    [Header("Options")]
    public bool clearOldTargets = true;
    public bool warnIfOutsideWindow = true;
    public string generatedPrefix = "FITTS_";

    private readonly List<RectTransform> spawnedTargets = new List<RectTransform>();

    // =========================
    // Public API: Visual Degree
    // =========================

    public List<RectTransform> GenerateVisualDegreeLayout(
        float amplitudeDeg,
        float targetWidthDeg,
        float pixelsPerDegree,
        int directionCount,
        bool includeCenterStartTarget = true,
        float startAngleDeg = 0f)
    {
        List<float> autoDirections = MakeEvenDirections(directionCount, startAngleDeg);

        return GenerateVisualDegreeLayout(
            amplitudeDeg,
            targetWidthDeg,
            pixelsPerDegree,
            autoDirections,
            includeCenterStartTarget
        );
    }

    public List<RectTransform> GenerateVisualDegreeLayout(
        float amplitudeDeg,
        float targetWidthDeg,
        float pixelsPerDegree,
        List<float> directionAnglesDeg,
        bool includeCenterStartTarget = true)
    {
        float amplitudePx = amplitudeDeg * pixelsPerDegree;
        float targetWidthPx = targetWidthDeg * pixelsPerDegree;

        return GeneratePixelLayout(
            amplitudePx,
            targetWidthPx,
            directionAnglesDeg,
            includeCenterStartTarget
        );
    }

    // =========================
    // Public API: Pixels
    // =========================

    public List<RectTransform> GeneratePixelLayout(
        float amplitudePx,
        float targetWidthPx,
        int directionCount,
        bool includeCenterStartTarget = true,
        float startAngleDeg = 0f)
    {
        List<float> autoDirections = MakeEvenDirections(directionCount, startAngleDeg);

        return GeneratePixelLayout(
            amplitudePx,
            targetWidthPx,
            autoDirections,
            includeCenterStartTarget
        );
    }

    public List<RectTransform> GeneratePixelLayout(
        float amplitudePx,
        float targetWidthPx,
        List<float> directionAnglesDeg,
        bool includeCenterStartTarget = true)
    {
        if (targetWindow == null)
            targetWindow = GetComponent<RectTransform>();

        if (targetWindow == null || targetPrefab == null)
        {
            Debug.LogError("[FittsLayoutGenerator] targetWindow / targetPrefab 연결 필요");
            return spawnedTargets;
        }

        if (clearOldTargets)
            ClearTargets();

        if (directionAnglesDeg == null || directionAnglesDeg.Count == 0)
        {
            Debug.LogError("[FittsLayoutGenerator] directionAnglesDeg가 비어 있음");
            return spawnedTargets;
        }

        if (includeCenterStartTarget)
        {
            RectTransform center = CreateTarget("Start_Center", targetWidthPx);
            center.anchoredPosition = Vector2.zero;
        }

        for (int i = 0; i < directionAnglesDeg.Count; i++)
        {
            float angleDeg = NormalizeAngle(directionAnglesDeg[i]);
            float theta = angleDeg * Mathf.Deg2Rad;

            Vector2 pos = new Vector2(
                Mathf.Cos(theta) * amplitudePx,
                Mathf.Sin(theta) * amplitudePx
            );

            RectTransform target = CreateTarget(
                $"Target_{i}_{Mathf.RoundToInt(angleDeg)}deg",
                targetWidthPx
            );

            target.anchoredPosition = pos;

            if (warnIfOutsideWindow)
                CheckTargetInsideWindow(target, pos, targetWidthPx);
        }

        float id = CalculateID(amplitudePx, targetWidthPx);

        Debug.Log(
            $"[FittsLayoutGenerator] Generated Layout\n" +
            $"A={amplitudePx:F1}px, W={targetWidthPx:F1}px, ID={id:F2}\n" +
            $"Directions={directionAnglesDeg.Count}"
        );

        return spawnedTargets;
    }

    public List<RectTransform> GetSpawnedTargets()
    {
        return spawnedTargets;
    }

    public float CalculateID(float amplitudePx, float targetWidthPx)
    {
        if (targetWidthPx <= 0.0001f)
            return 0f;

        return Mathf.Log((amplitudePx / targetWidthPx) + 1f, 2f);
    }

    // =========================
    // Internal
    // =========================

    private List<float> MakeEvenDirections(int directionCount, float startAngleDeg = 0f)
    {
        List<float> directions = new List<float>();

        int count = Mathf.Max(1, directionCount);

        for (int i = 0; i < count; i++)
        {
            float angle = startAngleDeg + i * 360f / count;
            directions.Add(NormalizeAngle(angle));
        }

        return directions;
    }

    private RectTransform CreateTarget(string targetName, float widthPixels)
    {
        RectTransform target = Instantiate(targetPrefab, targetWindow);
        target.name = generatedPrefix + targetName;

        target.anchorMin = new Vector2(0.5f, 0.5f);
        target.anchorMax = new Vector2(0.5f, 0.5f);
        target.pivot = new Vector2(0.5f, 0.5f);

        target.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, widthPixels);
        target.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, widthPixels);

        target.gameObject.SetActive(true);

        StretchChildrenToFill(target);

        spawnedTargets.Add(target);
        return target;
    }

    private void StretchChildrenToFill(RectTransform parent)
    {
        for (int i = 0; i < parent.childCount; i++)
        {
            RectTransform child = parent.GetChild(i) as RectTransform;

            if (child == null)
                continue;

            child.anchorMin = Vector2.zero;
            child.anchorMax = Vector2.one;
            child.offsetMin = Vector2.zero;
            child.offsetMax = Vector2.zero;
            child.pivot = new Vector2(0.5f, 0.5f);
        }
    }

    private void CheckTargetInsideWindow(RectTransform target, Vector2 pos, float widthPixels)
    {
        Rect rect = targetWindow.rect;
        float halfW = widthPixels * 0.5f;

        bool outside =
            pos.x - halfW < rect.xMin ||
            pos.x + halfW > rect.xMax ||
            pos.y - halfW < rect.yMin ||
            pos.y + halfW > rect.yMax;

        if (outside)
        {
            Debug.LogWarning(
                $"[FittsLayoutGenerator] {target.name} may be outside targetWindow. " +
                $"pos={pos}, W={widthPixels:F1}, window={rect}"
            );
        }
    }

    private float NormalizeAngle(float angle)
    {
        angle %= 360f;

        if (angle < 0f)
            angle += 360f;

        return angle;
    }

    [ContextMenu("Clear Fitts Layout")]
    public void ClearTargets()
    {
        spawnedTargets.Clear();

        if (targetWindow == null)
            targetWindow = GetComponent<RectTransform>();

        if (targetWindow == null)
            return;

        for (int i = targetWindow.childCount - 1; i >= 0; i--)
        {
            Transform child = targetWindow.GetChild(i);

            if (child == null)
                continue;

            if (!child.name.StartsWith(generatedPrefix))
                continue;

            if (Application.isPlaying)
                Destroy(child.gameObject);
            else
                DestroyImmediate(child.gameObject);
        }
    }
}