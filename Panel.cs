using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DoW4.Armoury;

/// <summary>
/// The Armoury panel in the Painter (bottom left, in the look of DoW4 Painter's Studio panel): the pieces in the parts
/// folder to put on the unit on show, and for the picked one where it sits, Move / Turn / Size, its colours, Remove.
/// Choices are kept per scheme and unit (Picks). The panel hides with the Studio panel (the Painter's scheme list and
/// pop-ups) when DoW4 Painter is installed.
/// </summary>
internal static partial class Panel
{
  static readonly Color PanelColor = new(0.045f, 0.047f, 0.055f, 0.97f);
  static readonly Color FrameColor = new(0.55f, 0.45f, 0.25f, 0.8f);
  static readonly Color ButtonColor = new(0.12f, 0.12f, 0.13f, 1f);
  static readonly Color LineColor = new(0.55f, 0.45f, 0.25f, 0.35f);
  static readonly Color TextColor = new(0.92f, 0.9f, 0.85f, 1f);
  static readonly Color Muted = new(0.6f, 0.58f, 0.54f, 1f);
  static readonly Color Gold = new(0.87f, 0.71f, 0.36f, 1f);
  static readonly Color Clear = new(0, 0, 0, 0);
  static readonly Color PickedColor = new(0.22f, 0.19f, 0.12f, 1f);

  /// <summary>Dec 22 (Andreas): the first public version's groups, from release.json, and the dev-only ones, from
  /// release.local.json (both embedded; package.ps1 reads the same files; release builds leave release.local.json out).</summary>
  static readonly (string[] First, string[] Dev) Release = ReadRelease();

  /// <summary>The panel's piece groups in their order: the first version's, then the dev-only ones (a part.json "group"
  /// not named in release.json comes after them, then Other).</summary>
  static readonly string[] GroupOrder = Release.First.Concat(Release.Dev).ToArray();

  /// <summary>0.4.3 (Dec 22: pieces that show an empty space where the head should be; they come back once heads
  /// work): release.json "hidden", packs held back. They aren't listed and aren't worn (Picks.Follow); their picks stay
  /// in picks.json, so they come back when a later release takes them off the list. The zip leaves them out
  /// (package.ps1); this hides them where an earlier zip installed them.</summary>
  internal static readonly HashSet<string> Hidden = new(ReadList("release.json", "hidden", false), StringComparer.OrdinalIgnoreCase);

  const float Step = 0.01f;
  const float Angle = 5f;

  static readonly Dictionary<string, string> MountLabels = new()
  {
    ["back"] = "Back",
    ["back-top"] = "Backpack top",
    ["chest"] = "Chest",
    ["helmet"] = "Whole helmet",
    ["helmet-top"] = "Helmet top",
    ["helmet-side"] = "Helmet side",
    ["head-top"] = "Head top",
    ["head-side"] = "Head side",
    ["belt"] = "Belt",
    ["thigh-l"] = "Left thigh",
    ["thigh-r"] = "Right thigh",
    ["knee-l"] = "Left knee",
    ["knee-r"] = "Right knee",
    ["pauldron-l"] = "Left shoulder",
    ["pauldron-r"] = "Right shoulder",
    ["weapon-top"] = "Weapon top",
  };

  /// <summary>"": its own colour (cloth: auto, a layer of the scheme); "own": cloth in its own colour; a painted type.</summary>
  internal static readonly string[] ColourChoices = { "", Paints.Own, "painted_metal_1", "painted_metal_2", "painted_metal_3", "painted_metal_4" };

  static GameObject? _root;
  static RectTransform? _panel;
  static RectTransform? _body;
  /// <summary>The row holding the scrolled viewport and its scrollbar (its height: FitScroll).</summary>
  static RectTransform? _scrollRow;
  static ScrollRect? _scroll;
  /// <summary>Canvas units kept free above the panel's top (the canvas is 1080 high).</summary>
  internal const float TopMargin = 12;
  static TMP_FontAsset? _font;
  static bool _open = true;
  static string _selected = "";
  static bool _dirty = true;
  static GameObject? _studio;
  static TextMeshProUGUI? _foldLabel;
  static TextMeshProUGUI? _title;
  /// <summary>The piece group open in the panel and below it the open sub-groups (Dec 23, PanelGroups); empty: none.</summary>
  static readonly List<string> OpenPath = new();
  /// <summary>Dec 23 (Andreas: a search box as the panel's first line): the box, its row, the query the rows show and
  /// when the text typed last is taken (a short wait while typing).</summary>
  static TMP_InputField? _search;
  static RectTransform? _searchRow;
  static string _query = "";
  static float _searchAt;
  /// <summary>Search results shown at most (the rest: type more).</summary>
  const int MaxFound = 60;
  static float _next;
  static float _nextStudioLook;

  /// <summary>The piece Freehand paints alone while this is its pack id (PieceParts.Selected, ApiVersion 2); "" off.
  /// Session only: it ends with another unit or scheme.</summary>
  internal static string PaintOnly = "";

  /// <summary>The picked piece on the unit on show (the place mode puts it where the player clicks).</summary>
  internal static Mounted? Picked => _selected != "" && Picks.Find(_selected) is { Alive: true } m ? m : null;

  /// <summary>The panel is on screen and open.</summary>
  internal static bool Shown => _root != null && !_root.WasCollected && _root.activeSelf && _open;

  internal static TMP_FontAsset? Font => _font;

  /// <summary>A screen point (Unity pixels, from the bottom left) is over the panel.</summary>
  internal static bool Contains(Vector2 screen) =>
    _panel != null && !_panel.WasCollected && _root != null && _root.activeSelf && RectTransformUtility.RectangleContainsScreenPoint(_panel, screen, null);

  /// <summary>The rows again at the next frame (after a click on the unit).</summary>
  internal static void Refresh() => _dirty = true;

  /// <summary>Every frame (Driver); works twice a second, or at once after a change.</summary>
  internal static void Tick()
  {
    PanelDrag.Tick();
    SearchTick();
    if (_dirty && _root != null && !_root.WasCollected && _root.activeSelf && Plugin.Cfg.Enabled.Value && SceneHooks.PainterOpen)
    {
      Fill();
    }
    FitScroll();
    PanelDrag.Place();
    if (Time.unscaledTime < _next)
    {
      return;
    }
    _next = Time.unscaledTime + 0.5f;
    if (!Plugin.Cfg.Enabled.Value || !SceneHooks.PainterOpen)
    {
      Hide();
      return;
    }
    if (Picks.Follow())
    {
      PaintOnly = "";
      _selected = FirstPicked();
      _dirty = true;
    }
    if (Picks.RetryPending())
    {
      _problem = "";
      _selected = _selected != "" ? _selected : FirstPicked();
      _dirty = true;
    }
    PutWaiting();
    Picks.Separate();
    if (Mix.Tick())
    {
      _selected = _selected == "" || Picks.Find(_selected) == null ? FirstPicked() : _selected;
      _dirty = true;
    }
    Picks.SaveNumbers();
    if (StudioHidden())
    {
      Hide();
      return;
    }
    if (_root == null || _root.WasCollected)
    {
      Build();
    }
    _root!.SetActive(true);
    if (_dirty)
    {
      Fill();
    }
  }

  static void Hide()
  {
    if (_root != null && !_root.WasCollected && _root.activeSelf)
    {
      _root.SetActive(false);
    }
  }

  /// <summary>The search box, or the box for a helmet list's name, has the keyboard.</summary>
  internal static bool Typing => Shown && (_search != null && !_search.WasCollected && _search.isFocused || _listField != null && !_listField.WasCollected && _listField.isFocused);

