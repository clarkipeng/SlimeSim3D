using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class ClipCaptureRunner
{
    [Serializable]
    class Config
    {
        public string scene, simSettings, display, preset, displayFloats, outDir;
        public int width = 1280, height = 720, fps = 60, seed = 1;
        public int warmupFrames = 0, frameCount = 300, saveEvery = 1;
        public float yaw, yawSpeed, pitch, radius = 1.2f, fov = 60f;
        public int stepsPerFrame = -1, numAgents = -1, warmupStepsPerFrame = -1;
        public float simDt = 0.02f;
        public bool postProcess;
        public int supersample = 1;
        public string stepsSchedule = "";
        public bool debugLog, bilinear;
    }

    public static void Run()
    {
        string[] args = Environment.GetCommandLineArgs();
        string path = args[Array.IndexOf(args, "-clipConfig") + 1];
        var c = JsonUtility.FromJson<Config>(File.ReadAllText(path));

        EditorSceneManager.OpenScene(c.scene);
        foreach (var b in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
        {
            string n = b.GetType().Name;
            if (n == "CinematicSequencer" || n == "OrbitCamera" || n == "BenchmarkRunner") b.enabled = false;
        }
        var sim = UnityEngine.Object.FindAnyObjectByType<Simulation>();
        if (!string.IsNullOrEmpty(c.simSettings)) sim.settings = AssetDatabase.LoadAssetAtPath<SlimeSettings>(c.simSettings);
        if (!string.IsNullOrEmpty(c.display)) sim.displayStrategy = AssetDatabase.LoadAssetAtPath<DisplayStrategy>(c.display);
        if (!string.IsNullOrEmpty(c.preset))
        {
            // Apply one of the project's display presets to a copy saved under Assets/ClipCapture/Looks.
            var look = UnityEngine.Object.Instantiate(sim.displayStrategy);
            var preset = AssetDatabase.LoadAssetAtPath<UnityEditor.Presets.Preset>(c.preset);
            if (preset == null || !preset.ApplyTo(look)) throw new Exception($"Preset {c.preset} did not apply to {sim.displayStrategy.GetType().Name}");
            // Optional single-field tweaks on top of the preset, e.g. "surfaceThreshold=0.3".
            if (!string.IsNullOrEmpty(c.displayFloats))
                foreach (var kv in c.displayFloats.Split(','))
                {
                    var p = kv.Split('=');
                    var field = look.GetType().GetField(p[0]);
                    if (field.FieldType == typeof(Vector3))
                    {
                        var v = p[1].Split(';');
                        field.SetValue(look, new Vector3(float.Parse(v[0]), float.Parse(v[1]), float.Parse(v[2])));
                    }
                    else if (field.FieldType == typeof(Color))
                    {
                        var v = p[1].Split(';');
                        field.SetValue(look, new Color(float.Parse(v[0]), float.Parse(v[1]), float.Parse(v[2]), float.Parse(v[3])));
                    }
                    else if (field.FieldType == typeof(int)) field.SetValue(look, int.Parse(p[1]));
                    else field.SetValue(look, float.Parse(p[1]));
                }
            Directory.CreateDirectory("Assets/ClipCapture/Looks");
            string lookPath = $"Assets/ClipCapture/Looks/{Path.GetFileName(Path.GetDirectoryName(c.preset))}_{Path.GetFileNameWithoutExtension(c.preset)}{(string.IsNullOrEmpty(c.displayFloats) ? "" : "_" + c.displayFloats.Replace('=', '-').Replace(',', '_'))}.asset";
            AssetDatabase.DeleteAsset(lookPath);
            AssetDatabase.CreateAsset(look, lookPath);
            AssetDatabase.SaveAssets();
            sim.displayStrategy = look;
        }

        if (c.postProcess) sim.postProcess = true; // the scene's own Smooth material (assigned, toggled off in the saved scene)
        var cap = new GameObject("ClipCapture").AddComponent<ClipCapture>();
        cap.outDir = c.outDir; cap.width = c.width; cap.height = c.height; cap.fps = c.fps; cap.seed = c.seed;
        cap.warmupFrames = c.warmupFrames; cap.frameCount = c.frameCount; cap.saveEvery = c.saveEvery;
        cap.yaw = c.yaw; cap.yawSpeed = c.yawSpeed; cap.pitch = c.pitch; cap.radius = c.radius; cap.fov = c.fov;
        cap.debugLog = c.debugLog; cap.bilinear = c.bilinear; cap.simDt = c.simDt; cap.supersample = c.supersample; cap.stepsSchedule = c.stepsSchedule; cap.stepsPerFrame = c.stepsPerFrame; cap.warmupStepsPerFrame = c.warmupStepsPerFrame; cap.numAgents = c.numAgents;
        Debug.Log($"[ClipCapture] entering play mode for {c.scene} -> {c.outDir}");
        EditorApplication.EnterPlaymode();
    }
}
