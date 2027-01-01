namespace DoW4.Armoury;

/// <summary>For other mods, called by name (DoW4 Copy Scheme does): what the Armoury knows about a scheme.</summary>
public static class SchemeApi
{
  /// <summary>Gives one of your schemes the pieces another one wears, with what a battle needs to show them. Pieces the
  /// target had go. Returns the number of unit types with pieces; -1: the target isn't one of your saved schemes.</summary>
  public static int CopyPieces(string from, string to)
  {
    if (string.IsNullOrEmpty(from) || from == to || !Share.Own(to))
    {
      return -1;
    }
    var pieces = Picks.Snapshot(from);
    if (!Picks.Restore(to, pieces))
    {
      return 0;
    }
    BattleRecipes.Copy(from, to);
    return Picks.Of(to).Keys.Select(k => k.Split('|')[0]).Distinct().Count();
  }
}
