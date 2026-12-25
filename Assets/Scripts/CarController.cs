using UnityEngine;
using UnityEngine.InputSystem;

// Street-racing physics car controller for 1 to 4 local players (Keyboard + Gamepad 1-4).
// Features 4-wheel ground contact probes, torque curve + quadratic aerodynamic drag,
// mechanical steering rack, tire friction-circle slip/drift, G-force weight transfer,
// and front wheel visual steering.
[RequireComponent(typeof(Rigidbody))]
public class CarController : MonoBehaviour
{
    [Header("Player & Tuning")]
    public int playerNumber = 1;
    public float acceleration = 31.5f;
    public float maxSpeed = 29.2f;
    public float turnSpeed = 120f;
    // Realistic-but-playable braking: about 2.9g peak, scaled by tire/surface grip at runtime.
    public float brakeForce = 28f;
    public float turboMultiplier = 1.48f;

    [Header("Realistic Weight, Aero & Tires")]
    // Per-vehicle profile applied by RaceManager from VehicleSelection.GetRealisticProfile().
    public float vehicleMass = 1400f;
    public float centerOfMassY = -0.40f;
    public float wheelBase = 2.80f;
    public float tireGrip = 1.0f;
    // Set per track by RaceManager (wet dusk asphalt grips less than dry night tarmac).
    public static float SurfaceGrip = 1.0f;
    // Downforce grows with speed squared so fast cars plant into the road and corners.
    public float downforceAtTopSpeed = 32f;
    // Extra gravity while airborne (not during a jump-pad launch) for realistic jump arcs.
    public float extraAirGravity = 22f;
    // Tire lateral grip stiffness and friction-circle ceiling. Handbrake loosens rear traction.
    // Lateral cap is about 1.5g before downforce, per-vehicle and surface grip multipliers.
    public float lateralGrip = 13f;
    public float handbrakeGrip = 2.4f;
    public float maxLateralTireAccel = 15f;
    // Mechanical steering rack response & engine braking.
    public float steerRackSpeed = 7.5f;
    public float engineBraking = 7.5f;
    public float rollingDrag = 0.24f;
    public float reverseTopSpeed = 10f;

    [Header("Nitro Tank")]
    public float nitroDrainRate = 0.42f;
    public float nitroRefillRate = 0.22f;

    [Header("Visuals & Effects")]
    public Transform[] wheels;
    public ParticleSystem nitroFlames;
    public ParticleSystem tireSmoke;
    public ParticleSystem collisionSparks;
    public GameObject shieldVisual;
    public GameObject brakeGlowObject;

    [Header("Audio")]
    public AudioSource engineSound;
    public AudioSource crashSound;

    static readonly Vector3[] WheelProbeLocalOffsets =
    {
        new Vector3(-0.74f, 0.65f,  1.32f), // Front Left
        new Vector3( 0.74f, 0.65f,  1.32f), // Front Right
        new Vector3(-0.74f, 0.65f, -1.28f), // Rear Left
        new Vector3( 0.74f, 0.65f, -1.28f), // Rear Right
    };

    readonly RaycastHit[] probeHits = new RaycastHit[4];

    Rigidbody rb;
    float throttle;
    float steering;
    float steerSmoothed;
    bool wantsTurbo;
    bool usingTurbo;
    bool handbrake;
    bool grounded;
    int groundedWheels;
    Vector3 groundNormal = Vector3.up;
    float prevForwardSpeed;
    float longG;
    float latG;
    float lateralSlipSpeed;
    float airLaunchTimer;      // grace period after a jump pad so extra gravity does not kill the jump
    float landingSettle;       // visual suspension squash after landing
    float bodyRoll;            // smoothed visual lean, degrees
    float bodyPitch;
    float wheelSpinAngle;
    Transform visualModel;     // "VisualModel" child swapped by RaceManager per garage choice
    float slowTimer;
    float boostFxTimer;
    float crashCooldown;
    float sparkCooldown;
    float nitroAmount = 1f;

    public float SpeedKmh { get; private set; }
    public float NitroNormalized => nitroAmount;
    public bool ShieldActive { get; set; }
    public bool CanControl { get; set; } = true;
    public bool IsSlowed => slowTimer > 0f;
    public bool IsTurboActive => usingTurbo || boostFxTimer > 0f;
    public bool IsBraking => throttle < -0.1f;

