using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DoW4.Armoury;

/// <summary>
/// The Armoury panel is dragged by its title row, like DoW4 Painter's Studio and Freehand's bars (Andreas, Dec 20:
/// "Armoury menu needs to be able to be moved around like freehand and studio"). The panel grows upwards from its bottom
/// left corner, so the place is that corner: [Panel] Left and Bottom in the cfg, written when the drag ends. While the
/// mouse button is down a clear layer over the screen keeps the Painter's camera out of it. The Studio's "Reset panel
/// places" (DoW4 Painter's AppDomain signal) puts it back at the defaults.
/// </summary>
internal static class PanelDrag
{
  const string ResetSignal = "DoW4Painter.PanelPlaces.Reset";
  static readonly Color Catch = new(0, 0, 0, 0.004f);
  static RectTransform? _panel;
  static GameObject? _shield;
  static bool _dragging;
  // The place the player chose: the bottom left corner. An open panel that would reach over the screen's top from there
  // is shown lower (Place), and goes back to it when it is minimised.
  static Vector2 _at;
  static int _resets = -1;
  static Sprite? _dots;

  /// <summary>A drag is under way (the mouse button is still down).</summary>
  internal static bool Dragging => _dragging;

  /// <summary>Makes the title row the panel's handle: a clear raycast target and uGUI's drag events.</summary>
  internal static void Grip(RectTransform head, RectTransform panel)
  {
    _panel = panel;
    _at = new Vector2(Plugin.Cfg.PanelLeft.Value, Plugin.Cfg.PanelBottom.Value);
    _resets = AppDomain.CurrentDomain.GetData(ResetSignal) is int n ? n : 0;
    // Six grip dots at the row's left, as DoW4 Painter's Studio and Freehand show (Andreas: "armoury lacks the 6 buttons").
    var dots = Panel.Node("Grip", head);
    dots.SetAsFirstSibling();
    var img = Panel.Add<Image>(dots.gameObject);
    img.sprite = _dots ??= DotsSprite();
    img.preserveAspect = true;
    img.color = new Color(0.6f, 0.58f, 0.54f, 1f);
    img.raycastTarget = false;
    var le = Panel.Add<LayoutElement>(dots.gameObject);
    le.preferredWidth = 10;
    le.minWidth = 10;
    if (head.GetComponent<Graphic>() is { } g)
    {
      g.raycastTarget = true;
    }
    else
    {
      Panel.Add<Image>(head.gameObject).color = Catch;
    }
    var t = Panel.Add<EventTrigger>(head.gameObject);
    On(t, EventTriggerType.BeginDrag, Begin);
    On(t, EventTriggerType.Drag, Drag);
    On(t, EventTriggerType.EndDrag, _ => End());
    var root = panel.parent;
    if (root != null)
    {
      var shield = Panel.Node("DragShield", root);
      shield.anchorMin = Vector2.zero;
      shield.anchorMax = Vector2.one;
      shield.offsetMin = Vector2.zero;
      shield.offsetMax = Vector2.zero;
      Panel.Add<Image>(shield.gameObject).color = Catch;
      _shield = shield.gameObject;
      _shield.SetActive(false);
    }
  }

  static void On(EventTrigger trigger, EventTriggerType type, Action<PointerEventData> act)
  {
    var entry = new EventTrigger.Entry { eventID = type };
    entry.callback.AddListener((UnityEngine.Events.UnityAction<BaseEventData>)new Action<BaseEventData>(data =>
    {
      try
      {
        if (data?.TryCast<PointerEventData>() is { } e)
        {
          act(e);
        }
      }
      catch (Exception ex)
      {
        Plugin.Logger.LogWarning("Armoury: panel drag: " + ex.Message);
      }
    }));
    trigger.triggers.Add(entry);
  }

  static void Begin(PointerEventData e)
  {
    if (e.button != PointerEventData.InputButton.Left || _panel == null || _panel.WasCollected)
    {
      return;
    }
    // The button the press started on (Open/Minimise) is not clicked when the button comes up.
    e.eligibleForClick = false;
    _dragging = true;
    _at = _panel.anchoredPosition;
    if (_shield != null && !_shield.WasCollected)
    {
      _shield.SetActive(true);
      _shield.transform.SetAsLastSibling();
    }
  }

