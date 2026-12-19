using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

[Serializable]
public class UnlockedDialogueMemory
{
    public string memoryId;
    public string speakerId;
    public string speakerName;
    public string lineText;
    public int pageIndex;
    public int slotIndexOnPage;
    public int unlockOrder;
}

public class MemoryBookManager : MonoBehaviour
{
    public static MemoryBookManager Instance { get; private set; }

    [Header("Dialogue Memory Settings")]
    [Min(1)]
    public int dialoguesPerPage = 4;

    [Header("Runtime Unlocked Data (Persists Across Loops / Deaths)")]
    public List<UnlockedDialogueMemory> unlockedDialogues = new List<UnlockedDialogueMemory>();
    public List<int> encounteredMonsterTypeIds = new List<int>();

    public event Action OnMemoryUpdated;

    private readonly HashSet<string> unlockedDialogueIds = new HashSet<string>();
    private readonly HashSet<int> encounteredMonstersSet = new HashSet<int>();

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
        RebuildSets();
    }

    private void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // Intentionally does NOT reset unlockedDialogues or encounteredMonstersSet on scene load / death.
        OnMemoryUpdated?.Invoke();
    }

    private void RebuildSets()
    {
        unlockedDialogueIds.Clear();
        for (int i = 0; i < unlockedDialogues.Count; i++)
        {
            UnlockedDialogueMemory entry = unlockedDialogues[i];
            if (entry != null && !string.IsNullOrEmpty(entry.memoryId))
            {
                unlockedDialogueIds.Add(entry.memoryId);
            }
        }

        encounteredMonstersSet.Clear();
        for (int i = 0; i < encounteredMonsterTypeIds.Count; i++)
        {
            encounteredMonstersSet.Add(encounteredMonsterTypeIds[i]);
        }
    }

    public bool RecordDialogueLine(string memoryId, string speakerId, string speakerName, string lineText)
    {
        if (string.IsNullOrEmpty(memoryId)) { return false; }
        if (unlockedDialogueIds.Contains(memoryId)) { return false; }

        int perPage = Mathf.Max(1, dialoguesPerPage);
        int orderIndex = unlockedDialogues.Count;
        int pageIdx = orderIndex / perPage;
        int slotIdx = orderIndex % perPage;

        UnlockedDialogueMemory entry = new UnlockedDialogueMemory
        {
            memoryId = memoryId,
            speakerId = speakerId ?? "",
            speakerName = speakerName ?? "",
            lineText = lineText ?? "",
            pageIndex = pageIdx,
            slotIndexOnPage = slotIdx,
            unlockOrder = orderIndex
        };

        unlockedDialogueIds.Add(memoryId);
        unlockedDialogues.Add(entry);
        OnMemoryUpdated?.Invoke();
        return true;
    }

    public int GetDialoguePageCount(int totalMonsterPages)
    {
        if (unlockedDialogues.Count == 0) { return 1; }
        int perPage = Mathf.Max(1, dialoguesPerPage);
        return Mathf.CeilToInt(unlockedDialogues.Count / (float)perPage);
    }

    public List<UnlockedDialogueMemory> GetDialoguesForPage(int pageIndex)
    {
        List<UnlockedDialogueMemory> result = new List<UnlockedDialogueMemory>();
        for (int i = 0; i < unlockedDialogues.Count; i++)
        {
            if (unlockedDialogues[i].pageIndex == pageIndex)
            {
                result.Add(unlockedDialogues[i]);
            }
        }
        result.Sort((a, b) => a.slotIndexOnPage.CompareTo(b.slotIndexOnPage));
        return result;
    }

    public void RecordMonsterEncounter(int monsterTypeId)
    {
        if (encounteredMonstersSet.Add(monsterTypeId))
        {
            encounteredMonsterTypeIds.Add(monsterTypeId);
            OnMemoryUpdated?.Invoke();
        }
    }

    public bool HasEncounteredMonster(int monsterTypeId)
    {
        return encounteredMonstersSet.Contains(monsterTypeId);
    }
}