  /// <summary>Every frame: the text typed is taken a moment after the last key (the rows are made again then), and while
  /// the box has the keyboard the game's keyboard is off (TypeGuard).</summary>
  static void SearchTick()
  {
    TypeGuard.Tick(Typing);
    if (_search == null || _search.WasCollected)
    {
      return;
    }
    var text = (_search.text ?? "").Trim();
    if (text == _query)
    {
      _searchAt = 0;
      return;
    }
    if (_searchAt == 0)
    {
      _searchAt = Time.unscaledTime + 0.3f;
    }
    if (Time.unscaledTime >= _searchAt)
    {
      _searchAt = 0;
      SetQuery(text);
    }
  }

  static void SetQuery(string text)
  {
    _query = text;
    _dirty = true;
    if (_scroll != null && !_scroll.WasCollected)
    {
      _scroll.verticalNormalizedPosition = 1f;
    }
  }

  /// <summary>Dev bridge "search &lt;text&gt;": types the text into the box ("search" alone clears it).</summary>
  internal static string Search(string text)
  {
    if (_search == null || _search.WasCollected)
    {
      return "panel not built";
    }
    _search.text = text;
    SetQuery(text.Trim());
    Fill();
    return Describe();
  }

  /// <summary>Dev bridge "searchfocus on|off": the box takes or lets go of the keyboard (as a click in it or elsewhere
  /// does), to check TypeGuard; with no word, whether the box has it and the game's keyboard is on.</summary>
  internal static string SearchFocus(string how)
  {
    if (_search == null || _search.WasCollected)
    {
      return "panel not built";
    }
    if (how == "on")
    {
      UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(_search.gameObject);
      _search.ActivateInputField();
    }
    else if (how == "off")
    {
      _search.DeactivateInputField(false);
      UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(null);
    }
    var kb = UnityEngine.InputSystem.Keyboard.current;
    return $"box focused {_search.isFocused}, typing {Typing}, guard off {TypeGuard.Off}, game keyboard {(kb == null ? "none" : kb.enabled ? "on" : "off")}";
  }

  /// <summary>DoW4 Painter's Studio panel is hidden (the scheme list or a pop-up is open): ours too.</summary>
  static bool StudioHidden()
  {
    if (_studio == null || _studio.WasCollected)
    {
      _studio = null;
      if (Time.unscaledTime >= _nextStudioLook)
      {
        _nextStudioLook = Time.unscaledTime + 5f;
        _studio = GameObject.Find("DoW4Painter_Studio");
      }
      return false;
    }
    return !_studio.activeSelf;
  }

  // --- Building ---

  static void Build()
  {
    _font ??= GameFont();
    _root = new GameObject("DoW4Armoury_Panel");
    Object.DontDestroyOnLoad(_root);
    var canvas = Add<Canvas>(_root);
    canvas.renderMode = RenderMode.ScreenSpaceOverlay;
    canvas.sortingOrder = 4980;
    var scaler = Add<CanvasScaler>(_root);
    scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
    scaler.referenceResolution = new Vector2(1920, 1080);
    scaler.matchWidthOrHeight = 1f;
    Add<GraphicRaycaster>(_root);

    _panel = Node("Panel", _root.transform);
    _panel.anchorMin = Vector2.zero;
    _panel.anchorMax = Vector2.zero;
    _panel.pivot = Vector2.zero;
    _panel.anchoredPosition = new Vector2(Plugin.Cfg.PanelLeft.Value, Plugin.Cfg.PanelBottom.Value);
    _panel.sizeDelta = new Vector2(420, 40);
    Add<Image>(_panel.gameObject).color = PanelColor;
    Frame(_panel.gameObject, FrameColor);
    var v = Add<VerticalLayoutGroup>(_panel.gameObject);
    v.padding = new RectOffset(10, 10, 8, 8);
    v.spacing = 6;
    v.childControlWidth = true;
    v.childControlHeight = true;
    v.childForceExpandWidth = true;
    v.childForceExpandHeight = false;
    Add<ContentSizeFitter>(_panel.gameObject).verticalFit = ContentSizeFitter.FitMode.PreferredSize;

    var head = Row(_panel, 26);
    _title = Label(head, "Armoury", 18, Gold);
    _title.fontStyle = FontStyles.UpperCase | FontStyles.Bold;
    Flex(_title.gameObject);
    // Dec 16 (Andreas: "there is no way to minimize the armoury"): a named button, kept on screen (the groups keep the
    // panel short enough that its top stays in view).
    (_, _foldLabel) = Btn(head, _open ? "Minimise" : "Open", () =>
    {
      _open = !_open;
      if (!_open)
      {
        Attach.SetPlacing(false);
      }
      Fill();
    }, 96, true, "Fold");
    PanelDrag.Grip(head, _panel);

    // Dec 23 (Andreas: "search box as the panel's first line"): pieces of every group by name; outside the scrolled rows
    // (made again on each change) so it keeps the keyboard while the list changes under it.
    _searchRow = Row(_panel, 30);
    _search = Field(_searchRow, "Search pieces...", 40);
    var (_, clear) = Btn(_searchRow, "Clear", () =>
    {
      if (_search != null && !_search.WasCollected)
      {
        _search.text = "";
      }
      SetQuery("");
      Fill();
    }, 64, true, "Search clear");
    clear.color = Muted;

    // Dec 20 (Andreas: "armoury needs a scrollbar, when certain things are on the menu gets to long and you can't move
    // up/down. same issue we had with the studio"): the rows scroll inside a masked viewport with a scrollbar, as tall
    // as they are but no higher than the screen's top (FitScroll), the way DoW4 Painter's Studio panel does it.
    _scrollRow = Row(_panel, 100);
    _scrollRow.GetComponent(Il2CppType.Of<HorizontalLayoutGroup>()).Cast<HorizontalLayoutGroup>().spacing = 4;
    var viewport = Node("Viewport", _scrollRow);
    Flex(viewport.gameObject);
    Add<Image>(viewport.gameObject).color = Clear;
    Add<RectMask2D>(viewport.gameObject);
    _body = Node("Body", viewport);
    _body.anchorMin = new Vector2(0, 1);
    _body.anchorMax = new Vector2(1, 1);
    _body.pivot = new Vector2(0.5f, 1);
    _body.anchoredPosition = Vector2.zero;
    _body.sizeDelta = Vector2.zero;
    var bv = Add<VerticalLayoutGroup>(_body.gameObject);
    bv.spacing = 6;
    bv.childControlWidth = true;
    bv.childControlHeight = true;
    bv.childForceExpandWidth = true;
    bv.childForceExpandHeight = false;
    Add<ContentSizeFitter>(_body.gameObject).verticalFit = ContentSizeFitter.FitMode.PreferredSize;
    _scroll = Add<ScrollRect>(viewport.gameObject);
    _scroll.content = _body;
    _scroll.viewport = viewport;
    _scroll.horizontal = false;
    _scroll.vertical = true;
    _scroll.movementType = ScrollRect.MovementType.Clamped;
    _scroll.inertia = false;
    _scroll.scrollSensitivity = 40;
    var track = Node("Scrollbar", _scrollRow);
    Width(track.gameObject, 6);
    Add<Image>(track.gameObject).color = new Color(1, 1, 1, 0.06f);
    var slide = Node("Sliding Area", track);
    Stretch(slide);
    var handle = Node("Handle", slide);
    Stretch(handle);
    var handleImage = Add<Image>(handle.gameObject);
    handleImage.color = new Color(Gold.r, Gold.g, Gold.b, 0.7f);
    var bar = Add<Scrollbar>(track.gameObject);
    bar.handleRect = handle;
    bar.targetGraphic = handleImage;
    bar.direction = Scrollbar.Direction.BottomToTop;
    _scroll.verticalScrollbar = bar;
    _scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
    _dirty = true;
  }