    // Applies this vehicle's realistic profile (mass, CoM height, wheelbase, tire grip)
    // and the shared realistic-but-playable brake/lateral caps. Called by RaceManager
    // for the garage-selected vehicle before the race starts.
    public void ApplyVehicleProfile(float massKg, float comY, float wheelbaseM, float grip)
    {
        vehicleMass = massKg;
        centerOfMassY = comY;
        wheelBase = wheelbaseM;
        tireGrip = grip;
        if (rb == null) rb = GetComponent<Rigidbody>();
        rb.mass = massKg;
        rb.centerOfMass = new Vector3(0f, comY, 0f);
        brakeForce = 28f * Mathf.Clamp(grip, 0.7f, 1.1f);
        maxLateralTireAccel = 15f * grip;
        lateralGrip = 13f * grip;
        turboMultiplier = 1.6f;
    }

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
        // Low center of mass keeps vehicles stable during high-speed drifts and ramp landings.
        // RaceManager replaces this with the selected vehicle's profile in ApplyVehicleProfile().
        rb.centerOfMass = new Vector3(0f, centerOfMassY, 0f);
        // Cap depenetration speed so road seams can never catapult a vehicle into the air.
        rb.maxDepenetrationVelocity = 4.0f;
        rb.angularDamping = 2.8f;
        rb.linearDamping = 0.08f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
    }

    void Update()
    {
        ReadInput();
        SpeedKmh = rb.linearVelocity.magnitude * 3.6f;

        if (crashCooldown > 0f) crashCooldown -= Time.deltaTime;
        if (sparkCooldown > 0f) sparkCooldown -= Time.deltaTime;
        if (boostFxTimer > 0f) boostFxTimer -= Time.deltaTime;

        // Drain nitro while boosting with Shift; refill smoothly when cruising.
        bool canBoost = CanControl && Time.timeScale > 0.01f && wantsTurbo && throttle > 0.1f && nitroAmount > 0.02f;
        usingTurbo = canBoost;
        if (usingTurbo)
            nitroAmount = Mathf.Clamp01(nitroAmount - nitroDrainRate * Time.deltaTime);
        else if (Time.timeScale > 0.01f)
            nitroAmount = Mathf.Clamp01(nitroAmount + nitroRefillRate * Time.deltaTime);

        // Spin wheel transforms and steer front wheels visually.
        float forwardSign = Vector3.Dot(rb.linearVelocity, transform.forward) >= 0f ? 1f : -1f;
        wheelSpinAngle = (wheelSpinAngle + SpeedKmh * forwardSign * Time.deltaTime * 5.5f) % 360f;
        float visualSteerDeg = steerSmoothed * 26f;
        if (wheels != null)
        {
            foreach (Transform wheel in wheels)
            {
                if (wheel == null) continue;
                bool isFront = wheel.name.EndsWith("LF") || wheel.name.EndsWith("RF");
                wheel.localRotation = Quaternion.Euler(wheelSpinAngle, isFront ? visualSteerDeg : 0f, 0f);
            }
        }

        // Toggle active Shield energy aura.
        if (shieldVisual != null && shieldVisual.activeSelf != ShieldActive)
            shieldVisual.SetActive(ShieldActive);

        // Toggle bright rear brake-light flare while braking/reversing.
        if (brakeGlowObject != null && brakeGlowObject.activeSelf != IsBraking)
            brakeGlowObject.SetActive(IsBraking);

        // Afterburner nitro flames during Shift turbo or Nitro pad burst.
        if (nitroFlames != null)
        {
            if (IsTurboActive && !nitroFlames.isPlaying) nitroFlames.Play();
            else if (!IsTurboActive && nitroFlames.isPlaying) nitroFlames.Stop();
        }

        // Tire smoke driven by real lateral slip, handbrake drifting, hard braking, or Nitro launch.
        if (tireSmoke != null)
        {
            bool drifting = grounded && lateralSlipSpeed > 3.2f && SpeedKmh > 18f;
            bool shouldSmoke = SpeedKmh > 16f && (drifting || (grounded && handbrake) || IsTurboActive || (grounded && IsBraking && SpeedKmh > 32f));
            if (shouldSmoke && !tireSmoke.isPlaying) tireSmoke.Play();
            else if (!shouldSmoke && tireSmoke.isPlaying) tireSmoke.Stop();
        }

        // Realistic G-force weight transfer: body roll from cornering G, squat/dive from acceleration/braking G.
        if (visualModel == null) visualModel = transform.Find("VisualModel");
        if (visualModel != null)
        {
            float targetRoll = Mathf.Clamp(-latG * 2.4f, -4.5f, 4.5f);
            float targetPitch = Mathf.Clamp(-longG * 1.4f, -2.4f, 3.0f);
            bodyRoll = Mathf.Lerp(bodyRoll, targetRoll, Time.deltaTime * 7.5f);
            bodyPitch = Mathf.Lerp(bodyPitch, targetPitch, Time.deltaTime * 7.5f);
            landingSettle = Mathf.Max(0f, landingSettle - Time.deltaTime * 3.5f);
            float squash = 1f - 0.065f * landingSettle;
            visualModel.localRotation = Quaternion.Euler(bodyPitch, 0f, bodyRoll);
            visualModel.localScale = new Vector3(1f, squash, 1f);
        }

        // Modulate engine pitch and volume with speed; scale down with 3-4 active cars and mute while paused.
        if (engineSound != null)
        {
            float mix = RaceManager.Instance != null ? RaceManager.Instance.EngineVolumeScale : 1f;
            engineSound.volume = Time.timeScale > 0.01f ? (IsTurboActive ? 0.30f : 0.22f) * mix : 0f;
            engineSound.pitch = 0.85f + Mathf.Clamp01(SpeedKmh / 185f) * 1.15f;
        }
    }

    void ReadInput()
    {
        if (!CanControl || Time.timeScale <= 0.01f)
        {
            throttle = 0f;
            steering = 0f;
            wantsTurbo = false;
            handbrake = false;
            return;
        }

        float kbThrottle = 0f;
        float kbSteer = 0f;
        bool kbTurbo = false;
        bool kbBrake = false;
        bool kbRespawn = false;

        Keyboard kb = Keyboard.current;
        if (kb != null)
        {
            switch (playerNumber)
            {
                case 1:
                    kbThrottle = (kb.wKey.isPressed ? 1f : 0f) - (kb.sKey.isPressed ? 1f : 0f);
                    kbSteer    = (kb.dKey.isPressed ? 1f : 0f) - (kb.aKey.isPressed ? 1f : 0f);
                    kbTurbo    = kb.leftShiftKey.isPressed;
                    kbBrake    = kb.spaceKey.isPressed;
                    kbRespawn  = kb.rKey.wasPressedThisFrame;
                    break;
                case 2:
                    kbThrottle = (kb.upArrowKey.isPressed ? 1f : 0f) - (kb.downArrowKey.isPressed ? 1f : 0f);
                    kbSteer    = (kb.rightArrowKey.isPressed ? 1f : 0f) - (kb.leftArrowKey.isPressed ? 1f : 0f);
                    kbTurbo    = kb.rightShiftKey.isPressed;
                    kbBrake    = kb.rightCtrlKey.isPressed;
                    kbRespawn  = kb.backspaceKey.wasPressedThisFrame;
                    break;
                case 3:
                    kbThrottle = (kb.iKey.isPressed ? 1f : 0f) - (kb.kKey.isPressed ? 1f : 0f);
                    kbSteer    = (kb.lKey.isPressed ? 1f : 0f) - (kb.jKey.isPressed ? 1f : 0f);
                    kbTurbo    = kb.uKey.isPressed;
                    kbBrake    = kb.hKey.isPressed;
                    kbRespawn  = kb.oKey.wasPressedThisFrame;
                    break;
                case 4:
                    kbThrottle = (kb.numpad8Key.isPressed ? 1f : 0f) - (kb.numpad5Key.isPressed ? 1f : 0f);
                    kbSteer    = (kb.numpad6Key.isPressed ? 1f : 0f) - (kb.numpad4Key.isPressed ? 1f : 0f);
                    kbTurbo    = kb.numpad7Key.isPressed;
                    kbBrake    = kb.numpad0Key.isPressed;
                    kbRespawn  = kb.numpad9Key.wasPressedThisFrame;
                    break;
            }
        }
        else
        {
            // Fallback for editor states where the InputSystem keyboard device is null
            // (requires Active Input Handling = Both). Same keys as the switch above.
            switch (playerNumber)
            {
                case 1:
                    kbThrottle = (Input.GetKey(KeyCode.W) ? 1f : 0f) - (Input.GetKey(KeyCode.S) ? 1f : 0f);
                    kbSteer    = (Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f);
                    kbTurbo    = Input.GetKey(KeyCode.LeftShift);
                    kbBrake    = Input.GetKey(KeyCode.Space);
                    kbRespawn  = Input.GetKeyDown(KeyCode.R);
                    break;
                case 2:
                    kbThrottle = (Input.GetKey(KeyCode.UpArrow) ? 1f : 0f) - (Input.GetKey(KeyCode.DownArrow) ? 1f : 0f);
                    kbSteer    = (Input.GetKey(KeyCode.RightArrow) ? 1f : 0f) - (Input.GetKey(KeyCode.LeftArrow) ? 1f : 0f);
                    kbTurbo    = Input.GetKey(KeyCode.RightShift);
                    kbBrake    = Input.GetKey(KeyCode.RightControl);
                    kbRespawn  = Input.GetKeyDown(KeyCode.Backspace);
                    break;
                case 3:
                    kbThrottle = (Input.GetKey(KeyCode.I) ? 1f : 0f) - (Input.GetKey(KeyCode.K) ? 1f : 0f);
                    kbSteer    = (Input.GetKey(KeyCode.L) ? 1f : 0f) - (Input.GetKey(KeyCode.J) ? 1f : 0f);
                    kbTurbo    = Input.GetKey(KeyCode.U);
                    kbBrake    = Input.GetKey(KeyCode.H);
                    kbRespawn  = Input.GetKeyDown(KeyCode.O);
                    break;
                case 4:
                    kbThrottle = (Input.GetKey(KeyCode.Keypad8) ? 1f : 0f) - (Input.GetKey(KeyCode.Keypad5) ? 1f : 0f);
                    kbSteer    = (Input.GetKey(KeyCode.Keypad6) ? 1f : 0f) - (Input.GetKey(KeyCode.Keypad4) ? 1f : 0f);
                    kbTurbo    = Input.GetKey(KeyCode.Keypad7);
                    kbBrake    = Input.GetKey(KeyCode.Keypad0);
                    kbRespawn  = Input.GetKeyDown(KeyCode.Keypad9);
                    break;
            }
        }

        float padThrottle = 0f;
        float padSteer = 0f;
        bool padTurbo = false;
        bool padBrake = false;
        bool padRespawn = false;

        int padIdx = playerNumber - 1;
        if (padIdx >= 0 && padIdx < Gamepad.all.Count)
        {
            Gamepad pad = Gamepad.all[padIdx];
            if (pad != null)
            {
                padThrottle = pad.rightTrigger.ReadValue() - pad.leftTrigger.ReadValue();
                if (Mathf.Abs(padThrottle) < 0.05f)
                    padThrottle = (pad.dpad.up.isPressed ? 1f : 0f) - (pad.dpad.down.isPressed ? 1f : 0f);

                float stickX = pad.leftStick.x.ReadValue();
                padSteer = Mathf.Abs(stickX) > 0.15f
                    ? stickX
                    : ((pad.dpad.right.isPressed ? 1f : 0f) - (pad.dpad.left.isPressed ? 1f : 0f));

                padTurbo = pad.buttonEast.isPressed || pad.rightShoulder.isPressed;
                padBrake = pad.buttonSouth.isPressed || pad.leftShoulder.isPressed;
                padRespawn = pad.buttonNorth.wasPressedThisFrame;
            }
        }

        throttle = Mathf.Clamp(kbThrottle + padThrottle, -1f, 1f);
        steering = Mathf.Clamp(kbSteer + padSteer, -1f, 1f);
        wantsTurbo = kbTurbo || padTurbo;
        handbrake = kbBrake || padBrake;

        if (kbRespawn || padRespawn)
            RaceManager.Instance?.RespawnCarAtLastCheckpoint(this);
    }

    void ProbeFourWheels()
    {
        groundedWheels = 0;
        Vector3 normalSum = Vector3.zero;
        Vector3 rayDir = -transform.up;

        for (int i = 0; i < WheelProbeLocalOffsets.Length; i++)
        {
            Vector3 origin = transform.TransformPoint(WheelProbeLocalOffsets[i]);
            int hitCount = Physics.RaycastNonAlloc(origin, rayDir, probeHits, 1.12f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float bestDist = float.MaxValue;
            Vector3 bestNormal = Vector3.zero;
            bool found = false;

            for (int h = 0; h < hitCount; h++)
            {
                Collider c = probeHits[h].collider;
                if (c == null || c.transform.IsChildOf(transform)) continue;
                if (probeHits[h].distance < bestDist)
                {
                    bestDist = probeHits[h].distance;
                    bestNormal = probeHits[h].normal;
                    found = true;
                }
            }

            if (found)
            {
                groundedWheels++;
                normalSum += bestNormal;
            }
        }

        grounded = groundedWheels > 0;
        groundNormal = grounded && normalSum.sqrMagnitude > 0.001f ? normalSum.normalized : Vector3.up;
    }

    void FixedUpdate()
    {
        if (slowTimer > 0f) slowTimer -= Time.fixedDeltaTime;
        if (airLaunchTimer > 0f) airLaunchTimer -= Time.fixedDeltaTime;
        float slowFactor = slowTimer > 0f ? 0.50f : 1f;

        ProbeFourWheels();
        float tractionScale = grounded ? Mathf.Lerp(0.50f, 1.0f, groundedWheels / 4f) : 0f;

        // Mechanical steering rack: smooth turn-in and slightly quicker self-centering return.
        float rackRate = Mathf.Abs(steering) > Mathf.Abs(steerSmoothed) ? steerRackSpeed : steerRackSpeed * 1.35f;
        steerSmoothed = Mathf.MoveTowards(steerSmoothed, steering, rackRate * Time.fixedDeltaTime);

        Vector3 forwardDir = grounded ? Vector3.ProjectOnPlane(transform.forward, groundNormal).normalized : transform.forward;
        if (forwardDir.sqrMagnitude < 0.001f) forwardDir = transform.forward;

        Vector3 forwardVel = Vector3.Project(rb.linearVelocity, transform.forward);
        float currentSpeed = forwardVel.magnitude * Mathf.Sign(Vector3.Dot(rb.linearVelocity, transform.forward));
        float safeMaxSpeed = Mathf.Max(1f, maxSpeed);
        float topSpeed = safeMaxSpeed * (usingTurbo ? turboMultiplier : 1f) * slowFactor;
        float speed01 = Mathf.Clamp01(Mathf.Abs(currentSpeed) / safeMaxSpeed);

        // Track longitudinal and lateral G-forces for suspension weight transfer.
        float rawLongG = (currentSpeed - prevForwardSpeed) / (Time.fixedDeltaTime * 9.81f);
        longG = Mathf.Lerp(longG, rawLongG, Time.fixedDeltaTime * 8f);
        prevForwardSpeed = currentSpeed;

        // --- Weight: speed-squared aerodynamic downforce while grounded, extra gravity when airborne ---
        if (grounded)
        {
            rb.AddForce(-groundNormal * (downforceAtTopSpeed * speed01 * speed01), ForceMode.Acceleration);
        }
        else if (airLaunchTimer <= 0f)
        {
            rb.AddForce(Vector3.down * extraAirGravity, ForceMode.Acceleration);
        }

        // --- Drivetrain: realistic torque curve + slope traction + quadratic aero drag ---
        // Snappy arcade launch (raised from the 0.42 realistic tune at player request for more speed).
        float effAccel = acceleration * 0.80f;
        // Combined tire/surface grip: per-car compound x per-track surface (wet dusk < dry night).
        float gripFactor = Mathf.Clamp(tireGrip * SurfaceGrip, 0.45f, 1.15f);
        if (throttle > 0f && currentSpeed < topSpeed)
        {
            float r = Mathf.Clamp01(Mathf.Max(0f, currentSpeed) / Mathf.Max(1f, topSpeed));
            float torqueCurve = 0.92f + 0.36f * (4f * r * (1f - r)) - 0.34f * r * r;
            float turboDrive = usingTurbo ? Mathf.Pow(turboMultiplier, 1.38f) : 1f;
            rb.AddForce(forwardDir * (effAccel * turboDrive * torqueCurve * throttle * tractionScale), ForceMode.Acceleration);
        }
        else if (throttle < 0f)
        {
            if (currentSpeed > 1f)
                rb.AddForce(-forwardDir * (brakeForce * gripFactor * Mathf.Abs(throttle) * tractionScale), ForceMode.Acceleration);
            else if (currentSpeed > -reverseTopSpeed)
                rb.AddForce(-forwardDir * (effAccel * 0.72f * Mathf.Abs(throttle) * tractionScale), ForceMode.Acceleration);
        }
        else if (grounded && Mathf.Abs(currentSpeed) > 0.2f)
        {
            // Engine braking when coasting off-throttle.
            rb.AddForce(-forwardDir * (Mathf.Sign(currentSpeed) * engineBraking * tractionScale), ForceMode.Acceleration);
        }

        // Quadratic aerodynamic drag (v^2) + steady tire rolling resistance.
        float aeroCoeff = (0.44f * effAccel) / (safeMaxSpeed * safeMaxSpeed);
        if (Mathf.Abs(currentSpeed) > 0.05f)
        {
            float dragDecel = aeroCoeff * currentSpeed * Mathf.Abs(currentSpeed);
            if (grounded) dragDecel += 0.95f * Mathf.Sign(currentSpeed) * tractionScale;
            rb.AddForce(-forwardVel.normalized * dragDecel, ForceMode.Acceleration);
        }

        // Handbrake: rear brake deceleration + reduced rear lateral grip for drifting.
        if (handbrake && grounded && Mathf.Abs(currentSpeed) > 0.5f)
            rb.AddForce(-forwardVel.normalized * (brakeForce * 0.42f * tractionScale), ForceMode.Acceleration);

        // --- Steering: speed-sensitive lock + trail-brake front bite + drift yaw ---
        float steerAmount = steerSmoothed * turnSpeed * Time.fixedDeltaTime;
        steerAmount *= Mathf.Clamp01(Mathf.Abs(currentSpeed) / 5.5f);
        // Speed-sensitive lock: less yaw at high speed, and longer wheelbases turn slower per steer input.
        steerAmount *= Mathf.Lerp(1.02f, 0.50f, speed01);
        steerAmount *= Mathf.Clamp(2.80f / Mathf.Max(1.5f, wheelBase), 0.82f, 1.12f);
        if (!grounded) steerAmount *= 0.22f;
        else if (handbrake) steerAmount *= 1.38f;
        else if (IsBraking && currentSpeed > 6f) steerAmount *= 1.12f; // trail-braking front weight transfer
        if (currentSpeed < -0.5f) steerAmount = -steerAmount;
        rb.MoveRotation(rb.rotation * Quaternion.Euler(0f, steerAmount, 0f));

        // --- Tire Friction Circle: progressive slip angle & realistic oil/handbrake drift ---
        Vector3 sideways = Vector3.Project(rb.linearVelocity, transform.right);
        lateralSlipSpeed = sideways.magnitude;
        if (grounded)
        {
            float oilGrip = slowTimer > 0f ? 0.45f : 1.0f;
            float driftGripRatio = handbrake ? (handbrakeGrip / Mathf.Max(0.1f, lateralGrip)) : 1.0f;
            float gripStiffness = lateralGrip * gripFactor * driftGripRatio * oilGrip * tractionScale;
            // Combined friction circle: hard longitudinal accel/braking eats into the lateral budget.
            float longMs2 = Mathf.Abs(longG) * 9.81f;
            float combinedFactor = 1f - 0.40f * Mathf.Clamp01(longMs2 / 15f);
            float maxTireAccel = (maxLateralTireAccel + downforceAtTopSpeed * 0.30f * speed01 * speed01) * gripFactor * combinedFactor * driftGripRatio * oilGrip * tractionScale;

            Vector3 wantedLateralAccel = -sideways * gripStiffness;
            if (wantedLateralAccel.magnitude > maxTireAccel)
                wantedLateralAccel = wantedLateralAccel.normalized * maxTireAccel;

            rb.AddForce(wantedLateralAccel, ForceMode.Acceleration);
            latG = Mathf.Lerp(latG, Vector3.Dot(wantedLateralAccel, transform.right) / 9.81f, Time.fixedDeltaTime * 8f);
        }
        else
        {
            latG = Mathf.Lerp(latG, 0f, Time.fixedDeltaTime * 6f);
        }

        // Upright stabilization keeps cars from flipping upside down after steep ramp/bridge jumps.
        // Softened (starts later, gentler torque) so landings can pitch/roll a little like a real car.
        if (Vector3.Dot(transform.up, Vector3.up) < 0.75f)
        {
            Vector3 uprightTorque = Vector3.Cross(transform.up, Vector3.up) * 9f;
            rb.AddTorque(uprightTorque - rb.angularVelocity * 2f, ForceMode.Acceleration);
        }
    }

    public void ApplyBoost(float power)
    {
        boostFxTimer = 1.35f;
        nitroAmount = Mathf.Clamp01(nitroAmount + 0.55f);
        rb.AddForce(transform.forward * power, ForceMode.VelocityChange);
        RaceManager.Instance?.ShowToast(this, "NITRO BOOST!", ToastStyle.Gold, 1.3f);
    }

    public void ApplyJump(float upwardPower, float forwardPower)
    {
        boostFxTimer = 1.0f;
        airLaunchTimer = 0.9f; // let the jump arc play out before extra gravity pulls us down
        rb.AddForce(Vector3.up * upwardPower + transform.forward * forwardPower, ForceMode.VelocityChange);
        RaceManager.Instance?.ShowToast(this, "AIR LAUNCH!", ToastStyle.Cyan, 1.2f);
    }

    public void ApplySlow(float seconds)
    {
        if (ShieldActive)
        {
            ShieldActive = false;
            RaceManager.Instance?.ShowToast(this, "SHIELD BLOCKED OIL!", ToastStyle.Cyan, 1.6f);
            return;
        }
        slowTimer = seconds;
        RaceManager.Instance?.ShowToast(this, "OIL SLICK!", ToastStyle.Red, 1.8f);
    }

    public void Respawn(Vector3 position, Quaternion rotation)
    {
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        slowTimer = 0f;
        airLaunchTimer = 0f;
        steerSmoothed = 0f;
        prevForwardSpeed = 0f;
        longG = 0f;
        latG = 0f;
        bodyRoll = 0f;
        bodyPitch = 0f;
        transform.SetPositionAndRotation(position + Vector3.up * 0.8f, rotation);
        RaceManager.Instance?.ShowToast(this, "RESPAWNED", ToastStyle.Cyan, 1.0f);
    }

    void OnCollisionEnter(Collision collision)
    {
        if (collision.contactCount == 0) return;
        float impact = collision.relativeVelocity.magnitude;
        Vector3 normal = collision.GetContact(0).normal;
        // Ignore routine flat road/ramp contact so driving over seams never triggers fake sparks or crash audio.
        bool isWallOrCarHit = Mathf.Abs(normal.y) < 0.62f;
        if (isWallOrCarHit && impact > 4.8f)
        {
            // Barrier hits scrub speed instead of bouncing/launching the car.
            rb.linearVelocity *= 0.72f;
            rb.angularVelocity *= 0.6f;
            if (crashSound != null && crashCooldown <= 0f)
            {
                crashSound.Play();
                crashCooldown = 0.25f;
            }
            TriggerSparks(collision, 18);
            ChaseCamera.ShakeForPlayer(playerNumber, Mathf.Clamp(impact * 0.022f, 0.08f, 0.34f), 0.22f);
        }
        else if (!isWallOrCarHit && impact > 11.5f)
        {
            landingSettle = 1f; // visual suspension squash, decays in Update
            // Subtle landing thud camera shake after big Track 2/4 bridge jumps.
            ChaseCamera.ShakeForPlayer(playerNumber, Mathf.Clamp((impact - 9f) * 0.015f, 0.06f, 0.20f), 0.16f);
        }
    }

    void OnCollisionStay(Collision collision)
    {
        if (SpeedKmh > 35f && sparkCooldown <= 0f && collision.contactCount > 0)
        {
            Vector3 normal = collision.GetContact(0).normal;
            if (Mathf.Abs(normal.y) < 0.45f)
            {
                TriggerSparks(collision, 7);
                sparkCooldown = 0.10f;
            }
        }
    }

    void TriggerSparks(Collision collision, int count)
    {
        if (collisionSparks != null && collision.contactCount > 0)
        {
            collisionSparks.transform.position = collision.GetContact(0).point + Vector3.up * 0.1f;
            collisionSparks.Emit(count);
        }
    }
}
