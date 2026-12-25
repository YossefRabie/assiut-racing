using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public enum ToastStyle { Gold, Cyan, Red, Green, Magenta }

[System.Serializable]
public class PlayerHudElements
{
    public GameObject viewportRoot;
    public Text speedNumberText;
    public Text vehicleNameText;
    public Image nitroFillImage;
    public Text positionText;
    public Text lapText;
    public Text statusPillText;
    public Image[] checkpointPips;
    public Sprite pipEmptySprite;
    public Sprite pipFilledSprite;

    public GameObject toastPanel;
    public Image toastBgImage;
    public Text toastText;
}

// Manages 3-2-1-GO countdown, 1-to-4 player split-screen layouts, laps, ordered checkpoints,
// live rankings, racing toasts, multi-finisher podium, Pause menu, How to Play, and Winner screen.
public class RaceManager : MonoBehaviour
{
    public static RaceManager Instance { get; private set; }

    [Header("Race Settings")]
    public string trackDisplayName = "NILE CORNICHE DUSK";
    public string nextTrackSceneName = "Track2_NightCorniche";
    public CarController[] cars;
    public ChaseCamera[] playerCameras;
    public VehicleSpec[] vehicleRoster;
    public Checkpoint[] orderedCheckpoints;
    public int totalLaps = 2;
    public int checkpointsPerLap = 4;
    public float fallHeight = -8f;
    public bool playCountdownOnStart = true;

    [Header("Split-Screen Player HUDs")]
    public PlayerHudElements[] playerHuds;
    public Text timerHudText;
    public RectTransform timerHudBar;
    public GameObject horizontalDividerBlack;
    public GameObject horizontalDividerAccent;
    public GameObject verticalDividerBlack;
    public GameObject verticalDividerAccent;
    public GameObject threePlayerStandingsPanel;
    public Text threePlayerStandingsText;

    // Live mini-map (built in code at Awake; one colored dot per player over the checkpoint bounds).
    GameObject minimapRoot;
    readonly RectTransform[] minimapDots = new RectTransform[4];
    readonly RectTransform[] minimapSpinners = new RectTransform[4];
    Vector2 minimapMinXZ;
    Vector2 minimapMaxXZ;
    float minimapWidth = 148f;
    float minimapHeight = 84f;
    bool minimapReady;

    [Header("Countdown & Toasts")]
    public GameObject countdownRoot;
    public Text countdownText;
    public Sprite toastGoldSprite;
    public Sprite toastCyanSprite;
    public Sprite toastRedSprite;
    public Sprite toastGreenSprite;
    public Sprite toastMagentaSprite;

    [Header("Overlays & Menus")]
    public GameObject pausePanel;
    public GameObject howToPlayPanel;
    public GameObject winnerPanel;
    public Text winnerHeadlineText;
    public Text winnerSubText;
    public Text winnerTimeText;

    [Header("Audio")]
    public AudioSource winSound;
    public AudioSource uiClickSound;
    public AudioSource countdownSound;

    class CarProgress
    {
        public int lap = 1;
        public int nextCheckpoint;
        public int totalPassed;
        public Vector3 respawnPosition;
        public Quaternion respawnRotation;
        public bool finished;
        public int finishOrder;
        public float finishTime;
        public float toastTimer;
        public Coroutine toastRoutine;
    }

    static readonly float[] RespawnLaneOffsets = { -3.9f, -1.3f, 1.3f, 3.9f };

    readonly List<CarController> activeCars = new List<CarController>();
    readonly Dictionary<CarController, CarProgress> progress = new Dictionary<CarController, CarProgress>();
    readonly Dictionary<CarController, string> selectedVehicleNames = new Dictionary<CarController, string>();
    readonly Dictionary<CarController, PlayerHudElements> carHudLookup = new Dictionary<CarController, PlayerHudElements>();

    int activePlayerCount = 1;
    int requiredFinishers = 1;
    int finishedCount;
    float raceTime;
    bool raceOver;
    bool isPaused;
    bool countdownActive;

    public int ActivePlayerCount => activePlayerCount;
    public float EngineVolumeScale => activePlayerCount <= 1 ? 1f : (activePlayerCount == 2 ? 0.85f : (activePlayerCount == 3 ? 0.65f : 0.55f));

    void Awake()
    {
        Instance = this;
        Time.timeScale = 1f;

        if (orderedCheckpoints == null || orderedCheckpoints.Length == 0)
        {
            List<Checkpoint> found = new List<Checkpoint>(FindObjectsByType<Checkpoint>());
            found.Sort((a, b) => a.checkpointIndex.CompareTo(b.checkpointIndex));
            orderedCheckpoints = found.ToArray();
        }

        // Surface grip per track: wet dusk asphalt (Track 1) < damp Barrage deck (Track 3) < dry night (Track 2/4).
        string sceneName = SceneManager.GetActiveScene().name;
        CarController.SurfaceGrip = sceneName == "Track1_Corniche" ? 0.88f
            : sceneName == "Track3_BarrageMedium" ? 0.95f
            : 1.0f;

        ConfigureActivePlayersAndLayout();
        ApplySelectedVehicles();
        BuildMinimap();

        foreach (CarController car in activeCars)
        {
            progress[car] = new CarProgress
            {
                respawnPosition = car.transform.position,
                respawnRotation = car.transform.rotation
            };
        }

        if (pausePanel != null) pausePanel.SetActive(false);
        if (howToPlayPanel != null) howToPlayPanel.SetActive(false);
        if (winnerPanel != null) winnerPanel.SetActive(false);
        if (countdownRoot != null) countdownRoot.SetActive(false);

        if (playerHuds != null)
        {
            foreach (var h in playerHuds)
                if (h != null && h.toastPanel != null)
                    h.toastPanel.SetActive(false);
        }
    }

