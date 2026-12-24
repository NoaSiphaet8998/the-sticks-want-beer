using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

[Serializable]
public class EnemyDefinition
{
    public int id;
    public string name;
    public string description;
    public int hp = 5;
    public int dmg = 1;
    public string spritePath = "";
    public string memoryBookImagePath = "";
}

[Serializable]
public class EnemyCatalogData
{
    public List<EnemyDefinition> enemies = new List<EnemyDefinition>();
}

public class Enemies : MonoBehaviour
{
    public Player player;
    public FightState fight;

    [Header("Enemy Catalog JSON")]
    public string enemyJsonFileName = "EnemyList.json";
    [Tooltip("If true, applies HP and DMG from EnemyList.json on Awake when a matching type ID exists.")]
    public bool applyStatsFromJsonOnAwake = true;
    [Tooltip("If true, attempts to load and apply spritePath image from each enemy's folder path.")]
    public bool applySpriteFromJsonPath = false;

    [System.Serializable]
    private class mob
    {
        [SerializeField] public int type; //matches EnemyDefinition.id in EnemyList.json
        [SerializeField] public int hp;
        [SerializeField] public int dmg;
        [SerializeField] public Transform spriteTransform;
        [SerializeField] public GameObject selectHintSprite;
        [SerializeField] public RectTransform clickArea;
        public HeartDisplay hpDis;
        public bool dead = false;
        [HideInInspector] public bool playingDeath = false;
        [HideInInspector] public Vector3 hintInitialScale = Vector3.one;
        [HideInInspector] public bool hintScaleCached = false;
    }

    [SerializeField] private mob[] mobList; //create per-scene in editor

    [Header("Hint Sprite Selection Visuals")]
    public Color baseSpriteColor = Color.white;
    public Color selectedTintColor = new Color(0.35f, 0.65f, 1f, 1f);
    public float pulseSpeed = 6f;

    [Tooltip("Assign Canvas camera if Canvas is Screen Space - Camera or World Space; leave null for Screen Space - Overlay.")]
    public Camera uiCamera;

    private Dictionary<int, EnemyDefinition> enemyCatalog = new Dictionary<int, EnemyDefinition>();
    private Dictionary<string, Sprite> loadedSpriteCache = new Dictionary<string, Sprite>();

    private bool isSelecting = false;
    private bool isAOESelection = false;
    private int selectedEnemyIndex = -1;

    public int MobCount => mobList != null ? mobList.Length : 0;
    public int SelectedEnemyIndex => selectedEnemyIndex;
    public bool IsSelecting => isSelecting;
    public bool IsAOESelection => isAOESelection;

    public bool isMoving { get; private set; }

    public bool isAnyPlayingDeath
    {
        get
        {
            if (mobList == null) { return false; }
            foreach (mob m in mobList)
            {
                if (m != null && m.playingDeath) { return true; }
            }
            return false;
        }
    }

    public bool AllDead
    {
        get
        {
            if (mobList == null || mobList.Length == 0) { return true; }
            foreach (mob m in mobList)
            {
                if (m != null && !m.dead) { return false; }
            }
            return true;
        }
    }

    private void Awake()
    {
        LoadEnemyCatalog();
        ApplyCatalogDataToMobs();
        CacheInitialStates();
        RecordEncountersInMemoryBook();
    }

    private void RecordEncountersInMemoryBook()
    {
        if (mobList == null || mobList.Length == 0) { return; }

        MemoryBookManager memoryBook = MemoryBookManager.Instance != null
            ? MemoryBookManager.Instance
            : FindAnyObjectByType<MemoryBookManager>();

        if (memoryBook == null) { return; }

        foreach (mob m in mobList)
        {
            if (m != null)
            {
                memoryBook.RecordMonsterEncounter(m.type);
            }
        }
    }

