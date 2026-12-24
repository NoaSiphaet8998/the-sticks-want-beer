using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.EventSystems;

[Serializable]
public class DialogueChoiceData
{
    public string choiceText = "";
    public string nextDialogueId = "";
}

[Serializable]
public class DialogueLineData
{
    [Tooltip("'character' or 'hint'")]
    public string type = "character";
    public string speaker = "";
    public string expression = "";
    [TextArea(2, 5)]
    public string text = "";
    public string eventKey = "";
    [Tooltip("Optional item ID from ItemList.json granted as soon as this line appears.")]
    public string giveItemId = "";
    [Min(1)]
    public int giveItemAmount = 1;

    [Header("Memory Book")]
    public bool recordInMemory = false;
    public string memoryId = "";
    public string memorySpeakerId = "";

    public List<DialogueChoiceData> choices = new List<DialogueChoiceData>();
}

[Serializable]
public class DialogueConversationData
{
    public string id = "";
    public List<DialogueLineData> lines = new List<DialogueLineData>();
}

[Serializable]
public class DialogueCatalogData
{
    public List<DialogueConversationData> dialogues = new List<DialogueConversationData>();
}

public class DialogueManager : MonoBehaviour
{
    public static DialogueManager Instance { get; private set; }

    [Header("JSON Settings (StreamingAssets)")]
    public string jsonFileName = "DialogueList.json";

    [Header("Character Dialogue UI (3 Text Objects)")]
    [Tooltip("Root panel for character conversations.")]
    public GameObject characterDialoguePanel;
    public TMP_Text characterNameText;
    public TMP_Text characterExpressionText;
    public TMP_Text characterDialogueText;

    [Header("System Hint UI (1 Text Object)")]
    [Tooltip("Root panel for narration / system hints.")]
    public GameObject systemHintPanel;
    public TMP_Text systemHintText;

    [Header("Branching Choice UI")]
    [Tooltip("Parent container holding the choice buttons.")]
    public GameObject choiceGroupRoot;
    [Tooltip("Pre-placed choice buttons (e.g. 2 to 4 buttons) inside choiceGroupRoot.")]
    public Button[] choiceButtons;

    [Header("Input & Scene References")]
    public Player player;
    public ItemSystem itemSystem;
    public InventoryUI inventoryUI;
    [Tooltip("Prevents the click that started the dialogue from immediately skipping line 0.")]
    public float clickCooldown = 0.08f;

    [Header("Debug")]
    public bool logDialogueDebug = true;

    public bool IsDialogueActive { get; private set; }
    public bool IsWaitingForChoice { get; private set; }

    public event Action<string> OnDialogueStarted;
    public event Action<string> OnDialogueEnded;
    public event Action<string> OnDialogueEvent;

    private readonly Dictionary<string, DialogueConversationData> catalog = new Dictionary<string, DialogueConversationData>();
    private DialogueConversationData activeConversation;
    private int currentLineIndex = -1;
    private float nextAllowedClickTime = 0f;
    private ItemSystem subscribedItemSystem;

