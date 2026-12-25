using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Controls Main Menu, Player Count (1-4P), 3D Car Selection (P1 -> PN), Track Selection, and How to Play.
// All menus use English UI typography with Assiut Corniche Rush branding.
public class MenuManager : MonoBehaviour
{
    public enum MenuScreen { Main, CarSelect, TrackSelect, HowToPlay }

    [Header("Panels")]
    public GameObject mainPanel;
    public GameObject carSelectPanel;
    public GameObject trackSelectPanel;
    public GameObject howToPlayPanel;

    [Header("3D Scene Staging")]
    public GameObject mainHeroGroup;
    public GameObject carSelectStage;
    public Transform previewPivot;
    public float turntableSpeed = 16f;
    public Vector3 garageCameraOffset = new Vector3(-4.65f, 1.58f, -4.15f);
    public Vector3 garageLookOffset = new Vector3(0f, 0.42f, 0f);
    public float garageFov = 43f;
    public Sprite titleWashGradient;
    public VehicleSpec[] vehicleRoster;
    public GameObject[] previewModels;

    [Header("Car Select UI")]
    public Text carSelectHeaderText;
    public Text carSelectBadgeText;
    public Image carSelectBadgeBg;
    public Image carSelectAccentLine;
    public Text carNameText;
    public Text carCategoryText;
    public Text carCounterText;
    public Text carSelectHintText;
    public Text carSelectOpponentText;
    public Image speedBarFill;
    public Image accelBarFill;
    public Image handlingBarFill;
    public Image confirmButtonBg;
    public Text confirmButtonText;
    public Sprite p1AccentSprite;
    public Sprite p2AccentSprite;
    public Sprite p3AccentSprite;
    public Sprite p4AccentSprite;

    [Header("Track Select Matchup")]
    public Text matchupSummaryText;

    [Header("Audio")]
    public AudioSource uiClickSound;
    public AudioSource uiConfirmSound;

    [Header("Opening Cinematic")]
    public IntroCinematic introCinematic;

    MenuScreen currentScreen = MenuScreen.Main;
    int selectingPlayer = 1;
    int browseIndex;
    Transform menuCamera;
    Camera mainCamComp;
    Vector3 menuCameraBasePos;
    Quaternion menuCameraBaseRot;
    float menuCameraBaseFov = 46f;
    float targetSpeedFill;
    float targetAccelFill;
    float targetHandlingFill;
    CanvasGroup mainCanvasGroup;
    Coroutine menuFadeRoutine;

    // Dynamically placed player count bar references on the Main Menu.
    readonly Button[] playerCountButtons = new Button[VehicleSelection.MaxPlayers];
    readonly Image[] playerCountButtonBgs = new Image[VehicleSelection.MaxPlayers];
    readonly Text[] playerCountButtonLabels = new Text[VehicleSelection.MaxPlayers];
    Text mainSectionBadgeText;
    Text mainControlsHintText;
    Sprite darkButtonSprite;
    bool padStickReady = true;

    public MenuScreen CurrentScreen => currentScreen;
    public int SelectingPlayer => selectingPlayer;
    public int BrowseIndex => browseIndex;

    void Start()
    {
        Time.timeScale = 1f;
        if (Camera.main != null)
        {
            mainCamComp = Camera.main;
            menuCamera = mainCamComp.transform;
            menuCameraBasePos = menuCamera.position;
            menuCameraBaseRot = menuCamera.rotation;
            menuCameraBaseFov = mainCamComp.fieldOfView;
        }
        BuildTitleScreenLayout();

        if (mainPanel != null)
        {
            mainCanvasGroup = mainPanel.GetComponent<CanvasGroup>();
            if (mainCanvasGroup == null) mainCanvasGroup = mainPanel.AddComponent<CanvasGroup>();
        }

        if (introCinematic == null) introCinematic = FindAnyObjectByType<IntroCinematic>();
        if (introCinematic != null && !IntroCinematic.HasPlayedIntroThisSession)
        {
            SetActivePanels(false, false, false, false);
            SetStageMode(false);
            introCinematic.CaptureMenuCameraPose(menuCameraBasePos, menuCameraBaseRot, menuCameraBaseFov);
            introCinematic.BeginIntro();
        }
        else
        {
            ShowMainPanel(false);
        }
    }

