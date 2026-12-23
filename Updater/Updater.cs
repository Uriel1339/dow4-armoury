using BepInEx;
using BepInEx.Preloader.Core.Patching;

namespace DoW4.Armoury.Updater;

/// <summary>
/// Runs before the game loads its plugins. With AutoUpdate on (the default) it checks GitHub at most every CheckHours
/// for a newer DoW4 Armoury and installs its code (<see cref="UpdateCheck"/>), so the game starts on the new version.
/// The pieces come from Nexus Mods only: the check notes which pack set the latest release goes with, and the Armoury
/// panel says when there are newer pieces (PackNotice.cs). It never stops the game from starting: a failure is logged
/// and the installed version runs. A copy of DoW4 Painter's updater (DoW4Painter.Updater).
/// Settings: BepInEx/config/com.dow4painter.armoury.updater.cfg.
/// </summary>
[PatcherPluginInfo("com.dow4painter.armoury.updater", "DoW4 Armoury Updater", "0.4.2")]
public class Updater : BasePatcher
{
  public override void Initialize()
  {
    var on = Config.Bind("Updates", "AutoUpdate", true,
      "Before the game starts, check GitHub for a newer DoW4 Armoury and install its code (new pieces come from Nexus Mods; the Armoury panel says when there are some). Set to false to update by hand from Nexus Mods.");
    var hours = Config.Bind("Updates", "CheckHours", 6, "Hours between update checks.");
    if (!on.Value)
    {
      Log.LogInfo("Auto-update is off");
      return;
    }
    var cache = Path.Combine(Paths.BepInExRootPath, "cache");
    // The packs file's name is PackNotice.LatestFile in the plugin.
    UpdateCheck.Run(Paths.GameRootPath, Path.Combine(cache, "dow4-armoury-update-check.txt"), Path.Combine(cache, "dow4-armoury-packs-latest.txt"),
      TimeSpan.FromHours(Math.Max(1, hours.Value)), Log.LogInfo, Log.LogWarning);
  }
}
