using KingArt.KaosClient.Public;
using KingArt.OnlineServices.ClientApi.SignalR.Data;
using UnityEngine;

namespace DoW4.Armoury;

/// <summary>
/// Which lobby a multiplayer battle came from (Dec 26): battle pieces are for private lobbies only, so the last lobby
/// seen is remembered (the game may leave it while the battle loads). Read once a second outside battles, and only with
/// [Battle] Pieces and [Multiplayer] Armoury on. Anything unclear counts as not private: no lobby seen, a ranked lobby,
/// a matchmaking search within ten minutes before, or a lobby last seen too long ago.
/// </summary>
internal static class BattleLobby
{
  /// <summary>A battle that starts later than this after its lobby was last seen isn't that lobby's.</summary>
  const float Fresh = 300f;
  const float AfterSearch = 600f;

  static float _next, _seenAt = float.NegativeInfinity, _searchAt = float.NegativeInfinity;
  static bool _private;
  static string _what = "no lobby seen";
  static bool _told;

  internal static void Tick()
  {
    if (!Plugin.Cfg.BattlePieces.Value || !Plugin.Cfg.Multiplayer.Value || Time.unscaledTime < _next)
    {
      return;
    }
    _next = Time.unscaledTime + 1f;
    try
    {
      var km = KingArt.GameCore.ServiceLocator.GetService<IKaosManager>();
      if (km == null)
      {
        return;
      }
      if (km.Matchmaking is { MatchmakingStarted: true })
      {
        _searchAt = Time.unscaledTime;
      }
      var lobby = km.Lobby;
      if (lobby == null || !lobby.IsConnected || string.IsNullOrEmpty(lobby.LobbyId) || lobby.Settings is not { } s)
      {
        return;
      }
      var ranked = s.TryCast<LobbySettings>()?.RankName is { Length: > 0 };
      _seenAt = Time.unscaledTime;
      _private = s.Visibility == LobbyVisibility.Private && !ranked;
      _what = $"{s.Visibility}{(ranked ? ", ranked" : "")}";
    }
    catch (Exception e)
    {
      _private = false;
      _what = "lobby not readable: " + e.Message;
      if (!_told)
      {
        _told = true;
        Plugin.Logger.LogInfo("Armoury: battle: " + _what);
      }
    }
  }

  /// <summary>Did this multiplayer battle come from a private lobby? why: what was seen, for the log.</summary>
  internal static bool Private(out string why)
  {
    var now = Time.unscaledTime;
    if (now - _searchAt < AfterSearch)
    {
      why = "a matchmaking search before it";
      return false;
    }
    if (now - _seenAt > Fresh)
    {
      why = "no lobby seen before it";
      return false;
    }
    why = "lobby " + _what;
    return _private;
  }

  /// <summary>The battle is over: the next one needs its own lobby.</summary>
  internal static void Forget()
  {
    _seenAt = _searchAt = float.NegativeInfinity;
    _private = false;
    _what = "no lobby seen";
  }
}
