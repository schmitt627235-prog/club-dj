using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;

internal sealed class ClubTelevisions : IDisposable
{
    internal const int Limit = 8;
    const float OutdoorFadeDistance = 6f;

    [Serializable]
    public sealed class Placement
    {
        public Vector3 position;
        public float yaw;
        public string scene = "";

        public bool Valid()
        {
            return scene != null && scene.Length <= 128 &&
                Finite(position.x) && Finite(position.y) && Finite(position.z) && Finite(yaw);
        }

        static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value) && Mathf.Abs(value) < 100000; }
    }

    sealed class Screen
    {
        public GameObject body;
        public MeshCollider pointer;
        public Renderer picture;
        public Text caption;
    }

    readonly List<Screen> screens = new List<Screen>();
    readonly List<string> pointerEvents = new List<string>();
    readonly string executable;
    readonly bool console;
    readonly bool webBrowser;
    readonly Texture2D texture = new Texture2D(2, 2, TextureFormat.RGB24, false);
    readonly Material screenMaterial;
    readonly Material frameMaterial;
    Placement[] positions;
    int sceneHandle;
    string renderUrl = "";
    bool renderPublic;
    volatile string directory;
    volatile Process helper;
    readonly object rendererLock = new object();
    int rendererGeneration;
    string latestFrame;
    volatile string currentUrl = "";
    volatile string pageTitle = "";
    volatile string notice = "";
    volatile string adBlock = "";
    volatile bool audioPlaying;
    volatile bool editingText;
    volatile string media = "";
    volatile string timeline = "";
    string parsedTimeline;
    float videoTime, videoDuration;
    bool videoPlaying;
    string videoId = "";
    Component[] musicPoints = new Component[0];
    static Type musicPointType;
    float nextMusicPoints;
    Component environment;
    Component interior;
    FieldInfo zoneVertices;
    FieldInfo environmentPlayer;
    bool programmeVisible;
    float nextVolume;
    float lastVolume = -1;
    int edit = -2;
    Screen preview;

    public string Error { get; private set; }
    public bool Editing { get { return edit >= -1; } }
    public int Count { get { return positions == null ? 0 : positions.Length; } }
    public bool HasScreensInScene { get { return screens.Exists(screen => screen != null); } }
    public Texture Texture { get { return texture; } }
    public string CurrentUrl { get { return currentUrl; } }
    public string PageTitle { get { return pageTitle; } }
    public string RoomVideoTitle
    {
        get
        {
            string[] fields = media.Split(new[] { ' ' }, 5);
            return fields.Length == 5 ? ReadLabel(fields[4]) : "";
        }
    }
    public string Notice { get { return notice; } }
    public string AdBlock { get { return adBlock; } }
    public bool AudioPlaying { get { return audioPlaying && helper != null && !helper.HasExited; } }
    public bool EditingText { get { return editingText; } }
    public bool HasVideoPicture
    {
        get
        {
            if (!musicFrameAvailable || media.Length == 0) return false;
            string[] fields = media.Split(new[] { ' ' }, 5);
            float width, height;
            return fields.Length == 5 && ReadCoordinate(fields[2], out width) && width >= 100 &&
                ReadCoordinate(fields[3], out height) && height >= 65;
        }
    }
    bool musicFrameAvailable;

    public bool ReadTimeline(out float time, out float duration, out bool playing, out string id)
    {
        string value = timeline;
        if (value != parsedTimeline)
        {
            parsedTimeline = value;
            string[] fields = value.Split(new[] { ' ' }, 4, StringSplitOptions.None);
            videoTime = videoDuration = 0;
            videoPlaying = false;
            videoId = "";
            if (fields.Length == 4 && ReadCoordinate(fields[0], out videoTime) &&
                ReadCoordinate(fields[1], out videoDuration))
            {
                videoPlaying = fields[2] == "1";
                videoId = fields[3];
            }
        }
        time = videoTime;
        duration = videoDuration;
        playing = videoPlaying;
        id = videoId;
        return duration > 0;
    }

    public ClubTelevisions(string pluginFolder, bool console = false, bool webBrowser = false)
    {
        this.console = console;
        this.webBrowser = webBrowser;
        executable = Path.Combine(pluginFolder, "TV", "ClubDjTv.exe");
        var shader = Shader.Find("Unlit/Texture") ?? Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("UI/Default");
        if (shader == null) throw new InvalidOperationException("Unity-Bildschirmschader fehlt.");
        screenMaterial = new Material(shader);
        screenMaterial.mainTexture = texture;
        frameMaterial = new Material(shader);
        var bezel = new Texture2D(1, 1, TextureFormat.RGB24, false);
        bezel.SetPixel(0, 0, new Color(0.055f, 0.06f, 0.07f));
        bezel.Apply();
        frameMaterial.mainTexture = bezel;
        BlankFrame();
    }

    public void Sync(Placement[] incoming)
    {
        var scene = SceneManager.GetActiveScene();
        string activeScene = scene.name;
        bool sameScene = sceneHandle == scene.handle;
        if (positions == incoming && sameScene) return;
        if (sameScene && positions != null && incoming != null &&
            positions.Length == incoming.Length && screens.Count == incoming.Length)
        {
            for (int i = 0; i < incoming.Length; i++)
            {
                if (screens[i] == null || screens[i].body == null) { screens[i] = null; continue; }
                if (incoming[i].scene == activeScene) PositionScreen(screens[i], incoming[i]);
                else { UnityEngine.Object.Destroy(screens[i].body); screens[i] = null; }
            }
        }
        else ClearScreens();
        positions = incoming;
        sceneHandle = scene.handle;
        if (incoming == null) return;
        for (int i = 0; i < incoming.Length; i++)
        {
            while (screens.Count <= i) screens.Add(null);
            if (screens[i] == null && incoming[i].scene == activeScene)
            {
                screens[i] = CreateScreen(false);
                PositionScreen(screens[i], incoming[i]);
            }
        }
    }

    Screen CreateScreen(bool ghost)
    {
        var root = new GameObject(ghost ? "Club-TV Vorschau" : "Club-TV");
        var frame = GameObject.CreatePrimitive(PrimitiveType.Cube);
        frame.transform.SetParent(root.transform, false);
        frame.transform.localPosition = new Vector3(0, -0.035f, 0.025f);
        frame.transform.localScale = new Vector3(1.70f, 1.08f, 0.07f);
        frame.GetComponent<Renderer>().sharedMaterial = frameMaterial;
        frame.GetComponent<Collider>().enabled = false;
        var panel = GameObject.CreatePrimitive(PrimitiveType.Quad);
        panel.transform.SetParent(root.transform, false);
        panel.transform.localPosition = new Vector3(0, 0, -0.02f);
        panel.transform.localScale = new Vector3(1.60f, 0.90f, 1);
        var renderer = panel.GetComponent<Renderer>();
        renderer.sharedMaterial = ghost ? frameMaterial : screenMaterial;
        var pointer = panel.GetComponent<MeshCollider>();
        pointer.enabled = !ghost;
        Text caption = null;
        if (!ghost)
        {
            var banner = new GameObject("Club-TV Titel", typeof(RectTransform), typeof(Canvas));
            banner.transform.SetParent(root.transform, false);
            banner.transform.localPosition = new Vector3(0, -0.497f, -0.026f);
            banner.transform.localScale = Vector3.one * 0.002f;
            banner.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            ((RectTransform)banner.transform).sizeDelta = new Vector2(820, 42);
            var label = new GameObject("Titel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            label.transform.SetParent(banner.transform, false);
            caption = label.GetComponent<Text>();
            caption.rectTransform.anchorMin = Vector2.zero;
            caption.rectTransform.anchorMax = Vector2.one;
            caption.rectTransform.offsetMin = Vector2.zero;
            caption.rectTransform.offsetMax = Vector2.zero;
            caption.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            caption.alignment = TextAnchor.MiddleCenter;
            caption.fontSize = 27;
            caption.raycastTarget = false;
            caption.color = Color.white;
        }
        return new Screen { body = root, pointer = pointer, picture = renderer, caption = caption };
    }

    static void PositionScreen(Screen screen, Placement placement)
    {
        screen.body.transform.SetPositionAndRotation(placement.position, Quaternion.Euler(0, placement.yaw, 0));
    }

    public int AimedTv(Camera camera)
    {
        RaycastHit hit;
        return Aim(camera, out hit) ? screens.FindIndex(screen => screen != null && screen.pointer == hit.collider) : -1;
    }

    static bool Aim(Camera camera, out RaycastHit hit)
    {
        return Physics.Raycast(camera.ViewportPointToRay(new Vector3(0.5f, 0.5f)), out hit, 12f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
    }

    public void BeginPlacement(int index)
    {
        CancelPlacement();
        edit = index;
        preview = CreateScreen(true);
    }

    public void CancelPlacement()
    {
        if (preview != null) UnityEngine.Object.Destroy(preview.body);
        preview = null;
        edit = -2;
    }

    public Placement[] UpdatePlacement(Camera camera)
    {
        if (!Editing) return null;
        if (camera == null || Keyboard.current == null || Keyboard.current.f4Key.wasPressedThisFrame)
        {
            CancelPlacement();
            return null;
        }
        var ray = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f));
        Vector3 flat = Vector3.ProjectOnPlane(ray.direction, Vector3.up);
        if (flat.sqrMagnitude < 0.01f) flat = camera.transform.forward;
        flat.Normalize();
        RaycastHit hit;
        bool surface = Aim(camera, out hit);
        var at = surface ? hit.point : ray.GetPoint(3);
        if (!surface || hit.normal.y > 0.65f) at += Vector3.up * 0.65f;
        at -= flat * 0.12f;
        var placement = new Placement {
            position = at, yaw = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg,
            scene = SceneManager.GetActiveScene().name
        };
        PositionScreen(preview, placement);
        if (!Keyboard.current.f7Key.wasPressedThisFrame) return null;

        var updated = new List<Placement>(positions ?? new Placement[0]);
        if (edit >= 0 && edit < updated.Count) updated[edit] = placement;
        else if (updated.Count < Limit) updated.Add(placement);
        CancelPlacement();
        return updated.ToArray();
    }

    public Placement[] Remove(int index)
    {
        if (index < 0 || index >= Count) return null;
        var updated = new List<Placement>(positions);
        updated.RemoveAt(index);
        return updated.ToArray();
    }

    public void Interact(Camera camera, int wheel)
    {
        if (!programmeVisible || camera == null || directory == null || helper == null || helper.HasExited) return;
        RaycastHit hit;
        if (!Aim(camera, out hit) || !screens.Exists(screen => screen != null && screen.pointer == hit.collider)) return;
        Vector2 uv = hit.textureCoord;
        Interact(uv, wheel);
    }

    public void Interact(Vector2 uv, int wheel, string action = "click")
    {
        if (directory == null || helper == null || helper.HasExited) return;
        int x = Mathf.Clamp(Mathf.FloorToInt(uv.x * 800), 0, 799);
        int y = Mathf.Clamp(Mathf.FloorToInt((1 - uv.y) * 450), 0, 449);
        if (action == "move" && pointerEvents.Count > 0 && pointerEvents[pointerEvents.Count - 1].StartsWith("move "))
            pointerEvents.RemoveAt(pointerEvents.Count - 1);
        if (pointerEvents.Count < 32)
            pointerEvents.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1} {2} {3}", action, x, y, wheel));
    }

    void FlushPointer()
    {
        if (pointerEvents.Count == 0) return;
        try
        {
            string pending = Path.Combine(directory, "click.tmp");
            string command = Path.Combine(directory, "click.txt");
            if (File.Exists(command)) return;
            File.WriteAllLines(pending, pointerEvents.ToArray());
            File.Move(pending, command);
            pointerEvents.Clear();
        }
        catch (IOException) { }
    }

    public bool German { get; set; }
    string browserLanguage = "";

    public void SetBrowserLanguage(bool german)
    {
        string language = german ? "de" : "en";
        if (directory == null || browserLanguage == language) return;
        try
        {
            File.WriteAllText(Path.Combine(directory, "language.txt"), language);
            browserLanguage = language;
        }
        catch (IOException) { }
    }

    public bool SendKeys(List<string> keys)
    {
        if (keys.Count == 0) return true;
        if (directory == null || helper == null || helper.HasExited) return false;
        try
        {
            foreach (string key in keys) helper.StandardInput.WriteLine(key);
            helper.StandardInput.Flush();
            return true;
        }
        catch (IOException) { return false; }
    }

    public void Render(string url, Camera camera, float monitorVolume = 0, bool publicWeb = false)
    {
        if (renderPublic == publicWeb && url.Length != 0 && url == currentUrl && helper != null && !helper.HasExited)
            renderUrl = url;
        if (renderUrl != url || renderPublic != publicWeb)
        {
            StopRenderer();
            renderUrl = url;
            renderPublic = publicWeb;
            Error = "";
            BlankFrame();
            if (url.Length != 0) StartRenderer(url, publicWeb);
        }
        if (directory == null) return;
        FlushPointer();
        string frame = Interlocked.Exchange(ref latestFrame, null);
        if (frame != null)
        {
            try { if (texture.LoadImage(Convert.FromBase64String(frame))) { Error = ""; musicFrameAvailable = true; } }
            catch (FormatException) { }
        }
        if (Time.unscaledTime < nextVolume) return;
        nextVolume = Time.unscaledTime + 0.12f;
        try
        {
            string errorPath = Path.Combine(directory, "error.txt");
            if (File.Exists(errorPath)) Error = File.ReadAllText(errorPath);
            float volume = Mathf.Round((console ? monitorVolume : ClubVolume(camera)) * 1000) / 1000;
            if (volume != lastVolume)
            {
                string path = Path.Combine(directory, "volume.txt");
                string pending = path + ".tmp";
                File.WriteAllText(pending, volume.ToString(CultureInfo.InvariantCulture));
                if (File.Exists(path)) File.Replace(pending, path, null);
                else File.Move(pending, path);
                lastVolume = volume;
            }
        }
        catch (IOException) { }
    }

    public float ClubVolume(Camera camera, Vector3? source = null)
    {
        var listener = UnityEngine.Object.FindFirstObjectByType<AudioListener>();
        var ear = listener != null ? listener.transform : camera == null ? null : camera.transform;
        if (ear == null) return 0;
        if (Time.unscaledTime >= nextMusicPoints)
        {
            nextMusicPoints = Time.unscaledTime + 2;
            if (environment == null || !environment.gameObject.activeInHierarchy)
            {
                var environmentType = Type.GetType(
                    "_Game._01_Club.Runtime.ClubSceneEnvironmentController, _Game._01_Club.Runtime");
                environment = environmentType == null ? null : UnityEngine.Object.FindFirstObjectByType(environmentType) as Component;
                var field = environmentType == null ? null : environmentType.GetField("_clubInteriorZone",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                environmentPlayer = environmentType == null ? null : environmentType.GetField("_localPlayer",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                interior = field == null || environment == null ? null : field.GetValue(environment) as Component;
                if (interior != null)
                {
                    var type = interior.GetType();
                    zoneVertices = type.GetField("_worldPoints", BindingFlags.Instance | BindingFlags.NonPublic);
                }
            }
            if (musicPointType == null)
                musicPointType = Type.GetType("_Game._01_Club.Runtime.ClubMusicPoint, _Game._01_Club.Runtime");
            if (musicPointType != null)
            {
                var found = UnityEngine.Object.FindObjectsByType(musicPointType, FindObjectsSortMode.None);
                musicPoints = Array.ConvertAll(found, point => point as Component);
            }
        }
        Vector3 listenerPosition = ear.position;
        var player = environment == null || environmentPlayer == null ? null : environmentPlayer.GetValue(environment) as Component;
        if (player != null) listenerPosition = player.transform.position;

        var vertices = interior == null || zoneVertices == null ? null : zoneVertices.GetValue(interior) as List<Vector3>;
        bool inside;
        float boundaryDistance = MeasureFootprint(listenerPosition, vertices, out inside);
        float distance = float.PositiveInfinity;
        foreach (var point in musicPoints)
            if (point != null)
                distance = Mathf.Min(distance, Vector3.Distance(listenerPosition, point.transform.position));
        foreach (var screen in screens)
            if (screen != null && screen.body != null)
                distance = Mathf.Min(distance, Vector3.Distance(listenerPosition, screen.body.transform.position));
        if (source.HasValue) distance = Mathf.Min(distance, Vector3.Distance(listenerPosition, source.Value));

        return CalculateClubVolume(distance, boundaryDistance, inside);
    }

    internal static float CalculateClubVolume(float sourceDistance, float boundaryDistance, bool inside)
    {
        float nearSource = 1 - Mathf.Clamp01((sourceDistance - 3f) / 30f);
        if (float.IsPositiveInfinity(boundaryDistance)) return 0.9f * nearSource;

        float roomVolume = Mathf.Lerp(0.28f, 0.9f, nearSource);
        float edgeVolume = Mathf.Lerp(0.14f, 0.28f, nearSource);
        if (inside) return Mathf.SmoothStep(edgeVolume, roomVolume, boundaryDistance / 4f);
        return Mathf.SmoothStep(edgeVolume, 0, boundaryDistance / OutdoorFadeDistance);
    }

    internal static float MeasureFootprint(Vector3 position, List<Vector3> corners, out bool inside)
    {
        // The visibility zone also checks height. Audio should continue on stairs within the footprint.
        inside = false;
        if (corners == null || corners.Count < 3) return float.PositiveInfinity;
        float minSq = float.PositiveInfinity;
        for (int i = 0; i < corners.Count; i++)
        {
            var from = corners[i];
            var to = corners[(i + 1) % corners.Count];
            var edge = new Vector2(to.x - from.x, to.z - from.z);
            var relative = new Vector2(position.x - from.x, position.z - from.z);
            if ((from.z > position.z) != (to.z > position.z) &&
                position.x < from.x + edge.x * relative.y / edge.y)
                inside = !inside;
            float t = edge.sqrMagnitude > 0 ? Mathf.Clamp01(Vector2.Dot(relative, edge) / edge.sqrMagnitude) : 0;
            minSq = Mathf.Min(minSq, (relative - edge * t).sqrMagnitude);
        }
        return Mathf.Sqrt(minSq);
    }

    void StartRenderer(string url, bool publicWeb)
    {
        int generation;
        lock (rendererLock) generation = rendererGeneration;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            string path = null;
            Process started = null;
            try
            {
                if (!File.Exists(executable)) throw new FileNotFoundException("TV-Browser fehlt im Mod-Ordner.");
                path = Path.Combine(Path.GetTempPath(), "ClubDjTv-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(path);
                started = Process.Start(new ProcessStartInfo {
                    FileName = executable, WorkingDirectory = Path.GetDirectoryName(executable),
                    Arguments = "\"" + url + "\" \"" + path + "\" " + Process.GetCurrentProcess().Id +
                        (publicWeb ? " public-tv" : webBrowser ? " browser" : console ? " console" : ""),
                    UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardOutput = true, RedirectStandardInput = true
                });
                started.OutputDataReceived += ReceiveBrowserOutput;
                started.BeginOutputReadLine();
                lock (rendererLock)
                {
                    if (generation == rendererGeneration)
                    {
                        helper = started;
                        directory = path;
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                lock (rendererLock)
                    if (generation == rendererGeneration) Error = ex.Message;
            }
            FinishRenderer(started, path);
        });
    }

    void ReceiveBrowserOutput(object sender, DataReceivedEventArgs args)
    {
        if (!ReferenceEquals(sender, helper) || args.Data == null) return;
        if (args.Data.StartsWith("frame ", StringComparison.Ordinal))
            Interlocked.Exchange(ref latestFrame, args.Data.Substring(6));
        else if (args.Data.StartsWith("url ", StringComparison.Ordinal))
            currentUrl = args.Data.Substring(4);
        else if (args.Data.StartsWith("title ", StringComparison.Ordinal))
            pageTitle = ReadLabel(args.Data.Substring(6));
        else if (args.Data.StartsWith("notice ", StringComparison.Ordinal))
            notice = ReadLabel(args.Data.Substring(7));
        else if (args.Data.StartsWith("adblock ", StringComparison.Ordinal))
            adBlock = args.Data.Substring(8);
        else if (args.Data == "audio 1" || args.Data == "audio 0")
            audioPlaying = args.Data == "audio 1";
        else if (args.Data == "editing 1" || args.Data == "editing 0")
            editingText = args.Data == "editing 1";
        else if (args.Data.StartsWith("media ", StringComparison.Ordinal))
            media = args.Data.Substring(6);
        else if (args.Data.StartsWith("timeline ", StringComparison.Ordinal))
            timeline = args.Data.Substring(9);
    }

    public void ShowProgramme(string kind, string title, ClubTelevisions mirror = null)
    {
        bool picture = kind == "web" && (mirror == null ? musicFrameAvailable : mirror.musicFrameAvailable);
        Texture pictureTexture = mirror == null ? texture : mirror.texture;
        if (screenMaterial.mainTexture != pictureTexture) screenMaterial.mainTexture = pictureTexture;
        programmeVisible = picture && mirror == null;
        string caption = kind != "web" ? "Club-TV" : picture ? (title == "" ? "Browser" : title) :
            German ? "Browser · F8 zum Öffnen" : "Browser · F8 to open";
        if (caption.Length > 62) caption = caption.Substring(0, 59) + "…";
        foreach (var screen in screens)
        {
            if (screen == null || screen.body == null) continue;
            if (screen.picture.enabled != picture) screen.picture.enabled = picture;
            if (screen.caption != null && screen.caption.text != caption) screen.caption.text = caption;
        }
    }

    static string ReadLabel(string encoded)
    {
        try { return Encoding.UTF8.GetString(Convert.FromBase64String(encoded)).Replace('\r', ' ').Replace('\n', ' ').Trim(); }
        catch (FormatException) { return ""; }
    }

    static bool ReadCoordinate(string text, out float value)
    {
        return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    void StopRenderer()
    {
        Process stopped;
        string path;
        lock (rendererLock)
        {
            rendererGeneration++;
            stopped = helper;
            path = directory;
            helper = null;
            directory = null;
        }
        if (stopped != null || path != null) ThreadPool.QueueUserWorkItem(_ => FinishRenderer(stopped, path));
        Interlocked.Exchange(ref latestFrame, null);
        currentUrl = "";
        pageTitle = "";
        notice = "";
        adBlock = "";
        audioPlaying = false;
        editingText = false;
        media = "";
        timeline = "";
        musicFrameAvailable = false;
        browserLanguage = "";
        lastVolume = -1;
        pointerEvents.Clear();
    }

    static void FinishRenderer(Process process, string directory)
    {
        if (process != null)
        {
            try
            {
                if (!process.HasExited)
                {
                    try { process.StandardInput.WriteLine("quit"); process.StandardInput.Flush(); }
                    catch (IOException) { }
                    if (!process.WaitForExit(700)) { process.Kill(); process.WaitForExit(350); }
                }
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            process.Dispose();
        }
        if (directory != null)
        {
            try
            {
                foreach (string file in new[] { "click.tmp", "click.txt", "keys.txt", "keys.txt.tmp", "volume.txt", "volume.txt.tmp", "error.txt" })
                    File.Delete(Path.Combine(directory, file));
                Directory.Delete(directory);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    void BlankFrame()
    {
        texture.Reinitialize(2, 2);
        var color = new Color(0.025f, 0.035f, 0.065f);
        texture.SetPixels(new[] { color, color, color, color });
        texture.Apply();
    }

    void ClearScreens()
    {
        foreach (var screen in screens)
            if (screen != null && screen.body != null) UnityEngine.Object.Destroy(screen.body);
        screens.Clear();
    }

    public void Dispose()
    {
        StopRenderer();
        CancelPlacement();
        ClearScreens();
        UnityEngine.Object.Destroy(frameMaterial.mainTexture);
        UnityEngine.Object.Destroy(frameMaterial);
        UnityEngine.Object.Destroy(screenMaterial);
        UnityEngine.Object.Destroy(texture);
    }
}

