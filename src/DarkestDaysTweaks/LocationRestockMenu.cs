using Il2CppDRS.Presentation.UI.Screens.Map;
using UnityEngine;
using UnityEngine.InputSystem;
using ItemId = Il2CppDRS.SerializableGuid.SerializableGuid;

namespace DarkestDaysTweaks;

internal sealed class LocationRestockMenu
{
    private enum Page { Closed, Actions, Adjust, RespawnResult, Result }
    private readonly LocationRestock restock;
    private LocationRestock.Selection? selection;
    private LocationRestock.Category[] categories = Array.Empty<LocationRestock.Category>();
    private int[] targets = Array.Empty<int>();
    private Page page;
    private int focus, previousDirection;
    private bool previousOpen, previousConfirm, previousBack;
    private string result = "";
    private GUIStyle? buttonStyle, labelStyle, valueStyle, modalStyle;
    private Canvas? canvas;

    internal LocationRestockMenu(LocationRestock restock) => this.restock = restock;
    internal bool IsModal => page != Page.Closed;

    internal void Update(Gamepad? pad, bool settingsOpen)
    {
        if (restock.Current != selection || settingsOpen || (selection != null && !IsCardVisible(selection)))
            Close();
        if (!settingsOpen && selection == null && restock.Current is { } current && IsCardVisible(current))
        {
            selection = current;
            canvas = current.Panel.GetComponentInParent<Canvas>()?.rootCanvas;
        }

        bool open = pad != null && pad.rightStickButton.isPressed && !pad.leftStickButton.isPressed;
        bool confirm = pad?.buttonSouth.isPressed == true;
        bool back = pad?.buttonEast.isPressed == true;
        int direction = 0;
        if (pad != null)
        {
            Vector2 stick = pad.leftStick.ReadValue();
            if (pad.dpad.up.isPressed || stick.y > .6f) direction = 1;
            else if (pad.dpad.down.isPressed || stick.y < -.6f) direction = 2;
            else if (pad.dpad.left.isPressed || stick.x < -.6f) direction = 3;
            else if (pad.dpad.right.isPressed || stick.x > .6f) direction = 4;
        }

        if (selection != null && Application.isFocused)
        {
            if (!IsModal && open && !previousOpen) Show(Page.Actions);
            else if (IsModal)
            {
                if (back && !previousBack) page = Page.Closed;
                else if (confirm && !previousConfirm) Activate();
                else if (direction != 0 && direction != previousDirection)
                {
                    if ((direction == 3 || direction == 4) && page == Page.Adjust && focus < targets.Length)
                        Change(focus, direction == 3 ? -1 : 1);
                    else
                        focus = (focus + (direction is 1 or 3 ? -1 : 1) + Controls) % Controls;
                }
            }
        }
        previousOpen = open;
        previousConfirm = confirm;
        previousBack = back;
        previousDirection = direction;
    }

    private int Controls => page switch
    {
        Page.Actions => 2,
        Page.Adjust => targets.Length + 2,
        _ => 1
    };

    private void Show(Page target)
    {
        if (selection == null) return;
        try
        {
            if (target == Page.Adjust)
            {
                categories = restock.Categories(selection);
                targets = categories.Select(row => row.Pips).ToArray();
            }
            page = target;
        }
        catch (Exception ex)
        {
            restock.ReportReadFailure(ex);
            result = "Could not read this location's supplies.";
            page = Page.Result;
        }
        focus = 0;
    }

    private void Change(int index, int delta)
    {
        targets[index] = Math.Clamp(targets[index] + delta, 0, 3);
    }

    private void Activate()
    {
        switch (page)
        {
            case Page.Actions:
                if (focus == 0) Show(Page.Adjust);
                else Respawn();
                break;
            case Page.Adjust:
                if (focus < targets.Length) Change(focus, 1);
                else if (focus == targets.Length) page = Page.Closed;
                else
                {
                    var chosen = categories.Select((category, index) => (category, index))
                        .Where(row => targets[row.index] != row.category.Pips)
                        .ToDictionary(row => row.category.Id, row => targets[row.index]);
                    if (chosen.Count > 0) Apply(chosen);
                }
                break;
            case Page.Result:
            case Page.RespawnResult:
                page = Page.Closed;
                break;
        }
    }

