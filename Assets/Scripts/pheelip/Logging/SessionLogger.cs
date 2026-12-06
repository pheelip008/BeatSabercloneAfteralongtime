// SessionLogger.cs
//
// CSV telemetry for the mode-switching pilot and the main study.
//
// This exists so the "rogue sample sizes" problem never happens again: every row carries
// participant, session, scene, technique and condition, so the participant-flow diagram and
// the per-analysis N both fall straight out of the data.
//
// Writes to Application.persistentDataPath, which on Quest is
//   /sdcard/Android/data/<package>/files/
// and on the Editor is the usual per-project persistent folder. The full path is logged on
// start so you can find it.
//
// EVENTS RECORDED
//   switch_start      user began a mode-switch interaction
//   switch_commit     mode actually changed; carries from, to and duration
//   switch_cancel     interaction ended with no change; carries duration
//   mode_change       any mode change, including ones not caused by a switcher
//   marker            arbitrary event pushed by scene scripts via LogMarker()
//
// Participants play with one controller, so nothing here reads a second one.
//
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

public class SessionLogger : MonoBehaviour
{
    [Header("Study metadata (set per run)")]
    public string participantId = "P00";
    public int    sessionNumber = 1;
    [Tooltip("Free-text condition label, e.g. Radial_DualTask or Cycle_Standalone.")]
    public string conditionLabel = "unset";

    [Header("Sources")]
    public VirtualHandDriver driver;
    [Tooltip("Switchers to record. Leave empty to auto-find every enabled one in the scene.")]
    public List<ModeSwitcherBase> switchers = new List<ModeSwitcherBase>();

    [Header("File")]
    [Tooltip("Flush to disk after this many rows. Lower is safer, higher is faster.")]
    public int flushEveryRows = 25;

    // ── runtime ───────────────────────────────────────────────────
    readonly List<string> buffer = new List<string>();
    string  filePath;
    float   sessionStart;
    int     rowsSinceFlush;
    bool    ready;

    void Awake()
    {
        if (!driver) driver = FindAnyObjectByType<VirtualHandDriver>();

        if (switchers == null || switchers.Count == 0)
        {
            switchers = new List<ModeSwitcherBase>(
                FindObjectsByType<ModeSwitcherBase>(FindObjectsSortMode.None));
        }

        sessionStart = Time.unscaledTime;
        OpenFile();
    }

    // Kept so the handlers can be detached again; anonymous lambdas cannot be unsubscribed,
    // and re-enabling this component would otherwise double every row.
    readonly List<(ModeSwitcherBase s,
                   System.Action started,
                   System.Action<int, int, float> committed,
                   System.Action<float> cancelled)> hooks = new();

    void OnEnable()
    {
        if (driver) driver.OnModeChanged += HandleModeChanged;

        foreach (var s in switchers)
        {
            if (!s) continue;

            var captured = s;
            System.Action started                    = () => HandleStarted(captured);
            System.Action<int, int, float> committed = (from, to, secs) => HandleCommitted(captured, from, to, secs);
            System.Action<float> cancelled           = secs => HandleCancelled(captured, secs);

            captured.OnSwitchStarted   += started;
            captured.OnSwitchCommitted += committed;
            captured.OnSwitchCancelled += cancelled;

            hooks.Add((captured, started, committed, cancelled));
        }
    }

    void OnDisable()
    {
        if (driver) driver.OnModeChanged -= HandleModeChanged;

        foreach (var h in hooks)
        {
            if (!h.s) continue;
            h.s.OnSwitchStarted   -= h.started;
            h.s.OnSwitchCommitted -= h.committed;
            h.s.OnSwitchCancelled -= h.cancelled;
        }
        hooks.Clear();

        Flush();
    }

    void OnApplicationPause(bool paused) { if (paused) Flush(); }
    void OnApplicationQuit()             { Flush(); }

    // ──────────────────────────────────────────────────────────────
    //  Public API for scene scripts
    // ──────────────────────────────────────────────────────────────

    /// <summary>Record an arbitrary event, e.g. "trial_start", "hit", "miss", "task_complete".</summary>
    public void LogMarker(string marker, string detail = "")
    {
        Write("marker", "", marker, detail, "", "", "");
    }

