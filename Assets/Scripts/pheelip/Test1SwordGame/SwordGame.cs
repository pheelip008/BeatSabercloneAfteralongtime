// SwordGame.cs
//
// Keeps the score and moves the targets. SwordBlade reports what the sword touched.
//
//   Hit a target    -> score goes up, the target jumps somewhere new.
//   Miss for a while -> the target jumps anyway.
//
// WHY TARGETS ARE PLACED FROM THE HEAD, NOT AT FIXED SPOTS
//   In VR you can be standing anywhere in your play space, facing any way. A fixed spot can end up
//   behind you or out of reach. The timed jump also fixes the first placement if the headset had not
//   started tracking yet when the scene began.
//
using TMPro;
using UnityEngine;

public class SwordGame : MonoBehaviour
{
    [Header("References")]
    public Transform head;
    public TMP_Text scoreText;
    public Transform[] targets;

    [Header("Where targets appear, measured from your head (metres)")]
    public float minDistance = 0.7f;
    public float maxDistance = 1.1f;
    [Tooltip("Degrees to the left or right of where you are looking.")]
    public float maxAngle = 45f;
    public float lowest = -0.5f;
    public float highest = 0.2f;
    [Tooltip("Targets will not appear closer together than this.")]
    public float minGap = 0.35f;

    [Header("Rules")]
    public int pointsPerHit = 1;
    [Tooltip("A target you have not hit moves after this many seconds.")]
    public float secondsBeforeTargetMoves = 6f;

    public int Score { get; private set; }

    // Stops one swing scoring twice if a target lands right on the blade.
    private const float HitCooldown = 0.3f;

    private float[] moveAt;
    private float[] hittableAt;

    private void Start()
    {
        moveAt = new float[targets.Length];
        hittableAt = new float[targets.Length];

        // Give the headset a moment to start tracking before the first placement.
        for (int i = 0; i < targets.Length; i++)
            moveAt[i] = Time.time + 1f;

        ShowScore();
    }

    private void Update()
    {
        for (int i = 0; i < targets.Length; i++)
        {
            if (Time.time >= moveAt[i])
                Place(i);
        }

        KeepScoreInView();
    }

    // Called by SwordBlade for everything the blade touches. Anything that is not a target is ignored.
    public void TryHit(Transform touched)
    {
        int i = System.Array.IndexOf(targets, touched);
        if (i < 0 || Time.time < hittableAt[i])
            return;

        Score += pointsPerHit;
        ShowScore();
        Place(i);
    }

    private void Place(int index)
    {
        Vector3 spot = RandomSpot();

        // Try a few times to find a spot that is clear of the other targets.
        for (int attempt = 0; attempt < 10 && TooCloseToAnother(spot, index); attempt++)
            spot = RandomSpot();

        targets[index].position = spot;
        moveAt[index] = Time.time + secondsBeforeTargetMoves;
        hittableAt[index] = Time.time + HitCooldown;
    }

    private Vector3 RandomSpot()
    {
        Vector3 direction = Quaternion.Euler(0f, Random.Range(-maxAngle, maxAngle), 0f) * HeadForwardFlat();
        return head.position
             + direction * Random.Range(minDistance, maxDistance)
             + Vector3.up * Random.Range(lowest, highest);
    }

    private bool TooCloseToAnother(Vector3 spot, int index)
    {
        for (int i = 0; i < targets.Length; i++)
        {
            if (i != index && Vector3.Distance(spot, targets[i].position) < minGap)
                return true;
        }
        return false;
    }

    // Where the head is facing, ignoring whether it is tilted up or down.
    private Vector3 HeadForwardFlat()
    {
        Vector3 flat = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        if (flat.sqrMagnitude < 0.01f) // Looking straight up or down, so use the top of the head instead.
            flat = Vector3.ProjectOnPlane(head.up, Vector3.up);
        return flat.normalized;
    }

    // The board drifts after you when you turn, so the score is never behind you.
    private void KeepScoreInView()
    {
        if (!scoreText)
            return;

        Transform board = scoreText.transform;
        Vector3 wanted = head.position + HeadForwardFlat() * 2f + Vector3.up * 0.55f;
        board.position = Vector3.Lerp(board.position, wanted, 1f - Mathf.Exp(-2f * Time.deltaTime));
        board.rotation = Quaternion.LookRotation(board.position - head.position);
    }

    private void ShowScore()
    {
        if (scoreText)
            scoreText.text = $"Score: {Score}";
    }
}