    void ConfigureActivePlayersAndLayout()
    {
        int available = cars != null ? cars.Length : 0;
        activePlayerCount = Mathf.Clamp(VehicleSelection.PlayerCount, 1, Mathf.Max(1, available));
        // 1P -> 1 finisher; 2P -> 1 finisher; 3P -> 2 finishers; 4P -> 3 finishers.
        requiredFinishers = activePlayerCount <= 2 ? 1 : Mathf.Min(3, activePlayerCount - 1);

        activeCars.Clear();
        carHudLookup.Clear();

        for (int i = 0; i < available; i++)
        {
            bool active = i < activePlayerCount;
            CarController car = cars[i];
            if (car != null)
            {
                car.gameObject.SetActive(active);
                if (active) activeCars.Add(car);
            }

            if (playerCameras != null && i < playerCameras.Length && playerCameras[i] != null)
            {
                playerCameras[i].gameObject.SetActive(active);
                if (active)
                    playerCameras[i].SetViewportRect(GetViewportRect(i, activePlayerCount));
            }

            if (playerHuds != null && i < playerHuds.Length && playerHuds[i] != null)
            {
                PlayerHudElements hud = playerHuds[i];
                if (hud.viewportRoot != null)
                {
                    hud.viewportRoot.SetActive(active);
                    if (active)
                    {
                        Rect vp = GetViewportRect(i, activePlayerCount);
                        RectTransform rt = hud.viewportRoot.GetComponent<RectTransform>();
                        if (rt != null)
                        {
                            rt.anchorMin = new Vector2(vp.x, vp.y);
                            rt.anchorMax = new Vector2(vp.xMax, vp.yMax);
                            rt.anchoredPosition = Vector2.zero;
                            rt.sizeDelta = Vector2.zero;
                        }
                        ApplyHudQuadrantScale(hud.viewportRoot.transform, activePlayerCount >= 3 ? 0.78f : 1f);
                    }
                }
                if (active && car != null)
                    carHudLookup[car] = hud;
            }
        }

        bool showHorizontal = activePlayerCount >= 2;
        bool showVertical = activePlayerCount >= 3;
        if (horizontalDividerBlack != null) horizontalDividerBlack.SetActive(showHorizontal);
        if (horizontalDividerAccent != null) horizontalDividerAccent.SetActive(showHorizontal);
        if (verticalDividerBlack != null) verticalDividerBlack.SetActive(showVertical);
        if (verticalDividerAccent != null) verticalDividerAccent.SetActive(showVertical);
        if (threePlayerStandingsPanel != null) threePlayerStandingsPanel.SetActive(activePlayerCount == 3);

        if (timerHudBar != null)
        {
            if (activePlayerCount >= 3)
            {
                timerHudBar.anchorMin = new Vector2(0.5f, 0.5f);
                timerHudBar.anchorMax = new Vector2(0.5f, 0.5f);
                timerHudBar.pivot = new Vector2(0.5f, 0.5f);
                timerHudBar.anchoredPosition = Vector2.zero;
                timerHudBar.sizeDelta = new Vector2(246f, 42f);
            }
            else
            {
                timerHudBar.anchorMin = new Vector2(0.5f, 1f);
                timerHudBar.anchorMax = new Vector2(0.5f, 1f);
                timerHudBar.pivot = new Vector2(0.5f, 1f);
                timerHudBar.anchoredPosition = Vector2.zero;
                timerHudBar.sizeDelta = new Vector2(360f, 48f);
            }
        }
    }

    static Rect GetViewportRect(int index, int count)
    {
        if (count <= 1) return new Rect(0f, 0f, 1f, 1f);
        if (count == 2)
        {
            return index == 0
                ? new Rect(0f, 0.5f, 1f, 0.5f)
                : new Rect(0f, 0f, 1f, 0.5f);
        }
        switch (index)
        {
            case 0:  return new Rect(0f, 0.5f, 0.5f, 0.5f);   // Top-Left
            case 1:  return new Rect(0.5f, 0.5f, 0.5f, 0.5f); // Top-Right
            case 2:  return new Rect(0f, 0f, 0.5f, 0.5f);     // Bottom-Left
            default: return new Rect(0.5f, 0f, 0.5f, 0.5f);   // Bottom-Right
        }
    }

    static void ApplyHudQuadrantScale(Transform viewportRoot, float scale)
    {
        Transform badge = viewportRoot.Find("PositionLapBadge");
        if (badge != null) badge.localScale = Vector3.one * scale;
        Transform speedo = viewportRoot.Find("SpeedometerCluster");
        if (speedo != null) speedo.localScale = Vector3.one * scale;
        Transform toast = viewportRoot.Find("RacingToast");
        if (toast != null)
        {
            toast.localScale = Vector3.one * scale;
            RectTransform trt = toast.GetComponent<RectTransform>();
            if (trt != null)
                trt.anchoredPosition = new Vector2(0f, scale < 0.95f ? -76f : -66f);
        }
    }

