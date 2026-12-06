// ArcheryGame.cs
//
// The archery range: rounds of ten arrows at three targets; the best round is kept. From round
// three the targets sway.
//
// Every shot goes to SessionLogger (when the scene has one) with its score, distance and the
// active 1MAP mode.
//
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;

public class ArcheryGame : MonoBehaviour
{
    [Header("Scene (set by the builder)")]
    public TMP_Text board;
    public Material fxMaterial;
    public ArcheryTarget[] targets;
    [Tooltip("Main Camera, for shot distances.")]
    public Transform player;

    [Header("Rules")]
    public int arrowsPerRound = 10;
    public float nextRoundDelay = 6f;
    public int swayFromRound = 3;
    public float swayAmplitude = 1.2f;

    int round = 1, arrowsLeft, inFlight, score, best, hits, bullseyes;
    float roundOverAt = -1f;
    readonly List<string> shots = new List<string>();
    readonly List<Arrow> landed = new List<Arrow>();
    VirtualHandDriver driver;
    SessionLogger logger;

    public bool CanShoot => arrowsLeft > 0 && roundOverAt < 0f;
    public int ArrowsLeft => arrowsLeft;

    void Start()
    {
        if (!player && Camera.main) player = Camera.main.transform;
        driver = FindAnyObjectByType<VirtualHandDriver>();
        logger = FindAnyObjectByType<SessionLogger>();
        if (fxMaterial) Fx.material = fxMaterial;
        StartRound();
    }

    void StartRound()
    {
        arrowsLeft = arrowsPerRound;
        inFlight = 0;
        score = hits = bullseyes = 0;
        roundOverAt = -1f;
        shots.Clear();

        foreach (var a in landed) if (a) Destroy(a.gameObject);
        landed.Clear();

        if (targets != null)
            foreach (var t in targets) if (t) t.swayAmplitude = round >= swayFromRound ? swayAmplitude : 0f;

        Log("round_start", "round=" + round);
    }

    public void ArrowShot()
    {
        arrowsLeft = Mathf.Max(0, arrowsLeft - 1);
        inFlight++;
    }

    public void ArrowLanded(Arrow arrow, int points, Vector3 at)
    {
        inFlight = Mathf.Max(0, inFlight - 1);
        score += points;
        if (points > 0) hits++;
        if (points >= 10) bullseyes++;
        shots.Add(points >= 10 ? "X" : points > 0 ? points.ToString() : "M");
        landed.Add(arrow);

        float dist = player ? Vector3.Distance(new Vector3(player.position.x, at.y, player.position.z), at) : 0f;
        Log("shot", "points=" + points + "|distance=" + dist.ToString("F1"));
        CheckRoundOver();
    }

    public void ArrowMissed()
    {
        inFlight = Mathf.Max(0, inFlight - 1);
        shots.Add("M");
        Log("shot", "points=0|distance=miss");
        CheckRoundOver();
    }

    void CheckRoundOver()
    {
        if (arrowsLeft > 0 || inFlight > 0 || roundOverAt >= 0f) return;
        roundOverAt = Time.time;
        bool record = score > best;
        best = Mathf.Max(best, score);
        if (player) Sfx.Play(record ? Sfx.Kind.Bullseye : Sfx.Kind.Start, player.position + player.forward, 0.7f);
        Log("round_over", "score=" + score + "|hits=" + hits + "|bullseyes=" + bullseyes);
    }

    void Update()
    {
        if (roundOverAt >= 0f && Time.time - roundOverAt >= nextRoundDelay)
        {
            round++;
            StartRound();
        }
        RefreshBoard();
    }

    void Log(string ev, string detail)
    {
        if (!logger) return;
        logger.LogMarker("archery_" + ev, detail + "|mode=" + (driver ? driver.StateLabel() : ""));
    }

    readonly StringBuilder sb = new StringBuilder();

    void RefreshBoard()
    {
        if (!board) return;

        sb.Clear();
        sb.Append("<size=125%><b>ARCHERY RANGE</b></size>   <color=#9fb3c8>round ").Append(round).Append("</color>\n");

        if (roundOverAt >= 0f)
        {
            int left = Mathf.CeilToInt(Mathf.Max(0f, nextRoundDelay - (Time.time - roundOverAt)));
            sb.Append("<color=#9be29b>Round over: <b>").Append(score).Append("</b>")
              .Append(score >= best && score > 0 ? "  new best!" : "").Append("   next round in ").Append(left).Append("</color>\n\n");
        }
        else
        {
            sb.Append("<color=#9fb3c8>Grip at the string, pull back, let go.</color>\n\n");
        }

        sb.Append("Arrows <b>").Append(arrowsLeft).Append("</b> / ").Append(arrowsPerRound)
          .Append("      Score <b>").Append(score).Append("</b>      Best <b>").Append(best).Append("</b>\n");
        sb.Append("Shots ");
        for (int i = 0; i < shots.Count; i++)
        {
            string s = shots[i];
            string c = s == "X" ? "#ffd27a" : s == "M" ? "#8a8a8a" : "#f2efe6";
            sb.Append(" <color=").Append(c).Append("><b>").Append(s).Append("</b></color>");
        }
        if (round >= swayFromRound) sb.Append("\n<color=#ffb27a>Targets are moving</color>");

        board.text = sb.ToString();
    }
}
