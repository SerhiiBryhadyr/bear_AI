// =====================================================================
// PerfRecorderMenu - the check mark for PerfRecorder (11.12)
// ---------------------------------------------------------------------
// Tools > Performance > Record in Play:
//   on  - every Play writes a performance report (World/PerfRecorder.cs);
//   off - the recorder is not created at all: zero cost.
// Can be switched during Play; remembered between Unity sessions.
// Tools > Performance > Open Reports Folder - Finder with the reports.
// Also tells the recorder what the Editor draws: is the Scene view
// visible? In the Editor that is one of the biggest costs of a frame.
// =====================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class PerfRecorderMenu
{
    const string PrefKey = "BearGame.PerfRecorder.RecordInPlay";
    const string MenuRecord = "Tools/Performance/Record in Play";
    const string MenuFolder = "Tools/Performance/Open Reports Folder";

    static PerfRecorderMenu()
    {
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        PerfRecorder.EditorStateProvider = SceneViewState;
        PerfRecorder.EditorInfoProvider = OpenWindows;
    }

    static bool On
    {
        get => EditorPrefs.GetBool(PrefKey, false);
        set => EditorPrefs.SetBool(PrefKey, value);
    }

    [MenuItem(MenuRecord, false, 300)]
    static void ToggleRecord()
    {
        On = !On;
        Debug.Log("[Perf] Record in Play: " + (On
            ? "ON - every Play writes a report to " + PerfRecorder.ReportFolder
            : "off - the recorder is not created"));

        if (EditorApplication.isPlaying)
        {
            if (On) PerfRecorder.Begin("check mark during Play");
            else PerfRecorder.End();
        }
    }

    [MenuItem(MenuRecord, true)]
    static bool ToggleRecordValidate()
    {
        Menu.SetChecked(MenuRecord, On);
        return true;
    }

    [MenuItem(MenuFolder, false, 301)]
    static void OpenFolder()
    {
        Directory.CreateDirectory(PerfRecorder.ReportFolder);
        EditorUtility.RevealInFinder(PerfRecorder.ReportFolder);
    }

    static void OnPlayModeChanged(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.EnteredPlayMode && On)
            PerfRecorder.Begin("Play");
    }

    // ---------------------------------------------------------------
    // Is a window actually drawn (its tab is the active one), not just
    // open behind another tab? Unity has no public call for this - read
    // through reflection; if that fails, "visible" is assumed.
    // ---------------------------------------------------------------
    static FieldInfo parentField;
    static bool parentFieldTried;

    static bool IsVisible(EditorWindow window)
    {
        try
        {
            if (!parentFieldTried)
            {
                parentFieldTried = true;
                parentField = typeof(EditorWindow).GetField("m_Parent", BindingFlags.Instance | BindingFlags.NonPublic);
            }
            object parent = parentField != null ? parentField.GetValue(window) : null;
            if (parent == null)
                return true;
            PropertyInfo actualView = parent.GetType().GetProperty("actualView",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (actualView == null)
                return true;
            return ReferenceEquals(actualView.GetValue(parent), window);
        }
        catch (Exception)
        {
            return true;
        }
    }

    // Every timeline row: the Scene view - "visible" / "hidden" / "none".
    static string SceneViewState()
    {
        var views = SceneView.sceneViews;
        if (views == null || views.Count == 0)
            return "none";
        foreach (object view in views)
            if (view is SceneView sceneView && IsVisible(sceneView))
                return "visible";
        return "hidden";
    }

    // Once, in the report header: every open Editor window.
    static string OpenWindows()
    {
        var parts = new List<string>();
        foreach (EditorWindow window in Resources.FindObjectsOfTypeAll<EditorWindow>())
        {
            string title = window.titleContent != null && !string.IsNullOrEmpty(window.titleContent.text)
                ? window.titleContent.text
                : window.GetType().Name;
            parts.Add(title + (IsVisible(window) ? (window.maximized ? " (MAXIMIZED)" : " (visible)") : " (tab hidden)"));
        }
        return string.Join(", ", parts);
    }
}
