using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

internal sealed class DjTransport
{
    static DjTransport instance;
    readonly Action<string> command;
    readonly Func<Component, bool> enabledFor;
    readonly FieldInfo categories;
    readonly FieldInfo[] huds;
    readonly FieldInfo[] buttons;
    readonly FieldInfo title;
    readonly FieldInfo playing;
    readonly MethodInfo setPlaying;
    readonly MethodInfo setTime;
    readonly MethodInfo formatTime;
    readonly FieldInfo totalSeconds;
    readonly FieldInfo totalLabel;
    readonly FieldInfo progress;
    readonly FieldInfo cover;
    readonly FieldInfo hasTrack;
    readonly Dictionary<Component, Snapshot> labels = new Dictionary<Component, Snapshot>();
    float nextUpdate;
    bool applying;

    sealed class Snapshot
    {
        public Component label;
        public PropertyInfo text;
        public string originalTitle;
        public string appliedTitle;
        public bool originalPlaying;
        public bool appliedPlaying;
        public float originalDuration, appliedDuration, originalPosition, position;
        public bool originalCover, originalHasTrack;
    }

    public DjTransport(Harmony harmony, Type viewer, Action<string> command, Func<Component, bool> enabledFor)
    {
        this.command = command;
        this.enabledFor = enabledFor;
        categories = AccessTools.Field(viewer, "_categoryRoot");
        huds = FindFields(viewer, "_masterPlayingHudder", "_deckAPlayingHudder", "_deckBPlayingHudder");
        var type = AccessTools.TypeByName("_Game.DJ.View.PlayingHudder");
        if (type == null) throw new MissingMemberException("PlayingHudder");
        buttons = FindFields(type, "_playPauseButton", "_previousButton", "_nextButton", "_likeButton", "_autoPlayModeButton");
        title = AccessTools.Field(type, "_trackNameText");
        playing = AccessTools.Field(type, "_isPlayingVisual");
        setPlaying = AccessTools.Method(type, "SetPlaying");
        setTime = AccessTools.Method(type, "SetCurrentTime");
        formatTime = AccessTools.Method(type, "FormatTime");
        totalSeconds = AccessTools.Field(type, "_totalSeconds");
        totalLabel = AccessTools.Field(type, "_totalTimeText");
        progress = AccessTools.Field(type, "_progressImage");
        cover = AccessTools.Field(type, "_coverImage");
        hasTrack = AccessTools.Field(type, "_hasTrackVisual");
        if (title == null || playing == null || setPlaying == null || setTime == null || totalSeconds == null ||
            totalLabel == null || formatTime == null || progress == null || cover == null || hasTrack == null)
            throw new MissingMemberException("PlayingHudder title/state");
        instance = this;
        harmony.Patch(AccessTools.Method(type, "HandlePlayPauseClicked"), prefix: new HarmonyMethod(typeof(DjTransport), "PlayPause"));
        harmony.Patch(AccessTools.Method(type, "HandlePreviousClicked"), prefix: new HarmonyMethod(typeof(DjTransport), "Previous"));
        harmony.Patch(AccessTools.Method(type, "HandleNextClicked"), prefix: new HarmonyMethod(typeof(DjTransport), "Next"));
        harmony.Patch(setTime, prefix: new HarmonyMethod(typeof(DjTransport), "KeepWebTime"));
    }

    static FieldInfo[] FindFields(Type type, params string[] names)
    {
        var fields = new List<FieldInfo>();
        foreach (string name in names)
        {
            var field = AccessTools.Field(type, name);
            if (field != null) fields.Add(field);
        }
        return fields.ToArray();
    }

    static bool PlayPause(Component __instance) { return Route(__instance, "toggle"); }
    static bool Previous(Component __instance) { return Route(__instance, "previous"); }
    static bool Next(Component __instance) { return Route(__instance, "next"); }

    static void KeepWebTime(Component __instance, ref float __0)
    {
        Snapshot saved;
        if (instance == null || instance.applying || !instance.labels.TryGetValue(__instance, out saved) ||
            !instance.enabledFor(__instance)) return;
        saved.originalPosition = __0;
        __0 = saved.position;
    }

    static bool Route(Component hud, string action)
    {
        if (instance == null || !instance.enabledFor(hud)) return true;
        instance.command(action);
        return false;
    }

    public bool BelongsTo(Component viewer, Component hud)
    {
        if (viewer == null || hud == null) return false;
        foreach (var field in huds)
            if (ReferenceEquals(field.GetValue(viewer), hud)) return true;
        return false;
    }

    public bool StockControlUnderPointer(Component viewer, Vector2 position, Camera camera)
    {
        if (viewer == null) return false;
        var categoryBar = categories == null ? null : categories.GetValue(viewer) as RectTransform;
        if (categoryBar != null)
            for (int i = 0; i < categoryBar.childCount; i++)
                if (Contains(categoryBar.GetChild(i) as RectTransform, position, camera)) return true;
        foreach (var field in huds)
        {
            var hud = field.GetValue(viewer) as Component;
            if (hud == null || !hud.gameObject.activeInHierarchy) continue;
            foreach (var buttonField in buttons)
            {
                var button = buttonField.GetValue(hud) as Component;
                if (button != null && Contains(button.transform as RectTransform, position, camera)) return true;
            }
        }
        return false;
    }

    static bool Contains(RectTransform transform, Vector2 position, Camera camera)
    {
        return transform != null && transform.gameObject.activeInHierarchy &&
            RectTransformUtility.RectangleContainsScreenPoint(transform, position, camera);
    }

