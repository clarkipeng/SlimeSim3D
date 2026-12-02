using System.IO;
using System.Reflection;
using UnityEngine;

// Runs the scene's Simulation at a fixed timestep and writes the display texture as PNG frames.
[DefaultExecutionOrder(-1000)]
public class ClipCapture : MonoBehaviour
{
    public string outDir;
    public int width = 1280, height = 720, fps = 60, seed = 1;
    public int warmupFrames = 0, frameCount = 300, saveEvery = 1;
    public float yaw, yawSpeed, pitch, radius = 1.2f, fov = 60f;
    public Vector3 target;
    public int stepsPerFrame = -1, numAgents = -1, warmupStepsPerFrame = -1;
    public float simDt = 0.02f;
    public int supersample = 1; // render at width*ss x height*ss, box-downsample on readback (his recorder rendered 2560x1440)
    public string stepsSchedule = ""; // "frame:steps,frame:steps,..." linearly interpolated over saved frames

    Simulation sim;
    Camera cam;
    RenderTexture srgb;
    Texture2D readback;
    int frame;

    void Awake()
    {
        Random.InitState(seed);
        // One rendered frame = one FixedUpdate of simDt seconds (the project's own 0.02 s by default).
        float dt = simDt > 0 ? simDt : 1f / fps;
        Time.captureDeltaTime = dt;
        Time.fixedDeltaTime = dt * 0.9999f; // exactly one FixedUpdate per rendered frame
        Time.maximumDeltaTime = 1f;
        sim = FindAnyObjectByType<Simulation>();
        sim.settings = Instantiate(sim.settings);
        if (stepsPerFrame > 0) sim.settings.stepsPerFrame = stepsPerFrame;
        if (numAgents > 0) sim.settings.numAgents = numAgents;
        sim.displayStrategy = Instantiate(sim.displayStrategy);
        if (debugLog && System.Environment.GetEnvironmentVariable("CLIP_NODISPLAY") == "1") sim.displayStrategy.shader = null;
        if (bilinear) sim.filterMode = FilterMode.Bilinear;
        sim.useFixedResolution = true;
        sim.fixedResolution = new Vector2Int(width * supersample, height * supersample);
        cam = sim.camera;
        cam.aspect = (float)width / height;
        cam.fieldOfView = fov;
        srgb = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        readback = new Texture2D(width, height, TextureFormat.RGB24, false, false);
        Directory.CreateDirectory(outDir);
        PlaceCamera();
    }

    void PlaceCamera()
    {
        int saved = frame - warmupFrames; // frame rendered this tick
        float t = Mathf.Max(0, saved) / (float)fps; // output seconds
        Quaternion rot = Quaternion.Euler(pitch, yaw + yawSpeed * t, 0);
        cam.transform.SetPositionAndRotation(target + rot * new Vector3(0, 0, -radius), rot);
    }

    public bool debugLog, bilinear;
    int fixedSteps;
    // Unity 6 drops the compute shader's buffer/int bindings that Simulation.Init sets once,
    // so re-apply them before every Simulation.FixedUpdate (this component runs first).
    void FixedUpdate()
    {
        fixedSteps++;
        int steps = frame < warmupFrames && warmupStepsPerFrame > 0 ? warmupStepsPerFrame : ScheduledSteps(frame - warmupFrames);
        if (steps > 0) sim.settings.stepsPerFrame = steps;
        var buf = (ComputeBuffer)typeof(Simulation).GetField("agentBuffer", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(sim);
        if (buf == null) return;
        int k = sim.compute.FindKernel("Update");
        sim.compute.SetBuffer(k, "agents", buf);
        sim.compute.SetInt("numAgents", sim.settings.numAgents);
        sim.compute.SetInt("resolution", sim.settings.resolution);
        sim.compute.SetInt("boundaryRadius", sim.settings.boundaryRadius);
    }

    int ScheduledSteps(int f)
    {
        if (string.IsNullOrEmpty(stepsSchedule)) return stepsPerFrame;
        var pts = stepsSchedule.Split(',');
        float pf = 0, ps = 0;
        for (int i = 0; i < pts.Length; i++)
        {
            var kv = pts[i].Split(':');
            float kf = float.Parse(kv[0]), ks = float.Parse(kv[1]);
            if (i == 0 && f <= kf) return Mathf.RoundToInt(ks);
            if (f <= kf) return Mathf.Max(1, Mathf.RoundToInt(Mathf.Lerp(ps, ks, (f - pf) / Mathf.Max(1, kf - pf))));
            pf = kf; ps = ks;
        }
        return Mathf.RoundToInt(ps);
    }

    void Update()
    {
        PlaceCamera();
        if (debugLog && frame < 6)
        {
            var buf = (ComputeBuffer)typeof(Simulation).GetField("agentBuffer", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(sim);
            var a = new Simulation.Agent[2];
            buf.GetData(a, 0, 0, 2);
            Debug.Log($"[ClipCapture] f{frame} dt={Time.deltaTime} fdt={Time.fixedDeltaTime} t={Time.time} fixedSteps={fixedSteps} simFrame={typeof(Simulation).GetField("simFrame", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(sim)} enabled={sim.isActiveAndEnabled} a0={a[0].position} d0={a[0].direction} a1={a[1].position}");
        }
    }


    // Runs before Simulation.LateUpdate, so the display texture holds the previous frame's render.
    void LateUpdate()
    {
        int saved = frame - 1 - warmupFrames;
        if (frame > 0 && saved >= 0 && saved % saveEvery == 0)
        {
            var display = (RenderTexture)typeof(Simulation)
                .GetField("displayTexture", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(sim);
            display.filterMode = FilterMode.Bilinear; // display texture only; 2:1 bilinear = 2x2 box average
            Graphics.Blit(display, srgb);
            var prev = RenderTexture.active;
            RenderTexture.active = srgb;
            readback.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            RenderTexture.active = prev;
            File.WriteAllBytes(Path.Combine(outDir, $"f{saved / saveEvery:D5}.png"), readback.EncodeToPNG());
        }
        if (saved + 1 >= frameCount)
        {
            Debug.Log($"[ClipCapture] done {outDir} frames={frame} t={Time.time:F3} fixed={Time.fixedTime:F3}");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(0);
#endif
        }
        frame++;
    }
}
