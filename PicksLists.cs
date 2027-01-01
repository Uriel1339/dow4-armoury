namespace DoW4.Armoury;

/// <summary>A saved helmet list (HelmetLists) put on: the unit on show, or every squad of the scheme.</summary>
internal static partial class Picks
{
  /// <summary>The squads a mix can go on, with the panel's names for them. Units of one model aren't here.</summary>
  static readonly (string Unit, string Name)[] Squads =
  {
    ("spm_intercessor", "Intercessors"), ("spm_asintercessor", "Assault Intercessors"), ("spm_infiltrator", "Infiltrators"), ("spm_eliminator", "Eliminators"),
    ("spm_eradicator", "Eradicators"), ("spm_bladeguard", "Bladeguard"), ("spm_outrider", "Outriders"), ("spm_terminator", "Terminators"),
  };

  internal static bool IsSquad(string archetype) => Squads.Any(s => s.Unit == archetype);

  /// <summary>The list's helmets as a mix for that unit type: those this PC has and that go on it. Null: none does.</summary>
  static Pick? MixOf(HelmetList list, string archetype)
  {
    var mix = new List<Pick>();
    foreach (var h in list.Helmets.Where(p => p.Under == null))
    {
      if (h.Pack != Mix.Standard && (Panel.Hidden.Contains(h.Pack) || !Allowed(h.Pack, archetype)
        || (GameParts.Owns(h.Pack) ? !GameParts.Captured(h.Pack) : !PackFolders.Has(h.Pack))))
      {
        continue;
      }
      if (h.Pack == Mix.Standard || archetype == list.Unit)
      {
        // the places the player gave them on this unit type
        mix.Add(h.Plain());
        mix.AddRange(list.Helmets.Where(p => p.Under == h.Pack).Select(p => p.Plain()));
        continue;
      }
      try
      {
        var made = New(h.Pack, mix, archetype);
        made[0].PaintAs = h.PaintAs;
        // the head the player chose under it, where it goes on this unit type too
        if (made.Count > 1 && list.Helmets.FirstOrDefault(p => p.Under == h.Pack) is { } head && Allowed(head.Pack, archetype))
        {
          made[1].Pack = head.Pack;
          made[1].Mount = head.Mount;
        }
        mix.AddRange(made);
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo($"Armoury: {h.Pack} of the list \"{list.Name}\" left out on {archetype}: {e.Message}");
      }
    }
    if (mix.FirstOrDefault(p => p.Under == null && p.Pack != Mix.Standard) is not { } first)
    {
      return null;
    }
    var carrier = first.Plain();
    carrier.Mix = mix;
    return carrier;
  }

  /// <summary>The list on the unit on show, as far as the scope reaches, in place of its helmets.</summary>
  internal static bool UseList(HelmetList list)
  {
    LastSwap = "";
    _mixFor = "";
    if (MixOf(list, Archetype()) is not { } carrier)
    {
      LastSwap = "None of this list's helmets go on this unit.";
      return false;
    }
    if (MixCarrier() is { } old)
    {
      Leave(old);
    }
    foreach (var p in OnShow.Values.Where(p => p.Under == null && Covers(p.Pack)).ToList())
    {
      TakeOff(p.Pack, false);
    }
    Wear(carrier);
    foreach (var head in carrier.Mix!.Where(p => p.Under == carrier.Pack).Select(p => p.Plain()).ToList())
    {
      Wear(head);
    }
    EnsureHeads();
    Commit(carrier);
    Plugin.Logger.LogInfo($"Armoury: helmet list \"{list.Name}\" on {Key}: {Mix.Helmets(carrier).Count} of {list.Count} helmets");
    return true;
  }

  /// <summary>A pick onto the model on show, or waiting for its pack.</summary>
  static void Wear(Pick p)
  {
    try
    {
      Put(p);
    }
    catch (Exception e)
    {
      if (e is not NotReadyException)
      {
        Plugin.Logger.LogInfo($"Armoury: {p.Pack} waits: {e.Message}");
      }
      Pending.Add(p);
    }
  }

