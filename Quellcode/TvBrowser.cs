using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

internal sealed class TvBrowser : Form
{
    readonly Uri start;
    readonly string folder;
    readonly int parent;
    readonly bool console;
    readonly bool webBrowser;
    readonly bool publicTv;
    readonly ConcurrentQueue<string> input = new ConcurrentQueue<string>();
    readonly WebView2 web = new WebView2 { Dock = DockStyle.Fill };
    readonly Timer timer = new Timer { Interval = 45 };
    readonly JavaScriptSerializer jsonReader = new JavaScriptSerializer();
    CoreWebView2Environment environment;
    CoreWebView2BrowserExtension adBlock;
    DateTime lastFrame;
    DateTime lastSentFrame;
    DateTime nextAudio;
    DateTime nextMedia;
    DateTime nextEditor;
    bool editorFocused;
    string lastMedia = "";
    string lastTimeline = "";
    bool screencastStarted;
    const string VolumeBridge = @"(() => {
        let level = 1;
        const samples = new WeakMap();
        const control = (action, time) => {
            if (!['play','pause','toggle'].includes(action)) return;
            const media = Array.from(document.querySelectorAll('video,audio')).filter(node=>node.readyState>0)
                .sort((a,b)=>Number(a.paused)-Number(b.paused) || b.clientWidth-a.clientWidth)[0];
            if (media) {
                if (typeof time === 'number' && Number.isFinite(media.duration) && time < media.duration &&
                    Math.abs(media.currentTime-time)>2) media.currentTime=time;
                if (action==='pause' || action==='toggle' && !media.paused) media.pause();
                else if (media.paused) media.play().catch(()=>{});
                return;
            }
            for (const frame of document.querySelectorAll('iframe')) if (samples.has(frame)) {
                frame.contentWindow?.postMessage({clubDjControl:[action,time]}, '*');
                return;
            }
        };
        Object.defineProperty(window,'__clubDjControlMedia',{value:control});
        const apply = media => { if (media instanceof HTMLMediaElement) media.volume = level; };
        const update = value => {
            if (typeof value !== 'number' || value < 0 || value > 1) return;
            level = value;
            document.querySelectorAll('video, audio').forEach(apply);
            for (let i = 0; i < window.frames.length; i++) {
                try { window.frames[i].postMessage({ clubDjTvVolume: level }, '*'); } catch (_) {}
            }
        };
        Object.defineProperty(window, '__clubDjTvVolume', {value: update});
        window.addEventListener('message', event => {
            if (window !== window.parent && event.source === window.parent && event.data)
                update(event.data.clubDjTvVolume);
            if (window !== window.parent && event.source === window.parent &&
                Array.isArray(event.data?.clubDjControl))
                control(...event.data.clubDjControl);
            if (event.data?.clubDjTimeline && Array.isArray(event.data.clubDjTimeline)) {
                for (const frame of document.querySelectorAll('iframe')) {
                    if (frame.contentWindow === event.source) samples.set(frame, event.data.clubDjTimeline);
                }
            }
        });
        window.__clubDjMediaRead = media => {
            if (!media) return null;
            if (media.tagName === 'IFRAME') return samples.get(media) || null;
            const active = !media.paused && !media.ended && media.readyState >= 2;
            return [media.currentTime || 0, Number.isFinite(media.duration) ? media.duration : 0,
                active, navigator.mediaSession?.metadata?.title || ''];
        };
        if (window !== window.parent) setInterval(() => {
            const value = window.__clubDjMediaRead(document.querySelector('video, audio'));
            if (value) window.parent.postMessage({clubDjTimeline: value}, '*');
        }, 200);
        for (const name of ['play', 'loadedmetadata'])
            document.addEventListener(name, event => apply(event.target), true);
    })();";
    const string ScrollBridge = @"(() => {
        const scrollable = element => element instanceof Element &&
            element.scrollHeight - element.clientHeight > 2 &&
            /^(auto|scroll|overlay)$/.test(getComputedStyle(element).overflowY);
        const move = (element, delta) => {
            if (!element) return false;
            const before = element.scrollTop;
            const top = Math.max(0, Math.min(before + delta, element.scrollHeight - element.clientHeight));
            if (top === before) return false;
            element.scrollTo({top, behavior:'instant'});
            return element.scrollTop !== before;
        };
        const scrollAt = (x,y,delta) => {
            if (![x,y,delta].every(Number.isFinite) || Math.abs(delta)>350) return false;
            const hit = document.elementFromPoint(x,y);
            if (hit?.tagName === 'IFRAME') {
                const rect=hit.getBoundingClientRect();
                hit.contentWindow?.postMessage({clubDjScroll:[x-rect.left,y-rect.top,delta]}, '*');
                return true;
            }
            for (let element=hit;element;element=element.parentElement) {
                if (scrollable(element) && move(element,delta)) return true;
            }
            const dialog = hit?.closest('dialog,[role=dialog],[aria-modal=true],#qc-cmp2-container');
            if (dialog) {
                const contents=Array.from(dialog.querySelectorAll('*')).filter(node=> {
                    if (!scrollable(node)) return false;
                    const rect=node.getBoundingClientRect();
                    return rect.width>100 && rect.height>60 && rect.bottom>0 && rect.top<innerHeight;
                });
                contents.sort((a,b)=>b.clientHeight-a.clientHeight);
                for (const element of contents) if (move(element,delta)) return true;
            }
            return move(document.scrollingElement,delta);
        };
        Object.defineProperty(window,'__clubDjScrollAt',{value:scrollAt});
        window.addEventListener('message', event => {
            if (window !== window.parent && event.source === window.parent &&
                Array.isArray(event.data?.clubDjScroll))
                scrollAt(...event.data.clubDjScroll);
        });
    })();";
    bool loaded;

    const string BrowserStartPage = @"<!doctype html>
