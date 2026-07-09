using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class FittsLayoutGenerator : MonoBehaviour
{
    [Header("UI")]
    public RectTransform targetWindow;
    public RectTransform targetPrefab;

    [Header("Fitts Parameters")]
    public float amplitudePixels = 400f;   // A
    public float targetWidthPixels = 64f;  // W
    public int directionCount = 8;

    [Header("Options")]
    public bool includeCenterStartTarget = true;
    public bool clearOldTargets = true;

    private readonly List<RectTransform> spawnedTargets = new List<RectTransform>();

    private void Start()
    {
        GenerateLayout();
    }

    [ContextMenu("Generate Fitts Layout")]
    public void GenerateLayout()
    {
        if (targetWindow == null || targetPrefab == null)
        {
            Debug.LogError("[FittsLayoutGenerator] targetWindow / targetPrefab 연결 필요");
            return;
        }

        if (clearOldTargets)
            ClearTargets();

        if (includeCenterStartTarget)
        {
            RectTransform center = CreateTarget("Start_Center");
            center.anchoredPosition = Vector2.zero;
        }

        for (int i = 0; i < directionCount; i++)
        {
            float theta = i * Mathf.PI * 2f / directionCount;

            Vector2 pos = new Vector2(
                Mathf.Cos(theta) * amplitudePixels,
                Mathf.Sin(theta) * amplitudePixels
            );

            RectTransform target = CreateTarget($"Target_{i}_{Mathf.RoundToInt(theta * Mathf.Rad2Deg)}deg");
            target.anchoredPosition = pos;
        }

        float id = Mathf.Log((amplitudePixels / targetWidthPixels) + 1f, 2f);
        Debug.Log($"Fitts Layout Generated: A={amplitudePixels}, W={targetWidthPixels}, ID={id:F2}");
    }

    private RectTransform CreateTarget(string targetName)
    {
        RectTransform target = Instantiate(targetPrefab, targetWindow);
        target.name = targetName;

        target.anchorMin = new Vector2(0.5f, 0.5f);
        target.anchorMax = new Vector2(0.5f, 0.5f);
        target.pivot = new Vector2(0.5f, 0.5f);

        target.sizeDelta = new Vector2(targetWidthPixels, targetWidthPixels);
        target.gameObject.SetActive(true);

        spawnedTargets.Add(target);
        return target;
    }

    private void ClearTargets()
    {
        for (int i = spawnedTargets.Count - 1; i >= 0; i--)
        {
            if (spawnedTargets[i] != null)
                DestroyImmediate(spawnedTargets[i].gameObject);
        }

        spawnedTargets.Clear();
    }
}