  /// <summary>
  /// The list on every squad of the scheme on show, whatever the scope. A sergeant who has helmets of his own (other ones
  /// than his squad's troopers) keeps them. Units not on show only get their picks: each has to be shown once before
  /// battles know how the helmets sit on it (Unmeasured).
  /// </summary>
  internal static void UseListOnAll(HelmetList list)
  {
    LastSwap = "";
    var scheme = SchemeOf(Key);
    var here = Archetype();
    if (scheme == "")
    {
      return;
    }
    var on = new List<string>();
    foreach (var (unit, name) in Squads)
    {
      var key = scheme + "|" + unit;
      if (unit == here)
      {
        var kept = Variants().Select(v => key + "|" + v).Where(OwnSergeant).ToList();
        var scope = Reach;
        try
        {
          if (!kept.Contains(Key))
          {
            Reach = kept.Count > 0 ? Scope.Troopers : Scope.Unit;
            if (UseList(list))
            {
              on.Add(name);
            }
            continue;
          }
        }
        finally
        {
          Reach = scope;
        }
      }
      if (MixOf(list, unit) is not { } carrier)
      {
        continue;
      }
      var keys = All.Keys.Where(k => k.StartsWith(key + "|", StringComparison.Ordinal)).Concat(unit == here ? Variants().Select(v => key + "|" + v) : Array.Empty<string>())
        .Distinct().Where(k => k != Key && !OwnSergeant(k)).ToList();
      if (unit != here)
      {
        keys.Add(key);
      }
      foreach (var k in keys)
      {
        var wears = k == key ? All.TryGetValue(k, out var l) ? l : All[k] = new List<Pick>() : OwnList(k);
        Dress(wears, carrier);
      }
      on.Add(name);
    }
    Save();
    LastSwap = on.Count == 0 ? "None of this list's helmets go on a squad." : $"\"{list.Name}\" is on {string.Join(", ", on)}.";
  }

  /// <summary>The mix onto a list of picks of a model that isn't on show, in place of its helmets.</summary>
  static void Dress(List<Pick> wears, Pick carrier)
  {
    if (Mix.Of(wears) is { } old)
    {
      wears.RemoveAll(p => p == old || p.Under == old.Pack);
    }
    var gone = Slots.Rivals(carrier.Pack, carrier.Mount, wears.Select(p => (p.Pack, p))).Select(r => r.Id).ToHashSet();
    wears.RemoveAll(p => gone.Contains(p.Pack) || p.Pack == carrier.Pack || p.Under != null && gone.Contains(p.Under) || Covers(p.Pack));
    wears.Add(carrier.Copy());
    if (!wears.Any(p => Slots.IsHead(p.Pack)))
    {
      wears.AddRange(carrier.Mix!.Where(p => p.Under == carrier.Pack).Select(p => p.Plain()));
    }
  }

  /// <summary>A sergeant's model with helmets of its own: other ones than every trooper of its unit wears.</summary>
  static bool OwnSergeant(string key)
  {
    if (UnitOf(key) == key || !IsSergeant(key) || !All.TryGetValue(key, out var own))
    {
      return false;
    }
    static string Helmets(List<Pick> list) => string.Join(",", (Mix.Of(list) is { } c ? Mix.Helmets(c) : list.Where(p => p.Under == null && Covers(p.Pack)))
      .Select(p => p.Pack).OrderBy(p => p, StringComparer.Ordinal));
    var his = Helmets(own);
    var unit = UnitOf(key);
    return his != "" && All.Where(kv => (kv.Key == unit || kv.Key.StartsWith(unit + "|", StringComparison.Ordinal)) && !IsSergeant(kv.Key)).All(kv => Helmets(kv.Value) != his);
  }

  /// <summary>The scheme's squads with a mix some of whose helmets no battle recipe knows yet, by name: the Painter has to
  /// show them once.</summary>
  internal static List<string> Unmeasured()
  {
    var scheme = SchemeOf(Key);
    var here = Archetype();
    return Squads.Where(s => s.Unit != here && All.Where(kv => kv.Key == scheme + "|" + s.Unit || kv.Key.StartsWith(scheme + "|" + s.Unit + "|", StringComparison.Ordinal))
        .Select(kv => Mix.Of(kv.Value)).Any(c => c != null && Mix.Usable(c, s.Unit).Any(h => h.Pack != Mix.Standard && !BattleRecipes.Knows(scheme, s.Unit, Mix.TextOf(h)))))
      .Select(s => s.Name).ToList();
  }
}