    public void LoadEnemyCatalog()
    {
        enemyCatalog.Clear();
        string path = Path.Combine(Application.streamingAssetsPath, enemyJsonFileName);
        if (!File.Exists(path))
        {
            Debug.LogWarning($"EnemyList.json not found at: {path}");
            return;
        }

        EnemyCatalogData data = JsonUtility.FromJson<EnemyCatalogData>(File.ReadAllText(path));
        if (data == null || data.enemies == null) { return; }

        foreach (EnemyDefinition def in data.enemies)
        {
            if (!enemyCatalog.ContainsKey(def.id))
            {
                enemyCatalog.Add(def.id, def);
            }
        }
    }

    public EnemyDefinition GetEnemyDefinition(int typeId)
    {
        enemyCatalog.TryGetValue(typeId, out EnemyDefinition def);
        return def;
    }

    public List<EnemyDefinition> GetAllEnemyDefinitions()
    {
        return new List<EnemyDefinition>(enemyCatalog.Values);
    }

    private string ResolveAssetRelativePath(string assetPath)
    {
        if (string.IsNullOrEmpty(assetPath)) { return ""; }
        if (Path.IsPathRooted(assetPath)) { return assetPath; }

        string normalized = assetPath.Replace('\\', '/');
        if (normalized.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized.Substring("Assets/".Length);
        }
        else if (string.Equals(normalized, "Assets", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "";
        }

        return Path.Combine(Application.dataPath, normalized);
    }

    public Sprite LoadSpriteFromPath(string assetPath)
    {
        if (string.IsNullOrEmpty(assetPath)) { return null; }

        if (loadedSpriteCache.TryGetValue(assetPath, out Sprite cached))
        {
            return cached;
        }

        string fullPath = ResolveAssetRelativePath(assetPath);

        if (!string.IsNullOrEmpty(fullPath) && File.Exists(fullPath))
        {
            byte[] fileBytes = File.ReadAllBytes(fullPath);
            Texture2D tex = new Texture2D(2, 2);
            if (tex.LoadImage(fileBytes))
            {
                Sprite created = Sprite.Create(
                    tex,
                    new Rect(0, 0, tex.width, tex.height),
                    new Vector2(0.5f, 0.5f)
                );
                loadedSpriteCache[assetPath] = created;
                return created;
            }
        }

        string resourcePath = Path.ChangeExtension(assetPath, null)?.Replace('\\', '/');
        if (!string.IsNullOrEmpty(resourcePath))
        {
            if (resourcePath.StartsWith("Assets/Resources/", StringComparison.OrdinalIgnoreCase))
            {
                resourcePath = resourcePath.Substring("Assets/Resources/".Length);
            }
            else if (resourcePath.StartsWith("Resources/", StringComparison.OrdinalIgnoreCase))
            {
                resourcePath = resourcePath.Substring("Resources/".Length);
            }

            Sprite resSprite = Resources.Load<Sprite>(resourcePath);
            if (resSprite != null)
            {
                loadedSpriteCache[assetPath] = resSprite;
                return resSprite;
            }
        }

        return null;
    }

    private void ApplyCatalogDataToMobs()
    {
        if (mobList == null) { return; }

        foreach (mob m in mobList)
        {
            if (m == null) { continue; }
            EnemyDefinition def = GetEnemyDefinition(m.type);
            if (def == null) { continue; }

            if (applyStatsFromJsonOnAwake)
            {
                m.hp = def.hp;
                m.dmg = def.dmg;
                if (m.hpDis != null)
                {
                    m.hpDis.HeartUpdate(m.hp);
                }
            }

            if (applySpriteFromJsonPath && m.spriteTransform != null && !string.IsNullOrEmpty(def.spritePath))
            {
                Sprite loaded = LoadSpriteFromPath(def.spritePath);
                if (loaded != null)
                {
                    SpriteRenderer sr = m.spriteTransform.GetComponentInChildren<SpriteRenderer>();
                    Image img = m.spriteTransform.GetComponentInChildren<Image>();
                    if (sr != null) { sr.sprite = loaded; }
                    if (img != null) { img.sprite = loaded; }
                }
            }
        }
    }

    public int GetMobTypeId(int index)
    {
        if (mobList == null || index < 0 || index >= mobList.Length || mobList[index] == null)
        {
            return -1;
        }
        return mobList[index].type;
    }

    public bool IsMobDead(int index)
    {
        if (mobList == null || index < 0 || index >= mobList.Length || mobList[index] == null)
        {
            return true;
        }
        return mobList[index].dead;
    }

    private void CacheInitialStates()
    {
        if (mobList == null) { return; }
        foreach (mob m in mobList)
        {
            if (m == null) { continue; }
            if (m.selectHintSprite != null && !m.hintScaleCached)
            {
                m.hintInitialScale = m.selectHintSprite.transform.localScale;
                m.hintScaleCached = true;
            }
            if (m.selectHintSprite != null)
            {
                m.selectHintSprite.SetActive(false);
            }
        }
    }

    private void Update()
    {
        if (!isSelecting || mobList == null) { return; }

        // Handle enemy click selection in Single ATK mode
        if (!isAOESelection && Input.GetMouseButtonDown(0))
        {
            for (int idx = 0; idx < mobList.Length; idx++)
            {
                mob m = mobList[idx];
                if (m == null || m.dead || m.clickArea == null) { continue; }

                if (RectTransformUtility.RectangleContainsScreenPoint(m.clickArea, Input.mousePosition, uiCamera))
                {
                    SelectSingleEnemy(idx);
                    break;
                }
            }
        }

        // Oscillate hint sprite X scale between 0.75 and 1.0 (relative to its initial scale)
        float pulseFactor = Mathf.Lerp(0.75f, 1f, (Mathf.Sin(Time.time * pulseSpeed) + 1f) * 0.5f);

        for (int idx = 0; idx < mobList.Length; idx++)
        {
            mob m = mobList[idx];
            if (m == null || m.dead || m.selectHintSprite == null) { continue; }

            bool isSelected = isAOESelection || (idx == selectedEnemyIndex);
            Vector3 s = m.hintInitialScale;
            if (isSelected)
            {
                s.x = m.hintInitialScale.x * pulseFactor;
            }
            m.selectHintSprite.transform.localScale = s;
        }
    }

    public bool BeginTargetSelection(bool aoe)
    {
        CacheInitialStates();

        if (AllDead) { return false; }

        isSelecting = true;
        isAOESelection = aoe;
        selectedEnemyIndex = -1;

        if (aoe)
        {
            for (int idx = 0; idx < mobList.Length; idx++)
            {
                mob m = mobList[idx];
                if (m == null || m.dead) { continue; }

                if (m.selectHintSprite != null)
                {
                    m.selectHintSprite.SetActive(true);
                    m.selectHintSprite.transform.localScale = m.hintInitialScale;
                }
                SetHintColor(m, selectedTintColor);
            }
            return true;
        }
        else
        {
            int firstLiving = GetFirstLivingEnemyIndex();
            if (firstLiving < 0)
            {
                CancelTargetSelection();
                return false;
            }

            for (int idx = 0; idx < mobList.Length; idx++)
            {
                mob m = mobList[idx];
                if (m == null || m.dead) { continue; }

                if (m.selectHintSprite != null)
                {
                    m.selectHintSprite.SetActive(true);
                    m.selectHintSprite.transform.localScale = m.hintInitialScale;
                }
            }

            SelectSingleEnemy(firstLiving);
            return true;
        }
    }

    private int GetFirstLivingEnemyIndex()
    {
        if (mobList == null) { return -1; }
        for (int idx = 0; idx < mobList.Length; idx++)
        {
            if (mobList[idx] != null && !mobList[idx].dead)
            {
                return idx;
            }
        }
        return -1;
    }

    private void SelectSingleEnemy(int index)
    {
        if (mobList == null || index < 0 || index >= mobList.Length) { return; }
        if (mobList[index] == null || mobList[index].dead) { return; }

        selectedEnemyIndex = index;

        for (int idx = 0; idx < mobList.Length; idx++)
        {
            mob m = mobList[idx];
            if (m == null || m.dead) { continue; }

            if (idx == selectedEnemyIndex)
            {
                SetHintColor(m, selectedTintColor);
            }
            else
            {
                SetHintColor(m, baseSpriteColor);
                if (m.selectHintSprite != null)
                {
                    m.selectHintSprite.transform.localScale = m.hintInitialScale;
                }
            }
        }
    }

    public void CancelTargetSelection()
    {
        isSelecting = false;
        isAOESelection = false;
        selectedEnemyIndex = -1;

        if (mobList == null) { return; }
        foreach (mob m in mobList)
        {
            if (m == null) { continue; }

            if (m.selectHintSprite != null)
            {
                m.selectHintSprite.transform.localScale = m.hintInitialScale;
                SetHintColor(m, baseSpriteColor);
                m.selectHintSprite.SetActive(false);
            }
        }
    }

    private void SetHintColor(mob m, Color color)
    {
        if (m == null || m.selectHintSprite == null) { return; }
        SpriteRenderer sr = m.selectHintSprite.GetComponentInChildren<SpriteRenderer>();
        TMP_Text tmp = m.selectHintSprite.GetComponentInChildren<TMP_Text>();
        if (sr != null) { sr.color = color; }
        if (tmp != null) { tmp.color = color; }
    }

    public void HideEmptyHeartDisplays()
    {
        if (mobList == null) { return; }
        foreach (mob m in mobList)
        {
            if (m == null) { continue; }
            if (m.hp <= 0 && m.hpDis != null)
            {
                m.hpDis.gameObject.SetActive(false);
            }
        }
    }

    public void Attack()
    {
        if (mobList == null || player == null || player.isDead) { return; }
        FightState activeFight = fight != null ? fight : FindAnyObjectByType<FightState>();

        foreach (mob i in mobList)
        {
            if (i == null || i.dead || i.playingDeath) { continue; }
            if (player.isDead) { break; }

            EnemyDefinition def = GetEnemyDefinition(i.type);
            string enemyName = def != null && !string.IsNullOrEmpty(def.name) ? def.name : $"type_{i.type}";

            if (player.hp <= i.dmg)
            {
                if (activeFight != null)
                {
                    activeFight.LockWeaponSwap($"EnemyLethalAttack({enemyName})");
                }
                Debug.Log($"[Enemies] '{enemyName}' dealt lethal damage ({i.dmg}).");
                player.Die(enemyName); // Die() already sets hp = 0 and calls NotifyHealthChanged()
                break;
            }
            else
            {
                player.SetHP(player.hp - i.dmg);
                player.FlashHurtRed();
                if (activeFight != null)
                {
                    activeFight.LockWeaponSwap($"EnemyHit({enemyName} dmg={i.dmg})");
                }
                Debug.Log($"[Enemies] '{enemyName}' hit player for {i.dmg}; player HP now {player.hp}.");
            }
        }
    }

    public void Hurt(int id, int dmg)
    {
        if (mobList == null || id < 0 || id >= mobList.Length) { return; }
        mob i = mobList[id];
        if (i == null || i.dead) { return; }

        if (i.hp <= dmg)
        {
            i.hp = 0;
            i.dead = true;
            if (i.hpDis != null)
            {
                i.hpDis.HeartUpdate(i.hp);
            }
            if (i.spriteTransform != null)
            {
                StartCoroutine(MobDieAnim(i));
            }
        }
        else
        {
            i.hp -= dmg;
            if (i.hpDis != null)
            {
                i.hpDis.HeartUpdate(i.hp);
            }
        }
    }

    private IEnumerator MobDieAnim(mob target, float jumpHeight = 100f, float duration = 0.55f)
    {
        if (target == null || target.spriteTransform == null) { yield break; }

        target.playingDeath = true;
        Transform t = target.spriteTransform;
        Vector3 startPos = t.position;
        Vector3 peakPos = startPos + new Vector3(0f, jumpHeight, 0f);
        Quaternion startRot = t.rotation;
        Quaternion endRot = startRot * Quaternion.Euler(0f, 0f, 180f);

        SpriteRenderer sr = t.GetComponentInChildren<SpriteRenderer>();
        TMP_Text tmp = t.GetComponentInChildren<TMP_Text>();
        Color startSrColor = sr != null ? sr.color : Color.white;
        Color startTmpColor = tmp != null ? tmp.color : Color.white;

        float halfDuration = Mathf.Max(0.0001f, duration * 0.5f);

        // Jump up and begin 180-degree rotation + red tint
        float elapsed = 0f;
        while (elapsed < halfDuration)
        {
            elapsed += Time.deltaTime;
            float p = Mathf.Clamp01(elapsed / halfDuration);
            t.position = Vector3.Lerp(startPos, peakPos, p);
            t.rotation = Quaternion.Lerp(startRot, endRot, p * 0.5f);
            ApplyTint(sr, tmp, startSrColor, startTmpColor, Color.red, p);
            yield return null;
        }
        t.position = peakPos;

        // Fall flat, complete 180-degree rotation, and stay red
        elapsed = 0f;
        while (elapsed < halfDuration)
        {
            elapsed += Time.deltaTime;
            float p = Mathf.Clamp01(elapsed / halfDuration);
            t.position = Vector3.Lerp(peakPos, startPos, p);
            t.rotation = Quaternion.Lerp(startRot, endRot, 0.5f + p * 0.5f);
            ApplyTint(sr, tmp, startSrColor, startTmpColor, Color.red, 1f);
            yield return null;
        }
        t.position = startPos;
        t.rotation = endRot;
        ApplyTint(sr, tmp, startSrColor, startTmpColor, Color.red, 1f);

        target.playingDeath = false;
    }

    private void ApplyTint(SpriteRenderer sr, TMP_Text tmp, Color srStart, Color tmpStart, Color targetColor, float blend)
    {
        if (sr != null)
        {
            sr.color = Color.Lerp(srStart, targetColor, blend);
        }
        if (tmp != null)
        {
            tmp.color = Color.Lerp(tmpStart, targetColor, blend);
        }
    }

    public IEnumerator MoveAllLunge(float deltaX, float deltaY, float duration = 0.12f)
    {
        if (mobList == null || mobList.Length == 0)
        {
            isMoving = false;
            yield break;
        }

        isMoving = true;

        List<Transform> activeTransforms = new List<Transform>();
        List<Vector3> startPositions = new List<Vector3>();
        List<Vector3> targetPositions = new List<Vector3>();
        Vector3 offset = new Vector3(deltaX, deltaY, 0f);

        foreach (mob m in mobList)
        {
            if (m == null || m.dead || m.spriteTransform == null) { continue; }
            Transform t = m.spriteTransform;
            activeTransforms.Add(t);
            startPositions.Add(t.position);
            targetPositions.Add(t.position + offset);
        }

        if (activeTransforms.Count == 0)
        {
            isMoving = false;
            yield break;
        }

        float halfDuration = Mathf.Max(0.0001f, duration * 0.5f);

        float elapsed = 0f;
        while (elapsed < halfDuration)
        {
            elapsed += Time.deltaTime;
            float progress = Mathf.Clamp01(elapsed / halfDuration);
            for (int idx = 0; idx < activeTransforms.Count; idx++)
            {
                activeTransforms[idx].position = Vector3.Lerp(startPositions[idx], targetPositions[idx], progress);
            }
            yield return null;
        }
        for (int idx = 0; idx < activeTransforms.Count; idx++)
        {
            activeTransforms[idx].position = targetPositions[idx];
        }

        elapsed = 0f;
        while (elapsed < halfDuration)
        {
            elapsed += Time.deltaTime;
            float progress = Mathf.Clamp01(elapsed / halfDuration);
            for (int idx = 0; idx < activeTransforms.Count; idx++)
            {
                activeTransforms[idx].position = Vector3.Lerp(targetPositions[idx], startPositions[idx], progress);
            }
            yield return null;
        }
        for (int idx = 0; idx < activeTransforms.Count; idx++)
        {
            activeTransforms[idx].position = startPositions[idx];
        }

        isMoving = false;
    }
}