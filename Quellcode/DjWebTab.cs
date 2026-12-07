using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

internal sealed class DjWebTab
{
    readonly RectTransform viewport;
    readonly RectTransform surface;
    readonly RectTransform categoryRoot;
    readonly Component selected;
    readonly Type categoryType;
    readonly MethodInfo setSelected;
    readonly FieldInfo button;
    readonly FieldInfo selectedFlag;
    readonly Dictionary<Component, bool> selection = new Dictionary<Component, bool>();
    readonly List<StockGroup> groups = new List<StockGroup>();
    readonly ScrollRect musicScroll, localScroll, categoryScroll;
    readonly Func<float> bottomInset;
    float nextSelectionCheck;

    sealed class StockGroup
    {
        public CanvasGroup group;
        public float alpha;
        public bool interactable, raycasts;
    }

    public RawImage Image { get; private set; }

    public DjWebTab(RectTransform viewport, ScrollRect musicScroll, RectTransform rows,
        Component localRows, RectTransform categoryRoot, Component selected, Type categoryType, Texture texture,
        Func<float> bottomInset)
    {
        this.viewport = viewport;
        this.categoryRoot = categoryRoot;
        this.selected = selected;
        this.categoryType = categoryType;
        this.musicScroll = musicScroll;
        this.bottomInset = bottomInset;
        localScroll = localRows == null ? null : localRows.GetComponentInChildren<ScrollRect>(true);
        categoryScroll = categoryRoot == null ? null : categoryRoot.GetComponentInParent<ScrollRect>();
        setSelected = AccessTools.Method(categoryType, "SetSelected");
        button = AccessTools.Field(categoryType, "_panelButton");
        selectedFlag = button == null ? null : AccessTools.Field(button.FieldType, "isSelected");

        // A sibling of the ScrollRect keeps the browser outside the native list's event chain.
        var parent = musicScroll == null ? viewport.parent : musicScroll.transform.parent;
        if (parent == null) parent = viewport.parent;
        var pane = new GameObject("Club DJ Web Category", typeof(RectTransform), typeof(CanvasRenderer),
            typeof(RawImage), typeof(LayoutElement), typeof(DjWebWheelSink));
        pane.transform.SetParent(parent, false);
        pane.GetComponent<LayoutElement>().ignoreLayout = true;
        Image = pane.GetComponent<RawImage>();
        Image.texture = texture;
        Image.raycastTarget = true;
        surface = Image.rectTransform;
        surface.anchorMin = surface.anchorMax = new Vector2(0.5f, 0.5f);
        surface.SetAsLastSibling();
        if (rows != viewport) HideRows(rows);
        if (localRows != null && !surface.IsChildOf(localRows.transform) && !rows.IsChildOf(localRows.transform))
            HideRows(localRows.transform);
        Update();
    }

    public bool CoversScroll(ScrollRect scroll, bool overBrowser)
    {
        if (scroll == null) return false;
        if (scroll == categoryScroll) return overBrowser;
        return scroll == musicScroll || scroll == localScroll;
    }

    public void Update()
    {
        if (surface == null || viewport == null) return;
        surface.pivot = viewport.pivot;
        float inset = bottomInset == null ? 0 : Mathf.Clamp(bottomInset(), 0, viewport.rect.height * 0.42f);
        surface.sizeDelta = new Vector2(viewport.rect.width, viewport.rect.height - inset);
        surface.SetPositionAndRotation(viewport.TransformPoint(new Vector3(0, inset * (1 - viewport.pivot.y), 0)),
            viewport.rotation);
        var parentScale = surface.parent.lossyScale;
        var scale = viewport.lossyScale;
        if (Mathf.Abs(parentScale.x) > 0.001f && Mathf.Abs(parentScale.y) > 0.001f && Mathf.Abs(parentScale.z) > 0.001f)
            surface.localScale = new Vector3(scale.x / parentScale.x, scale.y / parentScale.y, scale.z / parentScale.z);
        if (Time.unscaledTime < nextSelectionCheck || categoryRoot == null || selectedFlag == null || setSelected == null) return;
        nextSelectionCheck = Time.unscaledTime + 0.18f;
        foreach (Component item in categoryRoot.GetComponentsInChildren(categoryType, true))
        {
            if (item == null || !item.gameObject.activeSelf) continue;
            var panel = button.GetValue(item);
            if (panel == null) continue;
            bool current = (bool)selectedFlag.GetValue(panel);
            if (!selection.ContainsKey(item)) selection.Add(item, current);
            bool active = item == selected;
            if (current != active) setSelected.Invoke(item, new object[] { active });
        }
    }

    void HideRows(Transform rows)
    {
        if (rows == null || surface.IsChildOf(rows)) return;
        var group = rows.GetComponent<CanvasGroup>() ?? rows.gameObject.AddComponent<CanvasGroup>();
        groups.Add(new StockGroup { group = group, alpha = group.alpha, interactable = group.interactable, raycasts = group.blocksRaycasts });
        group.alpha = 0;
        group.interactable = false;
        group.blocksRaycasts = false;
    }

    public void Close()
    {
        foreach (var item in selection)
            if (item.Key != null) setSelected.Invoke(item.Key, new object[] { item.Value });
        foreach (var hidden in groups)
        {
            if (hidden.group == null) continue;
            hidden.group.alpha = hidden.alpha;
            hidden.group.interactable = hidden.interactable;
            hidden.group.blocksRaycasts = hidden.raycasts;
        }
        if (Image != null)
        {
            Image.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(Image.gameObject);
        }
    }
}

internal sealed class DjWebWheelSink : MonoBehaviour, IScrollHandler
{
    public void OnScroll(PointerEventData eventData) { eventData.Use(); }
}

