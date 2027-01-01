using System.Text.Json;
using UnityEngine;

namespace DoW4.Armoury;

/// <summary>
/// Mixed helmets (Dec 30, Ragnar120616: "is it possible to have more than one type of helmet for a unit?"): a squad whose
/// troopers wear different helmets. The unit's helmet pick carries a list (Pick.Mix) with every helmet of the mix, itself
/// among them; which of them is the carrier only says what the Painter shows now. In a battle each trooper gets one of the
/// list, shared out evenly in his squad (BattleUnits.Choose). In the Painter each model of the unit shows another one.
/// Everything outside this PC's memory (picks.json, undo steps, scheme codes) has the first helmet as the carrier
/// (<see cref="Canon"/>), so looking at another helmet changes nothing, and an Armoury from before the mix puts the first
/// helmet on every model.
/// </summary>
internal static class Mix
{
  /// <summary>Helmets in one mix: as many as the largest squads have models. Each has its own textures in a battle.</summary>
  internal const int Max = 10;

  /// <summary>The unit's own helmet as a choice (GameParts): nothing put on, nothing hidden.</summary>
  internal const string Standard = "standard-helmet";

  /// <summary>The pick that carries the mix, null without one.</summary>
  internal static Pick? Of(IEnumerable<Pick> list) => list.FirstOrDefault(p => p.Mix is { Count: > 0 });

  /// <summary>The mix's helmets in their order (the heads under open ones left out).</summary>
  internal static List<Pick> Helmets(Pick carrier) => carrier.Mix!.Where(p => p.Under == null).ToList();

  /// <summary>The helmets this PC can put on that unit type (a pack that isn't installed is skipped, not lost).</summary>
  internal static List<Pick> Usable(Pick carrier, string archetype) => Helmets(carrier).Where(p => p.Pack == Standard
    || !Panel.Hidden.Contains(p.Pack) && Picks.Allowed(p.Pack, archetype)
      && (GameParts.Owns(p.Pack) ? GameParts.Captured(p.Pack) : PackFolders.Has(p.Pack))).ToList();

  /// <summary>The heads that belong to the carrier: the ones put under it, and with an open helmet any head on the unit.</summary>
  static List<Pick> Heads(List<Pick> list, Pick carrier) => list.Where(p => p != carrier
    && (p.Under == carrier.Pack || p.Under == null && Slots.NeedsHead(carrier.Pack) != null && Slots.IsHead(p.Pack))).ToList();

  /// <summary>The carrier's own entry (and its head's) as the unit wears it now.</summary>
  internal static void Sync(List<Pick> list)
  {
    if (Of(list) is not { } carrier)
    {
      return;
    }
    var mix = carrier.Mix!;
    var heads = Heads(list, carrier);
    foreach (var h in heads)
    {
      h.Under = carrier.Pack;
    }
    mix.RemoveAll(p => p.Under == carrier.Pack);
    var at = mix.FindIndex(p => p.Under == null && p.Pack == carrier.Pack);
    if (at < 0)
    {
      at = mix.Count;
      mix.Add(carrier.Plain());
    }
    else
    {
      mix[at] = carrier.Plain();
    }
    mix.InsertRange(at + 1, heads.Select(h => h.Plain()));
  }

  /// <summary>The list with that helmet of the mix as the carrier; the list itself when it already is, or there is none.</summary>
  internal static List<Pick> As(List<Pick> list, string pack)
  {
    if (Of(list) is not { } carrier)
    {
      return list;
    }
    Sync(list);
    if (carrier.Pack == pack || carrier.Mix!.FirstOrDefault(p => p.Under == null && p.Pack == pack) is not { } entry)
    {
      return list;
    }
    var heads = Heads(list, carrier);
    var next = entry.Plain();
    next.Mix = carrier.Mix!;
    var o = list.Where(p => p != carrier && !heads.Contains(p)).ToList();
    o.Add(next);
    o.AddRange(carrier.Mix!.Where(p => p.Under == pack).Select(p => p.Plain()));
    return o;
  }

  /// <summary>The same picks whichever helmet is on show: the first one as the carrier, the pieces in a fixed order. A list
  /// without a mix comes back as it is.</summary>
  internal static List<Pick> Canon(List<Pick> list)
  {
    if (Of(list) == null)
    {
      return list;
    }
    var copy = list.Select(p => p.Copy()).ToList();
    copy = As(copy, Helmets(Of(copy)!)[0].Pack);
    var carrier = Of(copy)!;
    var heads = Heads(copy, carrier);
    return copy.Where(p => p != carrier && !heads.Contains(p)).OrderBy(p => p.Pack, StringComparer.Ordinal).Append(carrier).Concat(heads).ToList();
  }

  /// <summary>What one model wears: the list without the mix (its carrier an ordinary pick), the standard helmet as nothing.</summary>
  internal static List<Pick> Plain(List<Pick> list) => Of(list) == null ? list
    : list.Where(p => p.Pack != Standard).Select(p => p.Mix == null ? p : p.Plain()).ToList();

  /// <summary>The packs a list stands for, every helmet of its mix included.</summary>
  internal static IEnumerable<string> Packs(List<Pick> list) =>
    Of(list) is { } c ? list.Where(p => p != c && p.Under == null).Select(p => p.Pack).Concat(Helmets(c).Select(p => p.Pack)) : list.Select(p => p.Pack);

