using Assets.Code.UI.com.kingart.dow.ui.ViewModels;
using KingArt.BattleLib.Config;

namespace DoW4.Armoury;

/// <summary>
/// Dec 28 (Andreas: "make sure everything is as compatible as humanly possible"): armies whose models another mod draws
/// over the game's units. narfman0's DoW4 Factions (T'au and others) hides a stock unit and stands its own model there.
/// The hidden unit still has its stock type ("adm_skiranger") and, in battle, the
/// stock army's scheme, so our pieces went on a body nobody sees. That mod is looked up by name and is optional.
/// </summary>
internal static class Others
{
  static bool _looked;
  static Func<int, object?>? _forSlot;
  static Func<Faction, object?>? _forFaction;

  static void Look()
  {
    if (_looked)
    {
      return;
    }
    _looked = true;
    try
    {
      var packs = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "DoW4Factions")?.GetType("DoW4Factions.Packs");
      if (packs == null)
      {
        return;
      }
      _forSlot = packs.GetMethod("ForSlot", new[] { typeof(int) })?.CreateDelegate<Func<int, object?>>();
      _forFaction = packs.GetMethod("ForFaction", new[] { typeof(Faction) })?.CreateDelegate<Func<Faction, object?>>();
      Plugin.Logger.LogInfo($"Armoury: DoW4 Factions found: its armies stay without pieces (battle {(_forSlot != null ? "yes" : "no")}, Painter {(_forFaction != null ? "yes" : "no")})");
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Armoury: DoW4 Factions not read: " + e.Message);
    }
  }

  /// <summary>The entity belongs to an army that mod draws.</summary>
  internal static bool InBattle(int entity)
  {
    Look();
    if (_forSlot == null)
    {
      return false;
    }
    try
    {
      return _forSlot((int)KingArt.Entities.PuppetFactory.Instance.EntityService.GetBattleSlotId(entity)) != null;
    }
    catch (Exception)
    {
      return false;
    }
  }

  /// <summary>The Painter shows such an army's entry (or one a mod marks "(Space)").</summary>
  internal static bool InPainter()
  {
    Look();
    try
    {
      if (PainterHooks.Painter is not { } vm)
      {
        return false;
      }
      return vm.SelectedFaction?.Text?.EndsWith("(Space)", StringComparison.Ordinal) == true
        || _forFaction != null && _forFaction(vm.CurrentFaction) != null;
    }
    catch (Exception)
    {
      return false;
    }
  }
}
