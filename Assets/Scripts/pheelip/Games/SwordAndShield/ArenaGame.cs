// ArenaGame.cs
//
// The sword & shield sparring loop. One sentinel at a time, each a little quicker than the last.
// Five unblocked blows end the round; a new round starts by itself.
//
// Every event goes to SessionLogger (when the scene has one) with the attack slot
// (high/middle/low, left/right) and the active 1MAP mode, so block rate by mode and by slot comes
// straight out of the CSV.
//
using TMPro;
using UnityEngine;

public class ArenaGame : MonoBehaviour
{
    [Header("Scene (set by the builder)")]
    public Enemy enemyPrefab;
    [Tooltip("Main Camera.")]
    public Transform player;
    public TMP_Text board;
    [Tooltip("Quad in front of the camera that flashes red when a blow lands.")]
    public Renderer damageFlash;
    public Material fxMaterial;

    [Header("Rules")]
    public int playerHealth = 5;
    public float spawnDistance = 4.5f;
    [Tooltip("Sentinels appear within this many degrees either side of where you face.")]
    public float spawnArc = 45f;
    public float firstSpawnDelay = 5f;
    public float respawnDelay = 2.5f;
    public float restartDelay = 8f;

    [Header("Difficulty")]
    public float telegraphStart = 1.2f;
    public float telegraphMin = 0.55f;
    [Tooltip("Each defeated sentinel shortens the next one's wind-up by this much.")]
    public float telegraphStep = 0.08f;

    enum Phase { Countdown, Fighting, Between, Over }

    Phase phase;
    float phaseEnds;
    int health, defeated, blocks, parries, taken, clanks, round = 1;
    float telegraph;
    Enemy current;
    VirtualHandDriver driver;
    SessionLogger logger;
    float flash;
    MaterialPropertyBlock mpb;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    void Start()
    {
        if (!player && Camera.main) player = Camera.main.transform;
        driver = FindAnyObjectByType<VirtualHandDriver>();
        logger = FindAnyObjectByType<SessionLogger>();
        if (fxMaterial) Fx.material = fxMaterial;
        mpb = new MaterialPropertyBlock();
        NewRound();
    }

    void NewRound()
    {
        health = playerHealth;
        defeated = blocks = parries = taken = clanks = 0;
        telegraph = telegraphStart;
        phase = Phase.Countdown;
        phaseEnds = Time.time + firstSpawnDelay;
        Log("round_start", "round=" + round);
    }

    void Update()
    {
        switch (phase)
        {
            case Phase.Countdown:
            case Phase.Between:
                if (Time.time >= phaseEnds) Spawn();
                break;

            case Phase.Over:
                if (Time.time >= phaseEnds) { round++; NewRound(); }
                break;
        }

        flash = Mathf.MoveTowards(flash, 0f, Time.deltaTime * 2.2f);
        if (damageFlash)
        {
            damageFlash.enabled = flash > 0.001f;
            damageFlash.GetPropertyBlock(mpb);
            mpb.SetColor(BaseColorId, new Color(0.85f, 0.05f, 0.02f, 0.55f * flash));
            damageFlash.SetPropertyBlock(mpb);
        }

        RefreshBoard();
    }

    void Spawn()
    {
        if (!enemyPrefab || !player) return;

        Vector3 fwd = player.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-4f) fwd = transform.forward;
        fwd.Normalize();

        Vector3 dir = Quaternion.Euler(0f, Random.Range(-spawnArc, spawnArc), 0f) * fwd;
        Vector3 pos = new Vector3(player.position.x, transform.position.y, player.position.z) + dir * spawnDistance;

        current = Instantiate(enemyPrefab, pos, Quaternion.LookRotation(-dir, Vector3.up));
        current.player = player;
        current.telegraphSeconds = telegraph;
        current.OnEvent += HandleEnemy;

        phase = Phase.Fighting;
        if (defeated == 0) Sfx.Play(Sfx.Kind.Start, player.position + player.forward, 0.6f);
        Log("spawn", "windup=" + telegraph.ToString("F2"));
    }

    void HandleEnemy(Enemy enemy, string ev, string detail)
    {
        switch (ev)
        {
            case "blocked":    blocks++;  Buzz(0.7f, 0.12f); break;
            case "parried":    parries++; Buzz(0.5f, 0.10f); break;
            case "clank":      clanks++;  Buzz(0.2f, 0.04f); break;
            case "damaged":    Buzz(0.45f, 0.07f); break;
            case "hit_player":
                taken++;
                health--;
                flash = 1f;
                Buzz(1f, 0.25f);
                break;
            case "defeated":
                defeated++;
                telegraph = Mathf.Max(telegraphMin, telegraph - telegraphStep);
                current = null;
                phase = Phase.Between;
                phaseEnds = Time.time + respawnDelay;
                break;
        }

        Log(ev, detail);

        if (ev == "hit_player" && health <= 0) GameOver();
    }

    void GameOver()
    {
        phase = Phase.Over;
        phaseEnds = Time.time + restartDelay;
        if (current)
        {
            current.OnEvent -= HandleEnemy;
            Destroy(current.gameObject);
            current = null;
        }
        Sfx.Play(Sfx.Kind.GameOver, player.position + player.forward, 0.8f);
        Log("round_over", $"defeated={defeated} blocks={blocks} parries={parries} taken={taken}");
    }

    void Buzz(float amplitude, float seconds)
    {
        // The real controller is the only thing that can buzz, whichever hand took the blow.
        if (driver && driver.DominantInteractor) driver.DominantInteractor.SendHapticImpulse(amplitude, seconds);
    }

    void Log(string ev, string detail)
    {
        if (!logger) return;
        string mode = driver ? driver.StateLabel() : "";
        logger.LogMarker("arena_" + ev, detail + "|mode=" + mode);
    }

    void RefreshBoard()
    {
        if (!board) return;

        int strikes = blocks + parries + taken;
        string rate = strikes > 0 ? Mathf.RoundToInt(100f * (blocks + parries) / strikes) + "%" : "--";
        string hearts = new string('|', Mathf.Max(0, health)) + "<color=#5a3a3a>" + new string('|', Mathf.Max(0, playerHealth - health)) + "</color>";

        string status;
        switch (phase)
        {
            case Phase.Countdown:
                status = "<color=#ffd27a>Get ready... " + Mathf.CeilToInt(Mathf.Max(0f, phaseEnds - Time.time)) + "</color>";
                break;
            case Phase.Between:
                status = "<color=#9be29b>Defeated! Next one coming.</color>";
                break;
            case Phase.Over:
                status = "<color=#ff8a7a>Round over. New round in " + Mathf.CeilToInt(Mathf.Max(0f, phaseEnds - Time.time)) + "</color>";
                break;
            default:
                status = "<color=#9fb3c8>Block the red ring. Strike when the core glows gold.</color>";
                break;
        }

        board.text =
            "<size=125%><b>SPARRING RING</b></size>   <color=#9fb3c8>round " + round + "</color>\n" +
            status + "\n\n" +
            "Defeated <b>" + defeated + "</b>      Health <b><color=#ff6b6b>" + hearts + "</color></b>\n" +
            "Blocks <b>" + blocks + "</b>   Parries <b>" + parries + "</b>   Hits taken <b>" + taken + "</b>\n" +
            "Block rate <b>" + rate + "</b>      Wind-up <b>" + telegraph.ToString("0.00") + " s</b>";
    }
}
