using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class Study1Manager : MonoBehaviour
{
    public static Study1Manager Instance;

    [Header("Study Info")]
    public string participantId = "P00";
    public string techniqueName = "MouseLike";
    public string conditionName = "Task1_Fitts";

    [Header("References")]
    public FittsLayoutGenerator layoutGenerator;
    public FittsTrialDataLogger dataLogger;

    [Header("Fitts Settings")]
    public float pixelsPerDegree = 25f;
    public float amplitudeDeg = 18f;
    public float targetWidthDeg = 3f;

    [Header("Direction Settings")]
    [Tooltip("8이면 0,45,90... / 9이면 0,40,80... 자동 생성")]
    public int directionCount = 8;

    [Tooltip("0 = 오른쪽부터 시작, 90 = 위쪽부터 시작")]
    public float startAngleDeg = 90f;

    [Header("Task Flow")]
    [Tooltip("Ring Fitts task에서는 보통 false")]
    public bool includeCenterStartTarget = false;

    [Tooltip("8 targets면 4가 정확히 반대편, 9 targets면 4 또는 5")]
    public int sequenceStepOffset = 4;

    [Tooltip("true면 8개 target에서 0→4→1→5→2→6→3→7 식으로 진행")]
    public bool useOppositeLineSequence = true;

    [Tooltip("target sequence 전체를 몇 번 반복할지. pilot이면 3 추천")]
    public int sequenceRepeats = 3;

    [Tooltip("첫 active target index")]
    public int startTargetIndex = 0;

    [Header("Visuals")]
    public bool showInactiveTargets = true;

    public Color inactiveBackgroundColor = new Color(1f, 1f, 1f, 0.25f);
    public Color activeBackgroundColor = new Color(1f, 1f, 1f, 0.6f);
    public Color activeCheckmarkColor = new Color(0.1f, 1f, 0.2f, 1f);
    public Color finishedColor = new Color(0.2f, 0.6f, 1f, 1f);

    [Header("Optional Text")]
    public Text instructionText;
    public TextMeshProUGUI progressText;

    private List<RectTransform> currentTargets = new List<RectTransform>();
    private readonly List<Study1ToggleTarget> selectableTargets = new List<Study1ToggleTarget>();
    private readonly List<int> targetSequence = new List<int>();

    private int currentTargetIndex = 0;
    private int sequenceCursor = 0;

    // Data logic
    private bool taskRunning = false;
    private bool hasAnchorClick = false;

    private int previousTargetIndex = -1;

    private int currentClickCount = 0;
    private int totalClicksToRun = 0;

    private int recordedTrialCount = 0;
    private int totalTrialsToRecord = 0;

    private void Awake()
    {
        Instance = this;

        if (layoutGenerator == null)
        {
            GameObject fittsObj = GameObject.Find("Fitts Style UI");

            if (fittsObj != null)
                layoutGenerator = fittsObj.GetComponent<FittsLayoutGenerator>();
        }

        if (dataLogger == null)
            dataLogger = GetComponent<FittsTrialDataLogger>();

        if (dataLogger == null)
            dataLogger = FindObjectOfType<FittsTrialDataLogger>();

        if (dataLogger == null)
            Debug.LogWarning("[Study1Manager] FittsTrialDataLogger를 찾지 못했습니다. CSV 저장 없이 task만 진행됩니다.");
        else
            Debug.Log("[Study1Manager] DataLogger connected: " + dataLogger.name);
    }

    private void Start()
    {
        SetupTask1Layout();
        StartTaskSequence();
    }

    [ContextMenu("Setup Task1 Layout")]
    public void SetupTask1Layout()
    {
        if (layoutGenerator == null)
        {
            Debug.LogError("[Study1Manager] layoutGenerator가 연결되지 않았습니다.");
            return;
        }

        currentTargets = layoutGenerator.GenerateVisualDegreeLayout(
            amplitudeDeg,
            targetWidthDeg,
            pixelsPerDegree,
            directionCount,
            includeCenterStartTarget,
            startAngleDeg
        );

        PrepareToggleTargets();

        float nominalId = Mathf.Log((amplitudeDeg / targetWidthDeg) + 1f, 2f);

        Debug.Log(
            $"[Study1Manager] Task1 Layout Set\n" +
            $"A_config={amplitudeDeg}deg, W={targetWidthDeg}deg, ID_config={nominalId:F2}\n" +
            $"Directions={directionCount}, StartAngle={startAngleDeg}deg\n" +
            $"GeneratedTargets={currentTargets.Count}, SelectableTargets={selectableTargets.Count}"
        );
    }

    [ContextMenu("Start Task Sequence")]
    public void StartTaskSequence()
    {
        if (selectableTargets.Count == 0)
        {
            Debug.LogError("[Study1Manager] selectableTargets가 없습니다. SetupTask1Layout 먼저 실행하세요.");
            return;
        }

        BuildTargetSequence();

        if (targetSequence.Count == 0)
        {
            Debug.LogError("[Study1Manager] targetSequence가 비어 있습니다.");
            return;
        }

        taskRunning = true;
        hasAnchorClick = false;

        sequenceCursor = Mathf.Clamp(startTargetIndex, 0, targetSequence.Count - 1);
        currentTargetIndex = targetSequence[sequenceCursor];

        previousTargetIndex = -1;

        currentClickCount = 0;
        recordedTrialCount = 0;

        totalTrialsToRecord = targetSequence.Count * Mathf.Max(1, sequenceRepeats);
        totalClicksToRun = totalTrialsToRecord + 1;

        if (dataLogger != null)
            dataLogger.BeginSession(participantId, techniqueName, conditionName);

        ActivateTarget(currentTargetIndex);

        SetInstruction("Select the first green target to start.");
        UpdateProgressText();

        Debug.Log(
            $"[Study1Manager] Task started. First anchor target index = {currentTargetIndex}, " +
            $"TrialsToRecord={totalTrialsToRecord}, ClicksRequired={totalClicksToRun}"
        );
    }

    private void PrepareToggleTargets()
    {
        selectableTargets.Clear();

        for (int i = 0; i < currentTargets.Count; i++)
        {
            RectTransform rect = currentTargets[i];

            if (rect == null)
                continue;

            if (rect.name.Contains("Start_Center"))
                continue;

            Toggle toggle = rect.GetComponent<Toggle>();

            if (toggle == null)
            {
                Debug.LogWarning($"[Study1Manager] {rect.name}에 Toggle이 없습니다. Toggle을 추가합니다.");
                toggle = rect.gameObject.AddComponent<Toggle>();
            }

            Study1ToggleTarget target = rect.GetComponent<Study1ToggleTarget>();

            if (target == null)
                target = rect.gameObject.AddComponent<Study1ToggleTarget>();

            target.owner = this;
            target.targetIndex = selectableTargets.Count;
            target.rectTransform = rect;
            target.toggle = toggle;

            target.backgroundImage = FindBackgroundImage(rect);
            target.checkmarkImage = FindCheckmarkImage(rect);

            if (target.backgroundImage != null)
                toggle.targetGraphic = target.backgroundImage;

            if (target.checkmarkImage != null)
                toggle.graphic = target.checkmarkImage;

            toggle.onValueChanged.RemoveAllListeners();
            toggle.onValueChanged.AddListener(target.NotifyValueChanged);

            target.SetInactive(inactiveBackgroundColor, showInactiveTargets);

            selectableTargets.Add(target);
        }
    }

    private Image FindBackgroundImage(RectTransform rect)
    {
        Transform bg = rect.Find("Background");

        if (bg != null)
        {
            Image image = bg.GetComponent<Image>();

            if (image != null)
                return image;
        }

        Image rootImage = rect.GetComponent<Image>();

        if (rootImage != null)
            return rootImage;

        Image[] images = rect.GetComponentsInChildren<Image>(true);

        if (images != null && images.Length > 0)
            return images[0];

        return null;
    }

    private Image FindCheckmarkImage(RectTransform rect)
    {
        Transform checkmark = rect.Find("Background/Checkmark");

        if (checkmark != null)
        {
            Image image = checkmark.GetComponent<Image>();

            if (image != null)
                return image;
        }

        Image[] images = rect.GetComponentsInChildren<Image>(true);

        for (int i = 0; i < images.Length; i++)
        {
            if (images[i].name.ToLower().Contains("check"))
                return images[i];
        }

        return null;
    }

    private void BuildTargetSequence()
    {
        targetSequence.Clear();

        int count = selectableTargets.Count;

        if (count <= 0)
            return;

        if (useOppositeLineSequence && count % 2 == 0)
        {
            int half = count / 2;

            for (int i = 0; i < half; i++)
            {
                targetSequence.Add(i);
                targetSequence.Add(i + half);
            }

            Debug.Log("[Study1Manager] Opposite line sequence: " + SequenceToString());
            return;
        }

        int current = Mathf.Clamp(startTargetIndex, 0, count - 1);
        bool[] visited = new bool[count];

        for (int i = 0; i < count; i++)
        {
            targetSequence.Add(current);
            visited[current] = true;

            int next = current + sequenceStepOffset;
            next %= count;

            if (next < 0)
                next += count;

            if (visited[next] && i < count - 1)
            {
                for (int j = 0; j < count; j++)
                {
                    if (!visited[j])
                    {
                        next = j;
                        break;
                    }
                }
            }

            current = next;
        }

        Debug.Log("[Study1Manager] Step sequence: " + SequenceToString());
    }

    private string SequenceToString()
    {
        if (targetSequence.Count == 0)
            return "";

        string result = targetSequence[0].ToString();

        for (int i = 1; i < targetSequence.Count; i++)
            result += " -> " + targetSequence[i];

        return result;
    }

    private void ActivateTarget(int index)
    {
        currentTargetIndex = index;

        for (int i = 0; i < selectableTargets.Count; i++)
        {
            Study1ToggleTarget target = selectableTargets[i];

            if (target == null)
                continue;

            bool isActive = i == index;

            if (isActive)
            {
                target.SetActive(
                    activeBackgroundColor,
                    activeCheckmarkColor
                );
            }
            else
            {
                target.SetInactive(
                    inactiveBackgroundColor,
                    showInactiveTargets
                );
            }
        }

        Debug.Log($"[Study1Manager] Active target = {index}");
    }

    public void OnToggleTargetChanged(Study1ToggleTarget target, bool isOn)
    {
        if (!taskRunning || target == null)
            return;

        if (target.targetIndex != currentTargetIndex)
            return;

        // active target은 ON 상태로 시작함.
        // 사용자가 누르면 OFF로 바뀌므로, OFF 순간을 selection으로 처리.
        if (isOn)
            return;

        HandleCorrectSelection();
    }

    private void HandleCorrectSelection()
    {
        // 현재 active target을 사용자가 눌렀음
        currentClickCount++;

        // 첫 클릭은 trial row로 저장하지 않고, movement 시작 anchor로만 사용
        if (!hasAnchorClick)
        {
            hasAnchorClick = true;

            previousTargetIndex = currentTargetIndex;

            AdvanceToNextTarget();
            BeginCurrentTrial();

            SetInstruction("Select the green target.");
            UpdateProgressText();

            Debug.Log(
                $"[Study1Manager] Anchor click set at target {previousTargetIndex}. " +
                $"First trial started: {previousTargetIndex} -> {currentTargetIndex}"
            );

            return;
        }

        // 두 번째 클릭부터는 현재 진행 중인 trial 종료
        if (dataLogger != null)
            dataLogger.EndTrial(true);

        recordedTrialCount++;

        Debug.Log(
            $"[Study1Manager] Trial completed. " +
            $"Recorded={recordedTrialCount}/{totalTrialsToRecord}"
        );

        if (recordedTrialCount >= totalTrialsToRecord)
        {
            FinishTaskSequence();
            return;
        }

        previousTargetIndex = currentTargetIndex;

        AdvanceToNextTarget();
        BeginCurrentTrial();

        UpdateProgressText();
    }

    private void AdvanceToNextTarget()
    {
        sequenceCursor++;

        if (sequenceCursor >= targetSequence.Count)
            sequenceCursor = 0;

        currentTargetIndex = targetSequence[sequenceCursor];

        ActivateTarget(currentTargetIndex);
    }

    private void BeginCurrentTrial()
    {
        if (dataLogger == null)
        {
            Debug.LogWarning("[Study1Manager] dataLogger is NULL. Trial timing will not be saved.");
            return;
        }

        if (previousTargetIndex < 0 || previousTargetIndex >= selectableTargets.Count)
        {
            Debug.LogError(
                $"[Study1Manager] BeginCurrentTrial failed: invalid previousTargetIndex={previousTargetIndex}"
            );
            return;
        }

        if (currentTargetIndex < 0 || currentTargetIndex >= selectableTargets.Count)
        {
            Debug.LogError(
                $"[Study1Manager] BeginCurrentTrial failed: invalid currentTargetIndex={currentTargetIndex}"
            );
            return;
        }

        RectTransform fromRect = selectableTargets[previousTargetIndex].rectTransform;
        RectTransform toRect = selectableTargets[currentTargetIndex].rectTransform;

        if (fromRect == null || toRect == null)
        {
            Debug.LogError("[Study1Manager] BeginCurrentTrial failed: fromRect or toRect is NULL.");
            return;
        }

        Vector2 startPos = fromRect.anchoredPosition;
        Vector2 targetPos = toRect.anchoredPosition;

        float targetWidthPx = toRect.rect.width;
        float targetWidthDegActual = targetWidthPx / Mathf.Max(0.0001f, pixelsPerDegree);

        float actualAmplitudePx = Vector2.Distance(startPos, targetPos);
        float actualAmplitudeDeg = actualAmplitudePx / Mathf.Max(0.0001f, pixelsPerDegree);

        dataLogger.BeginTrial(
            recordedTrialCount,
            recordedTrialCount + 1,
            previousTargetIndex,
            currentTargetIndex,
            startPos,
            targetPos,
            amplitudeDeg,
            targetWidthDeg,
            actualAmplitudePx,
            actualAmplitudeDeg,
            targetWidthPx,
            targetWidthDegActual,
            false
        );

        Debug.Log(
            $"[Study1Manager] Begin Trial {recordedTrialCount}: " +
            $"{previousTargetIndex} -> {currentTargetIndex}, " +
            $"A_actual={actualAmplitudeDeg:F2}deg, W_actual={targetWidthDegActual:F2}deg"
        );
    }

    private void FinishTaskSequence()
    {
        taskRunning = false;

        for (int i = 0; i < selectableTargets.Count; i++)
        {
            Study1ToggleTarget target = selectableTargets[i];

            if (target == null)
                continue;

            target.SetFinished(finishedColor, showInactiveTargets);
        }

        SetInstruction("Finished.");
        UpdateProgressText();

        if (dataLogger != null)
            dataLogger.EndSessionAndSave();

        Debug.Log("[Study1Manager] Task finished.");
    }

    private void SetInstruction(string text)
    {
        if (instructionText != null)
            instructionText.text = text;
    }

    private void UpdateProgressText()
    {
        if (progressText == null)
            return;

        if (!taskRunning)
        {
            progressText.text =
                $"Finished Trials {recordedTrialCount}/{totalTrialsToRecord}";
            return;
        }

        if (!hasAnchorClick)
        {
            progressText.text =
                $"Click the first target to start\n" +
                $"Trials 0/{totalTrialsToRecord}";
            return;
        }

        progressText.text =
            $"Trial {recordedTrialCount + 1}/{totalTrialsToRecord}\n" +
            $"Click {currentClickCount + 1}/{totalClicksToRun}";
    }
}