  static void Drag(PointerEventData e)
  {
    if (!_dragging || _panel == null || _panel.WasCollected)
    {
      return;
    }
    var canvas = _panel.GetComponentInParent<Canvas>();
    var scale = canvas != null && canvas.scaleFactor > 0 ? canvas.scaleFactor : 1f;
    _at = Clamp(_at + e.delta / scale);
    Place();
  }

  /// <summary>The bottom edge the open panel's rows are measured from.</summary>
  internal static float Bottom => _at.y;

  /// <summary>Every frame: the panel at its place, its title row always below the screen's top and its width on screen
  /// (AvatarAs5286, Dec 30: minimised near the top, then opened, Minimise was above the screen and stayed there after a
  /// restart).</summary>
  internal static void Place()
  {
    if (_panel == null || _panel.WasCollected)
    {
      return;
    }
    var p = Clamp(_at);
    p.y = Mathf.Max(0, Mathf.Min(p.y, 1080f - Panel.TopMargin - _panel.rect.height));
    if ((_panel.anchoredPosition - p).sqrMagnitude > 0.01f)
    {
      _panel.anchoredPosition = p;
    }
  }

  /// <summary>Kept on screen: the whole width, and the title row below the top edge.</summary>
  static Vector2 Clamp(Vector2 p)
  {
    var width = 1920f;
    if (_panel != null && _panel.parent is RectTransform root)
    {
      width = Mathf.Max(400, root.rect.width);
    }
    var w = _panel != null ? _panel.rect.width : 420f;
    return new Vector2(Mathf.Clamp(p.x, 0, Mathf.Max(0, width - w)), Mathf.Clamp(p.y, 0, 1080f - Panel.TopMargin - 44f));
  }

  /// <summary>The place goes to the cfg and the clear layer goes.</summary>
  static void End()
  {
    if (_shield != null && !_shield.WasCollected)
    {
      _shield.SetActive(false);
    }
    if (!_dragging)
    {
      return;
    }
    _dragging = false;
    if (_panel == null || _panel.WasCollected)
    {
      return;
    }
    var at = _at;
    Plugin.Cfg.PanelLeft.Value = Mathf.Round(at.x);
    Plugin.Cfg.PanelBottom.Value = Mathf.Round(at.y);
    Plugin.Logger.LogInfo($"Armoury: panel moved to left {at.x:0}, bottom {at.y:0}");
  }

  /// <summary>Two columns of three dots (DoW4 Painter's PanelPlaces.DotsSprite).</summary>
  static Sprite DotsSprite()
  {
    const int w = 10, h = 16;
    var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "DoW4Armoury_grip", hideFlags = HideFlags.DontUnloadUnusedAsset };
    for (var y = 0; y < h; y++)
    {
      for (var x = 0; x < w; x++)
      {
        var a = 0f;
        foreach (var cx in new[] { 2.5f, 7f })
        {
          foreach (var cy in new[] { 2.5f, 8f, 13.5f })
          {
            a = Mathf.Max(a, Mathf.Clamp01(2.1f - Mathf.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy))));
          }
        }
        tex.SetPixel(x, y, new Color(1, 1, 1, a));
      }
    }
    tex.Apply(false, true);
    var s = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
    s.hideFlags = HideFlags.DontUnloadUnusedAsset;
    return s;
  }

  /// <summary>From Panel.Tick: a drag whose end never came ends once the left button is up; a Studio reset puts the
  /// panel back at the defaults.</summary>
  internal static void Tick()
  {
    if (_dragging && !Win.KeyHeld(0x01))
    {
      End();
    }
    var n = AppDomain.CurrentDomain.GetData(ResetSignal) is int i ? i : 0;
    if (_resets >= 0 && n != _resets)
    {
      _resets = n;
      Plugin.Cfg.PanelLeft.Value = (float)Plugin.Cfg.PanelLeft.DefaultValue;
      Plugin.Cfg.PanelBottom.Value = (float)Plugin.Cfg.PanelBottom.DefaultValue;
      _at = new Vector2(Plugin.Cfg.PanelLeft.Value, Plugin.Cfg.PanelBottom.Value);
      Place();
      Plugin.Logger.LogInfo("Armoury: panel back at its default place (Reset panel places)");
    }
  }
}
