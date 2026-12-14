using System;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

public class PlayerHealthTracker : MonoBehaviour
{
    public static PlayerHealthTracker Instance { get; private set; }

    [Header("JSON Persistence (StreamingAssets)")]
    public string jsonFileName = "PlayerHealth.json";
    public bool saveToJsonOnChange = true;
    public bool saveToJsonOnSceneLoad = true;
    public bool loadFromJsonOnStart = true;

    [Header("Scene Reset Settings")]
    [Tooltip("Build index treated as a fresh start / reset point (e.g. scene 0). Leave negative to never auto-reset on load.")]
    public int resetOnSceneBuildIndex = 0;
    [Tooltip("If true, refills HP to maxHP whenever resetOnSceneBuildIndex loads.")]
    public bool refillOnResetScene = true;

    [Header("Runtime State")]
    public bool hasRecordedState = false;
    public int savedHP = 20;
    public int savedMaxHP = 20;

    [Header("Debug")]
    public bool logHealthDebug = true;

    private Player boundPlayer;

    public string JsonFilePath
    {
        get
        {
#if UNITY_EDITOR
            string streamingDir = Path.Combine(Application.dataPath, "StreamingAssets");
            return Path.Combine(streamingDir, jsonFileName);
#else
            return Path.Combine(Application.streamingAssetsPath, jsonFileName);
#endif
        }
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);

