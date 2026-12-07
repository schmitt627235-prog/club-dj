using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx;
using _Game.SaveSystem;
using HarmonyLib;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.EventSystems;

[BepInPlugin("clubdj.shared", "Club DJ Shared Playback", "0.2.18")]
[DefaultExecutionOrder(32000)]
public sealed class ClubDj : BaseUnityPlugin
{
    const string StateMessage = "clubdj.shared.state.1";
    const string HelloMessage = "clubdj.shared.hello.1";
    static readonly Regex RoomPath = new Regex(@"\A/(?:[A-Za-z-]+/)?rooms/[A-Za-z0-9_-]+/?\z");

    [Serializable]
    sealed class Playback
    {
        public string kind = "";
        public string track = "";
        public string title = "";
        public double position;
        public double anchor;
        public bool playing;
        public bool seekable;
        public ClubTelevisions.Placement[] televisions;
    }

    Playback playback = new Playback();
    ClubTelevisions.Placement[] hostLayout;
    bool layoutPending;
    NetworkManager network;
    CustomMessagingManager messages;
    float nextHello;
    bool received;
    bool panel;
    CursorLockMode oldLock;
    bool oldCursor;
    static bool ownsCursor;
    Harmony harmony;
    Type viewerType;
    Type categoryType;
    FieldInfo categoryRoot;
    FieldInfo categoryTemplate;
    FieldInfo musicRoot;
    MethodInfo bindCategory;
    readonly Dictionary<Component, Component> webCategories = new Dictionary<Component, Component>();
    readonly List<string> browserKeys = new List<string>();
    RawImage djBrowserSurface;
    RectTransform djViewport;
    Keyboard djKeyboard;
    string djBrowserMode = "";
    string djNotice = "";
    bool djFocused;
    bool djRoomFieldFocused;
    bool aimingAtDjBrowser;
    static ClubDj djInputOwner;
    Component browserViewer;
    Component programmeViewer;
    DjWebTab webTab;
    bool webExpanded;
    bool standaloneBrowser;
    Transform browserMusicRows;
    Transform browserLocalRows;
    DjTransport transport;
    bool browserTvEnabled;
    float nextBrowserSync;
    float nextMonitorVolume;
    float monitorVolume;
    bool pultPlayingForClub;
    bool mouseCaptured;
    float acceptEditorUntil;
    ClubTelevisions djBrowser;
    ClubTelevisions generalPult;
    const string BrowserHome = "about:blank";
    string browserAddress = "";
    string browserVisited = "";
    bool followHostBrowser;
    bool privateSound = true;
    float nextWebSync;
    Vector3? djAnchor;
    bool djDragging;
    Vector2 lastDjPointer;
    float nextCategoryCheck;
    readonly List<InputAction> activeActions = new List<InputAction>();
    readonly HashSet<InputAction> suspendedActions = new HashSet<InputAction>();
    string status = "";
    Type djType;
    bool oldRunInBackground;
    ClubTelevisions televisions;
    AudienceMusic audience;
    int aimedTv = -1;
    bool Host { get { return network == null || network.IsHost; } }
    double Now { get { return network == null ? Time.realtimeSinceStartupAsDouble : network.ServerTime.Time; } }
    double Position { get { return Math.Max(0, playback.position + (playback.playing ? Now - playback.anchor : 0)); } }

    BepInEx.Configuration.ConfigEntry<bool> german;
    internal string L(string english, string deutsch) { return german != null && german.Value ? deutsch : english; }

    void DrawLanguageButton()
    {
        if (GUILayout.Button(L("Deutsch", "English"))) german.Value = !german.Value;
    }

    void Awake()
    {
        german = Config.Bind("Interface", "German", false, "Use German for the Club DJ interface.");
        djInputOwner = this;
        oldRunInBackground = Application.runInBackground;
        Application.runInBackground = true;
        djType = Type.GetType("_Game.DJ.View.DJMainCanvas, _Game.DJ.View");
        try { televisions = new ClubTelevisions(Path.GetDirectoryName(Info.Location)); }
        catch (Exception ex) { Logger.LogWarning("Club-TV: " + ex.Message); }
        var manager = AccessTools.TypeByName("_Game.Input.InputActionManager");
        var applyCursor = manager == null ? null : AccessTools.Method(manager, "ApplyCursorState");
        harmony = new Harmony("clubdj.shared.cursor");
        PatchLayoutSaving();
        try { audience = new AudienceMusic(harmony); }
        catch (Exception ex) { Logger.LogWarning(L("Could not hook the NPC music signal. ", "NPC-Musiksignal konnte nicht eingebunden werden. ") + ex.Message); }
        if (applyCursor != null)
            harmony.Patch(applyCursor, prefix: new HarmonyMethod(typeof(ClubDj), "AllowGameCursor"));
        viewerType = AccessTools.TypeByName("_Game.DJ.View.MusicViewer");
        categoryType = AccessTools.TypeByName("_Game.DJ.View.MusicCategoryItem");
        if (viewerType != null && categoryType != null)
        {
            categoryRoot = AccessTools.Field(viewerType, "_categoryRoot");
            categoryTemplate = AccessTools.Field(viewerType, "_localCategoryItemTemplate");
            musicRoot = AccessTools.Field(viewerType, "_musicItemRoot");
            bindCategory = AccessTools.Method(categoryType, "BindVirtual");
            foreach (string method in new[] { "HandleLocalMusicSelected", "HandleCategorySelected", "HandleFavoritesSelected" })
                harmony.Patch(AccessTools.Method(viewerType, method),
                    prefix: new HarmonyMethod(typeof(ClubDj), "BeforeMusicCategory"));
            foreach (string method in new[] { "HandleTrackClicked", "HandleTrackDeckClicked" })
            {
                var selection = AccessTools.Method(viewerType, method);
                if (selection != null)
                    harmony.Patch(selection, prefix: new HarmonyMethod(typeof(ClubDj), "BeforeStockTrack"));
            }
            harmony.Patch(AccessTools.Method(typeof(ScrollRect), "OnScroll"),
                prefix: new HarmonyMethod(typeof(ClubDj), "AllowNativeScroll"));
            var scrollDrag = AccessTools.TypeByName("_Game.DJ.View.CrosshairScrollDrag");
            if (scrollDrag != null)
            {
                foreach (string method in new[] { "BeginDrag", "UpdateDrag" })
                    harmony.Patch(AccessTools.Method(scrollDrag, method),
                        prefix: new HarmonyMethod(typeof(ClubDj), "AllowNativeCrosshairScroll"));
            }
            var itemType = AccessTools.TypeByName("_Game.DJ.View.MusicItem");
            if (itemType != null)
                foreach (string method in new[] { "CanInteract", "Trigger", "HandleClicked", "HandleDeckAClicked", "HandleDeckBClicked" })
                    harmony.Patch(AccessTools.Method(itemType, method),
                        prefix: new HarmonyMethod(typeof(ClubDj), "AllowMusicRow"));
            try { transport = new DjTransport(harmony, viewerType, OnNativeTransport, NativeTransportApplies); }
            catch (Exception ex) { Logger.LogWarning("DJ-Transport: " + ex.Message); }
        }
        Logger.LogInfo(L("Club DJ Shared Playback loaded. Press F8 for the mod menu.", "Club DJ Shared Playback geladen. F8 öffnet das Mod-Menü."));
    }