  /// <summary>Every frame: the scroll area as tall as the rows, at most up to the screen's top (the panel grows up from
  /// PanelBottom; above the rows the header and the panel's padding).</summary>
  static void FitScroll()
  {
    if (_scrollRow == null || _scrollRow.WasCollected || _body == null || _body.WasCollected || !_open || _root == null || !_root.activeSelf)
    {
      return;
    }
    // header, the search row (Dec 23), the spacing between them and the panel's padding
    var max = 1080f - PanelDrag.Bottom - TopMargin - 26 - 30 - 6 - 6 - 16;
    var h = Mathf.Clamp(_body.rect.height, 20, Mathf.Max(300, max));
    var l = Layout(_scrollRow.gameObject);
    if (Mathf.Abs(l.preferredHeight - h) > 0.5f)
    {
      l.preferredHeight = h;
      l.minHeight = h;
    }
  }

  static void Stretch(RectTransform r)
  {
    r.anchorMin = Vector2.zero;
    r.anchorMax = Vector2.one;
    r.offsetMin = Vector2.zero;
    r.offsetMax = Vector2.zero;
  }

  /// <summary>The body again from the current state (after every click: a handful of rows).</summary>
  static void Fill()
  {
    _dirty = false;
    if (_body == null || _body.WasCollected)
    {
      return;
    }
    _nameFocus |= KeepName();
    for (var i = _body.childCount - 1; i >= 0; i--)
    {
      var child = _body.GetChild(i).gameObject;
      child.SetActive(false);
      Object.Destroy(child);
    }
    if (_scrollRow != null && !_scrollRow.WasCollected)
    {
      _scrollRow.gameObject.SetActive(_open);
    }
    if (_searchRow != null && !_searchRow.WasCollected)
    {
      _searchRow.gameObject.SetActive(_open);
    }
    if (_foldLabel != null && !_foldLabel.WasCollected)
    {
      _foldLabel.text = _open ? "Minimise" : "Open";
    }
    if (_title != null && !_title.WasCollected)
    {
      var n = Picks.OnShow.Keys.Count(k => k != Mix.Standard);
      _title.text = n > 0 ? $"Armoury ({n} on)" : "Armoury";
    }
    if (!_open)
    {
      return;
    }
    if (_problem != "")
    {
      Wrap(_body, _problem, Gold);
    }
    if (PackFolders.Problem != "")
    {
      Wrap(_body, PackFolders.Problem, Gold);
    }
    if (Others.InPainter())
    {
      Wrap(_body, "Another mod draws this army's models, so the Armoury's pieces don't go on them.", Muted);
      return;
    }
    // Dec 20 (Dan: "if you are going to add a toggle, add it separately"): the Chaplain's hood and (same day) his back
    // wing, the Company Master's wings, chest emblem and cloak, a row each.
    foreach (var toggle in Picks.Archetype() != "" ? GameParts.TogglesOn(Picks.Archetype()) : Enumerable.Empty<GameParts.Toggle>())
    {
      var row = Row(_body, 28);
      var tl = Label(row, toggle.Label, 13, Muted);
      Width(tl.gameObject, 52);
      var off = Picks.OnShow.ContainsKey(toggle.Id);
      var id = toggle.Id;
      Btn(row, off ? toggle.Off : toggle.On, () => ToggleOff(id), 0, true, toggle.Label).Label.color = off ? Gold : TextColor;
    }
    var ids = Picks.Available();
    if (ids.Length == 0)
    {
      // Dec 25: only the unit type's own rules (part.json armies/units) leave a unit with no piece.
      var any = Picks.Listed().Length > 0;
      Wrap(_body, any ? "No piece is made for this unit." : "No pieces yet: they go in BepInEx/plugins/DoW4.Armoury/parts.", Muted);
      return;
    }
    ReachRow();
    MixRows(ids);
    OnNow();
    if (_query != "")
    {
      Found(ids);
    }
    else
    {
      // Dec 16 (Andreas: "it runs way too long ... emblems should likely be accordions that open/close"): the pieces in
      // groups, one group open at a time, two pieces a row, named without the group's word. Dec 23: a long group opens
      // into sub-groups (PanelGroups), one open at a time. 0.4.5: an optional download's group with no piece installed
      // shows its heading in its place and a note where to get it (MissingOptional).
      var groups = Groups(ids).ToDictionary(g => g.Key);
      foreach (var key in groups.Keys.Concat(MissingOptional()).Distinct().OrderBy(OrderOf).ThenBy(k => k).ToArray())
      {
        if (!groups.TryGetValue(key, out var group))
        {
          MissingRow(key);
          continue;
        }
        var open = OpenPath.Count > 0 && OpenPath[0] == group.Key;
        GroupRow("Group " + group.Key, Heading(group.Key), group.ToArray(), open, 0, () =>
        {
          var was = open;
          OpenPath.Clear();
          if (!was)
          {
            OpenPath.Add(group.Key);
          }
          Fill();
        });
        if (!open)
        {
          continue;
        }
        Tree(group.Key, group.ToArray(), 1);
        if (group.Key == GameParts.Group)
        {
          Wrap(_body, GameParts.Note(), Muted);
        }
        else if (group.Key == GameParts.OrkGroup)
        {
          GameParts.WantPieces();
          Wrap(_body, GameParts.OrkNote(), Muted);
        }
        else if (group.Key == "DoW4 Helmets" && groups.ContainsKey("DoW4 Heads"))
        {
          // Dec 26 (Andreas looked for the Eradicator Sergeant here): the bare-headed variants are heads.
          Wrap(_body, "The sergeants without a helmet (Eradicator, Eliminator, Infiltrator) and the captains' heads are under DoW4 Heads.", Muted);
        }
      }
    }
    if (Picks.LastSwap != "")
    {
      Wrap(_body, Picks.LastSwap, Gold);
    }
    if (Picks.OnShow.Count > 0 && Travel(Picks.SchemeId()) is { } travel)
    {
      Wrap(_body, travel, Muted);
    }
    if (_selected == "" || Picks.Find(_selected) is not { } m || !m.Alive)
    {
      Wrap(_body, "Open a group and click a piece to put it on the unit on show. Click it again to pick it for the controls below.", Muted);
      return;
    }
    Line(_body);
    var pack = m.Pack;
    Caption(_body, m.Custom ? $"{pack.Name}: on the {Attach.BoneLabel(m.Bone.name)}" : $"{pack.Name}: {MountLabel(m.MountName)}");
    if (pack.Mounts.Length > 1 || m.Custom)
    {
      var places = Row(_body, 28);
      foreach (var mount in pack.Mounts)
      {
        var (_, l) = Btn(places, ShortLabel(mount), () => Rebuild(m, mount, m.PaintAs), 0, true, "Place " + mount);
        l.color = mount == m.MountName ? Gold : TextColor;
      }
    }
    // Dec 30 (Andreas): not for a piece that replaces a body part (helmets, heads, pads): the buttons below move those.
    if (!Clickable(pack))
    {
      if (Attach.Placing)
      {
        Attach.SetPlacing(false);
      }
    }
    else
    {
      // 0.4.0: click on the unit to put the piece there; the bone view shows while this is on.
      var click = Row(_body, 28);
      var (_, cl) = Btn(click, Attach.Placing ? "Placing: click the unit" : "Click to place", () =>
      {
        Attach.SetPlacing(!Attach.Placing);
        Fill();
      }, 0, true, "Click place");
      cl.color = Attach.Placing ? Gold : TextColor;
      if (Attach.Placing)
      {
        var (_, bl) = Btn(click, Attach.Skeleton ? "Bones: on" : "Bones: off", () =>
        {
          Attach.Skeleton = !Attach.Skeleton;
          Fill();
        }, 104, true, "Bones");
        bl.color = Attach.Skeleton ? Gold : TextColor;
        Wrap(_body, Attach.Status != "" ? Attach.Status
          : "Click the unit where the piece goes: it sits on the surface there and moves with the bone under it. Gold marks are its usual places. Click the button again when done.", Muted);
      }
    }
    // Step 2 / Freehand (Andreas, Dec 16: "limit free hand to the selected accessory"): while on, Freehand strokes go on
    // this piece alone, on its own paint, never on the armour under it. Shown only with Freehand loaded.
    if (FreehandLoaded)
    {
      var paint = Row(_body, 28);
      var only = PaintOnly == pack.Id;
      var (_, pl) = Btn(paint, only ? "Freehand: this piece only" : "Freehand: whole unit", () =>
      {
        PaintOnly = PaintOnly == pack.Id ? "" : pack.Id;
        Fill();
      }, 0, true, "Freehand piece");
      pl.color = only ? Gold : TextColor;
    }
    var out1 = Mounts.DirOf(m.MountName);
    // Dec 29 (Nexus): on a shoulder "Out" is the unit's left or right, so Left and Right did the same as Out and In and
    // nothing moved the piece forward or back.
    var side = Math.Abs(out1.x) > 0.7f;
    Controls("Move", new (string, Action)[]
    {
      (side ? "Front" : "Left", () => Move(m, side ? Vector3.forward : Vector3.left)),
      (side ? "Back" : "Right", () => Move(m, side ? Vector3.back : Vector3.right)),
      ("Up", () => Move(m, Vector3.up)),
      ("Down", () => Move(m, Vector3.down)),
      ("Out", () => Move(m, out1)),
      ("In", () => Move(m, -out1)),
    });
    Controls("Turn", new (string, Action)[]
    {
      ("Turn L", () => Turn(m, new Vector3(0, -Angle, 0))),
      ("Turn R", () => Turn(m, new Vector3(0, Angle, 0))),
      ("Tilt +", () => Turn(m, new Vector3(Angle, 0, 0))),
      ("Tilt -", () => Turn(m, new Vector3(-Angle, 0, 0))),
      ("Lean L", () => Turn(m, new Vector3(0, 0, Angle))),
      ("Lean R", () => Turn(m, new Vector3(0, 0, -Angle))),
    });
    var size = Row(_body, 28);
    var sl = Label(size, "Size", 13, Muted);
    Width(sl.gameObject, 44);
    Btn(size, "-", () => Size(m, 1 / 1.05f), 40, true, "Size -");
    Btn(size, "+", () => Size(m, 1.05f), 40, true, "Size +");
    Label(size, $"{m.Scale * 100:0}%", 14, TextColor).alignment = TextAlignmentOptions.Center;
    Btn(size, "Reset", () => Reset(m), 0, true, "Reset");
    Btn(size, "Remove", () => Toggle(pack.Id, true), 80, true, "Remove");
    if (Picks.Reach != Picks.Scope.Model && Picks.ReachedCount() is var others && others > 0)
    {
      // Dec 24: a piece set up on one model before the scope was chosen goes onto the others as it is
      var copy = Row(_body, 28);
      Btn(copy, $"Copy this piece as it is to the {others} other model{(others == 1 ? "" : "s")}", () =>
      {
        Picks.SpreadNow(pack.Id);
        Fill();
      }, 0, true, "Copy to scope");
    }
    // Dec 19 (Discord): the Warsuit pilot helmet's targeting module over the other eye; any piece mirrors left to right.
    var flip = Row(_body, 28);
    var fl = Label(flip, "Side", 13, Muted);
    Width(fl.gameObject, 44);
    Btn(flip, m.Mirror ? "Mirrored: on" : "Mirrored: off", () => Mirror(m), 0, true, "Mirror").Label.color = m.Mirror ? Gold : TextColor;
    if (m.Bare)
    {
      Wrap(_body, "Hidden: this unit has no helmet. Put a helmet piece on to show it.", Muted);
    }

    // One button per material the unit's scheme doesn't paint: its own colour, or one of the scheme's painted colours.
    var unpainted = Mounts.Colourable(pack);
    if (unpainted.Length > 0)
    {
      // Dec 19 (Andreas: the labels went "GLA...", "MET..." with eight materials in one row): three to a row.
      RectTransform? colours = null;
      var inRow = 0;
      foreach (var mat in unpainted)
      {
        if (colours == null || inRow == 3)
        {
          colours = Row(_body, 30);
          inRow = 0;
        }
        inRow++;
        var now = Paints.Of(m.PaintAs, mat, unpainted);
        var cloth = PartNumbers.Cloths.Contains(mat) || m.Pack.Follows.ContainsKey(mat);
        var (_, l) = Btn(colours, $"{Cap(Zone(m, mat))}: {(cloth && now == "" ? "auto" : ColourLabel(now))}", () => Rebuild(m, m.MountName, Paints.Next(m.PaintAs, mat, unpainted)), 0, true, "Colours " + mat);
        l.color = now == "" ? TextColor : Gold;
      }
      var alone = unpainted.Where(x => !m.Pack.Follows.ContainsKey(x)).ToArray();
      Wrap(_body, ((alone.Length > 0 ? $"The scheme doesn't colour these parts of the piece by itself: {string.Join(", ", alone.Select(x => Zone(m, x)))}. Click one to try the scheme's painted colours on it, or keep the piece's own." : "")
        + string.Concat(m.ClothHow.Select(kv => $" {Cap(Nice(kv.Key))} on auto: {kv.Value}."))
        + string.Concat(m.Pack.Follows.Where(kv => unpainted.Contains(kv.Key)).Select(kv => $" {Cap(Zone(m, kv.Key))} on auto: the same colour as the {Zone(m, kv.Value)}, until you give it its own."))).Trim(), Muted);
    }
  }

