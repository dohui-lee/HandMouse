using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

public class FittsTrialDataLogger : MonoBehaviour
{
    [Header("Study Info")]
    public string participantId = "P00";
    public string techniqueName = "MouseLike";
    public string conditionName = "Task1_Fitts";

    [Header("Pointer")]
    [Tooltip("커서 RectTransform. 비워두면 pathLength 등 pointer 기반 값은 0 또는 fallback으로 저장됨.")]
    public RectTransform cursorRect;

    [Header("Save Options")]
    public string outputPrefix = "FittsTask1";
    public bool saveFrameSamples = false;

    private readonly List<TrialSummary> trialSummaries = new List<TrialSummary>();
    private readonly List<FrameSample> frameSamples = new List<FrameSample>();

    private TrialSummary currentTrial;
    private bool isRecording = false;
    private Vector2 lastPointerPos;
    private bool hasLastPointer = false;

    [Serializable]
    private class TrialSummary
    {
        public string participantId;
        public string techniqueName;
        public string conditionName;

        public int trialIndex;
        public int selectionIndex;
        public int fromTargetIndex;
        public int toTargetIndex;

        public bool isWarmup;
        public bool success;

        public float configuredAmplitudeDeg;
        public float configuredWidthDeg;

        public float actualAmplitudePx;
        public float actualAmplitudeDeg;

        public float targetWidthPx;
        public float targetWidthDeg;

        public float id;
        public float movementTime;
        public float throughput;

        public Vector2 startPosPx;
        public Vector2 targetPosPx;
        public Vector2 endpointPx;

        public float endpointErrorPx;
        public float endpointErrorDeg;

        public float pathLengthPx;
        public float maxOvershootPx;
        public float maxPerpendicularDeviationPx;

        public float startTime;
        public float endTime;
    }

    [Serializable]
    private class FrameSample
    {
        public int trialIndex;
        public float timeFromTrialStart;
        public float absoluteTime;
        public float pointerX;
        public float pointerY;
        public float targetX;
        public float targetY;
    }

    public void BeginSession(string participant, string technique, string condition)
    {
        participantId = participant;
        techniqueName = technique;
        conditionName = condition;

        trialSummaries.Clear();
        frameSamples.Clear();

        isRecording = false;
        currentTrial = null;
        hasLastPointer = false;

        Debug.Log($"[FittsTrialDataLogger] Session started: {participantId}, {techniqueName}, {conditionName}");
    }

    public void BeginTrial(
        int trialIndex,
        int selectionIndex,
        int fromTargetIndex,
        int toTargetIndex,
        Vector2 startPosPx,
        Vector2 targetPosPx,
        float configuredAmplitudeDeg,
        float configuredWidthDeg,
        float actualAmplitudePx,
        float actualAmplitudeDeg,
        float targetWidthPx,
        float targetWidthDeg,
        bool isWarmup)
    {
        if (isRecording)
            EndTrial(false);

        float id = CalculateID(actualAmplitudePx, targetWidthPx);

        currentTrial = new TrialSummary
        {
            participantId = participantId,
            techniqueName = techniqueName,
            conditionName = conditionName,

            trialIndex = trialIndex,
            selectionIndex = selectionIndex,
            fromTargetIndex = fromTargetIndex,
            toTargetIndex = toTargetIndex,

            isWarmup = isWarmup,
            success = false,

            configuredAmplitudeDeg = configuredAmplitudeDeg,
            configuredWidthDeg = configuredWidthDeg,

            actualAmplitudePx = actualAmplitudePx,
            actualAmplitudeDeg = actualAmplitudeDeg,

            targetWidthPx = targetWidthPx,
            targetWidthDeg = targetWidthDeg,

            id = id,

            startPosPx = startPosPx,
            targetPosPx = targetPosPx,

            pathLengthPx = 0f,
            maxOvershootPx = 0f,
            maxPerpendicularDeviationPx = 0f,

            startTime = Time.time
        };

        isRecording = true;

        lastPointerPos = GetCurrentPointerPositionOr(startPosPx);
        hasLastPointer = cursorRect != null;

        SampleFrame();

        Debug.Log(
            $"[FittsTrialDataLogger] Begin Trial {trialIndex} | " +
            $"from={fromTargetIndex}, to={toTargetIndex}, " +
            $"A_actual={actualAmplitudeDeg:F2}deg, W={targetWidthDeg:F2}deg, ID={id:F2}, warmup={isWarmup}"
        );
    }