    void ApplySelectedVehicles()
    {
        if (vehicleRoster == null || vehicleRoster.Length == 0) return;

        for (int i = 0; i < activeCars.Count; i++)
        {
            CarController car = activeCars[i];
            int idx = VehicleSelection.ClampIndex(VehicleSelection.GetIndexForPlayer(car.playerNumber), vehicleRoster.Length);
            VehicleSpec spec = vehicleRoster[idx];
            if (spec == null || spec.visualPrefab == null) continue;

            Transform oldVisual = car.transform.Find("VisualModel");
            if (oldVisual != null)
            {
                oldVisual.name = "OldVisual_Removing";
                Destroy(oldVisual.gameObject);
            }

            GameObject newVisual = Instantiate(spec.visualPrefab, car.transform);
            newVisual.name = "VisualModel";
            newVisual.transform.localPosition = Vector3.zero;
            newVisual.transform.localRotation = Quaternion.identity;
            newVisual.transform.localScale = Vector3.one;

            BoxCollider col = car.GetComponent<BoxCollider>();
            if (col != null)
            {
                float bodyH = Mathf.Max(0.75f, spec.colliderSize.y - 0.30f);
                col.size = new Vector3(spec.colliderSize.x * 0.96f, bodyH, spec.colliderSize.z * 0.94f);
                col.center = new Vector3(0f, 0.30f + bodyH * 0.5f, 0f);
            }
            CapsuleCollider belly = car.GetComponent<CapsuleCollider>();
            if (belly == null) belly = car.gameObject.AddComponent<CapsuleCollider>();
            belly.direction = 2;
            belly.radius = 0.28f;
            belly.height = Mathf.Max(1.8f, spec.colliderSize.z * 0.94f);
            belly.center = new Vector3(0f, 0.28f, 0f);
            if (col != null && col.sharedMaterial != null)
                belly.sharedMaterial = col.sharedMaterial;

            List<Transform> wheels = new List<Transform>();
            foreach (Transform t in newVisual.GetComponentsInChildren<Transform>(true))
            {
                if (t.name.StartsWith("Wheel_"))
                    wheels.Add(t);
            }
            car.wheels = wheels.ToArray();

            if (car.nitroFlames != null)
                car.nitroFlames.transform.localPosition = new Vector3(0f, 0.34f, spec.rearBumperZ - 0.14f);
            if (car.tireSmoke != null)
                car.tireSmoke.transform.localPosition = new Vector3(0f, 0.20f, spec.rearBumperZ + 0.55f);
            if (car.brakeGlowObject != null)
                car.brakeGlowObject.transform.localPosition = new Vector3(0f, spec.taillightY, spec.rearBumperZ - 0.04f);

            Transform beamL = car.transform.Find("HeadlightBeamL");
            Transform beamR = car.transform.Find("HeadlightBeamR");
            Transform tailGlow = car.transform.Find("TaillightRunningGlow");
            if (beamL != null) beamL.localPosition = new Vector3(-0.62f, spec.headlightY, spec.frontHeadlightZ + 0.05f);
            if (beamR != null) beamR.localPosition = new Vector3(0.62f, spec.headlightY, spec.frontHeadlightZ + 0.05f);
            if (tailGlow != null) tailGlow.localPosition = new Vector3(0f, spec.taillightY, spec.rearBumperZ - 0.16f);

            // +15% top speed and punch over the garage spec values (player-requested speed boost).
            car.maxSpeed = spec.maxSpeed * 1.15f;
            car.acceleration = spec.acceleration * 1.15f;
            car.turnSpeed = spec.turnSpeed;
            car.nitroDrainRate = spec.nitroDrainRate;

            RealisticProfile profile = VehicleSelection.GetRealisticProfile(idx);
            car.ApplyVehicleProfile(profile.mass, profile.centerOfMassY, profile.wheelBase, profile.tireGrip);

            selectedVehicleNames[car] = spec.displayName;
            if (carHudLookup.TryGetValue(car, out PlayerHudElements hud) && hud.vehicleNameText != null)
            {
                hud.vehicleNameText.text = "P" + car.playerNumber + "  //  " + spec.displayName;
                hud.vehicleNameText.color = VehicleSelection.GetPlayerColor(car.playerNumber);
            }
        }
    }

    void Start()
    {
        if (playCountdownOnStart && countdownRoot != null && countdownText != null)
            StartCoroutine(RunCountdownSequence());
    }