    void Update()
    {
        var current = NetworkManager.Singleton;
        if (current != null && (!current.IsListening || current.CustomMessagingManager == null))
            current = null;
        if (!ReferenceEquals(current, network))
        {
            Unregister();

            ShutdownDjBrowsers();
            if (televisions != null) televisions.CancelPlacement();
            received = false;
            nextHello = 0;
            network = current;
            Apply(new Playback { televisions = Host ? hostLayout : null });
            if (network != null)
            {
                messages = network.CustomMessagingManager;
                if (network.IsServer)
                    messages.RegisterNamedMessageHandler(HelloMessage, OnHello);
                else
                    messages.RegisterNamedMessageHandler(StateMessage, OnState);
            }
        }

        if (layoutPending && Host)
        {
            layoutPending = false;
            UpdateTelevisionPositions(hostLayout);
        }

        if (network != null && !Host && !received && network.IsConnectedClient && Time.unscaledTime >= nextHello)
        {
            nextHello = Time.unscaledTime + 3;
            using (var buffer = new FastBufferWriter(8, Allocator.Temp))
            {
                buffer.WriteValueSafe("1", true);
                messages.SendNamedMessage(HelloMessage, NetworkManager.ServerClientId, buffer, NetworkDelivery.ReliableSequenced);
            }
        }
        if (Keyboard.current != null && Keyboard.current.f8Key.wasPressedThisFrame)
        {
            if (standaloneBrowser) ReturnToDjMenu();
            else if (djFocused) ReleaseDjFocus();
            else if (televisions == null || !televisions.Editing) TogglePanel();
        }

        UpdateTelevisions();
        if (audience != null)
            audience.Update(Host && (pultPlayingForClub ||
                playback.kind == "web" && televisions != null && televisions.AudioPlaying));
    }

    void PatchLayoutSaving()
    {
        try
        {
            var coordinator = AccessTools.TypeByName("_Game.Persistence.SaveCoordinator");
            var load = coordinator == null ? null : AccessTools.Method(coordinator, "LoadFromManifestAsync", new[] { typeof(string) });
            if (load == null) throw new MissingMethodException("SaveCoordinator.LoadFromManifestAsync");
            var prepare = AccessTools.Method(typeof(SaveLoadBridge), "PrepareSession");
            var publish = AccessTools.Method(typeof(SaveFileHelper), "DeletePreviousNightFileSets");
            var delete = AccessTools.Method(typeof(SaveFileHelper), "DeleteSaveFileSet");
            harmony.Patch(prepare, postfix: new HarmonyMethod(typeof(ClubDj), "PrepareTvLayout"));
            harmony.Patch(load, prefix: new HarmonyMethod(typeof(ClubDj), "LoadTvLayout"));
            harmony.Patch(publish, prefix: new HarmonyMethod(typeof(ClubDj), "SaveTvLayout"));
            harmony.Patch(delete, postfix: new HarmonyMethod(typeof(ClubDj), "DeleteTvLayout"));
        }
        catch (Exception ex) { Logger.LogWarning("TV layout save integration: " + ex.Message); }
    }

    static void PrepareTvLayout()
    {
        var owner = djInputOwner;
        if (owner == null) return;
        owner.hostLayout = new ClubTelevisions.Placement[0];
        owner.layoutPending = true;
        if (owner.televisions != null) owner.televisions.CancelPlacement();
    }

    static void LoadTvLayout(string __0)
    {
        var owner = djInputOwner;
        if (owner == null) return;
        PrepareTvLayout();
        try { owner.hostLayout = TelevisionLayoutSave.Read(__0) ?? owner.hostLayout; }
        catch (Exception ex) { owner.Logger.LogWarning("Could not load TV layout: " + ex.Message); }
    }

    static void SaveTvLayout(string __0)
    {
        var owner = djInputOwner;
        if (owner == null || !owner.Host) return;
        try { TelevisionLayoutSave.Write(__0, owner.hostLayout); }
        catch (Exception ex) { owner.Logger.LogWarning("Could not save TV layout: " + ex.Message); }
    }

    static void DeleteTvLayout(string __0, bool __result)
    {
        var owner = djInputOwner;
        if (owner == null || !__result) return;
        try { TelevisionLayoutSave.Delete(__0); }
        catch (Exception ex) { owner.Logger.LogWarning("Could not delete TV layout: " + ex.Message); }
    }

    void Unregister()
    {
        if (messages != null)
        {
            messages.UnregisterNamedMessageHandler(HelloMessage);
            messages.UnregisterNamedMessageHandler(StateMessage);
            messages = null;
        }
    }

    void OnHello(ulong sender, FastBufferReader reader)
    {
        if (network != null && network.IsServer && network.ConnectedClients.ContainsKey(sender))
            Send(sender);
    }