    public MemoryBookUI memoryBookUI;
    [Tooltip("Prevents the click that closes the Memory Book from advancing dialogue.")]
    public float bookCloseGracePeriod = 0.15f;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        LoadCatalog();
        HideAllUI();
    }

    private void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
        BindSceneReferences();
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        UnbindItemSystem();
    }

    private void Start()
    {
        BindSceneReferences();
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        ForceCloseDialogue();
        BindSceneReferences();
    }

    public void BindSceneReferences()
    {
        player = FindAnyObjectByType<Player>();
        ItemSystem foundItemSys = FindAnyObjectByType<ItemSystem>();
        if (foundItemSys != subscribedItemSystem)
        {
            UnbindItemSystem();
            subscribedItemSystem = foundItemSys;
            itemSystem = foundItemSys;
            if (subscribedItemSystem != null)
            {
                subscribedItemSystem.OnDialogueTriggered += StartDialogue;
            }
        }
        if (memoryBookUI == null) { memoryBookUI = FindAnyObjectByType<MemoryBookUI>(); }
        if (inventoryUI == null) { inventoryUI = FindAnyObjectByType<InventoryUI>(); }
    }

    private void UnbindItemSystem()
    {
        if (subscribedItemSystem != null)
        {
            subscribedItemSystem.OnDialogueTriggered -= StartDialogue;
            subscribedItemSystem = null;
        }
    }

    public void LoadCatalog()
    {
        catalog.Clear();
        string path = Path.Combine(Application.streamingAssetsPath, jsonFileName);
        if (!File.Exists(path))
        {
            Debug.LogWarning($"[DialogueManager] '{jsonFileName}' not found at '{path}'.");
            return;
        }

        DialogueCatalogData data = JsonUtility.FromJson<DialogueCatalogData>(File.ReadAllText(path));
        if (data == null || data.dialogues == null)
        {
            Debug.LogWarning($"[DialogueManager] Failed to parse '{path}'.");
            return;
        }

        foreach (DialogueConversationData conv in data.dialogues)
        {
            if (conv != null && !string.IsNullOrEmpty(conv.id) && !catalog.ContainsKey(conv.id))
            {
                catalog.Add(conv.id, conv);
            }
        }

        if (logDialogueDebug)
        {
            Debug.Log($"[DialogueManager] Loaded {catalog.Count} conversations from '{path}'.");
        }
    }

    public bool HasDialogue(string dialogueId)
    {
        return !string.IsNullOrEmpty(dialogueId) && catalog.ContainsKey(dialogueId);
    }

    public void StartDialogue(string dialogueId)
    {
        if (string.IsNullOrEmpty(dialogueId)) { return; }

        if (!catalog.TryGetValue(dialogueId, out DialogueConversationData conv) || conv.lines == null || conv.lines.Count == 0)
        {
            Debug.LogWarning($"[DialogueManager] Dialogue ID '{dialogueId}' not found or has no lines.");
            return;
        }

        if (player == null) { player = FindAnyObjectByType<Player>(); }

        activeConversation = conv;
        currentLineIndex = -1;
        IsDialogueActive = true;
        IsWaitingForChoice = false;
        nextAllowedClickTime = Time.unscaledTime + clickCooldown;

        if (logDialogueDebug)
        {
            Debug.Log($"[DialogueManager] Starting dialogue '{dialogueId}' ({conv.lines.Count} lines).");
        }

        OnDialogueStarted?.Invoke(dialogueId);
        AdvanceToNextLine();
    }

    private void Update()
    {
        if (!IsDialogueActive || IsWaitingForChoice) { return; }
        if (Time.unscaledTime < nextAllowedClickTime) { return; }
        if (memoryBookUI == null) { memoryBookUI = FindAnyObjectByType<MemoryBookUI>(); }
        if (memoryBookUI != null &&
            (memoryBookUI.IsOpen || Time.unscaledTime - memoryBookUI.LastClosedTime < bookCloseGracePeriod))
        {
            return;
        }

        // Do not advance dialogue while inventory details / throw-out popup is open
        if (inventoryUI != null && inventoryUI.IsBlockingOverlayOpen) { return; }

        if (Input.GetMouseButtonDown(0))
        {
            // Ignore clicks that hit interactive UI buttons (e.g., inventory slots or Cancel/Close)
            if (IsPointerOverInteractiveUI()) { return; }

            nextAllowedClickTime = Time.unscaledTime + clickCooldown;
            OnCurrentLineCompleted();
        }
    }

    private bool IsPointerOverInteractiveUI()
    {
        if (EventSystem.current == null) { return false; }

        PointerEventData eventData = new PointerEventData(EventSystem.current)
        {
            position = Input.mousePosition
        };

        List<RaycastResult> results = new List<RaycastResult>();
        EventSystem.current.RaycastAll(eventData, results);

        for (int i = 0; i < results.Count; i++)
        {
            GameObject hit = results[i].gameObject;
            if (hit == null) { continue; }
            if (hit.GetComponentInParent<Selectable>() != null)
            {
                return true;
            }
        }

        return false;
    }

    private void OnCurrentLineCompleted()
    {
        if (activeConversation == null || currentLineIndex < 0 || currentLineIndex >= activeConversation.lines.Count)
        {
            EndDialogue();
            return;
        }

        DialogueLineData finishedLine = activeConversation.lines[currentLineIndex];
        if (!string.IsNullOrEmpty(finishedLine.eventKey))
        {
            ExecuteDialogueEvent(finishedLine.eventKey);
            if (!IsDialogueActive) { return; }
        }

        if (finishedLine.choices != null && finishedLine.choices.Count > 0)
        {
            ShowChoices(finishedLine.choices);
            return;
        }

        AdvanceToNextLine();
    }

    private void AdvanceToNextLine()
    {
        currentLineIndex++;
        if (activeConversation == null || currentLineIndex >= activeConversation.lines.Count)
        {
            EndDialogue();
            return;
        }

        DialogueLineData line = activeConversation.lines[currentLineIndex];
        DisplayLine(line);
    }

    private void DisplayLine(DialogueLineData line)
    {
        HideChoices();

        bool isHint = string.Equals(line.type, "hint", StringComparison.OrdinalIgnoreCase);

        if (isHint)
        {
            if (characterDialoguePanel != null) { characterDialoguePanel.SetActive(false); }
            if (systemHintPanel != null) { systemHintPanel.SetActive(true); }
            if (systemHintText != null) { systemHintText.text = line.text ?? ""; }
        }
        else
        {
            if (systemHintPanel != null) { systemHintPanel.SetActive(false); }
            if (characterDialoguePanel != null) { characterDialoguePanel.SetActive(true); }
            if (characterNameText != null) { characterNameText.text = line.speaker ?? ""; }
            if (characterExpressionText != null) { characterExpressionText.text = line.expression ?? ""; }
            if (characterDialogueText != null) { characterDialogueText.text = line.text ?? ""; }
        }

        if (!string.IsNullOrEmpty(line.giveItemId) && InventoryManager.Instance != null)
        {
            int amt = Mathf.Max(1, line.giveItemAmount);
            bool added = InventoryManager.Instance.AddItem(line.giveItemId, amt);
            if (logDialogueDebug)
            {
                Debug.Log($"[DialogueManager] Granted item '{line.giveItemId}' x{amt} on line display (added={added}).");
            }
        }

        if (!string.IsNullOrEmpty(line.eventKey) && line.eventKey.StartsWith("anim:", StringComparison.OrdinalIgnoreCase))
        {
            OnDialogueEvent?.Invoke(line.eventKey);
        }

        if (line.recordInMemory && MemoryBookManager.Instance != null)
        {
            string idToRecord = !string.IsNullOrEmpty(line.memoryId)
                ? line.memoryId
                : $"{activeConversation?.id}_{currentLineIndex}";
            MemoryBookManager.Instance.RecordDialogueLine(
                idToRecord,
                line.memorySpeakerId,
                line.speaker,
                line.text
            );
        }
    }

    private void ShowChoices(List<DialogueChoiceData> choices)
    {
        IsWaitingForChoice = true;

        if (characterDialoguePanel != null) { characterDialoguePanel.SetActive(false); }
        if (systemHintPanel != null) { systemHintPanel.SetActive(false); }

        if (choiceGroupRoot != null) { choiceGroupRoot.SetActive(true); }

        if (choiceButtons == null) { return; }

        for (int i = 0; i < choiceButtons.Length; i++)
        {
            Button btn = choiceButtons[i];
            if (btn == null) { continue; }

            btn.onClick.RemoveAllListeners();

            if (i < choices.Count && choices[i] != null)
            {
                btn.gameObject.SetActive(true);
                btn.interactable = true;

                TMP_Text label = btn.GetComponentInChildren<TMP_Text>();
                if (label != null)
                {
                    label.text = choices[i].choiceText;
                }

                string targetId = choices[i].nextDialogueId;
                btn.onClick.AddListener(() => SelectChoice(targetId));
            }
            else
            {
                btn.gameObject.SetActive(false);
            }
        }
    }

    private void HideChoices()
    {
        IsWaitingForChoice = false;
        if (choiceGroupRoot != null) { choiceGroupRoot.SetActive(false); }
    }

    private void SelectChoice(string nextDialogueId)
    {
        HideChoices();
        nextAllowedClickTime = Time.unscaledTime + clickCooldown;

        if (string.IsNullOrEmpty(nextDialogueId))
        {
            EndDialogue();
            return;
        }

        StartDialogue(nextDialogueId);
    }

    private void ExecuteDialogueEvent(string eventKey)
    {
        if (logDialogueDebug)
        {
            Debug.Log($"[DialogueManager] Executing eventKey '{eventKey}'.");
        }

        if (eventKey.StartsWith("death:", StringComparison.OrdinalIgnoreCase))
        {
            string reason = eventKey.Substring("death:".Length).Trim();
            EndDialogue();
            if (player == null) { player = FindAnyObjectByType<Player>(); }
            if (player != null)
            {
                player.Die(string.IsNullOrEmpty(reason) ? "dialogue_death" : reason);
            }
            return;
        }

        if (!eventKey.StartsWith("anim:", StringComparison.OrdinalIgnoreCase))
        {
            OnDialogueEvent?.Invoke(eventKey);
        }
    }

    public void EndDialogue()
    {
        string finishedId = activeConversation != null ? activeConversation.id : "";
        activeConversation = null;
        currentLineIndex = -1;
        IsDialogueActive = false;
        IsWaitingForChoice = false;
        HideAllUI();

        if (logDialogueDebug)
        {
            Debug.Log($"[DialogueManager] Ended dialogue '{finishedId}'.");
        }

        OnDialogueEnded?.Invoke(finishedId);
    }

    public void ForceCloseDialogue()
    {
        activeConversation = null;
        currentLineIndex = -1;
        IsDialogueActive = false;
        IsWaitingForChoice = false;
        HideAllUI();
    }

    private void HideAllUI()
    {
        if (characterDialoguePanel != null) { characterDialoguePanel.SetActive(false); }
        if (systemHintPanel != null) { systemHintPanel.SetActive(false); }
        HideChoices();
    }
}