    private void Update()
    {
        if (!isRecording || currentTrial == null)
            return;

        SampleFrame();
    }

    private void SampleFrame()
    {
        if (currentTrial == null || cursorRect == null)
            return;

        Vector2 pointer = cursorRect.anchoredPosition;

        if (hasLastPointer)
            currentTrial.pathLengthPx += Vector2.Distance(lastPointerPos, pointer);

        lastPointerPos = pointer;
        hasLastPointer = true;

        Vector2 movement = currentTrial.targetPosPx - currentTrial.startPosPx;
        float movementLength = movement.magnitude;

        if (movementLength > 0.0001f)
        {
            Vector2 dir = movement / movementLength;
            Vector2 fromStart = pointer - currentTrial.startPosPx;

            float projection = Vector2.Dot(fromStart, dir);
            float overshoot = Mathf.Max(0f, projection - movementLength);

            float perpendicular = Mathf.Abs(fromStart.x * dir.y - fromStart.y * dir.x);

            currentTrial.maxOvershootPx = Mathf.Max(currentTrial.maxOvershootPx, overshoot);
            currentTrial.maxPerpendicularDeviationPx = Mathf.Max(currentTrial.maxPerpendicularDeviationPx, perpendicular);
        }

        if (saveFrameSamples)
        {
            frameSamples.Add(new FrameSample
            {
                trialIndex = currentTrial.trialIndex,
                timeFromTrialStart = Time.time - currentTrial.startTime,
                absoluteTime = Time.time,
                pointerX = pointer.x,
                pointerY = pointer.y,
                targetX = currentTrial.targetPosPx.x,
                targetY = currentTrial.targetPosPx.y
            });
        }
    }

    public void EndTrial(bool success)
    {
        if (!isRecording || currentTrial == null)
            return;

        currentTrial.endTime = Time.time;
        currentTrial.movementTime = currentTrial.endTime - currentTrial.startTime;
        currentTrial.success = success;

        currentTrial.endpointPx = GetCurrentPointerPositionOr(currentTrial.targetPosPx);
        currentTrial.endpointErrorPx = Vector2.Distance(currentTrial.endpointPx, currentTrial.targetPosPx);

        if (currentTrial.targetWidthDeg > 0.0001f && currentTrial.targetWidthPx > 0.0001f)
        {
            float pixelsPerDegree = currentTrial.targetWidthPx / currentTrial.targetWidthDeg;
            currentTrial.endpointErrorDeg = currentTrial.endpointErrorPx / pixelsPerDegree;
        }

        if (currentTrial.movementTime > 0.0001f)
            currentTrial.throughput = currentTrial.id / currentTrial.movementTime;

        trialSummaries.Add(currentTrial);

        Debug.Log(
            $"[FittsTrialDataLogger] End Trial {currentTrial.trialIndex} | " +
            $"MT={currentTrial.movementTime:F3}s, TP={currentTrial.throughput:F2}, " +
            $"path={currentTrial.pathLengthPx:F1}px, error={currentTrial.endpointErrorPx:F1}px"
        );

        isRecording = false;
        currentTrial = null;
        hasLastPointer = false;
    }

    public void EndSessionAndSave()
    {
        if (isRecording)
            EndTrial(false);

        SaveSummaryCsv();

        if (saveFrameSamples)
            SaveFrameCsv();
    }

    public Vector2 GetCurrentPointerPositionOr(Vector2 fallback)
    {
        if (cursorRect != null)
            return cursorRect.anchoredPosition;

        return fallback;
    }