    void OnState(ulong sender, FastBufferReader reader)
    {
        if (sender != NetworkManager.ServerClientId || reader.Length > 8192) return;
        try
        {
            string json;
            reader.ReadValueSafe(out json, false);
            var incoming = JsonUtility.FromJson<Playback>(json);
            if (incoming == null || incoming.kind == null || incoming.track == null ||
                incoming.title != null && incoming.title.Length > 120 ||
                double.IsNaN(incoming.anchor) || double.IsInfinity(incoming.anchor) ||
                double.IsNaN(incoming.position) || double.IsInfinity(incoming.position)) return;
            Uri ignored;
            if (incoming.televisions != null)
            {
                if (incoming.televisions.Length > ClubTelevisions.Limit) return;
                foreach (var tv in incoming.televisions)
                    if (tv == null || !tv.Valid()) return;
            }
            if (incoming.kind != "" &&
                !(incoming.kind == "web" && Uri.TryCreate(incoming.track, UriKind.Absolute, out ignored) &&
                    WebPageAddress.CanShare(ignored))) return;
            received = true;
            Apply(incoming);
        }
        catch (Exception ex) { Logger.LogWarning(L("Discarded a DJ message. ", "DJ-Nachricht verworfen. ") + ex.GetType().Name); }
    }

    void Send(ulong client)
    {
        using (var buffer = new FastBufferWriter(8192, Allocator.Temp))
        {
            buffer.WriteValueSafe(JsonUtility.ToJson(playback), false);
            messages.SendNamedMessage(StateMessage, client, buffer, NetworkDelivery.ReliableFragmentedSequenced);
        }
    }

    void Publish(string kind, string track, double position, bool playing, string title = null, bool? seekable = null)
    {
        if (!Host) return;
        if (kind != "web") browserTvEnabled = false;
        Publish(new Playback { seekable = seekable ?? (kind == playback.kind && track == playback.track && playback.seekable), kind = kind, track = track, anchor = Now, position = position, playing = playing,
            title = title ?? (track == playback.track ? playback.title : ""), televisions = playback.televisions });
    }

    void Publish(Playback updated)
    {
        if (!Host) return;
        Apply(updated);
        if (network == null) return;
        foreach (ulong client in network.ConnectedClientsIds)
            if (client != network.LocalClientId) Send(client);
    }

    void UpdateTelevisionPositions(ClubTelevisions.Placement[] positions)
    {
        if (!Host || positions == null) return;
        hostLayout = positions;
        Publish(new Playback { kind = playback.kind, track = playback.track, position = playback.position,
            anchor = playback.anchor, seekable = playback.seekable, playing = playback.playing, title = playback.title, televisions = positions });
    }

    void Apply(Playback next)
    {
        if (next.track != playback.track || next.kind != playback.kind)
        {
            nextWebSync = 0;
            status = "";
        }
        playback = next;
    }

    static bool TryRoom(string text, out Uri uri)
    {
        return Uri.TryCreate(text, UriKind.Absolute, out uri) && text.Length <= 512 &&
            uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
            (uri.Host == "w2g.tv" || uri.Host == "www.w2g.tv") && RoomPath.IsMatch(uri.AbsolutePath);
    }

    void UpdateTelevisions()
    {
        if (televisions == null) return;
        televisions.German = german.Value;
        televisions.Sync(playback.televisions);
        var camera = Camera.main;
        if (!panel && camera != null) aimedTv = televisions.AimedTv(camera);
        if (Host && televisions.Editing)
            UpdateTelevisionPositions(televisions.UpdatePlacement(camera));
        if (!panel && !djFocused && !aimingAtDjBrowser && !televisions.Editing && Keyboard.current != null)
        {
            if (Keyboard.current.f9Key.wasPressedThisFrame) televisions.Interact(camera, 0);
            if (Keyboard.current.f10Key.wasPressedThisFrame) televisions.Interact(camera, 350);
            if (Keyboard.current.f11Key.wasPressedThisFrame) televisions.Interact(camera, -350);
        }
        ClubTelevisions picture = Host && browserTvEnabled ? generalPult : null;
        if (Time.unscaledTime >= nextMonitorVolume)
        {
            nextMonitorVolume = Time.unscaledTime + 0.16f;
            monitorVolume = televisions.ClubVolume(camera, djAnchor);
        }
        if (generalPult != null)
            generalPult.Render(BrowserHome, camera, picture != null ? monitorVolume :
                (standaloneBrowser || generalPult == djBrowser) && privateSound ? 0.65f : 0f);

        if (generalPult != null) generalPult.SetBrowserLanguage(german.Value);
        pultPlayingForClub = picture != null && picture.AudioPlaying;
        if (picture != null) UpdateBrowserProgramme(picture);
        string tvUrl = "";
        if (televisions.HasScreensInScene && picture == null)
        {
            if (playback.kind == "web" && followHostBrowser) tvUrl = playback.track;
        }
        bool remoteWeb = playback.kind == "web" && tvUrl != "";
        televisions.Render(tvUrl, camera, 0, remoteWeb);
        televisions.SetBrowserLanguage(german.Value);
        Uri room;
        if (remoteWeb && playback.seekable && !TryRoom(tvUrl, out room) && Time.unscaledTime >= nextWebSync)
        {
            nextWebSync = Time.unscaledTime + 1;
            televisions.SendKeys(new List<string> { "sync-web " + Position.ToString("F3",
                System.Globalization.CultureInfo.InvariantCulture) + " " + (playback.playing ? "1" : "0") });
        }

        var measured = picture ?? (HasSharedWebProgramme ? televisions : djBrowser);
        float current = 0, duration = 0;
        bool playing = false;
        string mediaId;
        if (measured != null) measured.ReadTimeline(out current, out duration, out playing, out mediaId);
        string title = picture != null ? SafeWebTitle(picture) : SharedTrackTitle();
        televisions.ShowProgramme(picture != null ? "web" : playback.kind, title, picture);
        if (transport == null) return;
        if (HasSharedWebProgramme || HasBrowserTrack())
        {
            if (picture == null && remoteWeb && playback.seekable)
                current = (float)Position;
            if (!HasSharedWebProgramme && djBrowser != null) title = SafeWebTitle(djBrowser);
            transport.ShowTitle(HasSharedWebProgramme || picture != null ? programmeViewer : browserViewer,
                title, measured != null && (playing || measured.AudioPlaying), current, duration);
        }
        else transport.HideTitle();
    }

