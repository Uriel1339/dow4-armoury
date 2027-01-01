using UnityEngine;

namespace DoW4.Armoury;

/// <summary>Mixed helmets on the unit on show (Mix): turning them on and off, adding, showing and taking out one, a random set.</summary>
internal static partial class Picks
{
  /// <summary>The unit the player turned mixed helmets on for while it had no helmet: the next one clicked starts the mix.</summary>
  static string _mixFor = "";

  /// <summary>Everything the model on show wears: on it, waiting to go on, held back.</summary>
  internal static List<Pick> Worn() => OnShow.Values.Concat(Pending).Concat(Kept).ToList();

  /// <summary>The helmet on show when it is one of a mix.</summary>
  internal static Pick? MixCarrier() => Mix.Of(OnShow.Values.Concat(Pending));

  /// <summary>Clicked helmets join the squad's mix.</summary>
  internal static bool MixOn => MixCarrier() != null || _mixFor != "" && _mixFor == UnitOf(Key);

  /// <summary>The panel's switch: the helmet on show becomes the mix's first; without one the next clicked does.</summary>
  internal static void StartMix()
  {
    var helmet = OnShow.Values.Concat(Pending).Where(p => p.Under == null && Covers(p.Pack)).OrderBy(p => Slots.IsHead(p.Pack)).FirstOrDefault();
    _mixFor = helmet == null ? UnitOf(Key) : "";
    if (helmet == null || helmet.Mix != null)
    {
      return;
    }
    helmet.Mix = new List<Pick> { helmet.Plain() };
    Commit(helmet);
  }

  /// <summary>One helmet for all again: the one on show.</summary>
  internal static void EndMix()
  {
    _mixFor = "";
    if (MixCarrier() is not { } carrier)
    {
      return;
    }
    if (carrier.Pack == Mix.Standard)
    {
      Leave(carrier);
      foreach (var key in Reached())
      {
        DropMix(key);
      }
      Save();
      return;
    }
    carrier.Mix = null;
    Spread(carrier);
    Save();
  }

  /// <summary>The mix off a model that isn't on show.</summary>
  static void DropMix(string key)
  {
    if (Shown(key) is not { } shown || Mix.Of(shown) == null)
    {
      return;
    }
    var list = OwnList(key);
    var old = Mix.Of(list)!;
    list.RemoveAll(p => p == old || p.Under == old.Pack);
    if (list.Count == 0 && !All.ContainsKey(UnitOf(key)))
    {
      All.Remove(key);
    }
  }

  /// <summary>The mix as it is now on every model the scope reaches, and saved.</summary>
  static void Commit(Pick carrier)
  {
    Mix.Look(Key, carrier.Pack);
    Mix.Changed();
    Spread(carrier);
    Save();
  }

  /// <summary>A helmet into the mix (one that is in it already comes on show).</summary>
  internal static void AddHelmet(string packId, Pick carrier)
  {
    LastSwap = "";
    var mix = carrier.Mix!;
    if (mix.Any(p => p.Under == null && p.Pack == packId))
    {
      Mix.Look(Key, packId);
      Mix.Touch();
      ShowHelmet(packId);
      return;
    }
    if (Mix.Helmets(carrier).Count >= Mix.Max)
    {
      LastSwap = $"A mix has at most {Mix.Max} helmets. Remove one first.";
      return;
    }
    var before = carrier.Pack;
    mix.AddRange(New(packId, mix));
    try
    {
      ShowHelmet(packId, true);
    }
    catch
    {
      ShowHelmet(before);
      (MixCarrier() ?? carrier).Mix!.RemoveAll(p => p.Pack == packId && p.Under == null || p.Under == packId);
      Save();
      throw;
    }
    if (MixCarrier() is { } now)
    {
      Commit(now);
    }
  }

  /// <summary>A helmet's pick as a click makes it, and the head under an open one (every model of the unit gets both, also
  /// the ones not on show). Its part number comes when it goes on a model (PartNumbers.Assign): its own, so each helmet of
  /// the mix keeps its own colours (Dec 31; before, all of them had one number and a colour given to one went for all).</summary>
  static List<Pick> New(string packId, List<Pick> mix, string? archetype = null)
  {
    archetype ??= Archetype();
    if (packId == Mix.Standard)
    {
      return new List<Pick> { new() { Pack = packId, Mount = "helmet" } };
    }
    var o = new List<Pick>
    {
      new()
      {
        Pack = packId, Mount = FitMount(packId) is { Length: > 0 } fit && Mounts.Known(fit) ? fit : Get(packId).Mount, Scale = SizeOn(packId, archetype),
      },
    };
    if (HeadUnder(packId, archetype) is { } head)
    {
      if (Ready(head.Pack))
      {
        head.Mount = Get(head.Pack).Mount;
      }
      // the same head under another helmet of the mix has its colours already
      head.N = mix.FirstOrDefault(p => p.Under != null && p.Pack == head.Pack && p.N != null)?.N;
      o.Add(head);
    }
    return o;
  }

