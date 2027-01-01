using TMPro;

namespace DoW4.Armoury;

/// <summary>The panel's mixed helmets rows (Mix): the switch, the helmets of the squad's mix, a random set.</summary>
internal static partial class Panel
{
  /// <summary>Helmets a random mix gets: a squad of five.</summary>
  const int RandomHelmets = 5;

  /// <summary>Units of one model: nothing to mix.</summary>
  static readonly string[] Heroes = { "spm_chaplain", "spm_librarian", "spm_phoboscpt", "spm_terminatorcpt", "spm_primarch" };

  static bool IsHelmetGroup(string group) => group.Contains("helmet", StringComparison.OrdinalIgnoreCase);

  /// <summary>On the model, or one of its squad's mixed helmets.</summary>
  static bool IsOn(string id) => Picks.OnShow.ContainsKey(id) || Picks.MixCarrier() is { } c && c.Mix!.Any(p => p.Under == null && p.Pack == id);

  /// <summary>The pieces a random mix takes: the open helmet group's (its open sub-group's), else those of the group the
  /// helmet on show is from, else the first helmet group's. Null when no group has two.</summary>
  static (string Name, string[] Ids)? RandomFrom(string[] ids)
  {
    var groups = Groups(ids).Where(g => IsHelmetGroup(g.Key)).ToDictionary(g => g.Key, g => g.ToArray());
    if (OpenPath.Count > 0 && groups.TryGetValue(OpenPath[0], out var open))
    {
      var name = Heading(OpenPath[0]);
      for (var level = 1; PanelGroups.Split(OpenPath[0], open, level, id => ShortName(SafeName(id))) is { } subs && OpenPath.Count > level; level++)
      {
        var key = OpenPath[level];
        if (subs.Where(s => s.Key == key).Select(s => s.Ids).FirstOrDefault() is not { Length: > 1 } sub)
        {
          break;
        }
        open = sub;
        name = key;
      }
      if (open.Length > 1)
      {
        return (name, open);
      }
    }
    var worn = Picks.MixCarrier()?.Pack ?? Picks.OnShow.Keys.FirstOrDefault(k => IsHelmetGroup(GroupOf(k)));
    if (worn != null && worn != Mix.Standard && groups.TryGetValue(GroupOf(worn), out var own) && own.Length > 1)
    {
      return (Heading(GroupOf(worn)), own);
    }
    return groups.Where(g => g.Value.Length > 1).OrderBy(g => OrderOf(g.Key)).Select(g => ((string, string[])?)(Heading(g.Key), g.Value)).FirstOrDefault();
  }

  static void MixRows(string[] ids)
  {
    var unit = Picks.Archetype();
    var carrier = Picks.MixCarrier();
    // (a unit of one model has nothing to mix; the crest goes on any unit, a Dreadnought too: it takes a helmet that covers a head)
    if (carrier == null && (!Picks.IsSquad(unit) || !ids.Any(id => IsHelmetGroup(GroupOf(id)) && Picks.Covers(id))))
    {
      return;
    }
    var on = Picks.MixOn;
    var head = Row(_body!, 28);
    Btn(head, on ? "Mixed helmets: on" : "Mixed helmets: off", () => MixDo(() =>
    {
      if (Picks.MixOn)
      {
        Picks.EndMix();
      }
      else
      {
        Picks.StartMix();
      }
    }), 0, true, "Mix").Label.color = on ? Gold : TextColor;
    if (!on)
    {
      return;
    }
    if (carrier == null)
    {
      Wrap(_body!, "Click helmets in the groups below, one after the other. In battles each model of a squad wears one of them.", Muted);
    }
    else
    {
      foreach (var h in Mix.Helmets(carrier))
      {
        var pack = h.Pack;
        var row = Row(_body!, 26);
        var shown = pack == carrier.Pack;
        var (_, name) = Btn(row, pack == Mix.Standard ? "Standard helmet" : SafeName(pack), () => MixDo(() =>
        {
          Mix.Look(Picks.Key, pack);
          Picks.ShowHelmet(pack);
        }), 0, true, "Mix show " + pack);
        name.alignment = TextAlignmentOptions.MidlineLeft;
        name.fontStyle = FontStyles.Normal;
        name.color = shown ? Gold : TextColor;
        Btn(row, "Remove", () => MixDo(() => Picks.RemoveHelmet(pack)), 80, true, "Mix off " + pack);
      }
    }
    if (carrier != null && carrier.Mix!.All(p => p.Pack != Mix.Standard))
    {
      Btn(Row(_body!, 28), "+ Standard helmet", () => MixDo(() => Picks.AddHelmet(Mix.Standard, carrier)), 0, true, "Mix standard");
    }
    if (RandomFrom(ids) is { } from)
    {
      Btn(Row(_body!, 28), $"Random {Math.Min(RandomHelmets, from.Ids.Length)}: {from.Name}", () => MixDo(() => Picks.RandomMix(from.Ids, RandomHelmets)), 0, true, "Mix random");
    }
    ListRows(carrier, unit);
    if (Mix.Trying != "")
    {
      Wrap(_body!, Mix.Trying, Gold);
    }
    else if (carrier != null)
    {
      Wrap(_body!, "In battles each model of a squad wears one of these. A click on a name shows that helmet here, a click on another helmet below adds it."
        + (Picks.Reach == Picks.Scope.Unit && Picks.Variants().Any(Picks.IsSergeant) ? " The sergeant wears them too. For him alone pick Sergeants above, for the others Troopers." : ""), Muted);
    }
  }