  /// <summary>
  /// Dec 24 (SW.RC: a helmet for an Intercessor squad took nine picks): which of the unit's models the next clicks
  /// change (Picks.Reach): the one on show, its troopers, its sergeants or all of them. Shown on units with more than one
  /// variant; Troopers and Sergeants only on units that have both.
  /// </summary>
  static void ReachRow()
  {
    var variants = Picks.Variants();
    if (variants.Length < 2)
    {
      return;
    }
    var sergeants = variants.Count(Picks.IsSergeant);
    var both = sergeants > 0 && sergeants < variants.Length;
    if (!both && Picks.Reach is Picks.Scope.Troopers or Picks.Scope.Sergeants)
    {
      Picks.Reach = Picks.Scope.Model;
    }
    // the buttons get the whole width ("Whole unit" was cut short beside a label)
    Label(Row(_body!, 18), "Apply clicks to", 13, Muted);
    var row = Row(_body!, 28);
    foreach (var (scope, label) in new[] { (Picks.Scope.Model, "This model"), (Picks.Scope.Troopers, "Troopers"), (Picks.Scope.Sergeants, "Sergeants"), (Picks.Scope.Unit, "Whole unit") })
    {
      if (!both && scope is Picks.Scope.Troopers or Picks.Scope.Sergeants)
      {
        continue;
      }
      var s = scope;
      Btn(row, label, () =>
      {
        Picks.Choose(s);
        Fill();
      }, 0, true, "Scope " + s).Label.color = Picks.Reach == s ? Gold : TextColor;
    }
    if (Picks.Reach != Picks.Scope.Model)
    {
      var n = Picks.ReachedCount();
      var who = Picks.Reach switch { Picks.Scope.Troopers => "trooper", Picks.Scope.Sergeants => "sergeant", _ => "" };
      Wrap(_body!, $"Pieces put on or taken off here, and the controls below, also change the {n} other {who}{(who == "" ? "model" : "")}{(n == 1 ? "" : "s")} of this unit. Pick This model to change only the one on show.", Gold);
    }
  }

  const int OnNowRows = 8;