public class Study1ToggleTarget : MonoBehaviour
{
    public Study1Manager owner;
    public int targetIndex;

    public RectTransform rectTransform;
    public Toggle toggle;
    public Image backgroundImage;
    public Image checkmarkImage;

    public void NotifyValueChanged(bool isOn)
    {
        if (owner != null)
            owner.OnToggleTargetChanged(this, isOn);
    }

    public void SetActive(Color backgroundColor, Color checkmarkColor)
    {
        gameObject.SetActive(true);

        if (backgroundImage != null)
            backgroundImage.color = backgroundColor;

        if (checkmarkImage != null)
            checkmarkImage.color = checkmarkColor;

        if (toggle != null)
        {
            toggle.interactable = true;
            toggle.SetIsOnWithoutNotify(true);
        }
    }

    public void SetInactive(Color backgroundColor, bool showInactive)
    {
        gameObject.SetActive(showInactive);

        if (backgroundImage != null)
            backgroundImage.color = backgroundColor;

        if (toggle != null)
        {
            toggle.interactable = false;
            toggle.SetIsOnWithoutNotify(false);
        }
    }

    public void SetFinished(Color color, bool showInactive)
    {
        gameObject.SetActive(showInactive);

        if (backgroundImage != null)
            backgroundImage.color = color;

        if (checkmarkImage != null)
            checkmarkImage.color = color;

        if (toggle != null)
        {
            toggle.interactable = false;
            toggle.SetIsOnWithoutNotify(false);
        }
    }
}