    public void OnIntroCompleted(bool skipped)
    {
        ShowMainPanel(false);
        if (mainPanel == null || mainCanvasGroup == null) return;
        if (menuFadeRoutine != null) StopCoroutine(menuFadeRoutine);
        menuFadeRoutine = StartCoroutine(FadeInStartMenu(skipped ? 0.18f : 0.60f, skipped ? -20f : -64f));
    }

    IEnumerator FadeInStartMenu(float duration, float startOffsetX)
    {
        RectTransform rt = mainPanel.GetComponent<RectTransform>();
        float t = 0f;
        mainCanvasGroup.alpha = 0f;
        if (rt != null) rt.anchoredPosition = new Vector2(startOffsetX, 0f);
        while (t < duration)
        {
            t += Time.unscaledDeltaTime;
            float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / duration));
            mainCanvasGroup.alpha = k;
            if (rt != null) rt.anchoredPosition = new Vector2(Mathf.Lerp(startOffsetX, 0f, k), 0f);
            yield return null;
        }
        mainCanvasGroup.alpha = 1f;
        if (rt != null) rt.anchoredPosition = Vector2.zero;
    }

    // Title-screen layout: full-screen Corniche backdrop, big logo top-left,
    // 1-4 player selector + menu stack lower-left.
    void BuildTitleScreenLayout()
    {
        if (mainPanel == null) return;
        Transform card = mainPanel.transform.Find("MainMenuCard");
        if (card == null) return;

        // Dark cinematic wash on the left so type reads over the scene.
        GameObject wash = new GameObject("TitleWash", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        wash.transform.SetParent(mainPanel.transform, false);
        wash.transform.SetAsFirstSibling();
        RectTransform washRt = wash.GetComponent<RectTransform>();
        washRt.anchorMin = new Vector2(0f, 0f);
        washRt.anchorMax = new Vector2(0f, 1f);
        washRt.pivot = new Vector2(0f, 0.5f);
        washRt.anchoredPosition = Vector2.zero;
        washRt.sizeDelta = new Vector2(840f, 0f);
        Image washImg = wash.GetComponent<Image>();
        if (titleWashGradient != null)
        {
            washImg.sprite = titleWashGradient;
            washImg.color = Color.white;
        }
        else
        {
            washImg.color = new Color(0.015f, 0.025f, 0.05f, 0.42f);
        }
        washImg.raycastTarget = false;

        Image cardImg = card.GetComponent<Image>();
        if (cardImg != null) { cardImg.color = new Color(0f, 0f, 0f, 0f); cardImg.raycastTarget = false; }

        Place(card, "GameLogo",     new Vector2(0f, 1f), new Vector2(84f, -64f),  new Vector2(760f, 176f), new Vector2(0f, 1f));
        Place(card, "SectionBadge", new Vector2(0f, 1f), new Vector2(92f, -252f), new Vector2(700f, 30f),  new Vector2(0f, 1f));
        Place(card, "PlayRaceBtn",  new Vector2(0f, 0f), new Vector2(92f, 356f),  new Vector2(520f, 76f),  new Vector2(0f, 0.5f));
        Place(card, "HowToPlayBtn", new Vector2(0f, 0f), new Vector2(92f, 262f),  new Vector2(520f, 66f),  new Vector2(0f, 0.5f));
        Place(card, "QuitBtn",      new Vector2(0f, 0f), new Vector2(92f, 178f),  new Vector2(520f, 60f),  new Vector2(0f, 0.5f));
        Place(card, "ControlsHint", new Vector2(0f, 0f), new Vector2(92f, 64f),   new Vector2(1100f, 32f), new Vector2(0f, 0.5f));

        AlignLeft(card, "SectionBadge");
        AlignLeft(card, "ControlsHint");

        Transform badgeT = mainPanel.transform.Find("SectionBadge");
        if (badgeT != null) mainSectionBadgeText = badgeT.GetComponent<Text>();
        Transform hintT = mainPanel.transform.Find("ControlsHint");
        if (hintT != null) mainControlsHintText = hintT.GetComponent<Text>();

        BuildPlayerCountSelector();
        RefreshMainMenuPlayerInfo();
    }

    void BuildPlayerCountSelector()
    {
        Transform howToBtn = mainPanel.transform.Find("HowToPlayBtn");
        Transform playBtn = mainPanel.transform.Find("PlayRaceBtn");
        Font uiFont = null;
        if (playBtn != null)
        {
            Transform lbl = playBtn.Find("Label");
            if (lbl != null)
            {
                Text t = lbl.GetComponent<Text>();
                if (t != null) uiFont = t.font;
            }
        }
        if (howToBtn != null)
        {
            Image img = howToBtn.GetComponent<Image>();
            if (img != null) darkButtonSprite = img.sprite;
        }
        if (uiFont == null) uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        GameObject bar = new GameObject("PlayerCountBar", typeof(RectTransform));
        bar.transform.SetParent(mainPanel.transform, false);
        RectTransform barRt = bar.GetComponent<RectTransform>();
        barRt.anchorMin = new Vector2(0f, 0f);
        barRt.anchorMax = new Vector2(0f, 0f);
        barRt.pivot = new Vector2(0f, 0.5f);
        barRt.anchoredPosition = new Vector2(92f, 446f);
        barRt.sizeDelta = new Vector2(520f, 52f);

        GameObject labelGo = new GameObject("PlayersLabel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text), typeof(Shadow));
        labelGo.transform.SetParent(bar.transform, false);
        RectTransform lblRt = labelGo.GetComponent<RectTransform>();
        lblRt.anchorMin = new Vector2(0f, 0.5f);
        lblRt.anchorMax = new Vector2(0f, 0.5f);
        lblRt.pivot = new Vector2(0f, 0.5f);
        lblRt.anchoredPosition = Vector2.zero;
        lblRt.sizeDelta = new Vector2(126f, 44f);
        Text lblTxt = labelGo.GetComponent<Text>();
        lblTxt.font = uiFont;
        lblTxt.fontSize = 19;
        lblTxt.alignment = TextAnchor.MiddleLeft;
        lblTxt.color = new Color(0.84f, 0.90f, 0.96f);
        lblTxt.text = "PLAYERS";
        Shadow lblShadow = labelGo.GetComponent<Shadow>();
        lblShadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
        lblShadow.effectDistance = new Vector2(1.5f, -1.5f);

        float startX = 132f;
        float btnW = 90f;
        float gap = 9f;

        for (int i = 0; i < VehicleSelection.MaxPlayers; i++)
        {
            int count = i + 1;
            GameObject btnGo = new GameObject("PlayerCountBtn_" + count, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            btnGo.transform.SetParent(bar.transform, false);
            RectTransform brt = btnGo.GetComponent<RectTransform>();
            brt.anchorMin = new Vector2(0f, 0.5f);
            brt.anchorMax = new Vector2(0f, 0.5f);
            brt.pivot = new Vector2(0f, 0.5f);
            brt.anchoredPosition = new Vector2(startX + i * (btnW + gap), 0f);
            brt.sizeDelta = new Vector2(btnW, 46f);

            Image img = btnGo.GetComponent<Image>();
            img.sprite = darkButtonSprite;
            img.type = Image.Type.Simple;

            Button btn = btnGo.GetComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => SelectPlayerCount(count));

            GameObject txtGo = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            txtGo.transform.SetParent(btnGo.transform, false);
            RectTransform trt = txtGo.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = Vector2.zero;
            trt.offsetMax = Vector2.zero;
            Text txt = txtGo.GetComponent<Text>();
            txt.font = uiFont;
            txt.fontSize = 20;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.text = count + "P";

            playerCountButtons[i] = btn;
            playerCountButtonBgs[i] = img;
            playerCountButtonLabels[i] = txt;
        }
    }

    public void SelectPlayerCount(int count)
    {
        PlayClick();
        VehicleSelection.PlayerCount = count;
        RefreshMainMenuPlayerInfo();
    }

    void RefreshMainMenuPlayerInfo()
    {
        int count = VehicleSelection.PlayerCount;
        for (int i = 0; i < VehicleSelection.MaxPlayers; i++)
        {
            bool selected = (i + 1) == count;
            if (playerCountButtonBgs[i] != null)
            {
                playerCountButtonBgs[i].sprite = selected && p1AccentSprite != null ? p1AccentSprite : darkButtonSprite;
                playerCountButtonBgs[i].color = selected ? Color.white : new Color(0.75f, 0.80f, 0.88f, 0.92f);
            }
            if (playerCountButtonLabels[i] != null)
            {
                playerCountButtonLabels[i].color = selected
                    ? new Color(0.03f, 0.04f, 0.06f)
                    : new Color(0.88f, 0.93f, 0.98f);
            }
        }

        if (mainSectionBadgeText != null)
        {
            mainSectionBadgeText.text = count == 1
                ? "ASSIUT CORNICHE  //  1-PLAYER SOLO TIME TRIAL"
                : "ASSIUT CORNICHE  //  " + count + "-PLAYER SPLIT-SCREEN SHOWDOWN";
        }

        if (mainControlsHintText != null)
        {
            switch (count)
            {
                case 1:
                    mainControlsHintText.text = "6 STREET MACHINES  •  P1: WASD + L-SHIFT + SPACE + R  OR  GAMEPAD 1";
                    break;
                case 2:
                    mainControlsHintText.text = "P1: WASD + L-SHIFT  •  P2: ARROWS + R-SHIFT  •  OR GAMEPADS 1-2";
                    break;
                case 3:
                    mainControlsHintText.text = "P1: WASD  •  P2: ARROWS  •  P3: IJKL + U/H/O  •  GAMEPADS 1-3";
                    break;
                default:
                    mainControlsHintText.text = "P1: WASD  •  P2: ARROWS  •  P3: IJKL  •  P4: NUM 8456  •  GAMEPADS 1-4";
                    break;
            }
        }
    }

    void Place(Transform card, string childName, Vector2 anchor, Vector2 pos, Vector2 size, Vector2 pivot)
    {
        Transform child = card.Find(childName);
        if (child == null) return;
        child.SetParent(mainPanel.transform, false);
        RectTransform rt = child.GetComponent<RectTransform>();
        rt.anchorMin = anchor;
        rt.anchorMax = anchor;
        rt.pivot = pivot;
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        Transform label = child.Find("Label");
        if (label != null)
        {
            RectTransform lrt = label.GetComponent<RectTransform>();
            lrt.anchorMin = Vector2.zero;
            lrt.anchorMax = Vector2.one;
            lrt.offsetMin = Vector2.zero;
            lrt.offsetMax = Vector2.zero;
        }
    }

    void AlignLeft(Transform card, string childName)
    {
        Transform child = mainPanel.transform.Find(childName);
        if (child == null) child = card.Find(childName);
        Text t = child != null ? child.GetComponent<Text>() : null;
        if (t != null) t.alignment = TextAnchor.MiddleLeft;
    }

    void Update()
    {
        if (introCinematic != null && introCinematic.IsPlaying)
            return;

        if (currentScreen == MenuScreen.CarSelect && previewPivot != null)
            previewPivot.Rotate(0f, turntableSpeed * Time.deltaTime, 0f, Space.World);

        if (speedBarFill != null) speedBarFill.fillAmount = Mathf.Lerp(speedBarFill.fillAmount, targetSpeedFill, Time.unscaledDeltaTime * 10f);
        if (accelBarFill != null) accelBarFill.fillAmount = Mathf.Lerp(accelBarFill.fillAmount, targetAccelFill, Time.unscaledDeltaTime * 10f);
        if (handlingBarFill != null) handlingBarFill.fillAmount = Mathf.Lerp(handlingBarFill.fillAmount, targetHandlingFill, Time.unscaledDeltaTime * 10f);

        if (menuCamera != null && currentScreen == MenuScreen.Main)
        {
            float t = Time.time * 0.07f;
            menuCamera.position = menuCameraBasePos + new Vector3(Mathf.Sin(t) * 1.6f, Mathf.Sin(t * 0.6f) * 0.25f, 0f);
            menuCamera.rotation = menuCameraBaseRot * Quaternion.Euler(0f, Mathf.Sin(t) * 2.2f, 0f);
            if (mainCamComp != null) mainCamComp.fieldOfView = Mathf.Lerp(mainCamComp.fieldOfView, menuCameraBaseFov, Time.unscaledDeltaTime * 7f);
        }
        else if (menuCamera != null && currentScreen == MenuScreen.CarSelect && previewPivot != null)
        {
            Vector3 targetPos = previewPivot.position + garageCameraOffset;
            Quaternion targetRot = Quaternion.LookRotation((previewPivot.position + garageLookOffset) - targetPos, Vector3.up);
            float k = Mathf.Clamp01(Time.unscaledDeltaTime * 8f);
            menuCamera.position = Vector3.Lerp(menuCamera.position, targetPos, k);
            menuCamera.rotation = Quaternion.Slerp(menuCamera.rotation, targetRot, k);
            if (mainCamComp != null) mainCamComp.fieldOfView = Mathf.Lerp(mainCamComp.fieldOfView, garageFov, k);
        }
        else if (menuCamera != null)
        {
            menuCamera.position = menuCameraBasePos;
            menuCamera.rotation = menuCameraBaseRot;
            if (mainCamComp != null) mainCamComp.fieldOfView = menuCameraBaseFov;
        }

        HandleMenuInput();
    }

    void HandleMenuInput()
    {
        Keyboard kb = Keyboard.current;
        if (currentScreen == MenuScreen.Main && kb != null)
        {
            if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame) SelectPlayerCount(1);
            else if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame) SelectPlayerCount(2);
            else if (kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame) SelectPlayerCount(3);
            else if (kb.digit4Key.wasPressedThisFrame || kb.numpad4Key.wasPressedThisFrame) SelectPlayerCount(4);
            return;
        }

        if (currentScreen == MenuScreen.CarSelect)
        {
            if (kb != null)
            {
                if (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame || kb.lKey.wasPressedThisFrame || kb.numpad6Key.wasPressedThisFrame)
                    NextCar();
                else if (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame || kb.jKey.wasPressedThisFrame || kb.numpad4Key.wasPressedThisFrame)
                    PrevCar();
                else if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)
                    ConfirmCar();
                else if (kb.escapeKey.wasPressedThisFrame)
                    BackFromCarSelect();
            }

            Gamepad activePad = GetMenuGamepadForPlayer(selectingPlayer);
            if (activePad != null)
            {
                float stickX = activePad.leftStick.x.ReadValue();
                if (activePad.dpad.right.wasPressedThisFrame || (padStickReady && stickX > 0.6f))
                {
                    padStickReady = false;
                    NextCar();
                }
                else if (activePad.dpad.left.wasPressedThisFrame || (padStickReady && stickX < -0.6f))
                {
                    padStickReady = false;
                    PrevCar();
                }
                else if (Mathf.Abs(stickX) < 0.25f)
                {
                    padStickReady = true;
                }

                if (activePad.buttonSouth.wasPressedThisFrame)
                    ConfirmCar();
                else if (activePad.buttonEast.wasPressedThisFrame)
                    BackFromCarSelect();
            }
        }
        else if (currentScreen == MenuScreen.TrackSelect)
        {
            if (kb != null && kb.escapeKey.wasPressedThisFrame)
                ShowCarSelectForPlayer(VehicleSelection.PlayerCount);
        }
        else if (currentScreen == MenuScreen.HowToPlay)
        {
            if (kb != null && kb.escapeKey.wasPressedThisFrame)
                ShowMainPanel();
        }
    }

    Gamepad GetMenuGamepadForPlayer(int playerNumber)
    {
        if (Gamepad.all.Count == 0) return null;
        int idx = playerNumber - 1;
        return idx >= 0 && idx < Gamepad.all.Count ? Gamepad.all[idx] : Gamepad.current;
    }

    public void ShowMainPanel() => ShowMainPanel(true);

    void ShowMainPanel(bool withSound)
    {
        if (withSound) PlayClick();
        currentScreen = MenuScreen.Main;
        SetActivePanels(true, false, false, false);
        SetStageMode(false);
        RefreshMainMenuPlayerInfo();
    }

    // Main Menu "PLAY" starts the P1 -> ... -> P(N) -> Track Select flow.
    public void StartCarSelectionFlow()
    {
        ShowCarSelectForPlayer(1);
    }

    public void ShowP1CarSelect() => ShowCarSelectForPlayer(1);
    public void ShowP2CarSelect() => ShowCarSelectForPlayer(2);
    public void BackFromTrackSelect() => ShowCarSelectForPlayer(VehicleSelection.PlayerCount);

    public void ShowCarSelectForPlayer(int playerNumber)
    {
        PlayClick();
        selectingPlayer = Mathf.Clamp(playerNumber, 1, VehicleSelection.PlayerCount);
        currentScreen = MenuScreen.CarSelect;
        SetActivePanels(false, true, false, false);
        SetStageMode(true);
        browseIndex = VehicleSelection.ClampIndex(VehicleSelection.GetIndexForPlayer(selectingPlayer), RosterCount());
        RefreshCarSelectUI();
    }

    public void ShowTrackSelect()
    {
        PlayClick();
        currentScreen = MenuScreen.TrackSelect;
        SetActivePanels(false, false, true, false);
        SetStageMode(false);
        UpdateMatchupText();
    }

    public void ShowHowToPlay()
    {
        PlayClick();
        currentScreen = MenuScreen.HowToPlay;
        SetActivePanels(false, false, false, true);
        SetStageMode(false);
    }

    public void PrevCar()
    {
        if (RosterCount() == 0) return;
        PlayClick();
        browseIndex = VehicleSelection.ClampIndex(browseIndex - 1, RosterCount());
        RefreshCarSelectUI();
    }

    public void NextCar()
    {
        if (RosterCount() == 0) return;
        PlayClick();
        browseIndex = VehicleSelection.ClampIndex(browseIndex + 1, RosterCount());
        RefreshCarSelectUI();
    }

    public void SelectCarIndex(int idx)
    {
        if (RosterCount() == 0) return;
        browseIndex = VehicleSelection.ClampIndex(idx, RosterCount());
        RefreshCarSelectUI();
    }

    public void ConfirmCar()
    {
        PlayConfirm();
        VehicleSelection.SetIndexForPlayer(selectingPlayer, browseIndex, RosterCount());
        if (selectingPlayer < VehicleSelection.PlayerCount)
            ShowCarSelectForPlayer(selectingPlayer + 1);
        else
            ShowTrackSelect();
    }

    public void BackFromCarSelect()
    {
        if (selectingPlayer > 1)
            ShowCarSelectForPlayer(selectingPlayer - 1);
        else
            ShowMainPanel();
    }

    public void StartTrack1()
    {
        PlayConfirm();
        Time.timeScale = 1f;
        SceneManager.LoadScene("Track1_Corniche");
    }

    public void StartTrack2()
    {
        PlayConfirm();
        Time.timeScale = 1f;
        SceneManager.LoadScene("Track2_NightCorniche");
    }

    public void StartTrack3()
    {
        PlayConfirm();
        Time.timeScale = 1f;
        SceneManager.LoadScene("Track3_BarrageMedium");
    }

    public void StartTrack4()
    {
        PlayConfirm();
        Time.timeScale = 1f;
        SceneManager.LoadScene("Track4_SkywayExtreme");
    }

    public void QuitGame()
    {
        PlayClick();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    void SetActivePanels(bool main, bool car, bool track, bool how)
    {
        if (mainPanel != null) mainPanel.SetActive(main);
        if (carSelectPanel != null) carSelectPanel.SetActive(car);
        if (trackSelectPanel != null) trackSelectPanel.SetActive(track);
        if (howToPlayPanel != null) howToPlayPanel.SetActive(how);
    }

    void SetStageMode(bool showroom)
    {
        if (mainHeroGroup != null) mainHeroGroup.SetActive(false);
        if (carSelectStage != null) carSelectStage.SetActive(showroom);
        if (showroom && previewPivot != null)
            previewPivot.rotation = Quaternion.Euler(0f, 148f, 0f);
    }

    void RefreshCarSelectUI()
    {
        int count = RosterCount();
        int totalPlayers = VehicleSelection.PlayerCount;
        bool isLastPlayer = selectingPlayer >= totalPlayers;
        Color accent = VehicleSelection.GetPlayerColor(selectingPlayer);

        if (carSelectHeaderText != null)
            carSelectHeaderText.text = "PLAYER " + selectingPlayer + "  //  SELECT YOUR RIDE";
        if (carSelectBadgeText != null)
        {
            carSelectBadgeText.text = "P" + selectingPlayer;
            carSelectBadgeText.color = new Color(0.04f, 0.05f, 0.08f);
        }
        if (carSelectBadgeBg != null) carSelectBadgeBg.color = accent;
        if (carSelectAccentLine != null) carSelectAccentLine.color = accent;

        if (confirmButtonBg != null)
        {
            Sprite targetSprite = GetAccentSpriteForPlayer(selectingPlayer);
            if (targetSprite != null) confirmButtonBg.sprite = targetSprite;
        }
        if (confirmButtonText != null)
        {
            confirmButtonText.text = isLastPlayer ? "SELECT TRACK  >" : "CONFIRM P" + selectingPlayer + "  >";
            confirmButtonText.color = selectingPlayer == 1
                ? new Color(0.03f, 0.04f, 0.06f)
                : new Color(0.92f, 0.99f, 1.0f);
        }

        if (carSelectHintText != null)
        {
            string backLabel = selectingPlayer > 1 ? "P" + (selectingPlayer - 1) + " GARAGE" : "BACK";
            carSelectHintText.text = "A / D OR ARROWS BROWSE   •   ENTER CONFIRM P" + selectingPlayer + "   •   ESC " + backLabel;
        }

        if (carSelectOpponentText != null)
        {
            if (selectingPlayer == 1)
            {
                carSelectOpponentText.text = "CONTROLS: " + VehicleSelection.GetControlsSummary(1);
            }
            else
            {
                StringBuilder sb = new StringBuilder("LOCKED: ");
                for (int p = 1; p < selectingPlayer; p++)
                {
                    if (p > 1) sb.Append("  |  ");
                    sb.Append("P").Append(p).Append(" ").Append(GetVehicleName(VehicleSelection.GetIndexForPlayer(p)));
                }
                sb.Append("   •   P").Append(selectingPlayer).Append(": ");
                sb.Append(VehicleSelection.GetControlsSummary(selectingPlayer));
                carSelectOpponentText.text = sb.ToString();
            }
        }

        if (previewModels != null)
        {
            for (int i = 0; i < previewModels.Length; i++)
                if (previewModels[i] != null)
                    previewModels[i].SetActive(i == browseIndex);
        }

        if (count > 0 && browseIndex < count && vehicleRoster[browseIndex] != null)
        {
            VehicleSpec spec = vehicleRoster[browseIndex];
            if (carNameText != null) carNameText.text = spec.displayName;
            if (carCategoryText != null)
            {
                carCategoryText.text = spec.category;
                carCategoryText.color = accent;
            }
            if (carCounterText != null) carCounterText.text = (browseIndex + 1).ToString("00") + " / " + count.ToString("00");
            targetSpeedFill = spec.speedRating;
            targetAccelFill = spec.accelRating;
            targetHandlingFill = spec.handlingRating;
        }
    }

    Sprite GetAccentSpriteForPlayer(int playerNumber)
    {
        switch (playerNumber)
        {
            case 1:  return p1AccentSprite;
            case 2:  return p2AccentSprite != null ? p2AccentSprite : p1AccentSprite;
            case 3:  return p3AccentSprite != null ? p3AccentSprite : (p2AccentSprite != null ? p2AccentSprite : p1AccentSprite);
            default: return p4AccentSprite != null ? p4AccentSprite : (p2AccentSprite != null ? p2AccentSprite : p1AccentSprite);
        }
    }

    void UpdateMatchupText()
    {
        if (matchupSummaryText == null) return;
        int totalPlayers = VehicleSelection.PlayerCount;
        StringBuilder sb = new StringBuilder();
        for (int p = 1; p <= totalPlayers; p++)
        {
            if (p > 1) sb.Append(totalPlayers <= 2 ? "     VS     " : "   •   ");
            sb.Append("P").Append(p).Append(": ").Append(GetVehicleName(VehicleSelection.GetIndexForPlayer(p)));
        }
        matchupSummaryText.fontSize = totalPlayers >= 3 ? 15 : 17;
        matchupSummaryText.text = sb.ToString();
    }

    string GetVehicleName(int idx)
    {
        int c = RosterCount();
        if (c == 0) return idx == 0 ? "ASSIUT TAXI" : "NILE MICROBUS";
        var spec = vehicleRoster[VehicleSelection.ClampIndex(idx, c)];
        return spec != null ? spec.displayName : "STREET CAR";
    }

    int RosterCount() => vehicleRoster != null ? vehicleRoster.Length : 0;

    void PlayClick()
    {
        if (uiClickSound != null && Time.timeSinceLevelLoad > 0.05f)
            uiClickSound.Play();
    }

    void PlayConfirm()
    {
        if (uiConfirmSound != null && Time.timeSinceLevelLoad > 0.05f)
            uiConfirmSound.Play();
        else PlayClick();
    }
}