  /// <summary>
  /// Dec 28 (Dan: "can we get the option to remove what we've added? once you switch a helmet u cannot go back"): what is
  /// on, right under the scope, each piece with its own Remove, and one button back to the game's own gear. Remove used to
  /// sit at the panel's end, for the picked piece only.
  /// </summary>
  static void OnNow()
  {
    var (here, others) = Picks.Dressed();
    if (!here && others == 0)
    {
      return;
    }
    // the head under an open helmet goes with it, the toggles have rows of their own
    // (and a squad's mixed helmets)
    var on = Picks.OnShow.Where(kv => kv.Value.Under == null && kv.Value.Mix == null && !GameParts.IsToggle(kv.Key)).Select(kv => kv.Key).ToList();
    if (on.Count > 0)
    {
      Label(Row(_body!, 18), "On this model", 13, Muted);
    }
    foreach (var id in on.Take(OnNowRows))
    {
      var piece = id;
      var row = Row(_body!, 26);
      var (_, name) = Btn(row, Picks.Meta(piece).Name, () =>
      {
        _selected = piece;
        Fill();
      }, 0, true, "On " + piece);
      name.alignment = TextAlignmentOptions.MidlineLeft;
      name.fontStyle = FontStyles.Normal;
      name.color = piece == _selected ? Gold : TextColor;
      Btn(row, "Remove", () => Toggle(piece, true), 80, true, "Off " + piece);
    }
    if (on.Count > OnNowRows)
    {
      Wrap(_body!, $"and {on.Count - OnNowRows} more, marked in their groups.", Muted);
    }
    var who = Picks.Reach switch
    {
      Picks.Scope.Troopers => " (all troopers)",
      Picks.Scope.Sergeants => " (all sergeants)",
      Picks.Scope.Unit => " (whole unit)",
      _ => "",
    };
    Btn(Row(_body!, 30), "Back to standard gear" + who, () =>
    {
      _problem = "";
      _waiting = "";
      try
      {
        var n = Picks.Standard();
        Picks.LastSwap = $"Standard gear on {n} model{(n == 1 ? "" : "s")}. Ctrl+Z brings the pieces back.";
      }
      catch (Exception e)
      {
        Problem("standard gear", e);
      }
      _selected = "";
      PaintOnly = "";
      Fill();
    }, 0, true, "Standard gear").Label.color = Gold;
  }

  /// <summary>A group's or sub-group's row: + / - and its name, and how many pieces it has (or how many are on).</summary>
  static void GroupRow(string name, string label, string[] ids, bool open, int level, Action click)
  {
    var onCount = ids.Count(IsOn);
    var head = Row(_body!, level > 0 ? 26 : 28);
    if (level > 0)
    {
      Spacer(head, 12 * level);
    }
    var (img, gl) = Btn(head, (open ? "–  " : "+  ") + label, click, 0, level == 0, name);
    gl.alignment = TextAlignmentOptions.MidlineLeft;
    gl.color = open ? Gold : TextColor;
    if (level > 0)
    {
      gl.fontStyle = FontStyles.Normal;
      gl.fontSize = 13;
      img.color = new Color(0.09f, 0.09f, 0.1f, 1f);
    }
    var count = Label(head, onCount > 0 ? $"{onCount} on" : $"{ids.Length}", 13, onCount > 0 ? Gold : Muted);
    count.alignment = TextAlignmentOptions.MidlineRight;
    Width(count.gameObject, 44);
  }

  /// <summary>A group's (or sub-group's) pieces: sub-groups when it is long (PanelGroups.Split), else two pieces a row.</summary>
  static void Tree(string group, string[] list, int level)
  {
    if (PanelGroups.Split(group, list, level, id => ShortName(SafeName(id))) is { } subs)
    {
      foreach (var (key, ids) in subs)
      {
        var open = OpenPath.Count > level && OpenPath[level] == key;
        var path = OpenPath.Take(level).Append(key).ToArray();
        GroupRow("Sub " + string.Join("/", path), key, ids, open, level, () =>
        {
          var was = open;
          while (OpenPath.Count > level)
          {
            OpenPath.RemoveAt(OpenPath.Count - 1);
          }
          if (!was)
          {
            OpenPath.Add(key);
          }
          Fill();
        });
        if (open)
        {
          Tree(group, ids, level + 1);
        }
      }
      return;
    }
    PieceRows(list, 12 * level);
  }

  /// <summary>Pieces two to a row, indented.</summary>
  static void PieceRows(string[] list, float indent)
  {
    for (var i = 0; i < list.Length; i += 2)
    {
      var row = Row(_body!, 28);
      Spacer(row, indent);
      for (var j = i; j < i + 2; j++)
      {
        if (j >= list.Length)
        {
          Spacer(row);
          continue;
        }
        var id = list[j];
        var on = IsOn(id);
        var (img, label) = Btn(row, ShortName(SafeName(id)) + (id == _selected && on ? " (picked)" : ""), () => Toggle(id), 0, true, "Piece " + id);
        // a hero pauldron not read yet: greyed (GameParts.Note says which hero to show); Buzzsnap's pieces while they load
        label.color = on ? Gold : GameParts.Owns(id) && !GameParts.Captured(id) ? Muted : TextColor;
        if (on)
        {
          img.color = PickedColor;
        }
      }
    }
  }

  /// <summary>The search's results: the pieces whose name, group, sub-group or id has every word typed, under their
  /// group's (and sub-group's) name, at most MaxFound.</summary>
  static void Found(string[] ids)
  {
    var words = PanelGroups.Words(_query);
    var hits = ids.Where(id => PanelGroups.Matches(words, id, SafeName(id), GroupOf(id))).ToArray();
    if (hits.Length == 0)
    {
      Wrap(_body!, $"No piece found for \"{_query}\".", Muted);
      return;
    }
    Wrap(_body!, hits.Length > MaxFound ? $"{hits.Length} pieces found; the first {MaxFound} show. Type more to narrow it." : $"{hits.Length} found:", Muted);
    var shown = 0;
    foreach (var group in Groups(hits))
    {
      foreach (var sub in group.GroupBy(id => string.Join(" / ", PanelGroups.PathOf(group.Key, id))).OrderBy(g => g.Key, StringComparer.Ordinal))
      {
        if (shown >= MaxFound)
        {
          return;
        }
        var list = sub.Take(MaxFound - shown).ToArray();
        shown += list.Length;
        var t = Label(Row(_body!, 20), Heading(group.Key) + (sub.Key != "" ? " / " + sub.Key : ""), 12, Gold);
        t.fontStyle = FontStyles.UpperCase;
        PieceRows(list, 12);
      }
    }
  }

  /// <summary>A text box (as DoW4 Painter's Ui.Field), made while inactive so it never runs without its parts.</summary>
  static TMP_InputField Field(RectTransform parent, string placeholder, int limit)
  {
    var go = new GameObject("Armoury Search");
    go.SetActive(false);
    go.transform.SetParent(parent, false);
    var box = Add<RectTransform>(go);
    var bg = Add<Image>(go);
    bg.color = new Color(0.08f, 0.08f, 0.09f, 1f);
    Frame(go, LineColor);
    var area = Node("Text Area", box);
    area.anchorMin = Vector2.zero;
    area.anchorMax = Vector2.one;
    area.offsetMin = new Vector2(8, 1);
    area.offsetMax = new Vector2(-8, -1);
    Add<RectMask2D>(area.gameObject);
    var hint = Label(area, placeholder, 13, Muted);
    hint.fontStyle = FontStyles.Italic;
    Stretch(hint.rectTransform);
    var text = Label(area, "", 14, TextColor);
    text.overflowMode = TextOverflowModes.Overflow;
    Stretch(text.rectTransform);
    var input = Add<TMP_InputField>(go);
    input.textViewport = area;
    input.textComponent = text;
    input.placeholder = hint;
    input.targetGraphic = bg;
    input.characterLimit = limit;
    Flex(go);
    go.SetActive(true);
    return input;
  }

  static bool? _freehand;