  // --- Saved lists ---

  /// <summary>The box a list's name is typed in, null while none is being named; its text survives the rows being made again.</summary>
  static TMP_InputField? _listField;
  static bool _naming;
  static string _listName = "";
  /// <summary>The list whose Delete was clicked once.</summary>
  static string _dropList = "";

  /// <summary>Before the rows go: what was typed so far, and whether the box had the keyboard.</summary>
  static bool KeepName()
  {
    if (_listField == null || _listField.WasCollected)
    {
      return false;
    }
    _listName = _listField.text ?? "";
    var had = _listField.isFocused;
    _listField = null;
    return had;
  }

  static string SchemeTitle()
  {
    try
    {
      return PainterHooks.Painter?.SelectedPreset?.SchemeData?.Title ?? "";
    }
    catch (Exception)
    {
      return "";
    }
  }

  static void ListRows(Pick? carrier, string unit)
  {
    var lists = HelmetLists.All;
    var focus = _nameFocus;
    _nameFocus = false;
    if (carrier != null && Mix.Helmets(carrier).Count > 1)
    {
      if (!_naming)
      {
        Btn(Row(_body!, 28), "Save as list", () =>
        {
          _naming = true;
          _nameFocus = true;
          _listName = HelmetLists.FreeName(SchemeTitle());
          Fill();
        }, 0, true, "List save");
      }
      else
      {
        var row = Row(_body!, 30);
        _listField = Field(row, "List name", HelmetLists.NameLength);
        _listField.text = _listName;
        Btn(row, "Save", () => MixDo(() =>
        {
          KeepName();
          if (_listName.Trim() != "" && Picks.MixCarrier() is { } now)
          {
            HelmetLists.Add(_listName, now, unit);
            _naming = false;
          }
        }), 56, true, "List name save");
        Btn(row, "Cancel", () =>
        {
          _naming = false;
          _listField = null;
          Fill();
        }, 64, true, "List name cancel");
        if (focus)
        {
          UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(_listField.gameObject);
          _listField.ActivateInputField();
        }
      }
    }
    else
    {
      _naming = false;
    }
    if (lists.Count == 0)
    {
      return;
    }
    Label(Row(_body!, 18), "Saved lists", 13, Muted);
    foreach (var l in lists)
    {
      var list = l;
      var row = Row(_body!, 26);
      var (_, name) = Btn(row, $"{list.Name} ({list.Count})", () => MixDo(() => Picks.UseList(list)), 0, true, "List use " + list.Name);
      name.alignment = TextAlignmentOptions.MidlineLeft;
      name.fontStyle = FontStyles.Normal;
      Btn(row, "All squads", () => MixDo(() => Picks.UseListOnAll(list)), 84, true, "List all " + list.Name);
      var sure = _dropList == list.Name;
      Btn(row, sure ? "Sure?" : "Delete", () =>
      {
        if (_dropList == list.Name)
        {
          HelmetLists.Delete(list);
          _dropList = "";
        }
        else
        {
          _dropList = list.Name;
        }
        Fill();
      }, 60, true, "List drop " + list.Name).Label.color = sure ? Gold : TextColor;
    }
    Wrap(_body!, "Click a name to put the list on this unit, or All squads for every squad of this scheme. Lists work in all your schemes. Colours stay with each scheme.", Muted);
    if (Picks.Unmeasured() is { Count: > 0 } units)
    {
      Wrap(_body!, $"Show these once here before a battle, so their helmets sit right: {string.Join(", ", units)}.", Gold);
    }
  }

  static bool _nameFocus;

  /// <summary>A click in these rows: what it does, then the controls on the helmet on show.</summary>
  static void MixDo(Action act)
  {
    _problem = "";
    _waiting = "";
    _dropList = "";
    Picks.LastSwap = "";
    try
    {
      act();
    }
    catch (Exception e)
    {
      Problem("mixed helmets", e);
    }
    PaintOnly = "";
    _selected = Picks.MixCarrier() is { } c && c.Pack != Mix.Standard ? c.Pack : FirstPicked();
    Fill();
  }
}