        if (loadFromJsonOnStart)
        {
            LoadFromJson();
        }
    }

    private void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        UnbindPlayer();
    }

    private void OnApplicationQuit()
    {
        if (saveToJsonOnChange || saveToJsonOnSceneLoad)
        {
            SaveToJson();
        }
    }

    private void Start()
    {
        BindAndSyncScenePlayer();
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        bool isResetScene = resetOnSceneBuildIndex >= 0 && scene.buildIndex == resetOnSceneBuildIndex && refillOnResetScene;
        if (isResetScene)
        {
            savedMaxHP = Mathf.Max(1, savedMaxHP);
            savedHP = savedMaxHP;
            hasRecordedState = true;
            if (logHealthDebug)
            {
                Debug.Log($"[PlayerHealthTracker] Loaded reset scene '{scene.name}' (index {scene.buildIndex}); refilling HP to {savedHP}/{savedMaxHP}.");
            }
        }

        BindAndSyncScenePlayer(forceRefillToMax: isResetScene);

        if (saveToJsonOnSceneLoad)
        {
            SaveToJson();
        }
    }

    public void SaveToJson()
    {
        try
        {
            string path = JsonFilePath;
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            TrackedPlayerHealthState data = new TrackedPlayerHealthState
            {
                hasRecordedState = hasRecordedState,
                hp = savedHP,
                maxHP = savedMaxHP
            };

            string json = JsonUtility.ToJson(data, true);
            File.WriteAllText(path, json);

            if (logHealthDebug)
            {
                Debug.Log($"[PlayerHealthTracker] Saved HP={savedHP}/{savedMaxHP} (recorded={hasRecordedState}) to '{path}'.");
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[PlayerHealthTracker] Failed to save JSON '{JsonFilePath}': {ex.Message}");
        }
    }

    public bool LoadFromJson()
    {
        string path = JsonFilePath;
        if (!File.Exists(path))
        {
            if (logHealthDebug)
            {
                Debug.Log($"[PlayerHealthTracker] No JSON file found at '{path}'; using Player/Inspector defaults.");
            }
            return false;
        }

        try
        {
            string raw = File.ReadAllText(path);
            TrackedPlayerHealthState data = JsonUtility.FromJson<TrackedPlayerHealthState>(raw);
            if (data == null) { return false; }

            hasRecordedState = data.hasRecordedState;
            savedMaxHP = Mathf.Max(1, data.maxHP);
            savedHP = Mathf.Clamp(data.hp, 0, savedMaxHP);

            if (logHealthDebug)
            {
                Debug.Log($"[PlayerHealthTracker] Loaded HP={savedHP}/{savedMaxHP} (recorded={hasRecordedState}) from '{path}'.");
            }
            return true;
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[PlayerHealthTracker] Failed to load JSON '{path}': {ex.Message}");
            return false;
        }
    }

    public void BindAndSyncScenePlayer(Player targetPlayer = null, bool forceRefillToMax = false)
    {
        Player found = targetPlayer != null ? targetPlayer : FindAnyObjectByType<Player>();
        if (found == null) { return; }

        if (boundPlayer != found)
        {
            UnbindPlayer();
            boundPlayer = found;
            boundPlayer.OnHealthChanged += HandlePlayerHealthChanged;
        }

        if (forceRefillToMax)
        {
            int targetMax = Mathf.Max(1, savedMaxHP > 0 ? savedMaxHP : boundPlayer.maxHP);
            boundPlayer.maxHP = targetMax;
            boundPlayer.hp = targetMax;
            savedMaxHP = targetMax;
            savedHP = targetMax;
            hasRecordedState = true;
            if (logHealthDebug)
            {
                Debug.Log($"[PlayerHealthTracker] Refilled '{boundPlayer.name}' to full HP={boundPlayer.hp}/{boundPlayer.maxHP}");
            }
        }
        else if (!hasRecordedState)
        {
            savedMaxHP = Mathf.Max(1, boundPlayer.maxHP);
            savedHP = Mathf.Clamp(boundPlayer.hp, 0, savedMaxHP);
            hasRecordedState = true;
            if (logHealthDebug)
            {
                Debug.Log($"[PlayerHealthTracker] Initialized state from Player -> HP={savedHP}/{savedMaxHP}");
            }
            if (saveToJsonOnChange)
            {
                SaveToJson();
            }
        }
        else
        {
            boundPlayer.maxHP = Mathf.Max(1, savedMaxHP);
            boundPlayer.hp = Mathf.Clamp(savedHP, 0, boundPlayer.maxHP);
            if (logHealthDebug)
            {
                Debug.Log($"[PlayerHealthTracker] Restored HP into '{boundPlayer.name}' -> HP={boundPlayer.hp}/{boundPlayer.maxHP}");
            }
        }

        RefreshHearts(boundPlayer);
    }

    private void UnbindPlayer()
    {
        if (boundPlayer != null)
        {
            boundPlayer.OnHealthChanged -= HandlePlayerHealthChanged;
            boundPlayer = null;
        }
    }

    private void HandlePlayerHealthChanged(int newHp, int newMaxHp)
    {
        savedMaxHP = Mathf.Max(1, newMaxHp);
        savedHP = Mathf.Clamp(newHp, 0, savedMaxHP);
        hasRecordedState = true;

        if (logHealthDebug)
        {
            Debug.Log($"[PlayerHealthTracker] Recorded HP change -> HP={savedHP}/{savedMaxHP}");
        }

        if (saveToJsonOnChange)
        {
            SaveToJson();
        }
    }

    public void SetRecordedHP(int newHp, int? newMaxHp = null, bool syncActivePlayer = true)
    {
        if (newMaxHp.HasValue)
        {
            savedMaxHP = Mathf.Max(1, newMaxHp.Value);
        }
        savedHP = Mathf.Clamp(newHp, 0, savedMaxHP);
        hasRecordedState = true;

        if (syncActivePlayer)
        {
            if (boundPlayer == null)
            {
                boundPlayer = FindAnyObjectByType<Player>();
            }
            if (boundPlayer != null)
            {
                boundPlayer.maxHP = savedMaxHP;
                boundPlayer.SetHP(savedHP);
            }
        }

        if (saveToJsonOnChange)
        {
            SaveToJson();
        }
    }

    public void ResetToFullHealth(bool syncActivePlayer = true)
    {
        int targetMax = boundPlayer != null ? Mathf.Max(1, boundPlayer.maxHP) : Mathf.Max(1, savedMaxHP);
        savedMaxHP = targetMax;
        savedHP = targetMax;
        hasRecordedState = true;

        if (syncActivePlayer && boundPlayer != null)
        {
            boundPlayer.maxHP = savedMaxHP;
            boundPlayer.SetHP(savedHP);
        }

        if (saveToJsonOnChange)
        {
            SaveToJson();
        }
    }

    private void RefreshHearts(Player p)
    {
        if (p == null) { return; }
        PlayerHearts hearts = p.hpDis != null ? p.hpDis : FindAnyObjectByType<PlayerHearts>();
        if (hearts != null)
        {
            hearts.BindToPlayer(p);
            hearts.HeartUpdate();
        }
    }
}

[Serializable]
public class TrackedPlayerHealthState
{
    public bool hasRecordedState = false;
    public int hp = 20;
    public int maxHP = 20;
}