    /// <summary>Force a write to disk. Called automatically on pause and quit.</summary>
    public void Flush()
    {
        if (!ready || buffer.Count == 0) return;

        try
        {
            File.AppendAllLines(filePath, buffer);
            buffer.Clear();
            rowsSinceFlush = 0;
        }
        catch (IOException e)
        {
            Debug.LogWarning("[SessionLogger] Write failed: " + e.Message);
        }
    }

    // ──────────────────────────────────────────────────────────────
    //  Event handlers
    // ──────────────────────────────────────────────────────────────

    void HandleStarted(ModeSwitcherBase s)
    {
        Write("switch_start", s.TechniqueName, "", "", "", "", "");
    }

    void HandleCommitted(ModeSwitcherBase s, int from, int to, float seconds)
    {
        Write("switch_commit", s.TechniqueName,
              ModeName(from), ModeName(to),
              F(seconds), Extra(s), "");
    }

    void HandleCancelled(ModeSwitcherBase s, float seconds)
    {
        Write("switch_cancel", s.TechniqueName, "", "", F(seconds), Extra(s), "");
    }

    void HandleModeChanged(VirtualHandDriver.Mode from, VirtualHandDriver.Mode to)
    {
        Write("mode_change", "",
              VirtualHandDriver.Label(from), VirtualHandDriver.Label(to),
              "", "", "");
    }

    // Radial reports how many sectors were visited, which is the overshoot measure.
    string Extra(ModeSwitcherBase s)
    {
        var radial = s as RadialModeSwitcher;
        return radial ? radial.LastSectorChanges.ToString(CultureInfo.InvariantCulture) : "";
    }

    string ModeName(int index)
    {
        if (!driver || driver.availableModes == null) return index.ToString();
        if (index < 0 || index >= driver.availableModes.Count) return index.ToString();
        return VirtualHandDriver.Label(driver.availableModes[index]);
    }

    // ──────────────────────────────────────────────────────────────
    //  File
    // ──────────────────────────────────────────────────────────────

    void OpenFile()
    {
        string safeId = string.IsNullOrWhiteSpace(participantId) ? "P00" : participantId.Trim();
        string stamp  = System.DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string name   = $"1map_{safeId}_s{sessionNumber}_{stamp}.csv";

        filePath = Path.Combine(Application.persistentDataPath, name);

        var header = new StringBuilder();
        header.Append("t_session,participant,session,scene,condition,event,technique,")
              .Append("from_mode,to_mode,duration_s,extra,x,y,z");

        try
        {
            File.WriteAllText(filePath, header.ToString() + "\n");
            ready = true;
            Debug.Log("[SessionLogger] Logging to: " + filePath);
        }
        catch (IOException e)
        {
            ready = false;
            Debug.LogError("[SessionLogger] Could not create log file: " + e.Message);
        }
    }

    void Write(string evt, string technique, string fromMode, string toMode,
               string duration, string extra, string zOrEmpty)
    {
        if (!ready) return;

        // x,y,z are reserved for positional rows; switch and marker rows leave them empty.
        string x = "", y = "", z = "";
        string dur = duration, ex = extra;

        string scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;

        var row = new StringBuilder();
        row.Append(F(Time.unscaledTime - sessionStart)).Append(',')
           .Append(Esc(participantId)).Append(',')
           .Append(sessionNumber).Append(',')
           .Append(Esc(scene)).Append(',')
           .Append(Esc(conditionLabel)).Append(',')
           .Append(Esc(evt)).Append(',')
           .Append(Esc(technique)).Append(',')
           .Append(Esc(fromMode)).Append(',')
           .Append(Esc(toMode)).Append(',')
           .Append(dur).Append(',')
           .Append(Esc(ex)).Append(',')
           .Append(x).Append(',')
           .Append(y).Append(',')
           .Append(z);

        buffer.Add(row.ToString());

        if (++rowsSinceFlush >= flushEveryRows) Flush();
    }

    static string F(float v) => v.ToString("F4", CultureInfo.InvariantCulture);

    static string Esc(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Contains(",") ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}
