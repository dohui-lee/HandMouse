using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Draws the 2D trajectory of the current UI cursor inside targetWindow.
/// 
/// Intended use:
/// - Attach this to any GameObject.
/// - It automatically reads MouseManager.Instance.Cursor / TargetWindow when available.
/// - It samples cursorRect.anchoredPosition and leaves small UI dots under targetWindow.
/// - No keyboard input.
/// 
/// Public methods for XR/UI events:
/// - StartRecording()
/// - StopRecording()
/// - SetRecording(bool)
/// - ClearTrail()
/// </summary>
public class UICursorTrajectoryDrawer : MonoBehaviour
{
    [Header("Target UI")]
    [Tooltip("비워두면 MouseManager.Instance.TargetWindow에서 자동 할당")]
    public RectTransform targetWindow;

    [Tooltip("비워두면 MouseManager.Instance.Cursor에서 자동 할당")]
    public RectTransform cursorRect;

    [Tooltip("Start/LateUpdate에서 MouseManager.Instance.Cursor / TargetWindow를 자동으로 읽어옵니다.")]
    public bool useMouseManagerReferences = true;

    [Header("Recording")]
    public bool recordOnStart = true;
    public bool isRecording = true;

    [Tooltip("몇 초마다 점을 찍을지")]
    public float sampleInterval = 0.025f;

    [Tooltip("cursor가 이 거리 이상 움직였을 때만 새 점 추가. 0이면 시간 기준으로 계속 추가")]
    public float minDistancePixels = 2.0f;

    [Tooltip("최대 점 개수. 오래된 점부터 삭제")]
    public int maxTrailDots = 600;

    [Header("Visual")]
    public Vector2 dotSize = new Vector2(6f, 6f);
    public Color dotColor = new Color(1f, 0.2f, 1f, 0.55f);

    [Tooltip("true면 원형 dot sprite를 런타임 생성. false면 Image 사각형 dot")]
    public bool useCircleDot = true;

    [Tooltip("최근 점일수록 진하게 보이게 alpha를 갱신")]
    public bool fadeOldDots = true;

    [Range(0f, 1f)]
    public float oldestAlphaMultiplier = 0.15f;

    [Header("Debug")]
    public bool logStatus = true;
    public float logInterval = 1.0f;

    private readonly List<GameObject> trailDots = new List<GameObject>();

    private Sprite circleSprite;
    private float nextSampleTime;
    private float nextLogTime;

    private bool hasLastSample;
    private Vector2 lastSamplePos;

    private void Start()
    {
        TryReadMouseManagerReferences();

        if (recordOnStart)
            StartRecording();
        else
            StopRecording();
    }

    private void LateUpdate()
    {
        TryReadMouseManagerReferences();

        if (targetWindow == null || cursorRect == null)
        {
            LogEvery("Waiting for targetWindow / cursorRect.");
            return;
        }

        if (!isRecording)
            return;

        if (Time.time < nextSampleTime)
            return;

        nextSampleTime = Time.time + Mathf.Max(0.001f, sampleInterval);

        Vector2 currentPos = cursorRect.anchoredPosition;

        if (hasLastSample && minDistancePixels > 0f)
        {
            float dist = Vector2.Distance(currentPos, lastSamplePos);

            if (dist < minDistancePixels)
                return;
        }

        AddTrailDot(currentPos);
        lastSamplePos = currentPos;
        hasLastSample = true;
    }

    private void TryReadMouseManagerReferences()
    {
        if (!useMouseManagerReferences)
            return;

        if (MouseManager.Instance != null &&
            MouseManager.Instance.Cursor != null &&
            MouseManager.Instance.TargetWindow != null)
        {
            cursorRect = MouseManager.Instance.Cursor;
            targetWindow = MouseManager.Instance.TargetWindow;
        }
    }

    public void StartRecording()
    {
        isRecording = true;
        hasLastSample = false;
        nextSampleTime = 0f;

        if (logStatus)
            Debug.Log("[UICursorTrajectoryDrawer] Recording started.");
    }

    public void StopRecording()
    {
        isRecording = false;

        if (logStatus)
            Debug.Log("[UICursorTrajectoryDrawer] Recording stopped.");
    }

    public void SetRecording(bool value)
    {
        if (value)
            StartRecording();
        else
            StopRecording();
    }

    public void ClearTrail()
    {
        for (int i = 0; i < trailDots.Count; i++)
        {
            if (trailDots[i] != null)
                Destroy(trailDots[i]);
        }

        trailDots.Clear();
        hasLastSample = false;

        if (logStatus)
            Debug.Log("[UICursorTrajectoryDrawer] Trail cleared.");
    }

    private void AddTrailDot(Vector2 anchoredPos)
    {
        if (targetWindow == null)
            return;

        GameObject obj = new GameObject("CURSOR_TRAJECTORY_DOT");
        obj.transform.SetParent(targetWindow, false);

        RectTransform rect = obj.AddComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = dotSize;
        rect.anchoredPosition = anchoredPos;

        Image image = obj.AddComponent<Image>();
        image.color = dotColor;
        image.raycastTarget = false;

        if (useCircleDot)
            image.sprite = GetCircleSprite();

        trailDots.Add(obj);

        while (trailDots.Count > maxTrailDots)
        {
            GameObject old = trailDots[0];
            trailDots.RemoveAt(0);

            if (old != null)
                Destroy(old);
        }

        if (fadeOldDots)
            UpdateDotAlphaGradient();

        if (cursorRect != null)
            cursorRect.SetAsLastSibling();
    }

    private void UpdateDotAlphaGradient()
    {
        int count = trailDots.Count;

        if (count <= 0)
            return;

        for (int i = 0; i < count; i++)
        {
            GameObject obj = trailDots[i];

            if (obj == null)
                continue;

            Image image = obj.GetComponent<Image>();

            if (image == null)
                continue;

            float t = count <= 1 ? 1f : i / (float)(count - 1);
            float alphaScale = Mathf.Lerp(oldestAlphaMultiplier, 1f, t);

            Color c = dotColor;
            c.a *= alphaScale;
            image.color = c;
        }
    }

    private Sprite GetCircleSprite()
    {
        if (circleSprite != null)
            return circleSprite;

        const int size = 32;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.name = "Runtime_Circle_Dot_Sprite_Texture";

        Vector2 center = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
        float radius = (size - 1) * 0.5f;
        float feather = 1.5f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x, y), center);
                float a = Mathf.Clamp01((radius - d) / feather);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        }

        tex.Apply();

        circleSprite = Sprite.Create(
            tex,
            new Rect(0f, 0f, size, size),
            new Vector2(0.5f, 0.5f),
            100f
        );

        circleSprite.name = "Runtime_Circle_Dot_Sprite";

        return circleSprite;
    }

    private void LogEvery(string message)
    {
        if (!logStatus)
            return;

        if (Time.time < nextLogTime)
            return;

        nextLogTime = Time.time + Mathf.Max(0.1f, logInterval);
        Debug.Log("[UICursorTrajectoryDrawer] " + message);
    }
}