  /// <summary>A helmet out of the mix. The last one leaves the unit with its own.</summary>
  internal static void RemoveHelmet(string packId)
  {
    if (MixCarrier() is not { } carrier)
    {
      return;
    }
    var left = Mix.Helmets(carrier).Where(p => p.Pack != packId).ToList();
    if (left.Count == 0 || left.Count == 1 && left[0].Pack == Mix.Standard)
    {
      Leave(carrier);
      foreach (var key in Reached())
      {
        DropMix(key);
      }
      Save();
      return;
    }
    if (carrier.Pack == packId)
    {
      var all = Mix.Helmets(carrier);
      var at = all.FindIndex(p => p.Pack == packId);
      ShowHelmet((at + 1 < all.Count ? all[at + 1] : all[at - 1]).Pack);
      carrier = MixCarrier() ?? carrier;
    }
    carrier.Mix!.RemoveAll(p => p.Pack == packId && p.Under == null || p.Under == packId);
    Commit(carrier);
  }

  /// <summary>A new mix of up to <paramref name="count"/> of these pieces, by chance.</summary>
  internal static void RandomMix(IReadOnlyList<string> from, int count)
  {
    var ids = from.Where(id => !GameParts.Owns(id) || GameParts.Captured(id)).OrderBy(_ => System.Random.Shared.Next()).Take(Math.Clamp(count, 1, Mix.Max)).ToList();
    if (ids.Count == 0)
    {
      return;
    }
    if (MixCarrier() is { } old)
    {
      Leave(old);
    }
    foreach (var p in OnShow.Values.Where(p => p.Under == null && Covers(p.Pack)).ToList())
    {
      TakeOff(p.Pack, false);
    }
    PutOnly(ids[0]);
    LastSwap = "";
    if (OnShow.Values.Concat(Pending).FirstOrDefault(p => p.Pack == ids[0]) is not { } first)
    {
      return;
    }
    var mix = new List<Pick> { first.Plain() };
    mix.AddRange(Worn().Where(p => p.Under == first.Pack).Select(p => p.Plain()));
    foreach (var id in ids.Skip(1))
    {
      try
      {
        mix.AddRange(New(id, mix));
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo($"Armoury: {id} left out of the random mix: {e.Message}");
      }
    }
    first.Mix = mix;
    Commit(first);
    Plugin.Logger.LogInfo($"Armoury: random mix on {Key}: {string.Join(", ", mix.Where(p => p.Under == null).Select(p => p.Pack))}");
  }

  /// <summary>A pick and the head under it off the model on show.</summary>
  static void Leave(Pick pick)
  {
    foreach (var p in Worn().Where(p => p == pick || p.Under == pick.Pack))
    {
      if (OnShow.TryGetValue(p.Pack, out var on) && on == p)
      {
        if (Find(p.Pack) is { } m)
        {
          Mounts.Remove(m);
        }
        OnShow.Remove(p.Pack);
      }
      Pending.Remove(p);
    }
  }

  /// <summary>Another helmet of the mix on the model on show; the others stay in the list. False when it is on already, or not
  /// in the mix. <paramref name="strict"/>: one that can't go on throws (a click), else it waits like any other pick.</summary>
  internal static bool ShowHelmet(string packId, bool strict = false)
  {
    var worn = Worn();
    if (Mix.Of(worn) is not { } carrier || carrier.Pack == packId)
    {
      return false;
    }
    var list = Mix.As(worn, packId);
    if (ReferenceEquals(list, worn))
    {
      return false;
    }
    Leave(carrier);
    foreach (var p in list.Where(p => !worn.Contains(p)))
    {
      try
      {
        Put(p);
      }
      catch (Exception e)
      {
        Pending.Add(p);
        if (strict && e is not NotReadyException)
        {
          throw;
        }
      }
    }
    EnsureHeads();
    var key = All.ContainsKey(Key) || !All.ContainsKey(UnitOf(Key)) ? Key : UnitOf(Key);
    All[key] = Worn();
    return true;
  }
}
