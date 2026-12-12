// =====================================================================
// PerfRecorder - a performance report of a Play session (11.12)
// ---------------------------------------------------------------------
// On / off: the check mark Tools > Performance > Record in Play
// (Editor/PerfRecorderMenu.cs). Off - the recorder does not exist: no
// object, no Update, no thread, nothing in the log. In a build - only
// with the command-line argument -perf.
//
// While it records:
//   1. Every frame (a few additions): frame time and Unity profiler
//      numbers - main thread, game code (PlayerLoop) vs the Editor
//      itself (EditorLoop), scripts, physics, waiting for the GPU,
//      batches / triangles, memory, garbage; GPU time (FrameTiming).
//   2. Every 2 s - one row in <logs>/Perf/perf_<date>_timeline.csv.
//   3. Every 4 s, on a background thread - the Mac (MacStats): every
//      core, GPU, memory pressure, swap, heat, top processes.
//   4. Every 10 s - a short [Perf] line with the clock time in the
//      Console / Editor.log: the bear's log can be matched to the
//      timeline by it. A frame longer than 0.5 s - [Perf] HITCH.
//   5. M in Play - a mark ("attempt 2 starts") in the report and log.
//   6. Play stops (or the check mark is removed) - perf_<date>_report.txt:
//      settings, summary, minute-by-minute table, worst moments with the
//      camera position (where on the map), top processes.
// Reports: ~/Library/Logs/Unity/Perf/ (next to Editor.log).
// Cost while recording: well under 1 ms per frame on the main thread;
// the Mac readings (3 small system tools every 4 s) run on another core.
// =====================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public class PerfRecorder : MonoBehaviour
{
    // ---------------------------------------------------------------
    // Settings - constants: the recorder is created from code and has
    // no Inspector of its own.
    // ---------------------------------------------------------------
    const float RowInterval = 2f;           // one timeline row (s)
    const int MacIntervalMs = 4000;         // one Mac reading (background thread)
    const float LogInterval = 10f;          // a [Perf] line in the Console / Editor.log
    const KeyCode MarkKey = KeyCode.M;      // a mark in Play
    const float HitchSeconds = 0.5f;        // a frame longer than this -> [Perf] HITCH
    const float GapSeconds = 2f;            // longer = Pause / Unity in the background: not a frame
    const int SkipFirstFrames = 5;          // the first frames after the start are loading

    // Unity profiler numbers read every frame: name -> CSV column.
    // _ms - time per frame, _mb - memory, _k - thousands, the rest - counts.
    // A name Unity does not have here -> "n/a" in the report.
    static readonly string[] MetricNames =
    {
        "Main Thread", "PlayerLoop", "EditorLoop", "BehaviourUpdate", "FixedBehaviourUpdate",
        "Physics.Simulate", "Gfx.WaitForPresentOnGfxThread", "Gfx.WaitForGfxCommandsFromMainThread",
        "Batches Count", "SetPass Calls Count", "Draw Calls Count", "Triangles Count", "Vertices Count", "Shadow Casters Count",
        "Total Used Memory", "System Used Memory", "Gfx Used Memory", "GC Used Memory", "GC Allocated In Frame"
    };
    static readonly string[] MetricColumns =
    {
        "main_ms", "game_ms", "editor_ms", "scripts_ms", "fixed_scripts_ms",
        "physics_ms", "wait_gpu_ms", "render_waits_main_ms",
        "batches", "setpass", "draw_calls", "tris_k", "verts_k", "shadow_casters",
        "unity_used_mb", "unity_system_mb", "gfx_mb", "gc_used_mb", "gc_alloc_kb_s"
    };
    const int IdxMain = 0, IdxGame = 1, IdxEditor = 2, IdxScripts = 3, IdxFixed = 4, IdxPhysics = 5,
              IdxWaitGpu = 6, IdxRenderWaits = 7, IdxBatches = 8, IdxSetPass = 9, IdxDraws = 10,
              IdxTris = 11, IdxShadowCasters = 13, IdxUsed = 14, IdxSystem = 15, IdxGfx = 16,
              IdxGcUsed = 17, IdxGcAlloc = 18;

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ---------------------------------------------------------------
    // Public: start / stop (the Editor menu, or -perf in a build).
    // ---------------------------------------------------------------
    public static PerfRecorder Instance { get; private set; }
    public static bool IsRecording => Instance != null;

    // Set by Editor/PerfRecorderMenu.cs (Editor code cannot live here).
    public static Func<string> EditorStateProvider;     // every row: Scene view "visible" / "hidden" / "none"
    public static Func<string> EditorInfoProvider;      // once: the open Editor windows

    public static string ReportFolder
    {
        get
        {
            string log = Application.consoleLogPath;
            string folder = string.IsNullOrEmpty(log) ? Application.persistentDataPath : Path.GetDirectoryName(log);
            return Path.Combine(folder, "Perf");
        }
    }

    static string pendingWhy = "";

    public static void Begin(string why)
    {
        if (Instance != null)
            return;
        pendingWhy = why;
        var holder = new GameObject("PerfRecorder (Tools > Performance)");
        holder.hideFlags = HideFlags.DontSave;          // never saved into the scene
        DontDestroyOnLoad(holder);
        holder.AddComponent<PerfRecorder>();
    }

    public static void End()
    {
        if (Instance != null)
            Destroy(Instance.gameObject);
    }

#if !UNITY_EDITOR
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void StartInBuild()
    {
        foreach (string argument in Environment.GetCommandLineArgs())
            if (argument == "-perf")
            {
                Begin("build, -perf");
                return;
            }
    }
#endif

    // ---------------------------------------------------------------
    // Data.
    // ---------------------------------------------------------------
    class Row
    {
        public DateTime Time;
        public float Seconds;               // since the start
        public string Mark = "";
        public int Frames;
        public float CountedTime;           // seconds of counted frames in this row
        public float Fps, AvgMs, WorstMs;
        public int Over50, Over100;
        public double[] Metrics;            // NaN = n/a
        public float GpuMs = -1f, RenderThreadMs = -1f;
        public int GcRuns;
        public Vector3 CameraPos;
        public bool HasCamera;
        public bool Focused;
        public string SceneView = "";
        public string Thermal = "";
        public MacSnapshot Mac;             // the latest Mac reading (the same one for ~2 rows)
        public int CamerasRendering;        // game cameras that really rendered in this row
        public int ScreenWidth, ScreenHeight;   // what the player's camera renders, pixels
    }

    struct Worst
    {
        public float Seconds;
        public string Time;
        public Vector3 Pos;
        public bool HasPos;
    }

    class ProcessStat
    {
        public double CpuSum;
        public float RssMax;
    }

    // 11.12: a camera that really rendered (RenderPipelineManager), not just "enabled".
    class CameraStat
    {
        public string Name;
        public int Renders;
        public int Width, Height, Display;
        public float Far, Depth;
        public bool ToTexture;
    }

    string why;
    DateTime startClock;
    float startRealtime, nextRow, nextLog, rowStartRealtime, lastHitchLog = -999f;
    string timelinePath, reportPath, header;
    StreamWriter csv;
    int coreColumns;
    int framesSeen;
    bool finished;

    // The current row.
    int rowFrames, rowOver50, rowOver100, rowUpdates, rowTimingFrames, rowGcStart;
    float rowTime, rowWorst;
    double[] rowMetricSum;
    double rowGpuSum, rowRenderSum;
    string pendingMark = "";

    // The current [Perf] log line.
    int logFrames;
    float logTime, logWorst;

    // The whole session.
    readonly List<float> frameTimes = new List<float>(8192);
    readonly List<Row> rows = new List<Row>();
    readonly float[] bucketTime = new float[5];         // <10, 10-20, 20-30, 30-60, 60+ fps
    float countedTime, gapTime;
    int gaps, hitches, gcStart;
    readonly List<Worst> worst = new List<Worst>();
    readonly List<string> marks = new List<string>();

    // Unity profiler.
    ProfilerRecorder[] recorders;
    bool[] available;
    readonly FrameTiming[] timing = new FrameTiming[1];
    bool frameTimingOn;

    // Cameras that really render (11.12). screenCamera - the last game camera
    // drawn straight to Display 1 = what the player sees (position, resolution).
    readonly Dictionary<Camera, int> rowCameraRenders = new Dictionary<Camera, int>();
    readonly Dictionary<int, CameraStat> cameraStats = new Dictionary<int, CameraStat>();
    readonly List<string> enabledAtStart = new List<string>();
    Camera screenCamera;
    bool cameraHook;

    // The Mac (background thread).
    Thread worker;
    volatile bool running;
    volatile MacSnapshot latestMac;
    int ownPid = -1;

    // ---------------------------------------------------------------
    // Start: files, profiler numbers, settings, the Mac thread.
    // ---------------------------------------------------------------
    void Awake()
    {
        Instance = this;
        why = pendingWhy;
        startClock = DateTime.Now;
        startRealtime = rowStartRealtime = Time.realtimeSinceStartup;
        nextRow = startRealtime + RowInterval;
        nextLog = startRealtime + LogInterval;
        coreColumns = Mathf.Max(1, SystemInfo.processorCount);

        try
        {
            Directory.CreateDirectory(ReportFolder);
            string stamp = startClock.ToString("yyyy-MM-dd_HHmmss", Inv);
            timelinePath = Path.Combine(ReportFolder, "perf_" + stamp + "_timeline.csv");
            reportPath = Path.Combine(ReportFolder, "perf_" + stamp + "_report.txt");
            csv = new StreamWriter(timelinePath, false, new UTF8Encoding(false));
        }
        catch (Exception e)
        {
            Debug.LogError("[Perf] cannot write to " + ReportFolder + ": " + e.Message + " - not recording.");
            enabled = false;
            Destroy(gameObject);
            return;
        }

        StartRecorders();
        try { frameTimingOn = FrameTimingManager.IsFeatureEnabled(); }
        catch (Exception) { frameTimingOn = false; }
        gcStart = rowGcStart = GC.CollectionCount(0);
        rowMetricSum = new double[MetricNames.Length];

        MacStats.Reset();
        try
        {
            using (var me = System.Diagnostics.Process.GetCurrentProcess())
                ownPid = me.Id;
        }
        catch (Exception) { ownPid = -1; }

        foreach (Camera c in Camera.allCameras)
            enabledAtStart.Add(c.name);
        RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        cameraHook = true;

        header = BuildHeader();
        csv.WriteLine(CsvHeader());
        csv.Flush();

        running = true;
        worker = new Thread(MacLoop) { IsBackground = true, Name = "PerfRecorder Mac" };
        worker.Start();

        Debug.Log("[Perf] recording (" + why + ") from " + Hms(DateTime.Now) + " -> " + timelinePath +
                  " | M - mark | the report is written when Play stops");
    }

    // Every camera the render pipeline draws (Scene view, previews and
    // reflection cameras are not counted - only game cameras).
    void OnBeginCamera(ScriptableRenderContext context, Camera cam)
    {
        if (cam == null || cam.cameraType != CameraType.Game)
            return;
        rowCameraRenders[cam] = rowCameraRenders.TryGetValue(cam, out int n) ? n + 1 : 1;
        if (cam.targetTexture == null && cam.targetDisplay == 0)
            screenCamera = cam;
    }

    void MacLoop()
    {
        while (running)
        {
            try { latestMac = MacStats.Sample(ownPid); }
            catch (Exception) { }
            for (int waited = 0; waited < MacIntervalMs && running; waited += 100)
                Thread.Sleep(100);
        }
    }

    // ---------------------------------------------------------------
    // Every frame: count it; every 2 s - a row; every 10 s - a log line.
    // ---------------------------------------------------------------
    void Update()
    {
        if (finished)
            return;

        framesSeen++;
        if (framesSeen > SkipFirstFrames)
            CountFrame(Time.unscaledDeltaTime);

        rowUpdates++;
        for (int i = 0; i < recorders.Length; i++)
            if (available[i])
                rowMetricSum[i] += recorders[i].LastValue;

        if (frameTimingOn)
        {
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, timing) > 0 && timing[0].gpuFrameTime > 0)
            {
                rowGpuSum += timing[0].gpuFrameTime;
                rowRenderSum += timing[0].cpuRenderThreadFrameTime;
                rowTimingFrames++;
            }
        }

        if (Input.GetKeyDown(MarkKey))
            AddMark();

        float now = Time.realtimeSinceStartup;
        if (now >= nextRow)
        {
            WriteRow();
            nextRow = now + RowInterval;
        }
        if (now >= nextLog)
        {
            WriteLogLine();
            nextLog = now + LogInterval;
        }
    }

    void CountFrame(float dt)
    {
        if (dt >= GapSeconds)
        {
            gaps++;
            gapTime += dt;
            return;
        }

        rowFrames++;
        rowTime += dt;
        if (dt > rowWorst) rowWorst = dt;
        if (dt > 0.05f) rowOver50++;
        if (dt > 0.1f) rowOver100++;

        logFrames++;
        logTime += dt;
        if (dt > logWorst) logWorst = dt;

        frameTimes.Add(dt);
        countedTime += dt;
        float fps = 1f / Mathf.Max(dt, 0.0001f);
        int bucket = fps < 10f ? 0 : fps < 20f ? 1 : fps < 30f ? 2 : fps < 60f ? 3 : 4;
        bucketTime[bucket] += dt;

        if (dt >= HitchSeconds)
        {
            hitches++;
            float now = Time.realtimeSinceStartup;
            if (now - lastHitchLog > 2f)            // not every frame when everything is slow
            {
                lastHitchLog = now;
                Debug.Log("[Perf] HITCH " + dt.ToString("F2", Inv) + " s at " + Hms(DateTime.Now));
            }
        }
        KeepWorst(dt);
    }

    void KeepWorst(float dt)
    {
        if (worst.Count >= 10 && dt <= worst[worst.Count - 1].Seconds)
            return;

        bool hasPos = TryCameraPosition(out Vector3 pos);
        var item = new Worst { Seconds = dt, Time = Hms(DateTime.Now), Pos = pos, HasPos = hasPos };
        int index = worst.FindIndex(w => w.Seconds < dt);
        if (index < 0) worst.Add(item);
        else worst.Insert(index, item);
        if (worst.Count > 10)
            worst.RemoveAt(worst.Count - 1);
    }

    void AddMark()
    {
        int number = marks.Count + 1;
        bool hasPos = TryCameraPosition(out Vector3 pos);
        string text = "M" + number + " at " + Hms(DateTime.Now) + " (" + F(Time.realtimeSinceStartup - startRealtime, 0) + " s)" +
                      (hasPos ? ", camera " + Pos(pos) : "");
        marks.Add(text);
        pendingMark = string.IsNullOrEmpty(pendingMark) ? "M" + number : pendingMark + " M" + number;
        Debug.Log("[Perf] MARK " + text);
    }

    // ---------------------------------------------------------------
    // One timeline row (every 2 s).
    // ---------------------------------------------------------------
    void WriteRow()
    {
        float now = Time.realtimeSinceStartup;
        double rowSeconds = now - rowStartRealtime;
        var row = new Row
        {
            Time = DateTime.Now,
            Seconds = now - startRealtime,
            Mark = pendingMark,
            Frames = rowFrames,
            CountedTime = rowTime,
            Fps = rowTime > 0f ? rowFrames / rowTime : 0f,
            AvgMs = rowFrames > 0 ? rowTime / rowFrames * 1000f : 0f,
            WorstMs = rowWorst * 1000f,
            Over50 = rowOver50,
            Over100 = rowOver100,
            Metrics = new double[MetricNames.Length],
            GcRuns = GC.CollectionCount(0) - rowGcStart,
            Focused = Application.isFocused,
            Thermal = MacStats.ThermalState(),
            Mac = latestMac
        };

        for (int i = 0; i < MetricNames.Length; i++)
            row.Metrics[i] = available[i] && rowUpdates > 0
                ? Scale(i, rowMetricSum[i] / rowUpdates, rowMetricSum[i], rowSeconds)
                : double.NaN;

        if (rowTimingFrames > 0)
        {
            row.GpuMs = (float)(rowGpuSum / rowTimingFrames);
            row.RenderThreadMs = (float)(rowRenderSum / rowTimingFrames);
        }
        row.HasCamera = TryCameraPosition(out row.CameraPos);
        row.CamerasRendering = rowCameraRenders.Count;
        if (screenCamera != null)
        {
            row.ScreenWidth = screenCamera.pixelWidth;
            row.ScreenHeight = screenCamera.pixelHeight;
        }
        foreach (KeyValuePair<Camera, int> pair in rowCameraRenders)
        {
            Camera cam = pair.Key;
            if (cam == null)
                continue;
            int id = cam.GetInstanceID();
            if (!cameraStats.TryGetValue(id, out CameraStat stat))
                cameraStats[id] = stat = new CameraStat { Name = cam.name };
            stat.Renders += pair.Value;
            stat.Width = cam.pixelWidth;
            stat.Height = cam.pixelHeight;
            stat.Display = cam.targetDisplay + 1;
            stat.Far = cam.farClipPlane;
            stat.Depth = cam.depth;
            stat.ToTexture = cam.targetTexture != null;
        }
        rowCameraRenders.Clear();

        if (EditorStateProvider != null)
        {
            try { row.SceneView = EditorStateProvider(); }
            catch (Exception) { row.SceneView = "?"; }
        }

        rows.Add(row);
        try
        {
            csv.WriteLine(CsvLine(row));
            csv.Flush();
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Perf] timeline row not written: " + e.Message);
        }

        pendingMark = "";
        rowFrames = rowOver50 = rowOver100 = rowUpdates = rowTimingFrames = 0;
        rowTime = rowWorst = 0f;
        rowGpuSum = rowRenderSum = 0;
        Array.Clear(rowMetricSum, 0, rowMetricSum.Length);
        rowGcStart = GC.CollectionCount(0);
        rowStartRealtime = now;
    }

    static double Scale(int i, double average, double sum, double seconds)
    {
        string column = MetricColumns[i];
        if (column == "gc_alloc_kb_s") return seconds > 0 ? sum / seconds / 1024.0 : double.NaN;
        if (column.EndsWith("_ms")) return average / 1e6;                  // nanoseconds -> ms
        if (column.EndsWith("_mb")) return average / (1024.0 * 1024.0);    // bytes -> MB
        if (column.EndsWith("_k")) return average / 1000.0;
        return average;
    }

    static int Decimals(int i)
    {
        return MetricColumns[i].EndsWith("_ms") ? 1 : 0;
    }

    // A short line for the Console / Editor.log (every 10 s).
    void WriteLogLine()
    {
        Row last = rows.Count > 0 ? rows[rows.Count - 1] : null;
        MacSnapshot m = latestMac;
        var b = new StringBuilder("[Perf] ");
        b.Append(Hms(DateTime.Now)).Append(" | ").Append(F(logTime > 0f ? logFrames / logTime : 0f, 1))
         .Append(" fps (worst ").Append(F(logWorst * 1000f, 0)).Append(" ms)");
        if (last != null)
            b.Append(" | game ").Append(Ms(last.Metrics[IdxGame])).Append(", editor ").Append(Ms(last.Metrics[IdxEditor]))
             .Append(", waits for GPU ").Append(Ms(last.Metrics[IdxWaitGpu]));
        if (m != null)
            b.Append(" | CPU ").Append(Pct(m.CpuTotalPercent)).Append(" (Unity ").Append(Pct(m.UnityCpuPercent))
             .Append(" of a core) | GPU ").Append(Pct(m.GpuPercent)).Append(" | RAM free ").Append(Pct(m.FreePercent))
             .Append(", swap ").Append(Gb(m.SwapUsedMB));
        b.Append(" | heat ").Append(last != null ? last.Thermal : MacStats.ThermalState());
        if (last != null && !string.IsNullOrEmpty(last.SceneView))
            b.Append(" | Scene view ").Append(last.SceneView);
        Debug.Log(b.ToString());

        logFrames = 0;
        logTime = logWorst = 0f;
    }

    // ---------------------------------------------------------------
    // Stop: the last row, the report, free everything.
    // ---------------------------------------------------------------
    void OnDestroy()
    {
        Finish();
        if (Instance == this)
            Instance = null;
    }

    void OnApplicationQuit()
    {
        Finish();
    }

    void Finish()
    {
        if (finished)
            return;
        finished = true;

        running = false;
        if (worker != null && worker.IsAlive)
            worker.Join(1500);

        if (cameraHook)
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            cameraHook = false;
        }

        if (csv != null)
        {
            if (rowFrames > 0)
                WriteRow();
            try { csv.Close(); } catch (Exception) { }

            try
            {
                File.WriteAllText(reportPath, BuildReport(), new UTF8Encoding(false));
                Debug.Log("[Perf] stopped at " + Hms(DateTime.Now) + " -> " + reportPath + " | " + ShortSummary());
            }
            catch (Exception e)
            {
                Debug.LogError("[Perf] report not written: " + e);
            }
        }

        if (recorders != null)
            for (int i = 0; i < recorders.Length; i++)
            {
                try { recorders[i].Dispose(); }
                catch (Exception) { }
            }
        recorders = null;
    }

    // ---------------------------------------------------------------
    // Unity profiler numbers: found by name among all Unity has here.
    // ---------------------------------------------------------------
    void StartRecorders()
    {
        recorders = new ProfilerRecorder[MetricNames.Length];
        available = new bool[MetricNames.Length];

        var handles = new Dictionary<string, ProfilerRecorderHandle>();
        try
        {
            var all = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(all);
            foreach (ProfilerRecorderHandle handle in all)
            {
                string name = ProfilerRecorderHandle.GetDescription(handle).Name;
                if (Array.IndexOf(MetricNames, name) >= 0 && !handles.ContainsKey(name))
                    handles[name] = handle;
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Perf] profiler list not read: " + e.Message);
        }

        for (int i = 0; i < MetricNames.Length; i++)
        {
            try
            {
                ProfilerRecorder recorder = handles.TryGetValue(MetricNames[i], out ProfilerRecorderHandle found)
                    ? new ProfilerRecorder(found, 1, ProfilerRecorderOptions.Default)
                    : ProfilerRecorder.StartNew(ProfilerCategory.Internal, MetricNames[i]);
                if (recorder.Valid && !recorder.IsRunning)
                    recorder.Start();
                recorders[i] = recorder;
                available[i] = recorder.Valid;
            }
            catch (Exception)
            {
                available[i] = false;
            }
        }
    }

    // ---------------------------------------------------------------
    // CSV.
    // ---------------------------------------------------------------
    string CsvHeader()
    {
        var b = new StringBuilder("clock,seconds,mark,frames,fps,avg_ms,worst_ms,over_50ms,over_100ms");
        foreach (string column in MetricColumns)
            b.Append(',').Append(column);
        b.Append(",gpu_ms,render_thread_ms,gc_runs,cam_x,cam_y,cam_z,unity_focused,scene_view,thermal,mac_reading,cpu_total_pct");
        for (int c = 0; c < coreColumns; c++)
            b.Append(",core").Append(c);
        b.Append(",unity_cpu_pct_of_core,unity_rss_mb,gpu_pct,gpu_renderer_pct,gpu_tiler_pct,gpu_mem_mb," +
                 "mem_free_pct,mem_used_mb,mem_app_mb,mem_wired_mb,mem_compressed_mb,mem_files_mb,mem_free_mb," +
                 "swap_used_mb,swap_in_mb,swap_out_mb,page_in_mb,page_out_mb");
        b.Append(",cameras_rendering,screen_w,screen_h");
        return b.ToString();
    }

    string CsvLine(Row r)
    {
        var b = new StringBuilder(640);
        b.Append(Hms(r.Time)).Append(',').Append(F(r.Seconds, 1)).Append(',').Append(r.Mark).Append(',').Append(r.Frames)
         .Append(',').Append(F(r.Fps, 1)).Append(',').Append(F(r.AvgMs, 1)).Append(',').Append(F(r.WorstMs, 0))
         .Append(',').Append(r.Over50).Append(',').Append(r.Over100);
        for (int i = 0; i < r.Metrics.Length; i++)
            b.Append(',').Append(F(r.Metrics[i], Decimals(i)));
        b.Append(',').Append(F(r.GpuMs, 1)).Append(',').Append(F(r.RenderThreadMs, 1)).Append(',').Append(r.GcRuns);
        if (r.HasCamera)
            b.Append(',').Append(r.CameraPos.x.ToString("F0", Inv)).Append(',').Append(r.CameraPos.y.ToString("F0", Inv))
             .Append(',').Append(r.CameraPos.z.ToString("F0", Inv));
        else
            b.Append(",,,");
        b.Append(',').Append(r.Focused ? 1 : 0).Append(',').Append(r.SceneView).Append(',').Append(r.Thermal);

        MacSnapshot m = r.Mac;
        b.Append(',').Append(m != null ? m.Sequence.ToString(Inv) : "").Append(',').Append(m != null ? F(m.CpuTotalPercent, 0) : "");
        for (int c = 0; c < coreColumns; c++)
            b.Append(',').Append(m != null && m.CorePercent != null && c < m.CorePercent.Length ? F(m.CorePercent[c], 0) : "");

        float[] values = m == null ? null : new[]
        {
            m.UnityCpuPercent, m.UnityRssMB, m.GpuPercent, m.GpuRendererPercent, m.GpuTilerPercent, m.GpuMemoryMB,
            m.FreePercent, m.UsedMB, m.AppMB, m.WiredMB, m.CompressedMB, m.FilesMB, m.FreeMB,
            m.SwapUsedMB, m.SwapInMB, m.SwapOutMB, m.PageInMB, m.PageOutMB
        };
        for (int i = 0; i < 18; i++)
            b.Append(',').Append(values != null ? F(values[i], i >= 14 ? 1 : 0) : "");
        b.Append(',').Append(r.CamerasRendering).Append(',').Append(r.ScreenWidth).Append(',').Append(r.ScreenHeight);
        return b.ToString();
    }

    // ---------------------------------------------------------------
    // The report header: what the machine and the scene were like.
    // ---------------------------------------------------------------
    string BuildHeader()
    {
        var b = new StringBuilder();
        b.AppendLine("=== Bear_Game - performance report (Tools > Performance) ===");
        b.AppendLine("Started: " + startClock.ToString("yyyy-MM-dd HH:mm:ss", Inv) + " (" + why + ")");
        b.AppendLine("Unity " + Application.unityVersion + (Application.isEditor ? ", Editor (Play mode)" : ", build") +
                     " | " + SystemInfo.operatingSystem);
        float ram = MacStats.TotalRamGB();
        b.AppendLine("Machine: " + SystemInfo.deviceModel + " | " + SystemInfo.processorType + ", " + SystemInfo.processorCount +
                     " cores (M1: 0-3 efficiency, 4-7 performance) | RAM " + (ram > 0 ? F(ram, 0) : F(SystemInfo.systemMemorySize / 1024f, 0)) +
                     " GB | GPU " + SystemInfo.graphicsDeviceName + " (" + SystemInfo.graphicsDeviceType + ")");
        b.AppendLine("Unity process: " + MacStats.Architecture());
        b.AppendLine("Power: " + MacStats.PowerSource() + " | Low Power Mode: " + MacStats.LowPowerMode() +
                     " | heat at the start: " + MacStats.ThermalState());
        b.AppendLine("Quality: " + QualitySettings.names[QualitySettings.GetQualityLevel()] + " | vSync " + QualitySettings.vSyncCount +
                     " | target fps " + Application.targetFrameRate + " | LOD bias " + F(QualitySettings.lodBias, 2) +
                     " | texture streaming " + (QualitySettings.streamingMipmapsActive ? "on" : "off") +
                     " | render size: see 'Cameras that really rendered'");

        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (urp != null)
            b.AppendLine("URP: " + urp.name + " | render scale " + F(urp.renderScale, 2) + " | shadow distance " + F(urp.shadowDistance, 0) +
                         " m, cascades " + urp.shadowCascadeCount + ", main light shadow map " + urp.mainLightShadowmapResolution +
                         " | MSAA " + urp.msaaSampleCount + "x | HDR " + (urp.supportsHDR ? "on" : "off"));
        else
            b.AppendLine("Render pipeline: " + (GraphicsSettings.currentRenderPipeline != null ? GraphicsSettings.currentRenderPipeline.name : "built-in"));

        b.AppendLine("Fog: " + (RenderSettings.fog ? RenderSettings.fogMode + ", density " + F(RenderSettings.fogDensity, 4) : "off"));
        b.AppendLine(TerrainLine());
        b.AppendLine(CameraLine());
        b.AppendLine(LightLine());
        if (EditorInfoProvider != null)
        {
            try { b.AppendLine("Editor windows: " + EditorInfoProvider()); }
            catch (Exception e) { b.AppendLine("Editor windows: ? (" + e.Message + ")"); }
        }

        var missing = new List<string>();
        for (int i = 0; i < MetricNames.Length; i++)
            if (!available[i])
                missing.Add(MetricNames[i]);
        b.AppendLine("Profiler numbers not available here: " + (missing.Count > 0 ? string.Join(", ", missing) : "none") +
                     " | GPU time (FrameTiming): " + (frameTimingOn ? "on" : "off - only GPU % from the Mac"));
        return b.ToString();
    }

    static string TerrainLine()
    {
        Terrain[] terrains = Terrain.activeTerrains;
        if (terrains == null || terrains.Length == 0)
            return "Terrain: none active";

        var groups = new Dictionary<string, int>();
        foreach (Terrain t in terrains)
        {
            string key = "pixel error " + F(t.heightmapPixelError, 0) + ", basemap " + F(t.basemapDistance, 0) +
                         " m, details " + F(t.detailObjectDistance, 0) + " m x" + F(t.detailObjectDensity, 2) +
                         ", trees " + F(t.treeDistance, 0) + " m, billboards from " + F(t.treeBillboardDistance, 0) +
                         " m, full trees max " + t.treeMaximumFullLODCount + ", shadows " + t.shadowCastingMode +
                         ", instanced " + (t.drawInstanced ? "yes" : "no") + (t.drawTreesAndFoliage ? "" : ", trees/details OFF");
            groups[key] = groups.TryGetValue(key, out int n) ? n + 1 : 1;
        }

        var b = new StringBuilder("Terrain: " + terrains.Length + " active");
        foreach (KeyValuePair<string, int> pair in groups)
            b.Append(" | ").Append(pair.Value).Append("x: ").Append(pair.Key);
        return b.ToString();
    }

    static string CameraLine()
    {
        Camera[] cameras = Camera.allCameras;           // the enabled ones
        var parts = new List<string>();
        foreach (Camera c in cameras)
            parts.Add(c.name + " (far " + F(c.farClipPlane, 0) + " m, display " + (c.targetDisplay + 1) + ", depth " + c.depth.ToString("F0", Inv) +
                      (c.targetTexture != null ? ", into a texture" : "") + ")");
        return "Cameras enabled: " + cameras.Length + " (which of them really render - see the section below)" +
               " | " + string.Join(", ", parts);
    }

    static string LightLine()
    {
        Light[] lights = FindObjectsOfType<Light>();
        int on = 0, shadows = 0;
        var parts = new List<string>();
        foreach (Light l in lights)
        {
            if (!l.enabled)
                continue;
            on++;
            if (l.shadows != LightShadows.None)
                shadows++;
            if (parts.Count < 8)
                parts.Add(l.name + " (" + l.type + (l.shadows != LightShadows.None ? ", shadows " + l.shadows : "") + ")");
        }
        return "Lights on: " + on + ", with shadows " + shadows + " | " + string.Join(", ", parts);
    }

    // ---------------------------------------------------------------
    // The report.
    // ---------------------------------------------------------------
    string BuildReport()
    {
        var b = new StringBuilder(header);
        DateTime end = DateTime.Now;
        b.AppendLine("Stopped: " + end.ToString("yyyy-MM-dd HH:mm:ss", Inv) + " | heat at the end: " + MacStats.ThermalState() +
                     " | power: " + MacStats.PowerSource());
        b.AppendLine();
        b.AppendLine("=== Summary ===");
        b.AppendLine("Recorded " + Duration((float)(end - startClock).TotalSeconds) + ", " + frameTimes.Count + " frames" +
                     (gaps > 0 ? " (pauses / Unity in the background: " + gaps + ", " + F(gapTime, 0) + " s - not counted)" : ""));

        double frameMs = double.NaN;
        if (frameTimes.Count > 0)
        {
            var sorted = new List<float>(frameTimes);
            sorted.Sort();
            float p50 = Percentile(sorted, 0.5f), p90 = Percentile(sorted, 0.9f);
            float p99 = Percentile(sorted, 0.99f), p999 = Percentile(sorted, 0.999f);
            float max = sorted[sorted.Count - 1];
            frameMs = countedTime / frameTimes.Count * 1000.0;

            b.AppendLine("FPS: average " + F(frameTimes.Count / countedTime, 1) + " | median " + F(1f / p50, 1) +
                         " | 1% low " + F(1f / p99, 1) + " | 0.1% low " + F(1f / p999, 1) + " | worst frame " + F(max * 1000f, 0) + " ms");
            b.AppendLine("Share of time at: <10 fps " + Share(0) + " | 10-20 " + Share(1) + " | 20-30 " + Share(2) +
                         " | 30-60 " + Share(3) + " | 60+ " + Share(4));
            b.AppendLine("Frame time: median " + F(p50 * 1000f, 0) + " ms | 90% " + F(p90 * 1000f, 0) + " | 99% " + F(p99 * 1000f, 0) +
                         " | hitches > " + F(HitchSeconds * 1000f, 0) + " ms: " + hitches);
        }

        b.AppendLine("Average frame " + F(frameMs, 1) + " ms: main thread " + Ms(MeanMetric(IdxMain)) +
                     " | game (PlayerLoop) " + Ms(MeanMetric(IdxGame)) + " | Editor (EditorLoop) " + Ms(MeanMetric(IdxEditor)) +
                     " | scripts Update " + Ms(MeanMetric(IdxScripts)) + ", FixedUpdate " + Ms(MeanMetric(IdxFixed)) +
                     " | physics " + Ms(MeanMetric(IdxPhysics)) + " | main thread waits for the GPU " + Ms(MeanMetric(IdxWaitGpu)) +
                     " | render thread waits for the main " + Ms(MeanMetric(IdxRenderWaits)) +
                     " | GPU (FrameTiming) " + Ms(MeanRows(r => r.GpuMs >= 0 ? r.GpuMs : double.NaN)));
        b.AppendLine("Guess (Claude checks it against the timeline): " + Bottleneck(frameMs));
        b.AppendLine("Render per frame: batches avg " + F(MeanMetric(IdxBatches), 0) + " max " + F(MaxMetric(IdxBatches), 0) +
                     " | SetPass avg " + F(MeanMetric(IdxSetPass), 0) + " | draw calls avg " + F(MeanMetric(IdxDraws), 0) +
                     " | triangles avg " + F(MeanMetric(IdxTris), 0) + "k max " + F(MaxMetric(IdxTris), 0) + "k" +
                     " | shadow casters avg " + F(MeanMetric(IdxShadowCasters), 0));
        b.AppendLine("Unity memory: used max " + F(MaxMetric(IdxUsed), 0) + " MB | process (system) max " + F(MaxMetric(IdxSystem), 0) +
                     " MB | graphics max " + F(MaxMetric(IdxGfx), 0) + " MB | GC heap max " + F(MaxMetric(IdxGcUsed), 0) +
                     " MB | garbage " + F(MeanMetric(IdxGcAlloc), 0) + " KB/s, GC runs " + (GC.CollectionCount(0) - gcStart));

        AppendMacSummary(b);
        AppendHeat(b);
        AppendCameras(b);
        AppendMinutes(b);
        AppendWorst(b);

        b.AppendLine();
        b.AppendLine("=== Marks (M) ===");
        if (marks.Count == 0) b.AppendLine("none");
        foreach (string mark in marks) b.AppendLine(mark);

        b.AppendLine();
        b.AppendLine("=== Problems while reading ===");
        lock (MacStats.Problems)
        {
            if (MacStats.Problems.Count == 0) b.AppendLine("none");
            foreach (string problem in MacStats.Problems) b.AppendLine(problem);
        }

        b.AppendLine();
        b.AppendLine("Timeline (a row every " + F(RowInterval, 0) + " s, all numbers): " + Path.GetFileName(timelinePath));
        return b.ToString();
    }

    string Bottleneck(double frameMs)
    {
        if (double.IsNaN(frameMs))
            return "not enough frames";

        double gpu = MeanRows(r => r.GpuMs >= 0 ? r.GpuMs : double.NaN);
        double wait = MeanMetric(IdxWaitGpu), game = MeanMetric(IdxGame), editor = MeanMetric(IdxEditor);
        double gpuPercent = MeanRows(r => r.Mac != null && r.Mac.GpuPercent >= 0 ? r.Mac.GpuPercent : double.NaN);

        if (!double.IsNaN(gpu) && gpu > 0.8 * frameMs)
            return "GPU - the graphics chip is the limit (GPU time ~ frame time)";
        if (!double.IsNaN(gpuPercent) && gpuPercent >= 90)
            return "GPU - the Mac reports the GPU busy " + F(gpuPercent, 0) + "% on average";
        if (!double.IsNaN(wait) && wait > 0.3 * frameMs)
            return "GPU - the main thread waits for it " + F(wait, 0) + " ms per frame";
        if (!double.IsNaN(editor) && !double.IsNaN(game) && editor > game)
            return "the Editor itself (windows, Scene view) costs more than the game - a build would be faster";
        if (!double.IsNaN(game) && game > 0.5 * frameMs)
            return "CPU - the game's own work on the main thread (scripts, physics, culling)";
        return "unclear - see the timeline";
    }

    void AppendMacSummary(StringBuilder b)
    {
        var readings = Readings();
        if (readings.Count == 0)
        {
            b.AppendLine("Mac: no readings" + (MacStats.Supported ? "" : " (not a Mac)"));
            return;
        }

        MacSnapshot first = readings[0], last = readings[readings.Count - 1];
        b.AppendLine("Mac memory: free (pressure) min " + Pct(Min(readings, m => m.FreePercent)) + ", avg " + Pct(Avg(readings, m => m.FreePercent)) +
                     " | used max " + F(Max(readings, m => m.UsedMB), 0) + " MB (Unity max " + F(Max(readings, m => m.UnityRssMB), 0) +
                     " MB) | compressed max " + F(Max(readings, m => m.CompressedMB), 0) + " MB | swap " + F(first.SwapUsedMB, 0) +
                     " -> " + F(last.SwapUsedMB, 0) + " MB (max " + F(Max(readings, m => m.SwapUsedMB), 0) + ")" +
                     " | moved to swap " + F(Sum(readings, m => m.SwapOutMB), 0) + " MB, back " + F(Sum(readings, m => m.SwapInMB), 0) +
                     " MB | pages out " + F(Sum(readings, m => m.PageOutMB), 0) + " MB");

        var cores = new StringBuilder();
        for (int c = 0; c < coreColumns; c++)
        {
            int core = c;
            float average = Avg(readings, m => m.CorePercent != null && core < m.CorePercent.Length ? m.CorePercent[core] : -1f);
            cores.Append(c == 0 ? "" : ", ").Append(c).Append(": ").Append(F(average, 0));
        }
        b.AppendLine("CPU: whole CPU avg " + Pct(Avg(readings, m => m.CpuTotalPercent)) + ", max " + Pct(Max(readings, m => m.CpuTotalPercent)) +
                     " | Unity avg " + Pct(Avg(readings, m => m.UnityCpuPercent)) + " of one core (max " + Pct(Max(readings, m => m.UnityCpuPercent)) +
                     ") | per core avg %: " + cores);
        b.AppendLine("GPU: avg " + Pct(Avg(readings, m => m.GpuPercent)) + ", max " + Pct(Max(readings, m => m.GpuPercent)) +
                     " (renderer " + Pct(Avg(readings, m => m.GpuRendererPercent)) + ", tiler " + Pct(Avg(readings, m => m.GpuTilerPercent)) +
                     ") | GPU memory max " + F(Max(readings, m => m.GpuMemoryMB), 0) + " MB");

        // Top processes: CPU summed per name in every reading, averaged over all readings.
        var stats = new Dictionary<string, ProcessStat>();
        foreach (MacSnapshot m in readings)
        {
            var perName = new Dictionary<string, ProcessLoad>();
            foreach (ProcessLoad p in m.TopProcesses)
            {
                if (perName.TryGetValue(p.Name, out ProcessLoad same))
                {
                    same.Cpu += p.Cpu;
                    same.RssMB += p.RssMB;
                    perName[p.Name] = same;
                }
                else
                {
                    perName[p.Name] = p;
                }
            }
            foreach (KeyValuePair<string, ProcessLoad> pair in perName)
            {
                if (!stats.TryGetValue(pair.Key, out ProcessStat stat))
                    stats[pair.Key] = stat = new ProcessStat();
                stat.CpuSum += pair.Value.Cpu;
                stat.RssMax = Mathf.Max(stat.RssMax, pair.Value.RssMB);
            }
        }
        var names = new List<string>(stats.Keys);
        names.Sort((x, y) => stats[y].CpuSum.CompareTo(stats[x].CpuSum));
        var top = new StringBuilder();
        for (int i = 0; i < names.Count && i < 8; i++)
            top.Append(i == 0 ? "" : " | ").Append(names[i]).Append(' ').Append(F(stats[names[i]].CpuSum / readings.Count, 0))
               .Append("%, ").Append(F(stats[names[i]].RssMax, 0)).Append(" MB");
        b.AppendLine("Top processes (avg % of one core, max memory): " + top);
    }

    void AppendHeat(StringBuilder b)
    {
        var count = new Dictionary<string, int>();
        string firstHot = null;
        foreach (Row r in rows)
        {
            count[r.Thermal] = count.TryGetValue(r.Thermal, out int n) ? n + 1 : 1;
            if (firstHot == null && r.Thermal != "Nominal" && r.Thermal != "n/a")
                firstHot = r.Thermal + " from " + Hms(r.Time) + " (" + Duration(r.Seconds) + " after the start)";
        }
        var parts = new List<string>();
        foreach (KeyValuePair<string, int> pair in count)
            parts.Add(pair.Key + " " + F(100f * pair.Value / Mathf.Max(1, rows.Count), 0) + "%");
        b.AppendLine("Heat (thermal state): " + string.Join(", ", parts) + (firstHot != null ? " | first above Nominal: " + firstHot : ""));
    }

    // 11.12: which cameras the render pipeline really drew, how often and how big.
    void AppendCameras(StringBuilder b)
    {
        b.AppendLine();
        b.AppendLine("=== Cameras that really rendered ===");
        int frames = Mathf.Max(1, framesSeen);
        var list = new List<CameraStat>(cameraStats.Values);
        list.Sort((x, y) => y.Renders.CompareTo(x.Renders));
        var rendered = new HashSet<string>();
        foreach (CameraStat c in list)
        {
            rendered.Add(c.Name);
            b.AppendLine(c.Name + " - " + F((float)c.Renders / frames, 2) + " times per frame (" + c.Renders + " renders), " +
                         c.Width + "x" + c.Height + " px (" + F(c.Width * c.Height / 1e6, 1) + " Mpx), far " + F(c.Far, 0) +
                         " m, display " + c.Display + ", depth " + c.Depth.ToString("F0", Inv) + (c.ToTexture ? ", into a texture" : ""));
        }
        if (list.Count == 0)
            b.AppendLine("none recorded");

        var silent = new List<string>();
        foreach (string name in enabledAtStart)
            if (!rendered.Contains(name))
                silent.Add(name);
        b.AppendLine("Enabled but never rendered: " + (silent.Count > 0 ? string.Join(", ", silent) : "none"));
        int everyFrame = list.FindAll(c => (float)c.Renders / frames > 0.5f).Count;
        if (everyFrame > 1)
            b.AppendLine("MORE THAN ONE camera (" + everyFrame + ") renders (almost) every frame - the GPU draws the scene that many times.");
    }

    void AppendMinutes(StringBuilder b)
    {
        b.AppendLine();
        b.AppendLine("=== Minute by minute ===");
        b.AppendLine("min  clock      fps  worst_ms  game_ms  editor_ms  gpu_ms  CPU%  GPU%  free%  swap_MB  heat      scene_view");

        int i = 0;
        while (i < rows.Count)
        {
            int minute = (int)(rows[i].Seconds / 60f);
            int frames = 0;
            float time = 0f, worstMs = 0f;
            var group = new List<Row>();
            while (i < rows.Count && (int)(rows[i].Seconds / 60f) == minute)
            {
                Row r = rows[i++];
                group.Add(r);
                frames += r.Frames;
                time += r.CountedTime;
                worstMs = Mathf.Max(worstMs, r.WorstMs);
            }
            Row lastRow = group[group.Count - 1];
            b.AppendLine(string.Format(Inv, "{0,-4} {1,-9} {2,5} {3,8} {4,8} {5,10} {6,7} {7,5} {8,5} {9,6} {10,8}  {11,-9} {12}",
                minute + 1, Hms(group[0].Time), F(time > 0f ? frames / time : 0f, 1), F(worstMs, 0),
                F(Mean(group, r => r.Metrics[IdxGame]), 0), F(Mean(group, r => r.Metrics[IdxEditor]), 0),
                F(Mean(group, r => r.GpuMs >= 0 ? r.GpuMs : double.NaN), 0),
                F(Mean(group, r => r.Mac != null && r.Mac.CpuTotalPercent >= 0 ? r.Mac.CpuTotalPercent : double.NaN), 0),
                F(Mean(group, r => r.Mac != null && r.Mac.GpuPercent >= 0 ? r.Mac.GpuPercent : double.NaN), 0),
                F(MinOf(group, r => r.Mac != null && r.Mac.FreePercent >= 0 ? r.Mac.FreePercent : double.NaN), 0),
                F(MaxOf(group, r => r.Mac != null && r.Mac.SwapUsedMB >= 0 ? r.Mac.SwapUsedMB : double.NaN), 0),
                lastRow.Thermal, lastRow.SceneView));
        }
    }

    void AppendWorst(StringBuilder b)
    {
        b.AppendLine();
        b.AppendLine("=== Worst single frames ===");
        if (worst.Count == 0) b.AppendLine("none");
        foreach (Worst w in worst)
            b.AppendLine(F(w.Seconds * 1000f, 0) + " ms at " + w.Time + (w.HasPos ? ", camera " + Pos(w.Pos) : ""));

        b.AppendLine();
        b.AppendLine("=== Slowest 2-second stretches (where on the map) ===");
        var slow = rows.FindAll(r => r.Frames > 0);
        slow.Sort((x, y) => x.Fps.CompareTo(y.Fps));
        for (int i = 0; i < slow.Count && i < 8; i++)
        {
            Row r = slow[i];
            b.AppendLine(Hms(r.Time) + " | " + F(r.Fps, 1) + " fps, worst " + F(r.WorstMs, 0) + " ms | game " + Ms(r.Metrics[IdxGame]) +
                         ", editor " + Ms(r.Metrics[IdxEditor]) + " | tris " + F(r.Metrics[IdxTris], 0) + "k" +
                         (r.Mac != null ? " | CPU " + Pct(r.Mac.CpuTotalPercent) + ", GPU " + Pct(r.Mac.GpuPercent) : "") +
                         (r.HasCamera ? " | camera " + Pos(r.CameraPos) : "") + (string.IsNullOrEmpty(r.Mark) ? "" : " | " + r.Mark));
        }
    }

    string ShortSummary()
    {
        if (frameTimes.Count == 0)
            return "no frames";
        var sorted = new List<float>(frameTimes);
        sorted.Sort();
        return "avg " + F(frameTimes.Count / countedTime, 1) + " fps, 1% low " + F(1f / Percentile(sorted, 0.99f), 1) +
               ", worst frame " + F(sorted[sorted.Count - 1] * 1000f, 0) + " ms";
    }

    // ---------------------------------------------------------------
    // Small helpers.
    // ---------------------------------------------------------------
    List<MacSnapshot> Readings()
    {
        var list = new List<MacSnapshot>();
        int lastSequence = -1;
        foreach (Row r in rows)
            if (r.Mac != null && r.Mac.Sequence != lastSequence)
            {
                list.Add(r.Mac);
                lastSequence = r.Mac.Sequence;
            }
        return list;
    }

    double MeanMetric(int index) => MeanRows(r => r.Metrics[index]);
    double MaxMetric(int index) => MaxOf(rows, r => r.Metrics[index]);
    double MeanRows(Func<Row, double> get) => Mean(rows, get);

    static double Mean(List<Row> list, Func<Row, double> get)
    {
        double sum = 0;
        int n = 0;
        foreach (Row r in list)
        {
            double v = get(r);
            if (double.IsNaN(v)) continue;
            sum += v;
            n++;
        }
        return n > 0 ? sum / n : double.NaN;
    }

    static double MaxOf(List<Row> list, Func<Row, double> get)
    {
        double max = double.NaN;
        foreach (Row r in list)
        {
            double v = get(r);
            if (!double.IsNaN(v) && (double.IsNaN(max) || v > max)) max = v;
        }
        return max;
    }

    static double MinOf(List<Row> list, Func<Row, double> get)
    {
        double min = double.NaN;
        foreach (Row r in list)
        {
            double v = get(r);
            if (!double.IsNaN(v) && (double.IsNaN(min) || v < min)) min = v;
        }
        return min;
    }

    // Mac readings: -1 = could not read, skipped.
    static float Avg(List<MacSnapshot> list, Func<MacSnapshot, float> get)
    {
        double sum = 0;
        int n = 0;
        foreach (MacSnapshot m in list)
        {
            float v = get(m);
            if (v < 0) continue;
            sum += v;
            n++;
        }
        return n > 0 ? (float)(sum / n) : -1f;
    }

    static float Max(List<MacSnapshot> list, Func<MacSnapshot, float> get)
    {
        float max = -1f;
        foreach (MacSnapshot m in list) max = Mathf.Max(max, get(m));
        return max;
    }

    static float Min(List<MacSnapshot> list, Func<MacSnapshot, float> get)
    {
        float min = float.MaxValue;
        foreach (MacSnapshot m in list)
        {
            float v = get(m);
            if (v >= 0 && v < min) min = v;
        }
        return min == float.MaxValue ? -1f : min;
    }

    static float Sum(List<MacSnapshot> list, Func<MacSnapshot, float> get)
    {
        float sum = 0f;
        bool any = false;
        foreach (MacSnapshot m in list)
        {
            float v = get(m);
            if (v < 0) continue;
            sum += v;
            any = true;
        }
        return any ? sum : -1f;
    }

    static float Percentile(List<float> sorted, float q)
    {
        int index = Mathf.Clamp(Mathf.CeilToInt(q * sorted.Count) - 1, 0, sorted.Count - 1);
        return sorted[index];
    }

    string Share(int bucket)
    {
        return countedTime > 0f ? F(100f * bucketTime[bucket] / countedTime, 0) + "%" : "n/a";
    }

    // Where the player is looking from: the camera drawn to the screen (11.12;
    // before - Camera.main, which in this scene is a fixed camera far away).
    bool TryCameraPosition(out Vector3 position)
    {
        Camera cam = screenCamera;
        if (cam == null)
            cam = Camera.main;
        if (cam == null && Camera.allCamerasCount > 0)
            cam = Camera.allCameras[0];
        position = cam != null ? cam.transform.position : Vector3.zero;
        return cam != null;
    }

    // Numbers: dot as the decimal point; negative / NaN = "n/a" (empty in CSV).
    static string F(double v, int decimals)
    {
        return double.IsNaN(v) || double.IsInfinity(v) || v < 0 ? "" : v.ToString("F" + decimals, Inv);
    }

    static string Ms(double v) => double.IsNaN(v) ? "n/a" : v.ToString("F1", Inv) + " ms";
    static string Pct(float v) => v < 0 ? "n/a" : v.ToString("F0", Inv) + "%";
    static string Gb(float mb) => mb < 0 ? "n/a" : (mb / 1024f).ToString("F1", Inv) + " GB";
    static string Hms(DateTime time) => time.ToString("HH:mm:ss", Inv);
    static string Pos(Vector3 p) => "(" + p.x.ToString("F0", Inv) + ", " + p.y.ToString("F0", Inv) + ", " + p.z.ToString("F0", Inv) + ")";

    static string Duration(float seconds)
    {
        int s = Mathf.Max(0, Mathf.RoundToInt(seconds));
        return s >= 60 ? (s / 60) + " min " + (s % 60) + " s" : s + " s";
    }
}