  /// <summary>A helmet's pick as a text (without its part number, which each model gives it): a recipe made for it keeps the
  /// same text.</summary>
  internal static string TextOf(Pick p)
  {
    var c = p.Plain();
    c.N = null;
    return JsonSerializer.Serialize(c);
  }

  // --- The Painter: which helmet a model shows, and each one put on once so battles know how it sits ---

  /// <summary>The helmet the player looked at last, per picks key (this session).</summary>
  static readonly Dictionary<string, string> Looked = new();

  internal static void Look(string key, string pack) => Looked[key] = pack;

  /// <summary>The helmet a model shows when it comes up: the one looked at last, else the unit's models take turns.</summary>
  internal static string Start(string key, Pick carrier, string archetype, int variant)
  {
    var can = Usable(carrier, archetype);
    if (can.Count == 0)
    {
      return carrier.Pack;
    }
    return Looked.TryGetValue(key, out var p) && can.Any(x => x.Pack == p) ? p : can[Math.Max(0, variant) % can.Count].Pack;
  }

  /// <summary>Seconds without a click before helmets are tried on, and how long one may take.</summary>
  const float Quiet = 2.5f, Longest = 9f;
  static float _quietUntil, _turned;
  static string _tryKey = "", _home = "", _toldMissing = "";
  static readonly HashSet<string> Tried = new();

  /// <summary>The panel's line while helmets are tried on, "" otherwise.</summary>
  internal static string Trying = "";

  /// <summary>A click in the panel, or a change: the trying on waits.</summary>
  internal static void Touch() => _quietUntil = Time.unscaledTime + Quiet;

  /// <summary>The mix changed: every helmet may be tried again.</summary>
  internal static void Changed()
  {
    Tried.Clear();
    _turned = Time.unscaledTime;
    Touch();
  }

  /// <summary>
  /// Twice a second in the Painter. A battle puts a helmet on the way the Painter measured it (BattleRecipes), so each helmet of
  /// a mix has to be on the model once. Helmets added with a click have been; the ones of a random mix or a scheme code
  /// haven't: they go on one after the other, then the one on show comes back. True when the model changed.
  /// </summary>
  internal static bool Tick()
  {
    var now = Time.unscaledTime;
    if (Picks.MixCarrier() is not { } carrier || !Plugin.Cfg.InBattle)
    {
      Trying = "";
      _home = "";
      return false;
    }
    if (_tryKey != Picks.Key)
    {
      _tryKey = Picks.Key;
      _home = "";
      Changed();
    }
    var helmets = Usable(carrier, Picks.Archetype());
    var missing = helmets.Where(h => Missing(h)).ToList();
    if (missing.Count == 0 && _home == "")
    {
      Trying = "";
      return false;
    }
    if (now < _quietUntil || Attach.Placing || Win.KeyHeld(0x01) || !Picks.Settled())
    {
      return false;
    }
    if (missing.Any(h => h.Pack == carrier.Pack) && now - _turned < Longest)
    {
      // on now: its recipe comes once it is painted
      return false;
    }
    Tried.Add(carrier.Pack);
    var next = missing.FirstOrDefault(h => !Tried.Contains(h.Pack));
    if (next != null)
    {
      if (next.Pack != Standard && !Picks.Ready(next.Pack))
      {
        return false;
      }
      _home = _home == "" ? carrier.Pack : _home;
      Trying = $"Trying on each helmet once for battles: {helmets.Count - missing.Count + 1} of {helmets.Count}.";
      _turned = now;
      return Picks.ShowHelmet(next.Pack);
    }
    var home = _home;
    _home = "";
    Trying = "";
    if (missing.Count > 0 && $"{Picks.Key}: no place measured yet for {string.Join(", ", missing.Select(m => m.Pack))}" is var text && text != _toldMissing)
    {
      _toldMissing = text;
      Plugin.Logger.LogInfo("Armoury: mixed helmets of " + text);
    }
    return home != "" && Picks.ShowHelmet(home);
  }

  /// <summary>No recipe for that helmet on this unit type yet. With a crest on the helmet's top the whole list counts: the
  /// crest shows on helmets and not on bare heads.</summary>
  static bool Missing(Pick helmet)
  {
    var worn = Picks.Worn();
    var crest = worn.Any(p => p.Mount.StartsWith("helmet-", StringComparison.Ordinal));
    if (!crest)
    {
      return helmet.Pack != Standard && !BattleRecipes.Knows(Picks.SchemeId(), Picks.Archetype(), TextOf(helmet));
    }
    var list = Plain(As(worn.Select(p => p.Copy()).ToList(), helmet.Pack));
    return list.Count > 0 && !BattleRecipes.KnowsList(Picks.SchemeId(), Picks.Archetype(), BattleRecipes.Sig(list));
  }

  /// <summary>Dev bridge "mix".</summary>
  internal static string Describe()
  {
    if (Picks.MixCarrier() is not { } c)
    {
      return $"no mix on {Picks.Key} (mode {(Picks.MixOn ? "on" : "off")})";
    }
    return $"{Picks.Key}: on show {c.Pack}; " + string.Join(", ", Helmets(c).Select(h => h.Pack + (h.N is { } n ? $" #{n}" : "") + (c.Mix!.FirstOrDefault(x => x.Under == h.Pack) is { } head ? $" over {head.Pack}" : "") + (Missing(h) ? " (not measured)" : "")))
      + (Trying != "" ? "; " + Trying : "");
  }
}