    void UpdateBrowserProgramme(ClubTelevisions pult)
    {
        if (Time.unscaledTime < nextBrowserSync) return;
        nextBrowserSync = Time.unscaledTime + 0.65f;
        Uri address;
        if (!Uri.TryCreate(pult.CurrentUrl, UriKind.Absolute, out address) ||
            !WebPageAddress.CanShareProgramme(address))
        {
            if (HasSharedWebProgramme)
                Publish(new Playback { anchor = Now, televisions = playback.televisions });
            return;
        }

        float current, duration;
        bool playing;
        string mediaId;
        bool seekable = pult.ReadTimeline(out current, out duration, out playing, out mediaId);
        string title = SafeWebTitle(pult);
        playing = seekable ? playing : playing || pult.AudioPlaying;
        if (playback.kind != "web" || playback.track != address.AbsoluteUri || playback.title != title ||
            playback.playing != playing || playback.seekable != seekable || seekable && Math.Abs(current - Position) > 2.2)
            Publish("web", address.AbsoluteUri, seekable ? current : 0, playing, title, seekable);
    }

    bool HasBrowserTrack()
    {
        var source = Host && browserTvEnabled ? generalPult : djBrowser;
        return source != null && (source.HasVideoPicture || source.AudioPlaying);
    }

    bool NativeTransportApplies(Component hud)
    {
        return transport != null && (HasSharedWebProgramme ? transport.BelongsTo(programmeViewer, hud) :
            HasBrowserTrack() && transport.BelongsTo(browserViewer, hud));
    }

    bool HasSharedWebProgramme { get { return playback.kind == "web"; } }

    string SharedTrackTitle()
    {
        return string.IsNullOrEmpty(playback.title) ? "Browser" : playback.title;
    }

    void OnNativeTransport(string command)
    {
        bool shared = HasSharedWebProgramme;
        if (shared && !Host || !shared && !HasBrowserTrack()) return;
        var target = Host && browserTvEnabled ? generalPult : shared ? televisions : djBrowser;
        if (target == null) return;
        if (!target.SendKeys(new List<string> { "transport " + command }))
            djNotice = L("The browser is not ready yet.", "Der Browser ist noch nicht bereit.");
    }

    void TogglePanel()
    {
        panel = !panel;
        if (panel)
        {
            oldLock = Cursor.lockState;
            oldCursor = Cursor.visible;
            ownsCursor = true;
            CaptureMenuInput();
        }
        else
        {
            ownsCursor = false;
            foreach (InputAction action in suspendedActions) action.Enable();
            suspendedActions.Clear();
            Cursor.lockState = oldLock;
            Cursor.visible = oldCursor;
        }
    }

    static bool AllowGameCursor() { return !ownsCursor; }

    static bool AllowMusicRow(Component __instance)
    {
        var owner = djInputOwner;
        if (owner == null || owner.djBrowserSurface == null || !owner.djBrowserSurface.isActiveAndEnabled) return true;
        var item = __instance.transform;
        return !(owner.browserMusicRows != null && item.IsChildOf(owner.browserMusicRows)) &&
            !(owner.browserLocalRows != null && item.IsChildOf(owner.browserLocalRows));
    }

    static void BeforeMusicCategory(Component __instance)
    {
        var owner = djInputOwner;
        if (owner != null && owner.browserViewer == __instance) owner.CloseDjBrowser();
    }

    static void BeforeStockTrack(Component __instance)
    {
        var owner = djInputOwner;
        if (owner == null || owner.webTab != null || !owner.Host || (!owner.HasSharedWebProgramme && !owner.browserTvEnabled) ||
            owner.programmeViewer != __instance) return;
        if (owner.browserTvEnabled && owner.generalPult != null)
            owner.generalPult.SendKeys(new List<string> { "transport pause" });
        owner.Publish("", "", 0, false);
    }

    static bool AllowNativeScroll(ScrollRect __instance, PointerEventData __0)
    {
        var owner = djInputOwner;
        if (owner == null || owner.webTab == null) return true;
        Vector2 cursor;
        bool over = (__0 != null && owner.TryDjCoordinates(__0.position, out cursor)) ||
            owner.TryAimedDjCoordinates(out cursor);
        return !owner.webTab.CoversScroll(__instance, over);
    }

    static bool AllowNativeCrosshairScroll(Component __instance)
    {
        var owner = djInputOwner;
        if (owner == null || owner.webTab == null) return true;
        var field = AccessTools.Field(__instance.GetType(), "_scrollRect");
        Vector2 cursor;
        return field == null || !owner.webTab.CoversScroll(field.GetValue(__instance) as ScrollRect,
            owner.TryAimedDjCoordinates(out cursor));
    }

    void LateUpdate()
    {
        if (webTab != null) webTab.Update();
        if (panel || djFocused) CaptureMenuInput();
        if (djFocused) UpdateDjBrowserInput();
        else if (!panel && (televisions == null || !televisions.Editing)) UpdateDjPointer();
        else aimingAtDjBrowser = false;
        if (Time.unscaledTime >= nextCategoryCheck)
        {
            nextCategoryCheck = Time.unscaledTime + 1f;
            InstallBrowserCategory();
        }
    }

    void InstallBrowserCategory()
    {
        if (categoryRoot == null || categoryTemplate == null || bindCategory == null) return;
        var destroyedViewers = new List<Component>();
        foreach (var existing in webCategories)
            if (existing.Key == null) destroyedViewers.Add(existing.Key);
        foreach (var viewer in destroyedViewers)
        {
            webCategories.Remove(viewer);
        }

        foreach (Component viewer in UnityEngine.Object.FindObjectsByType(viewerType, FindObjectsSortMode.None))
        {
            if (programmeViewer == null) programmeViewer = viewer;
            var root = categoryRoot.GetValue(viewer) as Transform;
            var template = categoryTemplate.GetValue(viewer) as Component;
            if (root == null || template == null || root.childCount < 2) continue;
            AddDjCategory(webCategories, viewer, root, template, "Browser", "OpenDjWeb", 2);
        }
    }

