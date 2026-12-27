namespace DoW4.Armoury;

/// <summary>
/// The unit type a model counts as. The game's archetype id ("spm_intercessor") names it, except for models whose id starts
/// with "csm_" (Chaos Space Marines of the Chaos Rises mod): they use a Space Marine archetype with a body of their own,
/// so they count as a type of their own ("csm_" and the model's name). Pieces made for "spm_" units stay off them;
/// part.json "units" can name them ("csm", or one type).
/// </summary>
internal static class UnitTypes
{
  const string Chaos = "csm_";
  static readonly string[] Leads = { "arch_", "unit_", "vehicle_" };

  /// <summary>An id without the game's leading word ("vehicle_spm_..." is a hero's model).</summary>
  static string Bare(string id)
  {
    foreach (var lead in Leads)
    {
      if (id.StartsWith(lead, StringComparison.OrdinalIgnoreCase))
      {
        return id[lead.Length..];
      }
    }
    return id;
  }

  internal static bool IsChaos(string? id) => !string.IsNullOrEmpty(id) && Bare(id).StartsWith(Chaos, StringComparison.OrdinalIgnoreCase);

  /// <summary>The unit type of a model: its own when one of its ids starts with "csm_", else the archetype.</summary>
  internal static string Of(string archetype, params string?[] ids)
  {
    if (IsChaos(archetype))
    {
      return archetype;
    }
    foreach (var id in ids)
    {
      if (IsChaos(id))
      {
        return Chaos + NameOf(Bare(id!)[Chaos.Length..]);
      }
    }
    return archetype;
  }

  /// <summary>The word after "csm_" ("chaosmarine_boltgun_None_0": chaosmarine), a sergeant's as his squad's.</summary>
  static string NameOf(string rest)
  {
    var n = 0;
    while (n < rest.Length && char.IsLetterOrDigit(rest[n]))
    {
      n++;
    }
    var word = rest[..n].ToLowerInvariant();
    return word.Length > 3 && word.EndsWith("sgt", StringComparison.Ordinal) ? word[..^3] : word;
  }
}