<html lang=""en""><meta charset=""utf-8""><meta name=""viewport"" content=""width=device-width, initial-scale=1"">
<title>Browser · Home</title>
<style>
  :root { color-scheme: dark; font-family: system-ui, sans-serif; background: #10131b; color: #f0f3f8; }
  body { min-height: 100vh; display: grid; place-items: center; margin: 0; }
  main { width: min(90%, 32rem); }
  h1 { font-size: 2rem; margin: 0 0 1rem; }
  form { display: flex; gap: .5rem; }
  input, button { font: inherit; border: 1px solid #505d75; border-radius: .45rem; padding: .7rem; }
  input { flex: 1; min-width: 0; background: #1b2331; }
  button { background: #33568e; color: white; }
</style>
<main><h1>Browser</h1><form id=""entry"">
<input id=""query"" aria-label=""Address or search term"" placeholder=""Address or search term"" maxlength=""1800"" required>
<button>Go</button></form></main>
<script>
document.getElementById('entry').onsubmit = event => {
  event.preventDefault();
  window.chrome.webview.postMessage(document.getElementById('query').value);
};
</script></html>";
    bool german;
    readonly System.Windows.Forms.Timer languageTimer = new System.Windows.Forms.Timer { Interval = 350 };
    static readonly string BrowserStartUri = "data:text/html;base64," +
        Convert.ToBase64String(Encoding.UTF8.GetBytes(BrowserStartPage));

    async System.Threading.Tasks.Task ReadLanguage(CoreWebView2 browser)
    {
        try
        {
            string path = Path.Combine(folder, "language.txt");
            bool useGerman = File.Exists(path) && File.ReadAllText(path) == "de";
            if (useGerman == german) return;
            german = useGerman;
            if (webBrowser && !publicTv) await ApplyBrowserLanguage(browser);
        }
        catch (IOException) { }
        catch (InvalidOperationException) { }
    }

    async System.Threading.Tasks.Task ApplyBrowserLanguage(CoreWebView2 browser)
    {
        if (!browser.Source.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase)) return;
        string script = german
            ? "document.documentElement.lang='de'; document.title='Browser · Startseite'; document.querySelector('#query').placeholder='Adresse oder Suchbegriff'; document.querySelector('#query').setAttribute('aria-label','Adresse oder Suchbegriff'); document.querySelector('button').textContent='Öffnen';"
            : "document.documentElement.lang='en'; document.title='Browser · Home'; document.querySelector('#query').placeholder='Address or search term'; document.querySelector('#query').setAttribute('aria-label','Address or search term'); document.querySelector('button').textContent='Go';";
        await browser.ExecuteScriptAsync("if (document.querySelector('#entry')) {" + script + "}");
    }

    static bool IsBrowserStartUri(string url) { return url == "about:blank" || url == BrowserStartUri; }

    TvBrowser(Uri start, string folder, int parent, bool console, bool webBrowser, bool publicTv)
    {
        this.start = start;
        this.folder = folder;
        this.parent = parent;
        this.console = console;
        this.webBrowser = webBrowser;
        this.publicTv = publicTv;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Location = new Point(-16000, -16000);
        ClientSize = new Size(800, 450);
        Controls.Add(web);
        timer.Tick += Tick;
        Shown += Initialize;
        FormClosed += (sender, args) => languageTimer.Dispose();
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    [STAThread]
    static void Main(string[] args)
    {
        Uri url;
        int pid;
        bool publicTv = args.Length == 4 && args[3] == "public-tv";
        bool webBrowser = args.Length == 4 && (args[3] == "browser" || publicTv);
        bool console = args.Length == 4 && args[3] == "browser";
        if (!(webBrowser || publicTv) || !Uri.TryCreate(args[0], UriKind.Absolute, out url) ||
            !Allowed(url, url, console, webBrowser, publicTv) || !Directory.Exists(args[1]) || !int.TryParse(args[2], out pid)) return;
        try
        {
            Application.EnableVisualStyles();
            Application.Run(new TvBrowser(url, args[1], pid, console, webBrowser, publicTv));
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(args[1], "error.txt"), ex.GetBaseException().Message); }
    }

    static bool Allowed(Uri uri, Uri start, bool console, bool webBrowser, bool publicTv)
    {
        if (publicTv) return WebPageAddress.CanShare(uri);
        if (webBrowser)
            return IsBrowserStartUri(uri.AbsoluteUri) || WebPageAddress.IsWeb(uri) && uri.Host != "accounts.google.com";
        return false;
    }

    static bool IsWatch(Uri uri) { return uri.Host == "w2g.tv" || uri.Host == "www.w2g.tv"; }
    static bool IsYouTube(Uri uri)
    {
        return uri.Host == "youtube.com" || uri.Host == "www.youtube.com" || uri.Host == "m.youtube.com";
    }

    void ReadInput()
    {
        try
        {
            string line;
            while ((line = Console.ReadLine()) != null)
            {
                if (line == "quit")
                {
                    if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(Close));
                    return;
                }
                if ((console || publicTv && line.StartsWith("sync-web ", StringComparison.Ordinal) ||
                    IsWatch(start) && line.StartsWith("transport ", StringComparison.Ordinal)) &&
                    line.Length <= 22000 && input.Count < 256) input.Enqueue(line);
            }
        }
        catch (IOException) { }
        catch (InvalidOperationException) { }
    }

    void ReportGoogleSignIn(Uri uri)
    {
        if (console && uri.Scheme == "https" && uri.IsDefaultPort && uri.Host == "accounts.google.com" &&
            uri.UserInfo.Length == 0)
        {
            Console.WriteLine("notice " + Convert.ToBase64String(Encoding.UTF8.GetBytes(
                german ? "Google-Konten lassen sich in diesem Spielbrowser nicht anmelden." : "Google sign-in is unavailable in this in-game browser.")));
        }
    }

    async void Initialize(object sender, EventArgs e)
    {
        try
        {
            bool privateBrowser = webBrowser && !publicTv;
            string name = privateBrowser ? "DjWeb" : IsWatch(start) || publicTv ? "DjWatch" : console ? "DjYouTube" : "TvWebView";
            var profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClubDJ", name);
            var options = new CoreWebView2EnvironmentOptions { AreBrowserExtensionsEnabled = privateBrowser };
            environment = await CoreWebView2Environment.CreateAsync(null, profile, options);
            await web.EnsureCoreWebView2Async(environment);
            if (console && IsWatch(start)) web.ZoomFactor = 0.8;
            var browser = web.CoreWebView2;
            browser.Settings.AreDevToolsEnabled = false;
            browser.Settings.AreDefaultContextMenusEnabled = false;
            browser.Settings.IsStatusBarEnabled = false;
            if (console) browser.IsMuted = true;
            await browser.AddScriptToExecuteOnDocumentCreatedAsync(VolumeBridge);
            await browser.AddScriptToExecuteOnDocumentCreatedAsync(ScrollBridge);
            if (webBrowser && !publicTv)
                browser.WebMessageReceived += (s, args) =>
                {
                    if (!IsBrowserStartUri(args.Source) || !IsBrowserStartUri(browser.Source)) return;
                    Uri destination;
                    if (WebPageAddress.TrySearchOrBrowse(args.TryGetWebMessageAsString(), out destination) &&
                        Allowed(destination, start, console, webBrowser, publicTv))
                        browser.Navigate(destination.AbsoluteUri);
                };
            browser.NewWindowRequested += (s, args) =>
            {
                args.Handled = true;
                Uri target;
                if (!console || !args.IsUserInitiated || !Uri.TryCreate(args.Uri, UriKind.Absolute, out target)) return;
                if (Allowed(target, start, console, webBrowser, publicTv)) browser.Navigate(target.AbsoluteUri);
                else ReportGoogleSignIn(target);
            };
            browser.DownloadStarting += (s, args) => args.Cancel = true;
            browser.PermissionRequested += (s, args) => args.State = CoreWebView2PermissionState.Deny;
            browser.NavigationStarting += (s, args) =>
            {
                Uri target;
                if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out target) || !Allowed(target, start, console, webBrowser, publicTv))
                {
                    args.Cancel = true;
                    if (target != null) ReportGoogleSignIn(target);
                }
            };
            browser.NavigationCompleted += async (s, args) =>
            {
                if (args.IsSuccess)
                {
                    loaded = true;
                    File.Delete(Path.Combine(folder, "error.txt"));
                    if (webBrowser && !publicTv) await ApplyBrowserLanguage(browser);
                }
                else if (!loaded && args.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                    File.WriteAllText(Path.Combine(folder, "error.txt"), "Navigation: " + args.WebErrorStatus);
                if (loaded && !screencastStarted)
                {
                    screencastStarted = true;
                    try
                    {
                        browser.GetDevToolsProtocolEventReceiver("Page.screencastFrame")
                            .DevToolsProtocolEventReceived += OnFrame;
                        await browser.CallDevToolsProtocolMethodAsync("Page.startScreencast",
                            "{\"format\":\"jpeg\",\"quality\":66,\"maxWidth\":800,\"maxHeight\":450,\"everyNthFrame\":1}");
                    }
                    catch (Exception) { }
                }
            };
            browser.ContentLoading += (s, args) => { if (!args.IsErrorPage) loaded = true; };
            browser.SourceChanged += (s, args) =>
            {
                lastMedia = lastTimeline = "";
                Console.WriteLine("url " + (IsBrowserStartUri(browser.Source) ? "about:blank" : browser.Source));
                Console.WriteLine("media ");
                Console.WriteLine("timeline ");
            };
            browser.DocumentTitleChanged += (s, args) => Console.WriteLine("title " +
                Convert.ToBase64String(Encoding.UTF8.GetBytes(browser.DocumentTitle ?? "")));
            browser.IsDocumentPlayingAudioChanged += (s, args) =>
                Console.WriteLine(browser.IsDocumentPlayingAudio ? "audio 1" : "audio 0");
            var reader = new System.Threading.Thread(ReadInput) { IsBackground = true, Name = "Club DJ input" };
            reader.Start();
            if (webBrowser && !publicTv && IsBrowserStartUri(start.AbsoluteUri)) browser.Navigate(BrowserStartUri);
            else browser.Navigate(start.AbsoluteUri);
            timer.Start();
            if (console || publicTv)
            {
                languageTimer.Tick += async (timerSender, args) =>
                {
                    await ReadLanguage(browser);
                };
                languageTimer.Start();
            }
            if (privateBrowser) await LoadAdBlock(browser);
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(folder, "error.txt"), ex.GetBaseException().Message);
            Close();
        }
    }

    async void OnFrame(object sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs args)
    {
        try
        {
            var frame = jsonReader.DeserializeObject(args.ParameterObjectAsJson) as System.Collections.Generic.Dictionary<string, object>;
            if (frame == null) return;
            await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Page.screencastFrameAck",
                "{\"sessionId\":" + Convert.ToInt32(frame["sessionId"]).ToString(CultureInfo.InvariantCulture) + "}");
            lastFrame = DateTime.UtcNow;
            if ((lastFrame - lastSentFrame).TotalMilliseconds < 30) return;
            lastSentFrame = lastFrame;
            Console.WriteLine("frame " + frame["data"]);
        }
        catch (Exception) { }
    }

    async void Tick(object sender, EventArgs e)
    {
        timer.Stop();
        try
        {
            try { using (var owner = Process.GetProcessById(parent)) { if (owner.HasExited) { Close(); return; } } }
            catch (ArgumentException) { Close(); return; }
            if (!loaded) return;
            var browser = web.CoreWebView2;
            var now = DateTime.UtcNow;
            if (console && now >= nextEditor)
            {
                nextEditor = now.AddMilliseconds(120);
                string result = await browser.ExecuteScriptAsync(@"(() => {
                    let active = document.activeElement;
                    while (active?.shadowRoot?.activeElement) active = active.shadowRoot.activeElement;
                    return !!active && (active.isContentEditable || active.tagName === 'TEXTAREA' ||
                        (active.tagName === 'INPUT' && /^(text|search|email|password|url|tel|number)$/i.test(active.type)));
                })()");
                bool focused = result == "true";
                if (editorFocused != focused)
                {
                    editorFocused = focused;
                    Console.WriteLine(focused ? "editing 1" : "editing 0");
                }
            }
            if (now >= nextMedia)
            {
                nextMedia = now.AddMilliseconds(180);
                await ReportVideo(browser);
            }
            if (now >= nextAudio)
            {
                nextAudio = now.AddMilliseconds(220);
                var volumePath = Path.Combine(folder, "volume.txt");
                float volume;
                if (File.Exists(volumePath) && float.TryParse(File.ReadAllText(volumePath), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out volume))
                {
                    volume = Math.Max(0, Math.Min(1, volume));
                    browser.IsMuted = volume == 0;
                    if (volume > 0)
                        await browser.ExecuteScriptAsync("window.__clubDjTvVolume && window.__clubDjTvVolume(" +
                            volume.ToString(CultureInfo.InvariantCulture) + ")");
                }
            }
            string key;
            for (int i = 0; i < 32 && input.TryDequeue(out key); i++)
            {
                if (webBrowser && !publicTv && key == "adblock" && adBlock != null)
                {
                    await adBlock.EnableAsync(!adBlock.IsEnabled);
                    ReportAdBlock();
                    if (!IsBrowserStartUri(browser.Source)) browser.Reload();
                    continue;
                }
                if (publicTv && key.StartsWith("sync-web ", StringComparison.Ordinal))
                {
                    var fields = key.Split(' ');
                    double time;
                    if (fields.Length == 3 && double.TryParse(fields[1], NumberStyles.Float, CultureInfo.InvariantCulture, out time) &&
                        time >= 0 && time <= 10000000 && (fields[2] == "1" || fields[2] == "0"))
                        await ControlWebMedia(browser, fields[2] == "1" ? "play" : "pause", time);
                    continue;
                }
                if (console && key.StartsWith("zoom ", StringComparison.Ordinal))
                {
                    if (key == "zoom out") web.ZoomFactor = Math.Max(0.55, web.ZoomFactor - 0.1);
                    else if (key == "zoom in") web.ZoomFactor = Math.Min(1.25, web.ZoomFactor + 0.1);
                    continue;
                }
                if (webBrowser && key == "back")
                {
                    if (browser.CanGoBack) browser.GoBack();
                    continue;
                }
                if (webBrowser && !publicTv && key == "forward")
                {
                    if (browser.CanGoForward) browser.GoForward();
                    continue;
                }
                if (webBrowser && key == "reload")
                {
                    browser.Reload();
                    continue;
                }
                if ((console || IsWatch(start)) && key.StartsWith("transport ", StringComparison.Ordinal))
                {
                    await RouteTransport(browser, key.Substring(10));
                    continue;
                }
                if (key == "blur")
                {
                    await browser.ExecuteScriptAsync("document.activeElement?.blur()");
                    continue;
                }
                if (key.StartsWith("navigate ", StringComparison.Ordinal))
                {
                    Uri url;
                    if (Uri.TryCreate(key.Substring(9), UriKind.Absolute, out url) && Allowed(url, start, console, webBrowser, publicTv))
                        browser.Navigate(url.AbsoluteUri);
                    continue;
                }
                    if (key.StartsWith("text ", StringComparison.Ordinal))
                    {
                        string value = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(key.Substring(5)));
                        await browser.CallDevToolsProtocolMethodAsync("Input.insertText",
                            "{\"text\":" + jsonReader.Serialize(value) + "}");
                    }
                    else
                    {
                        int code;
                        switch (key)
                        {
                            case "Enter": code = 13; break;
                            case "Tab": code = 9; break;
                            case "Backspace": code = 8; break;
                            case "Delete": code = 46; break;
                            case "ArrowLeft": code = 37; break;
                            case "ArrowUp": code = 38; break;
                            case "ArrowRight": code = 39; break;
                            case "ArrowDown": code = 40; break;
                            default: continue;
                        }
                        string data = ",\"key\":\"" + key + "\",\"code\":\"" + key +
                            "\",\"windowsVirtualKeyCode\":" + code + "}";
                        await browser.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", "{\"type\":\"rawKeyDown\"" + data);
                        await browser.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", "{\"type\":\"keyUp\"" + data);
                    }
            }
            string command = Path.Combine(folder, "click.txt");
            if (File.Exists(command))
            {
                var commands = File.ReadAllLines(command);
                File.Delete(command);
                foreach (string input in commands)
                {
                    string[] parts = input.Split(' ');
                    int x, y, wheel;
                    if (parts.Length != 4 || !int.TryParse(parts[1], out x) || !int.TryParse(parts[2], out y) ||
                        !int.TryParse(parts[3], out wheel) || Math.Abs((long)wheel) > 350 ||
                        x < 0 || x >= 800 || y < 0 || y >= 450) continue;
                    string cssX = (x / web.ZoomFactor).ToString("F2", CultureInfo.InvariantCulture);
                    string cssY = (y / web.ZoomFactor).ToString("F2", CultureInfo.InvariantCulture);
                    string json = ",\"x\":" + cssX + ",\"y\":" + cssY;
                    if (wheel != 0)
                    {
                        string moved = await browser.ExecuteScriptAsync("window.__clubDjScrollAt?.(" +
                            cssX + "," + cssY +
                            "," + wheel.ToString(CultureInfo.InvariantCulture) + ")");
                        if (moved == "true") continue;
                        json += ",\"deltaX\":0,\"deltaY\":" + wheel.ToString(CultureInfo.InvariantCulture) + "}";
                        await browser.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", "{\"type\":\"mouseWheel\"" + json);
                    }
                    else if (parts[0] == "move" || parts[0] == "hover")
                    {
                        string buttons = parts[0] == "move" ? "1" : "0";
                        await browser.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                            "{\"type\":\"mouseMoved\",\"buttons\":" + buttons + json + "}");
                    }
                    else
                    {
                        json += ",\"button\":\"left\",\"clickCount\":1}";
                        if (parts[0] == "click" || parts[0] == "down")
                            await browser.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", "{\"type\":\"mousePressed\"" + json);
                        if (parts[0] == "click" || parts[0] == "up")
                            await browser.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", "{\"type\":\"mouseReleased\"" + json);
                    }
                }
            }

            if ((DateTime.UtcNow - lastFrame).TotalMilliseconds > 750)
            {
                using (var output = new MemoryStream())
                {
                    await browser.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Jpeg, output);
                    Console.WriteLine("frame " + Convert.ToBase64String(output.ToArray()));
                }
            }
        }
        catch (IOException) { }
        catch (Exception ex) { if (!IsDisposed) File.WriteAllText(Path.Combine(folder, "error.txt"), ex.GetBaseException().Message); }
        finally { if (!IsDisposed && !Disposing) timer.Start(); }
    }

    async System.Threading.Tasks.Task LoadAdBlock(CoreWebView2 browser)
    {
        try
        {
            foreach (var installed in await browser.Profile.GetBrowserExtensionsAsync())
                if (installed.Name == "uBlock Origin Lite") { adBlock = installed; break; }
            if (adBlock == null)
            {
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Extensions", "uBlockOriginLite");
                if (File.Exists(Path.Combine(path, "manifest.json")))
                    adBlock = await browser.Profile.AddBrowserExtensionAsync(path);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("notice " + Convert.ToBase64String(Encoding.UTF8.GetBytes(
                (german ? "uBlock Origin Lite konnte nicht geladen werden: " : "Could not load uBlock Origin Lite: ") + ex.GetBaseException().Message)));
        }
        ReportAdBlock();
    }

    void ReportAdBlock()
    {
        Console.WriteLine(adBlock == null ? "adblock missing" : adBlock.IsEnabled ? "adblock on" : "adblock off");
    }

    async System.Threading.Tasks.Task RouteTransport(CoreWebView2 browser, string action)
    {
        if (action != "toggle" && action != "previous" && action != "next" && action != "play" && action != "pause") return;
        Uri current;
        bool youtube = Uri.TryCreate(browser.Source, UriKind.Absolute, out current) && IsYouTube(current);
        if (!youtube || action != "next" && action != "previous")
        {
            if (action == "next" || action == "previous") { ReportTransport(false, action); return; }
            await ControlWebMedia(browser, action, null);
            return;
        }
        string result = await browser.ExecuteScriptAsync("(() => { const action = " + jsonReader.Serialize(action) + @";
            const player = document.querySelector('#movie_player');
            if (!player) return false;
            if (action === 'play' || action === 'pause') {
                const media = player.querySelector('video');
                if (media && media.paused === (action === 'pause')) return true;
            }
            const selector = action === 'previous' ? '.ytp-prev-button' :
                action === 'next' ? '.ytp-next-button' : '.ytp-play-button';
            const button = player.querySelector(selector);
            if (!button || button.disabled || button.getAttribute('aria-disabled') === 'true' ||
                !button.getClientRects().length) return false;
            button.click();
            return true;
        })()");
        ReportTransport(result == "true", action);
    }

    void ReportTransport(bool available, string action)
    {
        string message = available ? "" : action == "previous" ? (german ? "Kein vorheriger Titel in dieser Wiedergabeliste." : "No previous track in this playlist.") :
            action == "next" ? (german ? "Kein nächster Titel in dieser Wiedergabeliste." : "No next track in this playlist.") : (german ? "Der Webplayer ist noch nicht bereit." : "The web player is not ready yet.");
        Console.WriteLine("notice " + Convert.ToBase64String(Encoding.UTF8.GetBytes(message)));
    }

    async System.Threading.Tasks.Task ControlWebMedia(CoreWebView2 browser, string action, double? seconds)
    {
        string position = seconds.HasValue ? seconds.Value.ToString("F3", CultureInfo.InvariantCulture) : "null";
        await browser.ExecuteScriptAsync("window.__clubDjControlMedia?.(" + jsonReader.Serialize(action) + "," + position + ")");
    }

    async System.Threading.Tasks.Task ReportVideo(CoreWebView2 browser)
    {
        string allowOtherMedia = webBrowser ? "true" : "false";
        string result = await browser.ExecuteScriptAsync("(() => { const general = " + allowOtherMedia + @";
            const allowed = /(?:[./])(?:youtube(?:-nocookie)?\.com|player\.vimeo\.com|dailymotion\.com)(?:[/:]|$)/i;
            const youtube = /(^|\.)youtube\.com$/i.test(location.hostname);
            const visible = [];
            for (const media of document.querySelectorAll('video, iframe')) {
                let info = window.__clubDjMediaRead?.(media);
                if (media.tagName === 'IFRAME' && !allowed.test(media.src || '') && !(general && info)) continue;
                let r = media.getBoundingClientRect();
                let x = Math.max(0, r.left), y = Math.max(0, r.top);
                let w = Math.min(innerWidth, r.right)-x, h = Math.min(innerHeight,r.bottom)-y;
                if (w < 100 || h < 65) continue;
                const front = document.elementFromPoint(x+w/2,y+h/2);
                const player = media.closest('#movie_player');
                if (front !== media && !media.contains(front) && !(youtube && player?.contains(front))) continue;
                const name = info?.[3] || media.title || media.getAttribute('aria-label') || '';
                const id = youtube ? player?.getVideoData?.()?.video_id ||
                    new URL(location.href).searchParams.get('v') || location.pathname.split('/')[2] || '' : '';
                visible.push([x,y,w,h,name,info?.[0] || 0,info?.[1] || 0,!!info?.[2],id]);
            }
            visible.sort((a,b)=>b[2]*b[3]-a[2]*a[3]);
            if (!visible.length) {
                const audio = window.__clubDjMediaRead?.(document.querySelector('audio'));
                return audio ? [0,0,0,0,audio[3] || '',audio[0],audio[1],audio[2],''] : null;
            }
            const best=visible[0], mediaName=navigator.mediaSession?.metadata?.title;
            if (mediaName) best[4]=mediaName;
            else if (/^(YouTube video player|YouTube|Embedded video)$/i.test(best[4])) best[4]='';
            return best;
        })()");
        var values = jsonReader.DeserializeObject(result) as object[];
        string region = "", timeline = "";
        if (values != null && values.Length == 9)
        {
            var fields = new string[5];
            for (int i = 0; i < 4; i++) fields[i] = (Convert.ToDouble(values[i]) * web.ZoomFactor).ToString("F2", CultureInfo.InvariantCulture);
            fields[4] = Convert.ToBase64String(Encoding.UTF8.GetBytes(Convert.ToString(values[4]) ?? ""));
            region = string.Join(" ", fields);
            timeline = Convert.ToDouble(values[5]).ToString("F3", CultureInfo.InvariantCulture) + " " +
                Convert.ToDouble(values[6]).ToString("F3", CultureInfo.InvariantCulture) + " " +
                (Convert.ToBoolean(values[7]) ? "1" : "0") + " " + (Convert.ToString(values[8]) ?? "");
        }
        if (region != lastMedia) { lastMedia = region; Console.WriteLine("media " + region); }
        if (timeline != lastTimeline) { lastTimeline = timeline; Console.WriteLine("timeline " + timeline); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { timer.Dispose(); web.Dispose(); }
        base.Dispose(disposing);
    }
}