    public Func<float> ViewportBottomInset(Component viewer, RectTransform viewport)
    {
        var corners = new Vector3[4];
        var bar = viewport.rect;
        float next = 0, inset = 0;
        return () =>
        {
            if (viewer == null || viewport == null) return 0;
            if (Time.unscaledTime < next) return inset;
            next = Time.unscaledTime + 0.2f;
            bar = viewport.rect;
            inset = 0;
            foreach (var field in huds)
            {
                var hud = field.GetValue(viewer) as Component;
                if (hud == null || !hud.gameObject.activeInHierarchy) continue;
                var track = title.GetValue(hud) as Component;
                var meter = progress.GetValue(hud) as Component;
                if (track != null) AccumulateInset(viewport, bar, track.transform as RectTransform, corners, ref inset);
                if (meter != null) AccumulateInset(viewport, bar, meter.transform as RectTransform, corners, ref inset);
                foreach (var buttonField in buttons)
                {
                    var control = buttonField.GetValue(hud) as Component;
                    if (control != null) AccumulateInset(viewport, bar, control.transform as RectTransform, corners, ref inset);
                }
            }
            return inset;
        };
    }

    static void AccumulateInset(RectTransform browser, Rect view, RectTransform control, Vector3[] corners, ref float inset)
    {
        if (control == null || !control.gameObject.activeInHierarchy) return;
        control.GetWorldCorners(corners);
        float top = float.NegativeInfinity, bottom = float.PositiveInfinity;
        float left = float.PositiveInfinity, right = float.NegativeInfinity;
        foreach (var corner in corners)
        {
            var local = browser.InverseTransformPoint(corner);
            top = Mathf.Max(top, local.y); bottom = Mathf.Min(bottom, local.y);
            left = Mathf.Min(left, local.x); right = Mathf.Max(right, local.x);
        }
        if (view.xMin < right && view.xMax > left && bottom < view.yMin + view.height * 0.36f &&
            top > view.yMin && top < view.yMin + view.height * 0.40f)
            inset = Mathf.Max(inset, top - view.yMin + view.height * 0.022f);
    }

    public void ShowTitle(Component viewer, string name, bool isPlaying, float position, float duration)
    {
        if (viewer == null || name == "") { HideTitle(); return; }
        if (Time.unscaledTime < nextUpdate) return;
        nextUpdate = Time.unscaledTime + 0.18f;
        foreach (var field in huds)
        {
            var hud = field.GetValue(viewer) as Component;
            if (hud == null || !hud.gameObject.activeInHierarchy) continue;
            var label = title.GetValue(hud) as Component;
            if (label == null) continue;
            Snapshot saved;
            if (!labels.TryGetValue(hud, out saved))
            {
                var text = AccessTools.Property(label.GetType(), "text");
                if (text == null) continue;
                var art = cover.GetValue(hud) as Image;
                var bar = progress.GetValue(hud) as Image;
                float nativeDuration = (float)totalSeconds.GetValue(hud);
                saved = new Snapshot {
                    label = label, text = text, originalDuration = nativeDuration,
                    originalPosition = bar == null ? 0 : bar.rectTransform.localScale.x * nativeDuration,
                    originalCover = art != null && art.enabled, originalHasTrack = (bool)hasTrack.GetValue(hud)
                };
                labels[hud] = saved;
            }
            var current = saved.text.GetValue(label, null) as string;
            bool currentPlaying = (bool)playing.GetValue(hud);
            if (saved.appliedTitle == null || current != saved.appliedTitle) saved.originalTitle = current;
            if (saved.appliedTitle == null || currentPlaying != saved.appliedPlaying) saved.originalPlaying = currentPlaying;
            float native = (float)totalSeconds.GetValue(hud);
            if (saved.appliedTitle != null && Mathf.Abs(native - saved.appliedDuration) > 0.1f)
                saved.originalDuration = native;
            var coverImage = cover.GetValue(hud) as Image;
            if (coverImage != null && coverImage.enabled) { saved.originalCover = true; coverImage.enabled = false; }
            if (current != name) saved.text.SetValue(label, name, null);
            hasTrack.SetValue(hud, true);
            if (currentPlaying != isPlaying) setPlaying.Invoke(hud, new object[] { isPlaying });
            duration = Mathf.Max(0, duration);
            position = duration > 0 ? Mathf.Clamp(position, 0, duration) : 0;
            SetHudTime(hud, position, duration, duration <= 0);
            saved.appliedDuration = duration;
            saved.position = position;
            saved.appliedTitle = name;
            saved.appliedPlaying = isPlaying;
        }
    }

    public void HideTitle()
    {
        foreach (var entry in labels)
        {
            var hud = entry.Key;
            var saved = entry.Value;
            if (hud == null || saved.label == null) continue;
            if ((saved.text.GetValue(saved.label, null) as string) == saved.appliedTitle)
                saved.text.SetValue(saved.label, saved.originalTitle ?? "", null);
            if ((bool)playing.GetValue(hud) == saved.appliedPlaying)
            {
                hasTrack.SetValue(hud, saved.originalHasTrack);
                setPlaying.Invoke(hud, new object[] { saved.originalPlaying });
            }
            var art = cover.GetValue(hud) as Image;
            if (art != null) art.enabled = saved.originalCover && art.sprite != null;
            SetHudTime(hud, saved.originalPosition, saved.originalDuration, false);
        }
        labels.Clear();
        nextUpdate = 0;
    }

    void SetHudTime(Component hud, float position, float duration, bool pending)
    {
        totalSeconds.SetValue(hud, duration);
        var label = totalLabel.GetValue(hud) as Component;
        if (label != null)
        {
            var text = AccessTools.Property(label.GetType(), "text");
            if (text != null) text.SetValue(label, pending ? "–:––" : formatTime.Invoke(null, new object[] { duration }), null);
        }
        applying = true;
        try { setTime.Invoke(hud, new object[] { position }); }
        finally { applying = false; }
    }
}