    private float CalculateID(float amplitudePx, float widthPx)
    {
        if (widthPx <= 0.0001f)
            return 0f;

        return Mathf.Log((amplitudePx / widthPx) + 1f, 2f);
    }

    private void SaveSummaryCsv()
    {
        string safeTechnique = MakeSafeFileName(techniqueName);
        string fileName = $"{outputPrefix}_{participantId}_{safeTechnique}_{DateTime.Now:yyyyMMdd_HHmmss}_summary.csv";
        string path = Path.Combine(Application.persistentDataPath, fileName);

        using (StreamWriter sw = new StreamWriter(path))
        {
            sw.WriteLine(
                "participantId,techniqueName,conditionName,trialIndex,selectionIndex,fromTargetIndex,toTargetIndex,isWarmup,success," +
                "configuredAmplitudeDeg,configuredWidthDeg,actualAmplitudePx,actualAmplitudeDeg,targetWidthPx,targetWidthDeg,ID,movementTime,throughput," +
                "startX,startY,targetX,targetY,endpointX,endpointY,endpointErrorPx,endpointErrorDeg,pathLengthPx,maxOvershootPx,maxPerpendicularDeviationPx,startTime,endTime"
            );

            foreach (TrialSummary t in trialSummaries)
            {
                sw.WriteLine(string.Join(",",
                    Escape(t.participantId),
                    Escape(t.techniqueName),
                    Escape(t.conditionName),
                    t.trialIndex,
                    t.selectionIndex,
                    t.fromTargetIndex,
                    t.toTargetIndex,
                    t.isWarmup,
                    t.success,
                    F(t.configuredAmplitudeDeg),
                    F(t.configuredWidthDeg),
                    F(t.actualAmplitudePx),
                    F(t.actualAmplitudeDeg),
                    F(t.targetWidthPx),
                    F(t.targetWidthDeg),
                    F(t.id),
                    F(t.movementTime),
                    F(t.throughput),
                    F(t.startPosPx.x),
                    F(t.startPosPx.y),
                    F(t.targetPosPx.x),
                    F(t.targetPosPx.y),
                    F(t.endpointPx.x),
                    F(t.endpointPx.y),
                    F(t.endpointErrorPx),
                    F(t.endpointErrorDeg),
                    F(t.pathLengthPx),
                    F(t.maxOvershootPx),
                    F(t.maxPerpendicularDeviationPx),
                    F(t.startTime),
                    F(t.endTime)
                ));
            }
        }

        Debug.Log($"[FittsTrialDataLogger] Summary CSV saved: {path}");
    }

    private void SaveFrameCsv()
    {
        string safeTechnique = MakeSafeFileName(techniqueName);
        string fileName = $"{outputPrefix}_{participantId}_{safeTechnique}_{DateTime.Now:yyyyMMdd_HHmmss}_frames.csv";
        string path = Path.Combine(Application.persistentDataPath, fileName);

        using (StreamWriter sw = new StreamWriter(path))
        {
            sw.WriteLine("trialIndex,timeFromTrialStart,absoluteTime,pointerX,pointerY,targetX,targetY");

            foreach (FrameSample s in frameSamples)
            {
                sw.WriteLine(string.Join(",",
                    s.trialIndex,
                    F(s.timeFromTrialStart),
                    F(s.absoluteTime),
                    F(s.pointerX),
                    F(s.pointerY),
                    F(s.targetX),
                    F(s.targetY)
                ));
            }
        }

        Debug.Log($"[FittsTrialDataLogger] Frame CSV saved: {path}");
    }

    private string F(float value)
    {
        return value.ToString("F6", CultureInfo.InvariantCulture);
    }

    private string Escape(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "";

        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private string MakeSafeFileName(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "Unknown";

        foreach (char c in Path.GetInvalidFileNameChars())
            value = value.Replace(c, '_');

        return value;
    }
}