  /// <summary>DoW4 Painter's Freehand is loaded (it asks PieceParts.Selected).</summary>
  static bool FreehandLoaded => _freehand ??= AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "DoW4Painter.Freehand");

  static string Cap(string s) => s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..] : s;

  /// <summary>Whether the pieces go with the scheme's codes (null without DoW4 Painter, which carries them).</summary>
  static string? Travel(string scheme) =>
    !Share.Painter ? null
    : Share.TooBig == scheme ? "Too many pieces on this scheme for its codes: codes keep the last set that fit."
    : !Share.Own(scheme) ? "A game scheme: its pieces stay on this PC. Pieces on your own saved schemes go with their scheme codes."
    : "Kept with this scheme: scheme codes you make from it bring the pieces along.";

  static void Controls(string title, (string Label, Action Click)[] buttons)
  {
    var row = Row(_body!, 28);
    var t = Label(row, title, 13, Muted);
    Width(t.gameObject, 44);
    foreach (var (label, click) in buttons)
    {
      Btn(row, label, click, 0, true, title + " " + label);
    }
  }

  // --- Actions ---

  /// <summary>The first piece on show for the controls (not the hood toggle).</summary>
  static string FirstPicked() => Picks.OnShow.Keys.FirstOrDefault(k => !GameParts.IsToggle(k)) ?? "";

  /// <summary>Why the last click did nothing (shown at the top of the panel until the next click), "" none.</summary>
  static string _problem = "";

  static void Problem(string id, Exception e)
  {
    // Picks.Put logged the whole of it, with the step it stopped at
    Plugin.Logger.LogWarning($"Armoury: {id}: {e.Message}");
    _problem = e is NotReadyException ? "The unit is still loading: this goes on by itself in a moment."
      : $"That didn't work ({Mounts.Step}): {e.Message.Split('\n')[0]} Details are in BepInEx/LogOutput.log.";
  }

  /// <summary>A built-in toggle's parts off (its piece on) or on again (the Chaplain's hood, his wing ...).</summary>
  static void ToggleOff(string id)
  {
    _problem = "";
    try
    {
      if (Picks.OnShow.ContainsKey(id))
      {
        Picks.TakeOff(id);
      }
      else
      {
        Picks.PutOn(id);
      }
    }
    catch (Exception e)
    {
      Problem(id, e);
    }
    if (_selected == id || Picks.Find(_selected) == null)
    {
      _selected = FirstPicked();
    }
    Fill();
  }

  /// <summary>The piece of Buzzsnap's clicked before his model was loaded, and the unit it was clicked for.</summary>
  static string _waiting = "", _waitingOn = "";

  /// <summary>The clicked piece goes on once it is read (the same unit still on show), or the wait ends.</summary>
  static void PutWaiting()
  {
    if (_waiting == "" || GameParts.PiecesLoading)
    {
      return;
    }
    var id = _waiting;
    _waiting = "";
    if (Picks.Archetype() == _waitingOn && !Picks.OnShow.ContainsKey(id) && GameParts.Captured(id))
    {
      Toggle(id);
    }
    _dirty = true;
  }

  static void Toggle(string id, bool remove = false)
  {
    // the note of what the last piece took off stays until the next click
    Picks.LastSwap = "";
    _problem = "";
    _waiting = "";
    if (GameParts.IsPiece(id) && !Picks.OnShow.ContainsKey(id) && !GameParts.Ready(id))
    {
      // Buzzsnap's pieces are on their way: this one goes on when they are here (Tick)
      GameParts.WantPieces(true);
      _waiting = id;
      _waitingOn = Picks.Archetype();
      Fill();
      return;
    }
    if (GameParts.Owns(id) && !GameParts.Captured(id) && !Picks.OnShow.ContainsKey(id))
    {
      // not read yet: the group's note says which hero to show
      Fill();
      return;
    }
    try
    {
      if (Picks.OnShow.ContainsKey(id))
      {
        if (remove || id == _selected)
        {
          if (remove)
          {
            Picks.TakeOff(id);
            _selected = FirstPicked();
          }
        }
        else
        {
          _selected = id;
        }
      }
      else
      {
        Picks.PutOn(id);
        _selected = Picks.OnShow.ContainsKey(id) ? id : FirstPicked();
      }
    }
    catch (Exception e)
    {
      Problem(id, e);
    }
    Fill();
  }

  /// <summary>The piece on show for a button made earlier: one built again since (the dev bridge's tangents, Dec 16: a
  /// colour click after it put a second seal on) is found by its pack.</summary>
  static Mounted Now(Mounted m) => Mounts.List.Contains(m) ? m : Picks.Find(m.Pack.Id) ?? m;

  static void Move(Mounted m, Vector3 by)
  {
    m = Now(m);
    m.Offset += by * Step;
    Picks.Changed(m);
  }

  static void Turn(Mounted m, Vector3 by)
  {
    m = Now(m);
    m.Turn += by;
    Picks.Changed(m);
  }

  static void Size(Mounted m, float by)
  {
    m = Now(m);
    m.Scale = Math.Clamp(m.Scale * by, 0.3f, 3f);
    Picks.Changed(m);
    Fill();
  }

  static void Mirror(Mounted m)
  {
    m = Now(m);
    m.Mirror = !m.Mirror;
    Picks.Changed(m);
    Fill();
  }

  /// <summary>Click to place is for pieces that sit on top of the unit (seals, skulls, wings), not for hoods and those that take a
  /// body part's place.</summary>
  static bool Clickable(Pack pack) => pack.Replaces == "" && pack.ReplacesBones.Length == 0 && !pack.Id.StartsWith("hood-");

  static void Reset(Mounted m)
  {
    m = Now(m);
    m.Offset = Vector3.zero;
    m.Turn = Vector3.zero;
    m.Scale = 1f;
    Picks.Changed(m);
    if (!m.Rest && !m.Custom && m.Pack.Replaces != "" && m.MountName.StartsWith("pauldron-", StringComparison.Ordinal))
    {
      // a pad moved before Dec 30: put on again, it faces as in the rest pose
      Rebuild(m, m.MountName, m.PaintAs);
      return;
    }
    Fill();
  }

  static void Rebuild(Mounted m, string mount, string paintAs)
  {
    m = Now(m);
    try
    {
      Picks.Rebuild(m, mount, paintAs);
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning($"Armoury: {m.Pack.Id}: {e.Message}");
    }
    Fill();
  }

  static string ColourLabel(string paintAs) => paintAs == "" || paintAs == Paints.Own ? "own" : "scheme " + paintAs[^1];

  internal static string MountLabel(string mount) => mount == Mounts.Custom ? "Clicked spot" : MountLabels.TryGetValue(mount, out var l) ? l : mount;

  /// <summary>For the place buttons (five fit in a row): "L thigh", "R knee".</summary>
  static string ShortLabel(string mount) => MountLabel(mount).Replace("Left ", "L ").Replace("Right ", "R ");

  static string Nice(string material) => material.Replace('_', ' ');

  /// <summary>A zone's name in the panel: the piece's own word for it (part.json "zone_names"), else its material.</summary>
  static string Zone(Mounted m, string material) => m.Pack.ZoneNames.TryGetValue(material, out var own) ? own : Nice(material);

  /// <summary>The pieces by group, in the panel's order.</summary>
  static IEnumerable<IGrouping<string, string>> Groups(string[] ids) => ids.GroupBy(GroupOf).OrderBy(g => OrderOf(g.Key)).ThenBy(g => g.Key);

  /// <summary>A group's place in the panel: release.json's order, then groups it doesn't name, then Other.</summary>
  static int OrderOf(string group) => Array.IndexOf(GroupOrder, group) is var k && k >= 0 ? k : group == "Other" ? 999 : 500;

  /// <summary>0.4.5 (Dec 23): release.json "optional_files", groups that ship as an optional download of their own (the
  /// main zip leaves them out). Per group: the unit types it goes on ("units", archetype ids; an id also covers those
  /// that start with it and "_", as part.json's) and the stock part its pieces replace ("replaces"), so a unit without
  /// that part (a Rhino) doesn't list it.</summary>
  static readonly Dictionary<string, (string[] Units, string Replaces)> Optional = ReadOptional();

  static string[]? _optionalFor;
  static string[] _optionalMissing = Array.Empty<string>();

  /// <summary>The optional groups with no piece installed that would go on the unit on show. The panel heads each with a
  /// note to download it separately: static text, nothing is checked online (Nexus Mods allows no update checks).</summary>
  static string[] MissingOptional()
  {
    if (Optional.Count == 0)
    {
      return Array.Empty<string>();
    }
    // The installed groups, read again only when the parts folder's listing changes (Picks.Listed keeps its array).
    var listed = Picks.Listed();
    if (!ReferenceEquals(listed, _optionalFor))
    {
      _optionalFor = listed;
      var have = new HashSet<string>(listed.Select(GroupOf), StringComparer.Ordinal);
      _optionalMissing = Optional.Keys.Where(g => !have.Contains(g)).ToArray();
    }
    var archetype = Picks.Archetype();
    if (archetype == "" || _optionalMissing.Length == 0)
    {
      return Array.Empty<string>();
    }
    static bool Is(string a, string u) => a == u || a.StartsWith(u + "_", StringComparison.Ordinal);
    return _optionalMissing.Where(g => Optional[g] is var o
      && (o.Units.Length == 0 || o.Units.Any(u => Is(archetype, u)))
      && (o.Replaces == "" || Mounts.HasReplaced(o.Replaces))).ToArray();
  }

  const string NotInstalled = "Not installed: download it separately on Nexus Mods (optional file on the DoW4 Armoury page).";

  /// <summary>An optional group that isn't installed: its heading in a group row's box, greyed and not a button (nothing
  /// to open), then where to get it.</summary>
  static void MissingRow(string group)
  {
    var head = Row(_body!, 28);
    var box = Node("Missing " + group, head);
    Add<Image>(box.gameObject).color = ButtonColor;
    Frame(box.gameObject, LineColor);
    Flex(box.gameObject);
    var l = Label(box, "   " + Heading(group), 12, Muted);
    l.fontStyle = FontStyles.UpperCase;
    l.rectTransform.anchorMin = Vector2.zero;
    l.rectTransform.anchorMax = Vector2.one;
    l.rectTransform.offsetMin = new Vector2(4, 0);
    l.rectTransform.offsetMax = new Vector2(-4, 0);
    var count = Label(head, "0", 13, Muted);
    count.alignment = TextAlignmentOptions.MidlineRight;
    Width(count.gameObject, 44);
    Wrap(_body!, NotInstalled, Muted);
  }

  static Dictionary<string, (string[] Units, string Replaces)> ReadOptional()
  {
    var o = new Dictionary<string, (string[] Units, string Replaces)>(StringComparer.Ordinal);
    try
    {
      using var s = typeof(Panel).Assembly.GetManifestResourceStream("DoW4.Armoury.release.json");
      if (s == null)
      {
        return o;
      }
      using var doc = System.Text.Json.JsonDocument.Parse(s);
      if (!doc.RootElement.TryGetProperty("optional_files", out var map) || map.ValueKind != System.Text.Json.JsonValueKind.Object)
      {
        return o;
      }
      foreach (var g in map.EnumerateObject())
      {
        var units = g.Value.ValueKind == System.Text.Json.JsonValueKind.Object && g.Value.TryGetProperty("units", out var u)
          && u.ValueKind == System.Text.Json.JsonValueKind.Array
          ? u.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x != "").ToArray()
          : Array.Empty<string>();
        var replaces = g.Value.ValueKind == System.Text.Json.JsonValueKind.Object && g.Value.TryGetProperty("replaces", out var r)
          && r.ValueKind == System.Text.Json.JsonValueKind.String ? r.GetString() ?? "" : "";
        o[g.Name] = (units, replaces);
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Armoury: release.json optional_files not read: " + e.Message);
    }
    return o;
  }

  /// <summary>A group's heading: "(dev)" after a group that isn't in the first public version (none marked when
  /// release.json couldn't be read).</summary>
  static string Heading(string group) => Release.First.Length == 0 || Release.First.Contains(group)
    ? Experimental.Contains(group) ? group + " (Experimental)" : group
    : group + " (dev)";

  /// <summary>The group is in this build's lists: a built-in dev group (GameParts.OrkGroup) isn't offered in a public
  /// build, which has no release.local.json.</summary>
  internal static bool Knows(string group) => Release.First.Contains(group) || Release.Dev.Contains(group);

  /// <summary>0.4.5 (Dec 23, Andreas: "maybe add for public mod version (Experimental) or something like that so ppl can
  /// have them but showing they don't work 100%"): release.json "experimental", public groups whose heading says so.</summary>
  static readonly HashSet<string> Experimental = new(ReadList("release.json", "experimental", false), StringComparer.Ordinal);

  /// <summary>Dev bridge "groups": the headings the panel shows for the unit on show, in order, with their counts.</summary>
  internal static string GroupList() =>
    $"on {(Picks.Archetype() is { Length: > 0 } a ? a : "(none)")}: " + string.Join(" | ", Groups(Picks.Available()).Select(g => (g.Key, $"{Heading(g.Key)} {g.Count()}"))
      .Concat(MissingOptional().Select(g => (g, $"{Heading(g)} not installed"))).OrderBy(x => OrderOf(x.Item1)).ThenBy(x => x.Item1).Select(x => x.Item2));

  static (string[] First, string[] Dev) ReadRelease()
  {
    var first = ReadList("release.json", "first_version", true);
    var dev = ReadList("release.json", "dev_only", false).Concat(ReadList("release.local.json", "dev_only", false))
      .Where(g => !first.Contains(g)).Distinct().ToArray();
    return (first, dev);
  }

  /// <summary>A list of strings from an embedded release file ("release.json" or, in dev builds, "release.local.json").</summary>
  static string[] ReadList(string file, string key, bool required)
  {
    try
    {
      using var s = typeof(Panel).Assembly.GetManifestResourceStream("DoW4.Armoury." + file);
      if (s == null)
      {
        if (required) Plugin.Logger.LogWarning($"Armoury: {file} missing from the DLL: no group marked (dev)");
        return Array.Empty<string>();
      }
      using var doc = System.Text.Json.JsonDocument.Parse(s);
      return doc.RootElement.TryGetProperty(key, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Array
        ? v.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x != "").ToArray()
        : Array.Empty<string>();
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning($"Armoury: {file} not read: " + e.Message);
      return Array.Empty<string>();
    }
  }

  /// <summary>A piece's group: its part.json "group", else from its id.</summary>
  internal static string GroupOf(string id)
  {
    try
    {
      if (Picks.Meta(id).Group is { Length: > 0 } g)
      {
        return g;
      }
    }
    catch
    {
      // a pack that didn't load: by its id
    }
    return id.StartsWith("emblem-sculpted") ? "Sculpted emblems"
      : id.StartsWith("emblem") ? "Emblems"
      : id.StartsWith("wax-seal") || id.StartsWith("purity-seal") ? "Purity Seals"
      : id.StartsWith("weapon") ? "Weapon charms"
      : id.StartsWith("helmet") ? "DoW4 Helmets"
      : id.StartsWith("pauldron") || id.StartsWith("shoulder") ? "Shoulders"
      : id.StartsWith("chest") ? "Chest"
      : id.StartsWith("back") ? "Back"
      : id.StartsWith("belt") ? "Belt"
      : "Other";
  }

  /// <summary>A piece's name inside its group: "Sculpted emblem: cross" -> "Cross", "Cross emblem" -> "Cross".</summary>
  static string ShortName(string name)
  {
    var colon = name.IndexOf(": ", StringComparison.Ordinal);
    if (colon > 0 && colon + 2 < name.Length)
    {
      return Cap(name[(colon + 2)..]);
    }
    return name.EndsWith(" emblem", StringComparison.OrdinalIgnoreCase) ? name[..^" emblem".Length]
      : name.EndsWith(" pauldron", StringComparison.OrdinalIgnoreCase) ? name[..^" pauldron".Length] : name;
  }

  static string SafeName(string id)
  {
    try
    {
      return Picks.Meta(id).Name;
    }
    catch
    {
      return id;
    }
  }

  /// <summary>Dev bridge: clicks the panel's button with that name ("Piece back-banner", "Move Out", "Colours"...).</summary>
  internal static string Press(string name)
  {
    if (_root == null || _root.WasCollected || !_root.activeSelf)
    {
      return "panel not on screen";
    }
    foreach (var c in _root.GetComponentsInChildren(Il2CppType.Of<Button>(), false))
    {
      var b = c.Cast<Button>();
      if (b.gameObject.name.Equals("Armoury " + name, StringComparison.OrdinalIgnoreCase))
      {
        b.onClick.Invoke();
        return "pressed " + name;
      }
    }
    return "no button " + name;
  }

  internal static string Describe()
  {
    if (_root == null || _root.WasCollected)
    {
      return "panel not built";
    }
    var names = new List<string>();
    foreach (var c in _root.GetComponentsInChildren(Il2CppType.Of<Button>(), false))
    {
      names.Add(c.Cast<Button>().gameObject.name.Replace("Armoury ", ""));
    }
    var picked = Picked;
    return $"panel {(_root.activeSelf ? "shown" : "hidden")}, key {Picks.Key}, on show [{string.Join(", ", Picks.OnShow.Select(kv => kv.Key + (kv.Value.Under != null ? " (under " + kv.Value.Under + ")" : "")))}], picked {_selected}"
      + $", open [{string.Join(" / ", OpenPath)}], search '{_query}'" + (Picks.LastSwap != "" ? $", last swap: {Picks.LastSwap}" : "")
      + (picked != null ? $" ({picked.MountName} on {picked.Bone.name})" : "") + $", placing {Attach.Placing}; buttons: {string.Join(" | ", names)}";
  }

  // --- Unity UI pieces (as DoW4 Painter's Ui.cs) ---

  /// <summary>The font most labels on screen have. Not TextMesh Pro's stock font (Liberation Sans), which a label without a font of its
  /// own gets: the first label found was sometimes one of those (Dec 31), and the panels came up in it. Null while there are only
  /// those: asked again later.</summary>
  static TMP_FontAsset? GameFont()
  {
    var seen = new Dictionary<IntPtr, (TMP_FontAsset Font, int Count)>();
    foreach (var obj in Object.FindObjectsByType(Il2CppType.Of<TMP_Text>(), FindObjectsSortMode.None))
    {
      var t = obj.Cast<TMP_Text>();
      if (t.isActiveAndEnabled && t.font is { } f && !f.name.StartsWith("Liberation", StringComparison.Ordinal))
      {
        seen[f.Pointer] = (f, seen.TryGetValue(f.Pointer, out var had) ? had.Count + 1 : 1);
      }
    }
    return seen.Count == 0 ? null : seen.Values.OrderByDescending(x => x.Count).First().Font;
  }

  internal static T Add<T>(GameObject go) where T : Component => go.AddComponent(Il2CppType.Of<T>()).Cast<T>();

  internal static RectTransform Node(string name, Transform parent)
  {
    var go = new GameObject(name);
    go.transform.SetParent(parent, false);
    return Add<RectTransform>(go);
  }

  static RectTransform Row(RectTransform parent, float height)
  {
    var r = Node("Row", parent);
    var h = Add<HorizontalLayoutGroup>(r.gameObject);
    h.spacing = 6;
    h.childControlWidth = true;
    h.childControlHeight = true;
    h.childForceExpandWidth = false;
    h.childForceExpandHeight = true;
    Height(r.gameObject, height);
    return r;
  }

  static void Spacer(RectTransform parent) => Flex(Node("Space", parent).gameObject);

  static void Spacer(RectTransform parent, float width) => Width(Node("Space", parent).gameObject, width);

  static void Line(RectTransform parent)
  {
    var l = Node("Line", parent);
    Add<Image>(l.gameObject).color = LineColor;
    Height(l.gameObject, 1);
  }

  static void Frame(GameObject go, Color color)
  {
    var o = Add<Outline>(go);
    o.effectColor = color;
    o.effectDistance = new Vector2(1, -1);
  }

  static TextMeshProUGUI Label(RectTransform parent, string text, float size, Color color)
  {
    var r = Node("Text", parent);
    var t = Add<TextMeshProUGUI>(r.gameObject);
    if (_font != null)
    {
      t.font = _font;
    }
    t.fontSize = size;
    t.color = color;
    t.alignment = TextAlignmentOptions.MidlineLeft;
    t.enableWordWrapping = false;
    t.overflowMode = TextOverflowModes.Ellipsis;
    t.raycastTarget = false;
    t.text = text;
    return t;
  }

  static void Caption(RectTransform parent, string text)
  {
    var t = Label(parent, text, 14, Muted);
    t.fontStyle = FontStyles.UpperCase;
    Height(t.gameObject, 17);
  }

  /// <summary>A note over several lines.</summary>
  static void Wrap(RectTransform parent, string text, Color color)
  {
    var t = Label(parent, text, 13, color);
    t.enableWordWrapping = true;
    t.overflowMode = TextOverflowModes.Overflow;
  }

  static (Image Img, TextMeshProUGUI Label) Btn(RectTransform parent, string text, Action click, float width, bool small, string? name = null)
  {
    var r = Node("Armoury " + (name ?? text), parent);
    var img = Add<Image>(r.gameObject);
    img.color = ButtonColor;
    Frame(r.gameObject, LineColor);
    var b = Add<Button>(r.gameObject);
    b.targetGraphic = img;
    var c = b.colors;
    c.normalColor = Color.white;
    c.highlightedColor = new Color(1.8f, 1.6f, 1.25f, 1f);
    c.pressedColor = new Color(0.8f, 0.7f, 0.5f, 1f);
    c.selectedColor = Color.white;
    b.colors = c;
    b.onClick.AddListener((UnityEngine.Events.UnityAction)(() =>
    {
      Mix.Touch();
      click();
    }));
    var label = Label(r, text, small ? 12 : 15, TextColor);
    label.alignment = TextAlignmentOptions.Center;
    label.fontStyle = FontStyles.UpperCase;
    label.rectTransform.anchorMin = Vector2.zero;
    label.rectTransform.anchorMax = Vector2.one;
    label.rectTransform.offsetMin = new Vector2(4, 0);
    label.rectTransform.offsetMax = new Vector2(-4, 0);
    if (width > 0)
    {
      Width(r.gameObject, width);
    }
    else
    {
      Flex(r.gameObject);
    }
    return (img, label);
  }

  static LayoutElement Layout(GameObject go)
  {
    var found = go.GetComponent(Il2CppType.Of<LayoutElement>());
    return found != null ? found.Cast<LayoutElement>() : Add<LayoutElement>(go);
  }

  static void Height(GameObject go, float h)
  {
    var l = Layout(go);
    l.preferredHeight = h;
    l.minHeight = h;
    l.flexibleHeight = 0;
  }

  static void Width(GameObject go, float w)
  {
    var l = Layout(go);
    l.preferredWidth = w;
    l.minWidth = w;
    l.flexibleWidth = 0;
  }

  static void Flex(GameObject go) => Layout(go).flexibleWidth = 1;
}
