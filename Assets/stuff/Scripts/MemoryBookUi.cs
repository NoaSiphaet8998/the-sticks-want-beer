using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class MemoryBookUI : MonoBehaviour
{
    private enum SpreadMode
    {
        TitlePage,
        DialogueCategory,
        MonsterCategory
    }

    public static MemoryBookUI Instance { get; private set; }
    public float closeGracePeriod = 0.15f;

    [Header("Root & Open Button")]
    public GameObject memoryBookRoot;
    public Button openBookButton;

    [Header("Animations (Optional - Skipped If Empty)")]
    public Animator bookAnimator;
    public string openBookAnimationState = "";
    public string flipPageAnimationState = "";

    [Header("Title Page")]
    public GameObject titlePageRoot;
    public GameObject firstPageBackground;

    [Header("Bookmarks (Flipped X Position; Image & Child TMP_Text Flipped Y)")]
    public Button dialogueBookmarkButton;
    public Button monsterBookmarkButton;

    [Header("Spread Containers (Left = Odd-Numbered / 0,2,4...; Right = Even-Numbered / 1,3,5...)")]
    public GameObject spreadRoot;
    public Transform leftPageContainer;
    public Transform rightPageContainer;

    [Header("Dialogue Category")]
    public GameObject dialogueEntryPrefab;
    [Tooltip("Child name or TMP_Text order: first TMP_Text = Dialogue, second TMP_Text = Character Name.")]
    public int dialogueTextIndex = 0;
    public int speakerNameTextIndex = 1;
    [Tooltip("Anchored Y position of the first (top) dialogue entry on a page.")]
    public float dialogueTopY = 180f;
    [Tooltip("Vertical distance subtracted for each subsequent dialogue entry on the page.")]
    public float dialogueVerticalSpacing = 90f;

    [Header("Monster Category (One Page Per Monster Type In Order)")]
    [Tooltip("Assign empty parent GameObjects for each monster page in order.")]
    public List<GameObject> monsterPageObjects = new List<GameObject>();

    [Header("Page Flip Buttons")]
    public Button prevPageButton;
    public Button nextPageButton;

    [Header("Debug")]
    public bool logBookDebug = false;

    private SpreadMode currentMode = SpreadMode.TitlePage;
    private int currentSpreadStartPage = 0; // Always even (0, 2, 4...) so left is even-index (1st, 3rd, 5th page) and right is odd-index (2nd, 4th...)
    private bool isOpen = false;
    private bool isAnimating = false;
    public bool IsOpen => isOpen;
    public float LastClosedTime { get; private set; } = -999f;

    private readonly List<GameObject> spawnedDialogueEntries = new List<GameObject>(); 
    private struct BookmarkCache
    {
        public Vector3 defaultLocalPos;
        public Vector3 defaultImageScale;
        public Vector3[] defaultTextScales;
        public bool cached;
    }

    private BookmarkCache dialogueBookmarkCache;
    private BookmarkCache monsterBookmarkCache;

    private void Awake()
    {
        if (openBookButton != null)
        {
            openBookButton.onClick.RemoveAllListeners();
            openBookButton.onClick.AddListener(OpenBook);
        }

        if (dialogueBookmarkButton != null)
        {
            dialogueBookmarkButton.onClick.RemoveAllListeners();
            dialogueBookmarkButton.onClick.AddListener(() => OnBookmarkClicked(dialogueBookmarkButton, SpreadMode.DialogueCategory));
        }

        if (monsterBookmarkButton != null)
        {
            monsterBookmarkButton.onClick.RemoveAllListeners();
            monsterBookmarkButton.onClick.AddListener(() => OnBookmarkClicked(monsterBookmarkButton, SpreadMode.MonsterCategory));
        }

        if (prevPageButton != null)
        {
            prevPageButton.onClick.RemoveAllListeners();
            prevPageButton.onClick.AddListener(OnPrevPageClicked);
        }

        if (nextPageButton != null)
        {
            nextPageButton.onClick.RemoveAllListeners();
            nextPageButton.onClick.AddListener(OnNextPageClicked);
        }

        CacheBookmarkDefaults(dialogueBookmarkButton, ref dialogueBookmarkCache);
        CacheBookmarkDefaults(monsterBookmarkButton, ref monsterBookmarkCache);

        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        SetBookOpenImmediate(false);
    }

    private void OnEnable()
    {
        if (MemoryBookManager.Instance != null)
        {
            MemoryBookManager.Instance.OnMemoryUpdated += RefreshIfOpen;
        }
    }

    private void OnDisable()
    {
        if (MemoryBookManager.Instance != null)
        {
            MemoryBookManager.Instance.OnMemoryUpdated -= RefreshIfOpen;
        }
    }

    private void Update()
    {
        if (!isOpen || isAnimating) { return; }

        if (Input.GetMouseButtonDown(0))
        {
            if (!IsPointerInsideBookOrOpenButton(Input.mousePosition))
            {
                CloseBook();
            }
        }
    }

    private bool IsPointerInsideBookOrOpenButton(Vector2 screenPos)
    {
        if (EventSystem.current == null) { return true; }

        PointerEventData data = new PointerEventData(EventSystem.current) { position = screenPos };
        List<RaycastResult> hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(data, hits);

        for (int i = 0; i < hits.Count; i++)
        {
            GameObject go = hits[i].gameObject;
            if (go == null) { continue; }
            if (memoryBookRoot != null && go.transform.IsChildOf(memoryBookRoot.transform))
            {
                return true;
            }
            if (openBookButton != null && (go == openBookButton.gameObject || go.transform.IsChildOf(openBookButton.transform)))
            {
                return true;
            }
        }

        return false;
    }

    public void OpenBook()
    {
        if (isAnimating) { return; }
        StartCoroutine(OpenBookRoutine());
    }

    private void CacheBookmarkDefaults(Button btn, ref BookmarkCache cache)
    {
        if (btn == null || cache.cached) { return; }

        cache.defaultLocalPos = btn.transform.localPosition;

        Image img = btn.GetComponent<Image>();
        cache.defaultImageScale = img != null ? img.rectTransform.localScale : Vector3.one;

        TMP_Text[] childTexts = btn.GetComponentsInChildren<TMP_Text>(true);
        cache.defaultTextScales = new Vector3[childTexts.Length];
        for (int i = 0; i < childTexts.Length; i++)
        {
            cache.defaultTextScales[i] = childTexts[i] != null
                ? childTexts[i].rectTransform.localScale
                : Vector3.one;
        }

        cache.cached = true;
    }

    private void ApplyBookmarkFlipped(Button btn, BookmarkCache cache, bool flipped)
    {
        if (btn == null || !cache.cached) { return; }

        Vector3 pos = cache.defaultLocalPos;
        pos.x = flipped ? -Mathf.Abs(cache.defaultLocalPos.x) : Mathf.Abs(cache.defaultLocalPos.x);
        btn.transform.localPosition = pos;

        float ySign = flipped ? -1f : 1f;

        Image img = btn.GetComponent<Image>();
        if (img != null)
        {
            Vector3 s = cache.defaultImageScale;
            s.y = Mathf.Abs(s.y) * ySign;
            img.rectTransform.localScale = s;
        }

        TMP_Text[] childTexts = btn.GetComponentsInChildren<TMP_Text>(true);
        for (int i = 0; i < childTexts.Length && i < cache.defaultTextScales.Length; i++)
        {
            if (childTexts[i] == null) { continue; }
            Vector3 s = cache.defaultTextScales[i];
            s.y = Mathf.Abs(s.y) * ySign;
            childTexts[i].rectTransform.localScale = s;
        }
    }

    private void SyncBookmarksToMode(SpreadMode mode)
    {
        bool dialogueFlipped = (mode == SpreadMode.DialogueCategory || mode == SpreadMode.MonsterCategory);
        bool monsterFlipped = (mode == SpreadMode.MonsterCategory);

        ApplyBookmarkFlipped(dialogueBookmarkButton, dialogueBookmarkCache, dialogueFlipped);
        ApplyBookmarkFlipped(monsterBookmarkButton, monsterBookmarkCache, monsterFlipped);
    }

    private IEnumerator OpenBookRoutine()
    {
        isOpen = true;
        if (memoryBookRoot != null) { memoryBookRoot.SetActive(true); }

        currentMode = SpreadMode.TitlePage;
        currentSpreadStartPage = 0;
        SyncBookmarksToMode(currentMode);
        RefreshView();

        yield return StartCoroutine(PlayOptionalAnimation(openBookAnimationState));
    }

    public void CloseBook()
    {
        if (isAnimating) { return; }
        currentMode = SpreadMode.TitlePage;
        currentSpreadStartPage = 0;
        SyncBookmarksToMode(currentMode);
        LastClosedTime = Time.unscaledTime;
        SetBookOpenImmediate(false);
    }

    private IEnumerator BookmarkAndFlipRoutine(Button bookmarkBtn, SpreadMode targetCategory)
    {
        bool changingSection = (currentMode != targetCategory);
        isAnimating = true;

        if (changingSection)
        {
            SyncBookmarksToMode(targetCategory);
            yield return StartCoroutine(PlayOptionalAnimation(flipPageAnimationState));
        }

        currentMode = targetCategory;
        currentSpreadStartPage = 0;
        isAnimating = false;
        RefreshView();
    }

    private IEnumerator FlipNextRoutine()
    {
        if (currentMode == SpreadMode.TitlePage)
        {
            isAnimating = true;
            currentMode = SpreadMode.DialogueCategory;
            currentSpreadStartPage = 0;
            SyncBookmarksToMode(currentMode);
            yield return StartCoroutine(PlayOptionalAnimation(flipPageAnimationState));
            isAnimating = false;
            RefreshView();
            yield break;
        }

        int totalPages = GetCategoryPageCount(currentMode);
        if (currentSpreadStartPage + 2 < totalPages)
        {
            isAnimating = true;
            yield return StartCoroutine(PlayOptionalAnimation(flipPageAnimationState));
            currentSpreadStartPage += 2;
            isAnimating = false;
            RefreshView();
        }
        else if (currentMode == SpreadMode.DialogueCategory)
        {
            isAnimating = true;
            currentMode = SpreadMode.MonsterCategory;
            currentSpreadStartPage = 0;
            SyncBookmarksToMode(currentMode);
            yield return StartCoroutine(PlayOptionalAnimation(flipPageAnimationState));
            isAnimating = false;
            RefreshView();
        }
    }

    private IEnumerator FlipPrevRoutine()
    {
        if (currentMode == SpreadMode.TitlePage) { yield break; }

        if (currentSpreadStartPage - 2 >= 0)
        {
            isAnimating = true;
            yield return StartCoroutine(PlayOptionalAnimation(flipPageAnimationState));
            currentSpreadStartPage -= 2;
            isAnimating = false;
            RefreshView();
        }
        else if (currentMode == SpreadMode.DialogueCategory)
        {
            isAnimating = true;
            currentMode = SpreadMode.TitlePage;
            currentSpreadStartPage = 0;
            SyncBookmarksToMode(currentMode);
            yield return StartCoroutine(PlayOptionalAnimation(flipPageAnimationState));
            isAnimating = false;
            RefreshView();
        }
        else if (currentMode == SpreadMode.MonsterCategory)
        {
            isAnimating = true;
            currentMode = SpreadMode.DialogueCategory;
            int diaPages = GetCategoryPageCount(SpreadMode.DialogueCategory);
            currentSpreadStartPage = Mathf.Max(0, ((diaPages - 1) / 2) * 2);
            SyncBookmarksToMode(currentMode);
            yield return StartCoroutine(PlayOptionalAnimation(flipPageAnimationState));
            isAnimating = false;
            RefreshView();
        }
    }

    private void PopulateDialoguePage(int pageIndex, Transform container)
    {
        if (container == null || dialogueEntryPrefab == null || MemoryBookManager.Instance == null) { return; }

        List<UnlockedDialogueMemory> entries = MemoryBookManager.Instance.GetDialoguesForPage(pageIndex);
        for (int i = 0; i < entries.Count; i++)
        {
            UnlockedDialogueMemory entry = entries[i];
            GameObject obj = Instantiate(dialogueEntryPrefab, container);
            spawnedDialogueEntries.Add(obj);

            RectTransform rt = obj.GetComponent<RectTransform>();
            if (rt != null)
            {
                Vector2 anchored = rt.anchoredPosition;
                anchored.y = dialogueTopY - (i * dialogueVerticalSpacing);
                rt.anchoredPosition = anchored;
            }

            TMP_Text[] texts = obj.GetComponentsInChildren<TMP_Text>(true);
            if (texts != null && texts.Length > 0)
            {
                if (dialogueTextIndex >= 0 && dialogueTextIndex < texts.Length && texts[dialogueTextIndex] != null)
                {
                    texts[dialogueTextIndex].text = entry.lineText;
                }
                if (speakerNameTextIndex >= 0 && speakerNameTextIndex < texts.Length && texts[speakerNameTextIndex] != null)
                {
                    texts[speakerNameTextIndex].text = entry.speakerName;
                }
            }
        }
    }

    private void SetBookOpenImmediate(bool open)
    {
        isOpen = open;
        if (memoryBookRoot != null) { memoryBookRoot.SetActive(open); }
    }

    private void OnBookmarkClicked(Button bookmarkBtn, SpreadMode targetCategory)
    {
        if (!isOpen || isAnimating) { return; }
        StartCoroutine(BookmarkAndFlipRoutine(bookmarkBtn, targetCategory));
    }

    private void OnNextPageClicked()
    {
        if (!isOpen || isAnimating) { return; }
        StartCoroutine(FlipNextRoutine());
    }

    private void OnPrevPageClicked()
    {
        if (!isOpen || isAnimating) { return; }
        StartCoroutine(FlipPrevRoutine());
    }

    private IEnumerator PlayOptionalAnimation(string stateName)
    {
        if (bookAnimator == null || string.IsNullOrEmpty(stateName))
        {
            yield break;
        }

        bookAnimator.enabled = true;
        bookAnimator.Play(stateName, 0, 0f);
        yield return null;

        AnimatorStateInfo info = bookAnimator.GetCurrentAnimatorStateInfo(0);
        float length = info.length > 0f ? info.length : 0.25f;
        float elapsed = 0f;
        while (elapsed < length)
        {
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }
    }

    private int GetCategoryPageCount(SpreadMode mode)
    {
        if (mode == SpreadMode.DialogueCategory)
        {
            int monsterCount = monsterPageObjects != null ? monsterPageObjects.Count : 0;
            return MemoryBookManager.Instance != null
                ? MemoryBookManager.Instance.GetDialoguePageCount(monsterCount)
                : 1;
        }
        if (mode == SpreadMode.MonsterCategory)
        {
            return monsterPageObjects != null ? monsterPageObjects.Count : 0;
        }
        return 1;
    }

    private void RefreshIfOpen()
    {
        if (isOpen)
        {
            RefreshView();
        }
    }

    private void RefreshView()
    {
        ClearSpawnedDialogueEntries();
        HideAllMonsterPages();

        bool isTitle = currentMode == SpreadMode.TitlePage;
        if (titlePageRoot != null) { titlePageRoot.SetActive(isTitle); }
        if (firstPageBackground != null) { firstPageBackground.SetActive(isTitle); }
        if (spreadRoot != null) { spreadRoot.SetActive(!isTitle); }

        if (prevPageButton != null)
        {
            prevPageButton.gameObject.SetActive(!isTitle);
        }

        if (nextPageButton != null)
        {
            if (isTitle)
            {
                nextPageButton.gameObject.SetActive(true);
            }
            else
            {
                int totalPages = GetCategoryPageCount(currentMode);
                bool hasMoreInCategory = currentSpreadStartPage + 2 < totalPages;
                bool canGoToNextCategory = currentMode == SpreadMode.DialogueCategory;
                nextPageButton.gameObject.SetActive(hasMoreInCategory || canGoToNextCategory);
            }
        }

        if (isTitle) { return; }

        int leftPageIdx = currentSpreadStartPage;
        int rightPageIdx = currentSpreadStartPage + 1;
        int pageCount = GetCategoryPageCount(currentMode);

        if (currentMode == SpreadMode.DialogueCategory)
        {
            PopulateDialoguePage(leftPageIdx, leftPageContainer);
            if (rightPageIdx < pageCount)
            {
                PopulateDialoguePage(rightPageIdx, rightPageContainer);
            }
        }
        else if (currentMode == SpreadMode.MonsterCategory)
        {
            PopulateMonsterPage(leftPageIdx, leftPageContainer);
            if (rightPageIdx < pageCount)
            {
                PopulateMonsterPage(rightPageIdx, rightPageContainer);
            }
        }
    }

    private void PopulateMonsterPage(int monsterIndex, Transform container)
    {
        if (container == null || monsterPageObjects == null) { return; }
        if (monsterIndex < 0 || monsterIndex >= monsterPageObjects.Count) { return; }

        GameObject pageObj = monsterPageObjects[monsterIndex];
        if (pageObj == null) { return; }

        bool encountered = MemoryBookManager.Instance != null &&
                           MemoryBookManager.Instance.HasEncounteredMonster(monsterIndex);

        if (!encountered)
        {
            pageObj.SetActive(false);
            return;
        }

        pageObj.transform.SetParent(container, false);
        pageObj.SetActive(true);
    }

    private void ClearSpawnedDialogueEntries()
    {
        for (int i = 0; i < spawnedDialogueEntries.Count; i++)
        {
            if (spawnedDialogueEntries[i] != null)
            {
                Destroy(spawnedDialogueEntries[i]);
            }
        }
        spawnedDialogueEntries.Clear();
    }

    private void HideAllMonsterPages()
    {
        if (monsterPageObjects == null) { return; }
        for (int i = 0; i < monsterPageObjects.Count; i++)
        {
            if (monsterPageObjects[i] != null)
            {
                monsterPageObjects[i].SetActive(false);
            }
        }
    }

    public static bool IsBlockingWorldClick(float? customGracePeriod = null)
    {
        MemoryBookUI book = Instance != null ? Instance : FindAnyObjectByType<MemoryBookUI>();
        if (book == null) { return false; }

        float grace = customGracePeriod ?? book.closeGracePeriod;
        return book.IsOpen || (Time.unscaledTime - book.LastClosedTime < grace);
    }
}