    void AddDjCategory(Dictionary<Component, Component> entries, Component viewer, Transform root, Component template,
        string title, string handler, int index)
    {
        Component existing;
        if (entries.TryGetValue(viewer, out existing) && existing != null) return;
        var category = Instantiate(template, root, false);
        entries[viewer] = category;
        category.name = "ClubDJ_" + title;
        var parameters = bindCategory.GetParameters();
        var callback = Delegate.CreateDelegate(parameters[2].ParameterType, this, AccessTools.Method(typeof(ClubDj), handler));
        object source = AccessTools.Field(categoryType, "_source").GetValue(template);
        bindCategory.Invoke(category, new object[] { source, title, callback });
        category.transform.SetSiblingIndex(index);
        category.gameObject.SetActive(true);
        AccessTools.Method(categoryType, "SetInteractable").Invoke(category, new object[] { true });
        Logger.LogInfo(L("Added this DJ booth tab: ", "Reiter am DJ-Pult hinzugefügt: ") + title);
    }

    void OpenDjWeb(Component category)
    {
        if (televisions == null) { if (!panel) TogglePanel(); return; }
        Component viewer = null;
        foreach (var entry in webCategories) if (entry.Value == category) { viewer = entry.Key; break; }
        var content = viewer == null || musicRoot == null ? null : musicRoot.GetValue(viewer) as RectTransform;
        var scroll = content == null ? null : content.GetComponentInParent<ScrollRect>();
        var viewport = scroll != null && scroll.viewport != null ? scroll.viewport :
            content == null ? null : content.parent as RectTransform;
        if (viewport == null) { if (!panel) TogglePanel(); return; }
        if (djBrowserSurface != null && viewport == djViewport)
        {
            if (Host) browserTvEnabled = true;
            if (panel) TogglePanel();
            return;
        }
        CloseDjBrowser();
        if (panel) TogglePanel();
        if (!StartBrowser())
        {
            TogglePanel();
            return;
        }
        djBrowser = generalPult;
        djViewport = viewport;
        browserViewer = viewer;
        programmeViewer = viewer;
        browserMusicRows = content;
        var localField = AccessTools.Field(viewerType, "_localMusicPanel");
        var localRows = localField == null ? null : localField.GetValue(viewer) as Component;
        browserLocalRows = localRows == null ? null : localRows.transform;
        djBrowserMode = "web";
        djAnchor = viewport.position;
        webTab = new DjWebTab(viewport, scroll, content, localRows, categoryRoot.GetValue(viewer) as RectTransform,
            category, categoryType, djBrowser.Texture, transport == null ? null : transport.ViewportBottomInset(viewer, viewport));
        djBrowserSurface = webTab.Image;
    }

    bool StartBrowser()
    {
        try
        {
            if (generalPult == null)
                generalPult = new ClubTelevisions(Path.GetDirectoryName(Info.Location), true, true);
            if (Host) browserTvEnabled = true;
            return true;
        }
        catch (Exception ex)
        {
            status = ex.Message;
            return false;
        }
    }

    void OpenStandaloneBrowser()
    {
        if (!StartBrowser()) return;
        TogglePanel();
        FocusDj();
        standaloneBrowser = true;
        webExpanded = true;
    }

    void ReturnToDjMenu()
    {
        ReleaseDjFocus();
        TogglePanel();
    }

    void UpdateDjPointer()
    {
        Vector2 cursor;
        aimingAtDjBrowser = TryAimedDjCoordinates(out cursor);
        var keyboard = Keyboard.current;
        var mouse = Mouse.current;
        if (mouseCaptured && mouse != null && mouse.leftButton.wasReleasedThisFrame)
        {
            if (djBrowser != null) djBrowser.Interact(aimingAtDjBrowser ? cursor : lastDjPointer, 0, "up");
            mouseCaptured = false;
        }
        if (keyboard == null) return;
        if (TryPultKeyboardScroll(keyboard, aimingAtDjBrowser, cursor)) return;
        if (keyboard.f3Key.wasPressedThisFrame && djBrowserSurface != null && djBrowserSurface.isActiveAndEnabled)
        {
            var camera = Camera.main;
            if (camera != null && Vector3.SqrMagnitude(camera.transform.position - djBrowserSurface.transform.position) <= 25)
            {
                FocusDj();
                webExpanded = true;
                return;
            }
        }
        if (!aimingAtDjBrowser) return;
        if (keyboard.f4Key.wasPressedThisFrame && (televisions == null || !televisions.Editing)) FocusDj();
        else if (keyboard.f9Key.wasPressedThisFrame) djBrowser.Interact(cursor, 0);

        if (mouse == null || djFocused) return;
        lastDjPointer = cursor;
        if (mouse.leftButton.wasPressedThisFrame)
        {
            mouseCaptured = true;
            acceptEditorUntil = djBrowser.EditingText ? 0 : Time.unscaledTime + 0.65f;
            djBrowser.Interact(cursor, 0, "down");
        }
        else if (mouse.delta.ReadValue().sqrMagnitude > 0)
            djBrowser.Interact(cursor, 0, mouseCaptured ? "move" : "hover");
        float delta = mouse.scroll.ReadValue().y;
        if (Mathf.Abs(delta) > 0) djBrowser.Interact(cursor, delta > 0 ? -240 : 240);
        if (!mouseCaptured && Time.unscaledTime < acceptEditorUntil && djBrowser.EditingText)
        {
            acceptEditorUntil = 0;
            FocusDj();
        }
    }

    bool TryPultKeyboardScroll(Keyboard keyboard, bool haveCursor, Vector2 cursor)
    {
        int delta = keyboard.f10Key.wasPressedThisFrame ? 320 : keyboard.f11Key.wasPressedThisFrame ? -320 : 0;
        if (delta == 0 || generalPult == null) return false;
        if (standaloneBrowser)
        {
            generalPult.Interact(haveCursor ? cursor : new Vector2(0.5f, 0.5f), delta);
            return true;
        }
        if (djBrowser == null || djBrowserSurface == null || !djBrowserSurface.isActiveAndEnabled) return false;
        if (!haveCursor)
        {
            var camera = Camera.main;
            if (camera == null || Vector3.SqrMagnitude(camera.transform.position - djBrowserSurface.transform.position) > 25) return false;
            cursor = new Vector2(0.5f, 0.5f);
        }
        djBrowser.Interact(cursor, delta);
        return true;
    }

