using UnityEngine;

// Metadata and tuned driving stats for each playable garage vehicle.
// Stored as Inspector-editable entries on MenuManager and RaceManager.
[System.Serializable]
public class VehicleSpec
{
    public string displayName = "ASSIUT TAXI";
    public string category = "EGYPTIAN STREET SEDAN";
    public GameObject visualPrefab;

    [Header("Physics & FX Fit")]
    public Vector3 colliderSize = new Vector3(1.9f, 1.35f, 4.45f);
    public Vector3 colliderCenter = new Vector3(0f, 0.72f, 0f);
    public float rearBumperZ = -2.22f;
    public float frontHeadlightZ = 2.18f;
    public float headlightY = 0.74f;
    public float taillightY = 0.80f;

    [Header("Showroom Stat Bars (0 to 1)")]
    [Range(0f, 1f)] public float speedRating = 0.64f;
    [Range(0f, 1f)] public float accelRating = 0.66f;
    [Range(0f, 1f)] public float handlingRating = 0.72f;

    [Header("Actual Race Tuning")]
    public float maxSpeed = 29.2f;
    public float acceleration = 31.5f;
    public float turnSpeed = 120f;
    public float nitroDrainRate = 0.40f;
}

// Realistic handling profile for one garage vehicle (indexed like the vehicle roster):
// kerb mass, center-of-mass height offset, wheelbase, and tire grip multiplier.
public struct RealisticProfile
{
    public float mass;
    public float centerOfMassY;
    public float wheelBase;
    public float tireGrip;

    public RealisticProfile(float mass, float centerOfMassY, float wheelBase, float tireGrip)
    {
        this.mass = mass;
        this.centerOfMassY = centerOfMassY;
        this.wheelBase = wheelBase;
        this.tireGrip = tireGrip;
    }
}

// Persists player count (1 to 4) and each player's chosen garage vehicle index across scene loads.
public static class VehicleSelection
{
    public const int MaxPlayers = 4;

    // Roster order: 0 Taxi, 1 Microbus, 2 JDM Coupe, 3 Muscle GT, 4 Night SUV, 5 Patrol.
    // Heavier/taller vehicles (Microbus, SUV) sit higher and corner softer;
    // the light coupe is low with the best tire grip.
    static readonly RealisticProfile[] RealisticProfiles =
    {
        new RealisticProfile(1350f, -0.38f, 2.70f, 0.92f), // Assiut Taxi
        new RealisticProfile(1950f, -0.22f, 3.10f, 0.82f), // Nile Microbus
        new RealisticProfile(1250f, -0.48f, 2.65f, 1.08f), // JDM Tuner Coupe
        new RealisticProfile(1650f, -0.40f, 2.85f, 0.97f), // Black Muscle GT
        new RealisticProfile(2100f, -0.26f, 2.90f, 0.90f), // Night Apex SUV
        new RealisticProfile(1500f, -0.40f, 2.80f, 1.00f), // Patrol Interceptor
    };

    public static RealisticProfile GetRealisticProfile(int rosterIndex)
    {
        if (rosterIndex < 0 || rosterIndex >= RealisticProfiles.Length)
            return new RealisticProfile(1400f, -0.40f, 2.80f, 1.0f);
        return RealisticProfiles[rosterIndex];
    }

    // Default to 4-player mode; selectable 1..4 from Main Menu.
    static int playerCount = MaxPlayers;
    public static int PlayerCount
    {
        get => playerCount;
        set => playerCount = Mathf.Clamp(value, 1, MaxPlayers);
    }

    // Defaults: P1 = Assiut Taxi (0), P2 = Nile Microbus (1), P3 = JDM Coupe (2), P4 = Muscle GT (3).
    public static readonly int[] PlayerIndices = { 0, 1, 2, 3 };

    public static int P1Index
    {
        get => PlayerIndices[0];
        set => PlayerIndices[0] = value;
    }

    public static int P2Index
    {
        get => PlayerIndices[1];
        set => PlayerIndices[1] = value;
    }

    public static int GetIndexForPlayer(int playerNumber)
    {
        int slot = Mathf.Clamp(playerNumber - 1, 0, MaxPlayers - 1);
        return PlayerIndices[slot];
    }

    public static void SetIndexForPlayer(int playerNumber, int index, int rosterCount)
    {
        int slot = Mathf.Clamp(playerNumber - 1, 0, MaxPlayers - 1);
        PlayerIndices[slot] = ClampIndex(index, rosterCount);
    }

    public static int ClampIndex(int index, int rosterCount)
    {
        if (rosterCount <= 0) return 0;
        int mod = index % rosterCount;
        return mod < 0 ? mod + rosterCount : mod;
    }

    public static Color GetPlayerColor(int playerNumber)
    {
        switch (playerNumber)
        {
            case 1:  return new Color(1.00f, 0.78f, 0.08f); // Gold
            case 2:  return new Color(0.00f, 0.90f, 1.00f); // Cyan
            case 3:  return new Color(0.15f, 0.94f, 0.52f); // Emerald Green
            default: return new Color(0.92f, 0.32f, 0.98f); // Neon Magenta
        }
    }

    public static string GetControlsSummary(int playerNumber)
    {
        switch (playerNumber)
        {
            case 1:  return "W A S D + L-SHIFT (NITRO)  •  SPACE (DRIFT)  •  R (RESPAWN)  •  PAD 1";
            case 2:  return "ARROWS + R-SHIFT (NITRO)  •  R-CTRL (DRIFT)  •  BACKSPACE (RESPAWN)  •  PAD 2";
            case 3:  return "I J K L + U (NITRO)  •  H (DRIFT)  •  O (RESPAWN)  •  PAD 3";
            default: return "NUM 8 4 5 6 + NUM 7 (NITRO)  •  NUM 0 (DRIFT)  •  NUM 9 (RESPAWN)  •  PAD 4";
        }
    }

    public static string FormatOrdinal(int rank)
    {
        switch (rank)
        {
            case 1:  return "1ST";
            case 2:  return "2ND";
            case 3:  return "3RD";
            case 4:  return "4TH";
            default: return rank + "TH";
        }
    }
}