    IEnumerator RunCountdownSequence()
    {
        countdownActive = true;
        foreach (CarController c in activeCars)
            c.CanControl = false;

        if (countdownSound != null) countdownSound.Play();
        countdownRoot.SetActive(true);

        string[] steps = { "3", "2", "1", "GO!" };
        Color[] colors =
        {
            new Color(1.0f, 0.25f, 0.22f),
            new Color(1.0f, 0.62f, 0.10f),
            new Color(1.0f, 0.86f, 0.12f),
            new Color(0.0f, 0.94f, 1.0f)
        };

        for (int i = 0; i < steps.Length; i++)
        {
            countdownText.text = steps[i];
            countdownText.color = colors[i];
            countdownText.rectTransform.localScale = Vector3.one * 1.45f;

            if (i == steps.Length - 1)
            {
                countdownActive = false;
                foreach (CarController c in activeCars)
                    c.CanControl = true;
            }

            float dur = i == steps.Length - 1 ? 0.65f : 0.78f;
            float t = 0f;
            while (t < dur)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / dur);
                countdownText.rectTransform.localScale = Vector3.Lerp(Vector3.one * 1.45f, Vector3.one * 0.95f, k);
                yield return null;
            }
        }

        countdownRoot.SetActive(false);
    }

    public void SkipCountdown()
    {
        StopAllCoroutines();
        countdownActive = false;
        if (countdownRoot != null) countdownRoot.SetActive(false);
        foreach (CarController c in activeCars)
            c.CanControl = true;
    }

    void Update()
    {
        Keyboard kb = Keyboard.current;
        if (!raceOver && !countdownActive && kb != null && (kb.escapeKey.wasPressedThisFrame || kb.pKey.wasPressedThisFrame))
            TogglePause();

        if (!raceOver && !isPaused && !countdownActive)
            raceTime += Time.deltaTime;

        foreach (CarController car in activeCars)
        {
            if (car.transform.position.y < fallHeight)
                RespawnCarAtLastCheckpoint(car);

            if (!raceOver && !isPaused && !countdownActive && !progress[car].finished && car.SpeedKmh > 12f)
                CheckWrongWay(car);
        }

        UpdateHud();
    }

    void CheckWrongWay(CarController car)
    {
        if (orderedCheckpoints == null || orderedCheckpoints.Length == 0) return;
        CarProgress p = progress[car];
        int idx = Mathf.Clamp(p.nextCheckpoint, 0, orderedCheckpoints.Length - 1);
        Checkpoint cp = orderedCheckpoints[idx];
        if (cp == null) return;

        Vector3 toCp = Vector3.ProjectOnPlane(cp.transform.position - car.transform.position, Vector3.up).normalized;
        float align = Vector3.Dot(Vector3.ProjectOnPlane(car.transform.forward, Vector3.up).normalized, toCp);
        if (align < -0.45f && p.toastTimer <= 0f)
        {
            ShowToast(car, "WRONG WAY!", ToastStyle.Red, 0.55f);
        }
    }

    float ComputeRaceScore(CarController car)
    {
        CarProgress p = progress[car];
        if (p.finished)
            return 1000000f - p.finishOrder * 1000f;

        float score = p.totalPassed * 1000f;
        if (orderedCheckpoints != null && orderedCheckpoints.Length > 0)
        {
            int idx = Mathf.Clamp(p.nextCheckpoint, 0, orderedCheckpoints.Length - 1);
            if (orderedCheckpoints[idx] != null)
            {
                float dist = Vector3.Distance(car.transform.position, orderedCheckpoints[idx].transform.position);
                score += Mathf.Clamp(500f - dist, 0f, 500f);
            }
        }
        return score;
    }

    void UpdateHud()
    {
        if (timerHudText != null)
            timerHudText.text = FormatTime(raceTime, false);

        if (activeCars.Count == 0) return;

        int[] ranks = new int[activeCars.Count];
        float[] scores = new float[activeCars.Count];
        for (int i = 0; i < activeCars.Count; i++)
            scores[i] = ComputeRaceScore(activeCars[i]);

        for (int i = 0; i < activeCars.Count; i++)
        {
            int r = 1;
            for (int j = 0; j < activeCars.Count; j++)
            {
                if (i != j && scores[j] > scores[i])
                    r++;
            }
            ranks[i] = r;
        }

        for (int i = 0; i < activeCars.Count; i++)
        {
            CarController car = activeCars[i];
            if (!carHudLookup.TryGetValue(car, out PlayerHudElements hud)) continue;
            CarProgress p = progress[car];
            if (p.toastTimer > 0f) p.toastTimer -= Time.deltaTime;

            if (hud.speedNumberText != null)
                hud.speedNumberText.text = Mathf.RoundToInt(car.SpeedKmh).ToString();

            if (hud.nitroFillImage != null)
                hud.nitroFillImage.fillAmount = car.NitroNormalized;

            if (hud.positionText != null)
            {
                hud.positionText.text = VehicleSelection.FormatOrdinal(ranks[i]);
                hud.positionText.color = GetRankColor(ranks[i]);
            }

            if (hud.lapText != null)
                hud.lapText.text = "LAP " + Mathf.Min(p.lap, totalLaps) + "/" + totalLaps;

            if (hud.checkpointPips != null)
            {
                for (int k = 0; k < hud.checkpointPips.Length; k++)
                {
                    if (hud.checkpointPips[k] == null) continue;
                    hud.checkpointPips[k].sprite = (k < p.nextCheckpoint)
                        ? hud.pipFilledSprite
                        : hud.pipEmptySprite;
                }
            }

            if (hud.statusPillText != null)
            {
                if (p.finished)
                {
                    hud.statusPillText.text = "FINISHED " + VehicleSelection.FormatOrdinal(p.finishOrder);
                    hud.statusPillText.color = new Color(1.0f, 0.78f, 0.08f);
                }
                else if (car.IsSlowed)
                {
                    hud.statusPillText.text = "OIL SLOW";
                    hud.statusPillText.color = new Color(1.0f, 0.30f, 0.36f);
                }
                else if (car.ShieldActive)
                {
                    hud.statusPillText.text = "SHIELD ON";
                    hud.statusPillText.color = new Color(0.15f, 1.0f, 0.65f);
                }
                else if (car.IsTurboActive)
                {
                    hud.statusPillText.text = "NITRO ACTIVE";
                    hud.statusPillText.color = new Color(1.0f, 0.78f, 0.08f);
                }
                else
                {
                    hud.statusPillText.text = "NITRO";
                    hud.statusPillText.color = new Color(0.75f, 0.80f, 0.88f);
                }
            }
        }

        if (activePlayerCount == 3 && threePlayerStandingsText != null)
        {
            List<CarController> sorted = GetSortedStandings();
            StringBuilder sb = new StringBuilder();
            for (int r = 0; r < sorted.Count; r++)
            {
                CarController c = sorted[r];
                CarProgress cp = progress[c];
                string cname = selectedVehicleNames.ContainsKey(c) ? selectedVehicleNames[c] : ("CAR " + c.playerNumber);
                if (r > 0) sb.Append('\n');
                sb.Append(VehicleSelection.FormatOrdinal(r + 1))
                  .Append("   P").Append(c.playerNumber)
                  .Append("  //  ").Append(cname);
                if (cp.finished)
                    sb.Append("   (").Append(FormatTime(cp.finishTime, true)).Append(")");
                else
                    sb.Append("   •  LAP ").Append(Mathf.Min(cp.lap, totalLaps)).Append("/").Append(totalLaps);
            }
            threePlayerStandingsText.text = sb.ToString();
        }

        UpdateMinimap();
    }

    void BuildMinimap()
    {
        Canvas canvas = null;
        if (timerHudText != null) canvas = timerHudText.GetComponentInParent<Canvas>();
        if (canvas == null && timerHudBar != null) canvas = timerHudBar.GetComponentInParent<Canvas>();
        if (canvas == null) canvas = FindAnyObjectByType<Canvas>();
        if (canvas == null || orderedCheckpoints == null || orderedCheckpoints.Length == 0) return;

        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        foreach (Checkpoint cp in orderedCheckpoints)
        {
            if (cp == null) continue;
            Vector3 p = cp.transform.position;
            minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
            minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z);
        }
        if (maxX <= minX || maxZ <= minZ) return;

        float padX = (maxX - minX) * 0.18f + 8f;
        float padZ = (maxZ - minZ) * 0.18f + 8f;
        minimapMinXZ = new Vector2(minX - padX, minZ - padZ);
        minimapMaxXZ = new Vector2(maxX + padX, maxZ + padZ);

        float rangeX = Mathf.Max(40f, minimapMaxXZ.x - minimapMinXZ.x);
        float rangeZ = Mathf.Max(40f, minimapMaxXZ.y - minimapMinXZ.y);
        minimapWidth = 176f;
        minimapHeight = Mathf.Clamp(minimapWidth * rangeZ / rangeX, 64f, 112f);

        GameObject border = new GameObject("MinimapBorder", typeof(RectTransform), typeof(Image));
        border.transform.SetParent(canvas.transform, false);
        border.transform.SetAsFirstSibling(); // draw under the pause/winner panels
        RectTransform brt = border.GetComponent<RectTransform>();
        brt.anchorMin = new Vector2(0.5f, 1f);
        brt.anchorMax = new Vector2(0.5f, 1f);
        brt.pivot = new Vector2(0.5f, 1f);
        brt.anchoredPosition = new Vector2(0f, -54f);
        brt.sizeDelta = new Vector2(minimapWidth + 4f, minimapHeight + 4f);
        border.GetComponent<Image>().color = new Color(1f, 0.75f, 0.08f, 0.9f);

        GameObject bg = new GameObject("MinimapBG", typeof(RectTransform), typeof(Image));
        bg.transform.SetParent(border.transform, false);
        RectTransform bgrt = bg.GetComponent<RectTransform>();
        bgrt.anchorMin = Vector2.zero;
        bgrt.anchorMax = Vector2.one;
        bgrt.offsetMin = new Vector2(2f, 2f);
        bgrt.offsetMax = new Vector2(-2f, -2f);
        bg.GetComponent<Image>().color = new Color(0.02f, 0.03f, 0.06f, 0.82f);

        // Map a world position to panel-local coordinates (panel center = 0,0, +Z = up/north).
        Vector2 MapPoint(Vector3 w)
        {
            float nx = Mathf.Clamp01((w.x - minimapMinXZ.x) / rangeX);
            float ny = Mathf.Clamp01((w.z - minimapMinXZ.y) / rangeZ);
            return new Vector2((nx - 0.5f) * (minimapWidth - 20f), (ny - 0.5f) * (minimapHeight - 20f));
        }

        // Track path: glowing segments joining the checkpoints in order (closed loop).
        int cpCount = orderedCheckpoints.Length;
        for (int k = 0; k < cpCount; k++)
        {
            Vector2 a = MapPoint(orderedCheckpoints[k].transform.position);
            Vector2 b = MapPoint(orderedCheckpoints[(k + 1) % cpCount].transform.position);
            GameObject seg = new GameObject("MinimapPath", typeof(RectTransform), typeof(Image));
            seg.transform.SetParent(bg.transform, false);
            RectTransform srt = seg.GetComponent<RectTransform>();
            srt.anchorMin = new Vector2(0.5f, 0.5f);
            srt.anchorMax = new Vector2(0.5f, 0.5f);
            srt.pivot = new Vector2(0.5f, 0.5f);
            Vector2 delta = b - a;
            srt.anchoredPosition = (a + b) * 0.5f;
            srt.sizeDelta = new Vector2(delta.magnitude + 4f, 3f);
            srt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
            seg.GetComponent<Image>().color = new Color(0.55f, 0.82f, 1f, 0.9f);
        }

        // Checkpoint markers: white squares, gold diamond for the start/finish gate.
        for (int k = 0; k < cpCount; k++)
        {
            GameObject marker = new GameObject("MinimapCP", typeof(RectTransform), typeof(Image));
            marker.transform.SetParent(bg.transform, false);
            RectTransform mrt = marker.GetComponent<RectTransform>();
            mrt.anchorMin = new Vector2(0.5f, 0.5f);
            mrt.anchorMax = new Vector2(0.5f, 0.5f);
            mrt.pivot = new Vector2(0.5f, 0.5f);
            mrt.anchoredPosition = MapPoint(orderedCheckpoints[k].transform.position);
            if (k == 0)
            {
                mrt.sizeDelta = new Vector2(12f, 12f);
                mrt.localRotation = Quaternion.Euler(0f, 0f, 45f);
                marker.GetComponent<Image>().color = new Color(1f, 0.75f, 0.08f, 1f);
            }
            else
            {
                mrt.sizeDelta = new Vector2(8f, 8f);
                marker.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.9f);
            }
        }

        Font uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        // North indicator.
        if (uiFont != null)
        {
            GameObject north = new GameObject("MinimapNorth", typeof(RectTransform), typeof(Text));
            north.transform.SetParent(bg.transform, false);
            RectTransform nrt = north.GetComponent<RectTransform>();
            nrt.anchorMin = new Vector2(0.5f, 1f);
            nrt.anchorMax = new Vector2(0.5f, 1f);
            nrt.pivot = new Vector2(0.5f, 1f);
            nrt.anchoredPosition = new Vector2(0f, -1f);
            nrt.sizeDelta = new Vector2(24f, 13f);
            Text ntext = north.GetComponent<Text>();
            ntext.font = uiFont;
            ntext.fontSize = 10;
            ntext.fontStyle = FontStyle.Bold;
            ntext.alignment = TextAnchor.MiddleCenter;
            ntext.color = new Color(1f, 0.75f, 0.08f, 1f);
            ntext.text = "N";
        }

        // Player markers: white-backed colored diamond that turns with the car + P# label.
        for (int i = 0; i < minimapDots.Length; i++)
        {
            Color playerColor = VehicleSelection.GetPlayerColor(i + 1);

            GameObject dotGroup = new GameObject("MinimapP" + (i + 1), typeof(RectTransform));
            dotGroup.transform.SetParent(bg.transform, false);
            RectTransform grt = dotGroup.GetComponent<RectTransform>();
            grt.anchorMin = new Vector2(0.5f, 0.5f);
            grt.anchorMax = new Vector2(0.5f, 0.5f);
            grt.pivot = new Vector2(0.5f, 0.5f);
            grt.sizeDelta = new Vector2(16f, 16f);

            GameObject spinner = new GameObject("Dir", typeof(RectTransform));
            spinner.transform.SetParent(dotGroup.transform, false);
            RectTransform srt = spinner.GetComponent<RectTransform>();
            srt.anchorMin = new Vector2(0.5f, 0.5f);
            srt.anchorMax = new Vector2(0.5f, 0.5f);
            srt.pivot = new Vector2(0.5f, 0.5f);
            srt.sizeDelta = new Vector2(16f, 16f);

            GameObject halo = new GameObject("Halo", typeof(RectTransform), typeof(Image));
            halo.transform.SetParent(spinner.transform, false);
            RectTransform hrt = halo.GetComponent<RectTransform>();
            hrt.anchorMin = new Vector2(0.5f, 0.5f);
            hrt.anchorMax = new Vector2(0.5f, 0.5f);
            hrt.pivot = new Vector2(0.5f, 0.5f);
            hrt.sizeDelta = new Vector2(15f, 15f);
            hrt.localRotation = Quaternion.Euler(0f, 0f, 45f);
            halo.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.95f);

            GameObject diamond = new GameObject("Diamond", typeof(RectTransform), typeof(Image));
            diamond.transform.SetParent(spinner.transform, false);
            RectTransform drt = diamond.GetComponent<RectTransform>();
            drt.anchorMin = new Vector2(0.5f, 0.5f);
            drt.anchorMax = new Vector2(0.5f, 0.5f);
            drt.pivot = new Vector2(0.5f, 0.5f);
            drt.sizeDelta = new Vector2(10f, 10f);
            drt.localRotation = Quaternion.Euler(0f, 0f, 45f);
            diamond.GetComponent<Image>().color = playerColor;

            if (uiFont != null)
            {
                GameObject label = new GameObject("Label", typeof(RectTransform), typeof(Text));
                label.transform.SetParent(dotGroup.transform, false);
                RectTransform lrt = label.GetComponent<RectTransform>();
                lrt.anchorMin = new Vector2(0.5f, 0.5f);
                lrt.anchorMax = new Vector2(0.5f, 0.5f);
                lrt.pivot = new Vector2(0.5f, 0.5f);
                lrt.anchoredPosition = new Vector2(14f, 10f);
                lrt.sizeDelta = new Vector2(26f, 12f);
                Text ltext = label.GetComponent<Text>();
                ltext.font = uiFont;
                ltext.fontSize = 10;
                ltext.fontStyle = FontStyle.Bold;
                ltext.alignment = TextAnchor.MiddleCenter;
                ltext.color = playerColor;
                ltext.text = "P" + (i + 1);
            }

            minimapDots[i] = grt;
            minimapSpinners[i] = srt;
        }

        minimapRoot = border;
        minimapReady = true;
    }

    void UpdateMinimap()
    {
        if (!minimapReady || minimapRoot == null) return;
        // Stays visible under the pause/winner panels (built as first canvas sibling).

        float rangeX = Mathf.Max(1f, minimapMaxXZ.x - minimapMinXZ.x);
        float rangeZ = Mathf.Max(1f, minimapMaxXZ.y - minimapMinXZ.y);
        for (int i = 0; i < minimapDots.Length; i++)
        {
            RectTransform dot = minimapDots[i];
            if (dot == null) continue;
            CarController car = null;
            foreach (CarController c in activeCars)
                if (c.playerNumber == i + 1) { car = c; break; }

            dot.gameObject.SetActive(car != null);
            if (car == null) continue;

            float nx = Mathf.Clamp01((car.transform.position.x - minimapMinXZ.x) / rangeX);
            float ny = Mathf.Clamp01((car.transform.position.z - minimapMinXZ.y) / rangeZ);
            dot.anchoredPosition = new Vector2(
                (nx - 0.5f) * (minimapWidth - 20f),
                (ny - 0.5f) * (minimapHeight - 20f));

            RectTransform spinner = minimapSpinners[i];
            if (spinner != null)
            {
                Vector3 f = car.transform.forward;
                float heading = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
                spinner.localRotation = Quaternion.Euler(0f, 0f, -heading);
            }
        }
    }

    static Color GetRankColor(int rank)
    {
        switch (rank)
        {
            case 1:  return new Color(1.00f, 0.78f, 0.08f); // Gold
            case 2:  return new Color(0.84f, 0.90f, 0.96f); // Silver
            case 3:  return new Color(0.95f, 0.58f, 0.25f); // Bronze
            default: return new Color(0.62f, 0.68f, 0.78f); // Slate
        }
    }

    public void ShowToast(CarController car, string message, ToastStyle style, float duration)
    {
        if (car == null || !carHudLookup.TryGetValue(car, out PlayerHudElements hud)) return;
        if (hud.toastPanel == null || hud.toastText == null) return;

        CarProgress p = progress[car];
        p.toastTimer = duration;
        hud.toastText.text = message;
        if (hud.toastBgImage != null)
            hud.toastBgImage.sprite = GetToastSprite(style);

        hud.toastText.color = style == ToastStyle.Red
            ? new Color(1.0f, 0.86f, 0.86f)
            : Color.white;

        if (p.toastRoutine != null) StopCoroutine(p.toastRoutine);
        p.toastRoutine = StartCoroutine(HideToastAfter(hud.toastPanel, duration));
    }

    Sprite GetToastSprite(ToastStyle style)
    {
        switch (style)
        {
            case ToastStyle.Red:     return toastRedSprite;
            case ToastStyle.Cyan:    return toastCyanSprite;
            case ToastStyle.Green:   return toastGreenSprite != null ? toastGreenSprite : toastCyanSprite;
            case ToastStyle.Magenta: return toastMagentaSprite != null ? toastMagentaSprite : toastCyanSprite;
            default:                 return toastGoldSprite;
        }
    }

    static ToastStyle GetPlayerAccentToastStyle(int playerNumber)
    {
        switch (playerNumber)
        {
            case 1:  return ToastStyle.Gold;
            case 2:  return ToastStyle.Cyan;
            case 3:  return ToastStyle.Green;
            default: return ToastStyle.Magenta;
        }
    }

    IEnumerator HideToastAfter(GameObject panel, float duration)
    {
        panel.SetActive(true);
        yield return new WaitForSeconds(duration);
        panel.SetActive(false);
    }

    public void RespawnCarAtLastCheckpoint(CarController car)
    {
        if (car == null || !progress.ContainsKey(car)) return;
        CarProgress p = progress[car];
        car.Respawn(p.respawnPosition, p.respawnRotation);
    }

    public void CarPassedCheckpoint(CarController car, Checkpoint checkpoint)
    {
        if (raceOver || car == null || !progress.ContainsKey(car)) return;
        CarProgress p = progress[car];
        if (p.finished) return;

        // Enforce strict checkpoint order so shortcuts never count.
        if (checkpoint.checkpointIndex != p.nextCheckpoint) return;

        int slot = Mathf.Clamp(car.playerNumber - 1, 0, RespawnLaneOffsets.Length - 1);
        float laneOffset = RespawnLaneOffsets[slot];
        p.respawnPosition = checkpoint.transform.position + checkpoint.transform.right * laneOffset;
        p.respawnRotation = checkpoint.transform.rotation;
        p.nextCheckpoint++;
        p.totalPassed++;

        if (p.nextCheckpoint >= checkpointsPerLap)
        {
            p.nextCheckpoint = 0;
            p.lap++;
            if (p.lap > totalLaps)
            {
                p.finished = true;
                p.finishOrder = ++finishedCount;
                p.finishTime = raceTime;
                car.CanControl = false;

                if (finishedCount >= requiredFinishers)
                {
                    FinishRace();
                }
                else
                {
                    ShowToast(car, "FINISHED " + VehicleSelection.FormatOrdinal(p.finishOrder) + "!", ToastStyle.Gold, 3.0f);
                }
            }
            else if (p.lap == totalLaps)
            {
                ShowToast(car, "FINAL LAP!", ToastStyle.Gold, 2.2f);
            }
            else
            {
                ShowToast(car, "LAP " + p.lap + "!", GetPlayerAccentToastStyle(car.playerNumber), 1.6f);
            }
        }
        else
        {
            ShowToast(car, "CHECKPOINT " + p.nextCheckpoint + "/" + checkpointsPerLap,
                GetPlayerAccentToastStyle(car.playerNumber), 1.15f);
        }
    }

    List<CarController> GetSortedStandings()
    {
        List<CarController> sorted = new List<CarController>(activeCars);
        sorted.Sort((a, b) => ComputeRaceScore(b).CompareTo(ComputeRaceScore(a)));
        return sorted;
    }

    void FinishRace()
    {
        raceOver = true;
        foreach (CarController c in activeCars)
            c.CanControl = false;

        List<CarController> standings = GetSortedStandings();
        CarController winner = standings.Count > 0 ? standings[0] : null;
        if (winner != null)
            ShowToast(winner, "FINISH!", ToastStyle.Gold, 3.0f);
        if (winSound != null) winSound.Play();

        if (winnerPanel != null) winnerPanel.SetActive(true);
        if (winnerHeadlineText != null && winner != null)
        {
            winnerHeadlineText.text = activePlayerCount == 1
                ? "FINISH!  //  SOLO RUN"
                : "PLAYER " + winner.playerNumber + " WINS";
        }

        if (winnerSubText != null)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < standings.Count; i++)
            {
                CarController c = standings[i];
                CarProgress cp = progress[c];
                string cname = selectedVehicleNames.ContainsKey(c) ? selectedVehicleNames[c] : ("CAR " + c.playerNumber);
                if (i > 0) sb.Append('\n');
                sb.Append(VehicleSelection.FormatOrdinal(i + 1))
                  .Append("  P").Append(c.playerNumber)
                  .Append("  //  ").Append(cname);
                if (cp.finished)
                    sb.Append("  —  ").Append(FormatTime(cp.finishTime, true));
                else
                    sb.Append("  —  LAP ").Append(Mathf.Min(cp.lap, totalLaps)).Append("/").Append(totalLaps);
            }
            winnerSubText.fontSize = standings.Count >= 3 ? 19 : 22;
            winnerSubText.text = sb.ToString();
        }

        if (winnerTimeText != null && winner != null)
        {
            float winT = progress[winner].finished ? progress[winner].finishTime : raceTime;
            winnerTimeText.text = "WINNING TIME  " + FormatTime(winT, true);
        }
    }

    static string FormatTime(float t, bool hundredths)
    {
        int mins = Mathf.FloorToInt(t / 60f);
        float secs = t - mins * 60f;
        return mins.ToString("00") + ":" + secs.ToString(hundredths ? "00.00" : "00.0");
    }

    public void TogglePause()
    {
        if (raceOver || countdownActive) return;
        PlayUiClick();
        isPaused = !isPaused;
        Time.timeScale = isPaused ? 0f : 1f;

        if (pausePanel != null) pausePanel.SetActive(isPaused);
        if (!isPaused && howToPlayPanel != null) howToPlayPanel.SetActive(false);
    }

    public void ResumeRace()
    {
        if (!isPaused) return;
        TogglePause();
    }

    public void ToggleHowToPlay()
    {
        PlayUiClick();
        if (howToPlayPanel != null)
            howToPlayPanel.SetActive(!howToPlayPanel.activeSelf);
    }

    public void RestartRace()
    {
        PlayUiClick();
        Time.timeScale = 1f;
        SceneManager.LoadScene(SceneManager.GetActiveScene().name);
    }

    public void LoadNextTrack()
    {
        PlayUiClick();
        Time.timeScale = 1f;
        if (!string.IsNullOrEmpty(nextTrackSceneName))
            SceneManager.LoadScene(nextTrackSceneName);
    }

    public void LoadMainMenu()
    {
        PlayUiClick();
        Time.timeScale = 1f;
        SceneManager.LoadScene("MainMenu");
    }

    void PlayUiClick()
    {
        if (uiClickSound != null) uiClickSound.Play();
    }
}