    bool TryAimedDjCoordinates(out Vector2 cursor)
    {
        cursor = Vector2.zero;
        if (standaloneBrowser || djBrowserSurface == null || !djBrowserSurface.isActiveAndEnabled || djBrowser == null) return false;
        var camera = Camera.main;
        if (camera == null || Vector3.SqrMagnitude(camera.transform.position - djBrowserSurface.transform.position) > 25 ||
            camera.WorldToScreenPoint(djBrowserSurface.transform.position).z <= 0) return false;
        return TryDjCoordinates(camera.ViewportToScreenPoint(new Vector3(0.5f, 0.5f, 0)), out cursor);
    }

    bool TryDjCoordinates(Vector2 position, out Vector2 uv)
    {
        uv = Vector2.zero;
        if (webExpanded)
        {
            var frame = ExpandedBrowserRect();
            var uiPoint = new Vector2(position.x, Screen.height - position.y);
            if (!frame.Contains(uiPoint)) return false;
            Vector2 normalized = Rect.PointToNormalized(frame, uiPoint);
            uv = new Vector2(normalized.x, 1 - normalized.y);
            return true;
        }
        var surface = djBrowserSurface.rectTransform;
        var canvas = djBrowserSurface.canvas;
        var eventCamera = canvas != null && canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null :
            canvas != null && canvas.worldCamera != null ? canvas.worldCamera : Camera.main;
        if (transport != null && transport.StockControlUnderPointer(browserViewer, position, eventCamera))
            return false;
        Vector2 local;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(surface, position, eventCamera, out local) ||
            !surface.rect.Contains(local)) return false;
        uv = Rect.PointToNormalized(surface.rect, local);
        return true;
    }

    void FocusDj()
    {
        if (djFocused) return;
        djFocused = true;
        oldLock = Cursor.lockState;
        oldCursor = Cursor.visible;
        ownsCursor = true;
        djKeyboard = Keyboard.current;
        if (djKeyboard != null) djKeyboard.onTextInput += QueueBrowserText;
        CaptureMenuInput();
    }

    void QueueBrowserText(char character)
    {
        if (djRoomFieldFocused || char.IsControl(character) || browserKeys.Count >= 128) return;
        QueueBrowserText(character.ToString());
    }

    void QueueBrowserText(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 4096) return;
        browserKeys.Add("text " + Convert.ToBase64String(Encoding.UTF8.GetBytes(value)));
    }

    void UpdateDjBrowserInput()
    {
        if (generalPult == null || !standaloneBrowser &&
            (djBrowserSurface == null || djViewport == null || !djViewport.gameObject.activeInHierarchy) ||
            djKeyboard != null && (djKeyboard.escapeKey.wasPressedThisFrame || djKeyboard.f4Key.wasPressedThisFrame))
        {
            ReleaseDjFocus();
            return;
        }
        if (!standaloneBrowser && djKeyboard != null && djKeyboard.f3Key.wasPressedThisFrame) webExpanded = !webExpanded;
        if (djKeyboard != null && !djRoomFieldFocused)
        {
            if (djKeyboard.enterKey.wasPressedThisFrame) browserKeys.Add("Enter");
            if (djKeyboard.backspaceKey.wasPressedThisFrame) browserKeys.Add("Backspace");
            if (djKeyboard.tabKey.wasPressedThisFrame) browserKeys.Add("Tab");
            if (djKeyboard.deleteKey.wasPressedThisFrame) browserKeys.Add("Delete");
            if (djKeyboard.leftArrowKey.wasPressedThisFrame) browserKeys.Add("ArrowLeft");
            if (djKeyboard.rightArrowKey.wasPressedThisFrame) browserKeys.Add("ArrowRight");
            if (djKeyboard.upArrowKey.wasPressedThisFrame) browserKeys.Add("ArrowUp");
            if (djKeyboard.downArrowKey.wasPressedThisFrame) browserKeys.Add("ArrowDown");
            if ((djKeyboard.leftCtrlKey.isPressed || djKeyboard.rightCtrlKey.isPressed) && djKeyboard.vKey.wasPressedThisFrame)
                QueueBrowserText(GUIUtility.systemCopyBuffer);
            if (browserKeys.Count >= 128 || generalPult.SendKeys(browserKeys)) browserKeys.Clear();
        }
        var mouse = Mouse.current;
        if (mouse == null) return;
        Vector2 uv;
        bool inside = TryDjCoordinates(mouse.position.ReadValue(), out uv);
        if (inside) lastDjPointer = uv;
        if (djKeyboard != null) TryPultKeyboardScroll(djKeyboard, inside, uv);
        if (djDragging && mouse.leftButton.wasReleasedThisFrame)
        {
            generalPult.Interact(lastDjPointer, 0, "up");
            djDragging = false;
        }
        if (!inside) return;
        if (mouse.leftButton.wasPressedThisFrame)
        {
            generalPult.Interact(lastDjPointer, 0, "down");
            djDragging = true;
        }
        else if (mouse.delta.ReadValue().sqrMagnitude > 0)
            generalPult.Interact(lastDjPointer, 0, djDragging ? "move" : "hover");
        float delta = mouse.scroll.ReadValue().y;
        if (Mathf.Abs(delta) > 0) generalPult.Interact(lastDjPointer, delta > 0 ? -240 : 240);
    }

    void CloseDjBrowser()
    {
        if (djBrowserMode == "") return;
        if (!standaloneBrowser) ReleaseDjFocus();
        if (mouseCaptured && djBrowser != null) djBrowser.Interact(lastDjPointer, 0, "up");
        mouseCaptured = false;
        acceptEditorUntil = 0;
        browserMusicRows = null;
        browserLocalRows = null;
        if (transport != null && !HasSharedWebProgramme) transport.HideTitle();
        djBrowserMode = "";
        djNotice = "";
        if (webTab != null) webTab.Close();
        webTab = null;
        djBrowser = null;
        djBrowserSurface = null;
        djViewport = null;
        browserViewer = null;
    }

    void ShutdownDjBrowsers()
    {
        ReleaseDjFocus();
        CloseDjBrowser();
        if (generalPult != null) generalPult.Dispose();
        generalPult = null;
        browserTvEnabled = followHostBrowser = false;
        browserAddress = "";
        browserVisited = "";
        programmeViewer = null;
        djAnchor = null;
    }

    void ReleaseDjFocus()
    {
        if (!djFocused) return;
        djFocused = false;
        webExpanded = false;
        standaloneBrowser = false;
        djRoomFieldFocused = false;
        if (djKeyboard != null) djKeyboard.onTextInput -= QueueBrowserText;
        if (djDragging && generalPult != null) generalPult.Interact(lastDjPointer, 0, "up");
        if (generalPult != null) generalPult.SendKeys(new List<string> { "blur" });
        djDragging = false;
        djKeyboard = null;
        browserKeys.Clear();
        ownsCursor = false;
        foreach (InputAction action in suspendedActions) action.Enable();
        suspendedActions.Clear();
        Cursor.lockState = oldLock;
        Cursor.visible = oldCursor;
    }

    void DrawDjBrowserControls()
    {
        if (webExpanded)
        {
            var frame = ExpandedBrowserRect();
            var previous = GUI.color;
            GUI.color = new Color(0.06f, 0.06f, 0.09f, 1);
            GUI.DrawTexture(new Rect(frame.x - 6, frame.y - 6, frame.width + 12, frame.height + 12),
                Texture2D.whiteTexture);
            GUI.color = previous;
            GUI.DrawTexture(frame, generalPult.Texture, ScaleMode.StretchToFill);
        }
        float width = Mathf.Min(Screen.width - 30, 690);
        GUILayout.BeginArea(new Rect((Screen.width - width) / 2, Screen.height - 135, width, 130), GUI.skin.box);
        GUILayout.BeginHorizontal();
        if (!djRoomFieldFocused && !string.IsNullOrEmpty(generalPult.CurrentUrl) && browserVisited != generalPult.CurrentUrl)
        {
            browserVisited = generalPult.CurrentUrl;
            browserAddress = browserVisited == BrowserHome ? "" : browserVisited;
        }
        if (GUILayout.Button(L("Back", "Zurück"))) generalPult.SendKeys(new List<string> { "back" });
        if (GUILayout.Button(L("Forward", "Vor"))) generalPult.SendKeys(new List<string> { "forward" });
        GUI.SetNextControlName("ClubDjRoomLink");
        browserAddress = GUILayout.TextField(browserAddress, 1800, GUILayout.MinWidth(150));
        djRoomFieldFocused = GUI.GetNameOfFocusedControl() == "ClubDjRoomLink";
        bool enter = djRoomFieldFocused && Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Return;
        if (GUILayout.Button(L("Go", "Öffnen")) || enter)
        {
            OpenBrowserAddress();
            if (enter) Event.current.Use();
        }
        if (GUILayout.Button(L("Reload", "Neu laden"))) generalPult.SendKeys(new List<string> { "reload" });
        if (GUILayout.Button(L("Resume movement", "Zurück zur Spielfigur"))) ReleaseDjFocus();
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        if (standaloneBrowser && GUILayout.Button(L("Menu · F8", "Menü · F8"))) ReturnToDjMenu();
        if (!standaloneBrowser && djFocused && GUILayout.Button(webExpanded ? L("Back to DJ booth · F3", "Zurück ans Pult · F3") : L("Expand · F3", "Großansicht · F3"))) webExpanded = !webExpanded;
        if (GUILayout.Button(L("Zoom out", "Kleinere Webseite"))) generalPult.SendKeys(new List<string> { "zoom out" });
        if (GUILayout.Button(L("Zoom in", "Größere Webseite"))) generalPult.SendKeys(new List<string> { "zoom in" });
        privateSound = GUILayout.Toggle(privateSound, L("Listen privately", "Privat hören"));
        string adBlock = generalPult.AdBlock;
        if ((adBlock == "on" || adBlock == "off") &&
            GUILayout.Button(adBlock == "on" ? L("Ad blocker on", "Werbeblocker an") : L("Ad blocker off", "Werbeblocker aus")))
            generalPult.SendKeys(new List<string> { "adblock" });
        DrawLanguageButton();
        GUILayout.EndHorizontal();
        GUILayout.Label(standaloneBrowser ? L("F8 menu · F4 or Esc resume movement", "F8 Menü · F4 oder Esc zurück zur Spielfigur") :
            L("F10/F11 scroll. F4, F8 or Esc releases browser input.", "F10/F11 scrollt. F4, F8 oder Esc beendet die Texteingabe."));
        if (!string.IsNullOrEmpty(djNotice)) GUILayout.Label(djNotice);
        if (generalPult != null && !string.IsNullOrEmpty(generalPult.Notice)) GUILayout.Label(generalPult.Notice);
        if (generalPult != null && !string.IsNullOrEmpty(generalPult.Error)) GUILayout.Label(generalPult.Error);
        GUILayout.EndArea();
    }

    void OpenBrowserAddress()
    {
        Uri address;
        if (!WebPageAddress.TrySearchOrBrowse(browserAddress, out address)) { djNotice = L("Enter a web address or search term.", "Eine Webadresse oder einen Suchbegriff eingeben."); return; }
        if (!generalPult.SendKeys(new List<string> { "navigate " + address.AbsoluteUri }))
            djNotice = L("The browser is still loading. Try again shortly.", "Der Browser lädt noch. Versuch es gleich erneut.");
        else
        {
            browserAddress = address.AbsoluteUri;
            djNotice = "";
            GUI.FocusControl(null);
            djRoomFieldFocused = false;
        }
    }

    static string SafeWebTitle(ClubTelevisions pult)
    {
        string title = pult.RoomVideoTitle;
        if (string.IsNullOrEmpty(title)) title = pult.PageTitle;
        if (string.IsNullOrWhiteSpace(title)) return "Browser";
        return title.Length > 120 ? title.Substring(0, 120) : title;
    }

    static Rect ExpandedBrowserRect()
    {
        float width = Mathf.Min(Screen.width - 36, Mathf.Max(40, Screen.height - 156) * 16f / 9f);
        float height = width * 9f / 16f;
        return new Rect((Screen.width - width) / 2, (Screen.height - 140 - height) / 2, width, height);
    }

    void CaptureMenuInput()
    {
        activeActions.Clear();
        InputSystem.ListEnabledActions(activeActions);
        foreach (InputAction action in activeActions)
        {
            // These are the game's action maps. IMGUI uses the window's own input events.
            if (action.actionMap == null) continue;
            switch (action.actionMap.name)
            {
                case "Player":
                case "UI":
                case "Bouncer":
                case "PointerWorld":
                case "DJ":
                case "PhotoMode":
                    suspendedActions.Add(action);
                    action.Disable();
                    break;
            }
        }
        if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
        if (!Cursor.visible) Cursor.visible = true;
    }

    float nextDjCheck;
    CanvasGroup djCanvas;
    bool DjVisible()
    {
        if (djType == null) return false;
        if (Time.unscaledTime >= nextDjCheck)
        {
            nextDjCheck = Time.unscaledTime + 0.75f;
            var dj = UnityEngine.Object.FindFirstObjectByType(djType) as Component;
            djCanvas = dj == null ? null : dj.GetComponent<CanvasGroup>();
            if (dj != null && djCanvas == null)
            {
                var field = djType.GetField("_canvasGroup", BindingFlags.Instance | BindingFlags.NonPublic);
                djCanvas = field == null ? null : field.GetValue(dj) as CanvasGroup;
            }
        }
        return djCanvas != null && djCanvas.isActiveAndEnabled && djCanvas.alpha > 0.9f && djCanvas.interactable;
    }

    void OnGUI()
    {
        if (!panel)
        {
            if (djFocused)
            {
                DrawDjBrowserControls();
                return;
            }
            if (aimingAtDjBrowser && (televisions == null || !televisions.Editing))
            {
                string controls = L("Left click · Scroll wheel / F10–F11 · F3 expand", "Linksklick · Mausrad / F10–F11 scrollen · F3 Großansicht");
                GUI.Box(new Rect(Screen.width / 2 - 245, Screen.height - 65, 490, 28), controls);
                string message = djBrowser != null && !string.IsNullOrEmpty(djBrowser.Notice) ? djBrowser.Notice : djNotice;
                if (!string.IsNullOrEmpty(message))
                    GUI.Box(new Rect(Screen.width / 2 - 305, Screen.height - 98, 610, 28), message);
                return;
            }
            if (televisions != null && televisions.Editing)
            {
                GUI.Box(new Rect(Screen.width / 2 - 200, Screen.height - 100, 400, 35),
                    L("Position TV · F7 confirm · F4 cancel", "TV ausrichten · F7 bestätigen · F4 abbrechen"));
                return;
            }
            if (aimedTv >= 0 && televisions != null)
                GUI.Box(new Rect(Screen.width / 2 - 130, Screen.height - 100, 260, 32),
                    L("F9 click · F10/F11 scroll · F8 menu", "F9 Klick · F10/F11 scrollen · F8 Menü"));
            if (DjVisible())
            {
                if (GUI.Button(new Rect(18, 18, 180, 32), L("Co-op DJ · F8", "Koop-DJ · F8"))) TogglePanel();
            }
            return;
        }

        float width = Mathf.Min(Screen.width - 30, 610);
        var bounds = new Rect((Screen.width - width) / 2, 55, width, Mathf.Min(Screen.height - 70, 445));
        var previousColor = GUI.color;
        GUI.color = new Color(0.10f, 0.11f, 0.15f);
        GUI.DrawTexture(bounds, Texture2D.whiteTexture);
        GUI.color = previousColor;
        GUILayout.BeginArea(new Rect(bounds.x + 12, bounds.y + 10, bounds.width - 24, bounds.height - 20));
        GUILayout.Label(L("Co-op DJ", "Koop-DJ"));
        DrawLanguageButton();
        if (GUILayout.Button(L("Open browser", "Browser öffnen"))) OpenStandaloneBrowser();
        if (televisions != null)
        {
            GUILayout.Label("Club-TVs: " + televisions.Count + " / " + ClubTelevisions.Limit);
            if (Host)
            {
                GUILayout.BeginHorizontal();
                if (televisions.Count < ClubTelevisions.Limit && GUILayout.Button(L("Place TV", "TV platzieren")))
                {
                    if (Camera.main != null) { televisions.BeginPlacement(-1); TogglePanel(); }
                    else status = L("Enter the club before placing a TV.", "Betritt zum Platzieren zuerst den Club.");
                }
                if (aimedTv >= 0)
                {
                    if (GUILayout.Button(L("Move targeted TV", "Anvisierten TV verschieben"))) { televisions.BeginPlacement(aimedTv); TogglePanel(); }
                    if (GUILayout.Button(L("Remove targeted TV", "Anvisierten TV entfernen"))) UpdateTelevisionPositions(televisions.Remove(aimedTv));
                }
                GUILayout.EndHorizontal();
            }
            if (!string.IsNullOrEmpty(televisions.Error))
                GUILayout.Label("TV-Browser: " + televisions.Error);
        }
        if (playback.kind != "")
        {
            if (playback.kind == "web")
            {
                Uri shared;
                string origin = Uri.TryCreate(playback.track, UriKind.Absolute, out shared) ? shared.IdnHost : "";
                GUILayout.Label(L("Shared website: ", "Geteilte Webseite: ") + origin);
                if (!Host && GUILayout.Button(followHostBrowser ? L("Stop following host browser", "Host-Browser nicht mehr folgen") :
                    L("Follow host browser for this session", "Host-Browser in dieser Sitzung folgen")))
                    followHostBrowser = !followHostBrowser;
            }
            if (Host)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(playback.playing ? "Pause" : L("Resume", "Weiter")))
                    OnNativeTransport("toggle");
                if (GUILayout.Button(L("Stop", "Stopp"))) Publish("", "", 0, false);
                GUILayout.EndHorizontal();
            }
        }
        if (Host && browserTvEnabled && playback.kind == "" && GUILayout.Button(L("Stop sharing browser", "Browserübertragung stoppen")))
            Publish("", "", 0, false);
        if (status.Length > 0) GUILayout.Label(status);
        if (GUILayout.Button(L("Close · F8", "Schließen · F8"))) TogglePanel();
        GUILayout.EndArea();
    }

    void OnDestroy()
    {
        Application.runInBackground = oldRunInBackground;
        Unregister();
        if (televisions != null) televisions.Dispose();
        if (audience != null) audience.Update(false);
        ShutdownDjBrowsers();
        if (panel) TogglePanel();
        if (harmony != null) harmony.UnpatchSelf();
        foreach (var category in webCategories.Values)
            if (category != null) Destroy(category.gameObject);
        if (djInputOwner == this) djInputOwner = null;
    }
}