    private void Respawn()
    {
        if (selection == null || restock.Current != selection) return;
        try
        {
            result = LocationZombieRespawn.Apply(selection);
        }
        catch (Exception ex)
        {
            restock.ReportReadFailure(ex);
            result = "Could not finish restoring zombies.";
        }
        Show(Page.RespawnResult);
    }

    private void Apply(Dictionary<ItemId, int> targets)
    {
        if (selection == null) return;
        result = restock.Apply(selection, targets);
        Show(Page.Result);
    }

    internal void Close()
    {
        selection = null;
        canvas = null;
        page = Page.Closed;
    }

    private static bool IsCardVisible(LocationRestock.Selection selected) =>
        selected.Panel.isActiveAndEnabled && selected.Panel.m_lootCategoryParent?.isActiveAndEnabled == true;

    private static Rect ScreenRect(RectTransform rect, Camera? camera)
    {
        Rect local = rect.rect;
        Vector2 a = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(new Vector3(local.xMin, local.yMin)));
        Vector2 b = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(new Vector3(local.xMax, local.yMax)));
        return Rect.MinMaxRect(a.x, Screen.height - b.y, b.x, Screen.height - a.y);
    }

    internal void Draw()
    {
        if (selection == null || restock.Current != selection || !IsCardVisible(selection)) return;
        var panel = selection.Panel;
        var supplies = panel.m_lootCategoryParent.transform.TryCast<RectTransform>();
        if (supplies == null || canvas == null) return;
        var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        Rect anchor = ScreenRect(supplies, camera);
        if (anchor.width < 50 || anchor.yMax <= 0 || anchor.yMax >= Screen.height) return;
        float scale = Mathf.Clamp(anchor.width / 420f, .5f, 1.5f);
        float buttonHeight = 32 * scale, hintHeight = Gamepad.current == null ? 0 : 19 * scale, gap = 5 * scale;
        float top = anchor.yMax + gap;
        var action = (panel.m_prepareScavengeButton?.isActiveAndEnabled == true ? panel.m_prepareScavengeButton :
            panel.m_editScavengeButton?.isActiveAndEnabled == true ? panel.m_editScavengeButton : null)
            ?.transform.TryCast<RectTransform>();
        if (action != null)
        {
            Rect actionRect = ScreenRect(action, camera);
            if (actionRect.y < top + buttonHeight + hintHeight + gap)
                top = Mathf.Max(top, actionRect.yMax + 2 * gap);
        }

        Rect strip = new(anchor.x, top, anchor.width, buttonHeight + hintHeight + gap);
        if (strip.yMax >= Screen.height)
        {
            // A tall game card can use the whole right edge at small resolutions.
            strip.x = anchor.x - strip.width - 2 * gap;
            strip.y = Mathf.Clamp(anchor.yMax - strip.height, gap, Screen.height - strip.height - gap);
        }
        buttonStyle ??= Mod.CopyStyle(GUI.skin.button);
        labelStyle ??= Mod.CopyStyle(GUI.skin.label);
        if (valueStyle == null)
        {
            valueStyle = Mod.CopyStyle(GUI.skin.label);
            valueStyle.alignment = TextAnchor.MiddleCenter;
        }
        buttonStyle.fontSize = Mathf.Clamp(Mathf.RoundToInt(15 * scale), 10, 23);
        labelStyle.fontSize = Mathf.Clamp(Mathf.RoundToInt(13 * scale), 10, 20);
        valueStyle.fontSize = labelStyle.fontSize;

        GUI.Box(strip, "");
        bool enabled = GUI.enabled;
        GUI.enabled = enabled && !IsModal;
        float width = strip.width - 2 * gap;
        float halfWidth = (width - gap) / 2;
        if (GUI.Button(new Rect(strip.x + gap, strip.y + gap / 2, halfWidth, buttonHeight), "Adjust supplies", buttonStyle))
            Show(Page.Adjust);
        if (GUI.Button(new Rect(strip.x + 2 * gap + halfWidth, strip.y + gap / 2, halfWidth, buttonHeight), "Respawn zombies", buttonStyle))
            Respawn();
        GUI.enabled = enabled;
        if (hintHeight > 0)
            GUI.Label(new Rect(strip.x + gap, strip.y + buttonHeight + gap / 2, strip.width - 2 * gap, hintHeight),
                "R3: location actions", labelStyle);

        if (IsModal && Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape)
        {
            Event.current.Use();
            page = Page.Closed;
        }
        if (IsModal) DrawModal(scale);
    }

    private void DrawModal(float scale)
    {
        string title = page switch
        {
            Page.Actions => "Location actions",
            Page.RespawnResult => "Respawn zombies",
            _ => "Adjust supplies"
        };
        float width = Math.Min(Screen.width * .9f, 470 * scale);
        float rowHeight = 31 * scale, margin = 12 * scale;
        float height = (page == Page.Adjust ? Math.Max(1, categories.Length) + 4 : 5) * rowHeight;
        float x = (Screen.width - width) / 2, y = (Screen.height - height) / 2;
        float contentWidth = width - margin * 2;
        if (modalStyle == null)
        {
            modalStyle = Mod.CopyStyle(GUI.skin.box);
            modalStyle.normal.background = Texture2D.whiteTexture;
        }
        var color = GUI.color;
        GUI.color = new Color(.13f, .15f, .18f, .98f);
        GUI.Box(new Rect(x, y, width, height), "", modalStyle);
        GUI.color = color;
        Rect Row(int row) => new(x + margin, y + margin + row * rowHeight, contentWidth, rowHeight - 3 * scale);
        bool Button(int control, Rect rect, string label, bool enabled = true)
        {
            bool previous = GUI.enabled;
            GUI.enabled = previous && enabled;
            bool clicked = GUI.Button(rect, label, buttonStyle);
            GUI.enabled = previous;
            if (focus == control && Gamepad.current != null)
                GUI.Box(new Rect(rect.x - 4 * scale, rect.y, 3 * scale, rect.height), "");
            return clicked;
        }

        GUI.Label(Row(0), $"{title} | {selection?.Name}", labelStyle);
        switch (page)
        {
            case Page.Adjust:
                if (categories.Length == 0) GUI.Label(Row(1), "No eligible supply categories at this location.", labelStyle);
                for (int i = 0; i < categories.Length; i++)
                {
                    var row = Row(i + 1);
                    var category = categories[i];
                    GUI.Label(new Rect(row.x, row.y, row.width * .6f, row.height), category.Name, labelStyle);
                    float arrow = 30 * scale;
                    if (GUI.Button(new Rect(row.xMax - arrow * 3, row.y, arrow, row.height), "−", buttonStyle)) { focus = i; Change(i, -1); }
                    GUI.Label(new Rect(row.xMax - arrow * 2, row.y, arrow, row.height), targets[i].ToString(), valueStyle);
                    if (GUI.Button(new Rect(row.xMax - arrow, row.y, arrow, row.height), "+", buttonStyle)) { focus = i; Change(i, 1); }
                    if (focus == i && Gamepad.current != null)
                        GUI.Box(new Rect(row.x - 4 * scale, row.y, 3 * scale, row.height), "");
                }
                int actions = Math.Max(1, categories.Length) + 1;
                if (Button(targets.Length, Row(actions), "Cancel")) page = Page.Closed;
                if (Button(targets.Length + 1, Row(actions + 1), "Apply to this location",
                    categories.Where((row, i) => targets[i] != row.Pips).Any()))
                {
                    focus = targets.Length + 1;
                    Activate();
                }
                break;
            case Page.Actions:
                if (Button(0, Row(1), "Adjust supplies")) Show(Page.Adjust);
                if (Button(1, Row(2), "Respawn zombies")) Respawn();
                break;
            case Page.Result:
            case Page.RespawnResult:
                GUI.Label(Row(1), result, labelStyle);
                if (Button(0, Row(3), "Close")) page = Page.Closed;
                break;
        }
    }
}
