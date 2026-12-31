using System;
using UnityEngine;

public class BossQTEProjectile : MonoBehaviour
{
    public int laneIndex;
    public float spawnX;
    public float targetLineX;
    public float hitWindowHalfWidth;
    public float missPastOffset;
    public float travelDuration;
    public Vector3 playerMissDestination;
    public float missDiveSpeed = 400f;
    public int damageOnMiss = 2;

    public SpriteRenderer spriteRenderer;
    public RectTransform clickRect;
    public Camera clickCamera;

    private float startY;
    private bool missedToPlayer;
    private bool frozen;
    private bool resolved;
    private float moveSpeedX;

    public bool IsResolved => resolved;
    public bool IsDivingToPlayer => missedToPlayer;

    public Action<BossQTEProjectile> OnHitByPlayer;
    public Action<BossQTEProjectile> OnMissDamagePlayer;

    public void Initialize(
        int lane,
        float startX,
        float y,
        float lineX,
        float halfWindow,
        float pastOffset,
        float duration,
        Vector3 missDest,
        float diveSpeed,
        int missDamage,
        Sprite sprite,
        Camera cam = null)
    {
        laneIndex = lane;
        spawnX = startX;
        startY = y;
        targetLineX = lineX;
        hitWindowHalfWidth = Mathf.Max(0.01f, halfWindow);
        missPastOffset = Mathf.Max(0f, pastOffset);
        travelDuration = Mathf.Max(0.05f, duration);
        playerMissDestination = missDest;
        missDiveSpeed = Mathf.Max(1f, diveSpeed);
        damageOnMiss = missDamage;
        clickCamera = cam;
        moveSpeedX = Mathf.Abs(spawnX - targetLineX) / Mathf.Max(0.05f, duration);

        if (spriteRenderer == null) { spriteRenderer = GetComponentInChildren<SpriteRenderer>(); }
        if (clickRect == null) { clickRect = GetComponentInChildren<RectTransform>(); }
        if (spriteRenderer != null && sprite != null) { spriteRenderer.sprite = sprite; }

        transform.position = new Vector3(spawnX, startY, transform.position.z);
        transform.rotation = Quaternion.identity;
        missedToPlayer = false;
        frozen = false;
        resolved = false;
    }

    public bool IsWithinHitWindow()
    {
        if (resolved || missedToPlayer || frozen) { return false; }
        return Mathf.Abs(transform.position.x - targetLineX) <= hitWindowHalfWidth;
    }

    public bool IsClickedAt(Vector2 screenPos)
    {
        if (resolved || missedToPlayer || frozen) { return false; }

        if (clickRect != null && clickRect.GetComponentInParent<Canvas>() != null)
        {
            Camera canvasCam = PlayerSceneFlow.ResolveCanvasCamera(clickRect, clickCamera);
            if (RectTransformUtility.RectangleContainsScreenPoint(clickRect, screenPos, canvasCam))
            {
                return true;
            }
        }

        Camera worldCam = clickCamera != null ? clickCamera : Camera.main;
        if (worldCam == null) { return false; }

        float zDist = Mathf.Abs(worldCam.transform.position.z - transform.position.z);
        Vector3 worldPoint = worldCam.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, zDist));
        Vector2 point2D = new Vector2(worldPoint.x, worldPoint.y);

        Collider2D col = GetComponentInChildren<Collider2D>();
        if (col != null && col.OverlapPoint(point2D))
        {
            return true;
        }

        if (spriteRenderer != null && spriteRenderer.sprite != null)
        {
            Bounds b = spriteRenderer.bounds;
            if (point2D.x >= b.min.x && point2D.x <= b.max.x &&
                point2D.y >= b.min.y && point2D.y <= b.max.y)
            {
                return true;
            }
        }

        return false;
    }

    public void ConsumeByPlayerHit()
    {
        if (resolved || missedToPlayer) { return; }
        resolved = true;
        OnHitByPlayer?.Invoke(this);
        Destroy(gameObject);
    }

    public void FreezeMidAir()
    {
        frozen = true;
    }

    private bool IsPausedByOverlays()
    {
        if (MemoryBookUI.IsBlockingWorldClick()) { return true; }

        InventoryUI invUi = FindAnyObjectByType<InventoryUI>();
        return invUi != null && invUi.IsBlockingOverlayOpen;
    }

    private void Update()
    {
        if (resolved || frozen) { return; }
        if (IsPausedByOverlays()) { return; }

        if (!missedToPlayer)
        {
            float nextX = transform.position.x - moveSpeedX * Time.deltaTime;
            transform.position = new Vector3(nextX, startY, transform.position.z);

            float missThresholdX = targetLineX - missPastOffset;
            if (nextX < missThresholdX)
            {
                missedToPlayer = true;
                Vector3 dir = (playerMissDestination - transform.position).normalized;
                float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
                transform.rotation = Quaternion.Euler(0f, 0f, angle);
            }
        }
        else
        {
            transform.position = Vector3.MoveTowards(
                transform.position,
                playerMissDestination,
                missDiveSpeed * Time.deltaTime
            );

            if ((transform.position - playerMissDestination).sqrMagnitude <= 0.01f)
            {
                resolved = true;
                OnMissDamagePlayer?.Invoke(this);
                Destroy(gameObject);
            }
        }
    }
}