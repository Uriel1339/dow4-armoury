using System.Reflection;
using Assets.Code.ArmyPainter.Input;
using HarmonyLib;
using UnityEngine;

namespace DoW4.Armoury;

/// <summary>
/// Ctrl+Z and Ctrl+Y (or Ctrl+Shift+Z) for the Armoury's pieces (Andreas, Dec 26: "armoury specific stuff should be
/// standalone AND compatible with dow4painter"): put on, taken off, moved, turned, sized and coloured pieces of the scheme
/// on show, on every unit type. Steps are PieceParts.EditSnapshot texts, looked at after a click or key press.
/// While DoW4 Painter's shared history is on (a scheme being edited, DoW4Painter.InGame.SharedHistory) it holds the pieces
/// too and this one only follows along. Without it the game's own Ctrl+Z still works on the scheme: whichever changed
/// last, the pieces or the scheme, is what a Ctrl+Z takes back.
/// </summary>
[HarmonyPatch]
internal static class PieceUndo
{
  const int MaxSteps = 60;

  static readonly List<string> Steps = new();
  static int _at = -1;
  static string _scheme = "";
  static float _checkAt = -1f, _lateAt = -1f;
  static bool _z, _y;
  static int _tookFrame = -10;
  static string _said = "";
  static float _saidUntil = -1f;
  // The game's newest snapshot of the scheme, and when it and the pieces last changed.
  static IntPtr _gameTop;
  static float _gameAt = -1f, _piecesAt = -1f;

  internal static int UndoCount => Math.Max(0, _at);
  internal static int RedoCount => Math.Max(0, Steps.Count - 1 - _at);

  static bool OursLast => _at > 0 && _piecesAt >= _gameAt;

  /// <summary>The game's Ctrl+Z: not when the pieces changed last (theirs is taken back then).</summary>
  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterInputManager), nameof(ArmyPainterInputManager.RevertChanges))]
  static bool Reverting(ref bool __result)
  {
    if (!SceneHooks.PainterOpen || Shared.On || !OursLast && Time.frameCount - _tookFrame > 2)
    {
      return true;
    }
    __result = true;
    return false;
  }

  /// <summary>Every frame (Driver.Update).</summary>
  internal static void Tick()
  {
    if (_saidUntil >= 0f && Time.unscaledTime >= _saidUntil)
    {
      _saidUntil = -1f;
      if (Attach.Status == _said)
      {
        Attach.Status = "";
        Panel.Refresh();
      }
    }
    var scheme = SceneHooks.PainterOpen ? Picks.SchemeId() : "";
    if (scheme == "")
    {
      Steps.Clear();
      _at = -1;
      _scheme = "";
      return;
    }
    if (scheme != _scheme || Shared.On || _at < 0)
    {
      // Another scheme, or the shared history has them: what is there now is where our own steps start. Read again when
      // the shared history lets go.
      if (scheme != _scheme || Steps.Count != 0 || !Shared.On)
      {
        Steps.Clear();
        _at = -1;
        _scheme = scheme;
        if (!Shared.On)
        {
          Steps.Add(PieceParts.EditSnapshot(scheme));
          _at = 0;
        }
      }
      return;
    }
    var now = Time.unscaledTime;
    var top = Mounts.Scene?.ArmyPainterInputSystem?._revertUtil?._schemeSnapshots is { Count: > 0 } list ? list[0]?.SnapShot?.Pointer ?? IntPtr.Zero : IntPtr.Zero;
    if (top != _gameTop)
    {
      _gameTop = top;
      _gameAt = now;
    }
    var focused = Win.GameFocused();
    var ctrl = Win.KeyHeld(0x11);
    var held = focused && Win.KeyHeld(0x01);
    if (held)
    {
      _checkAt = now + 0.2f;
      _lateAt = now + 1f;
    }
    if (!held && (_checkAt >= 0f && now >= _checkAt || _lateAt >= 0f && now >= _lateAt))
    {
      if (now >= _checkAt)
      {
        _checkAt = -1f;
      }
      if (now >= _lateAt)
      {
        _lateAt = -1f;
      }
      Look();
    }
    bool z = Win.KeyHeld(0x5A), y = Win.KeyHeld(0x59);
    if (focused && ctrl && !held && !Typing())
    {
      var redo = z && !_z && Win.KeyHeld(0x10) || y && !_y;
      if (redo ? RedoCount > 0 : z && !_z && OursLast)
      {
        Say(redo ? Redo() : Undo());
      }
    }
    _z = z;
    _y = y;
  }

  /// <summary>A text field has the keyboard (the panel's search, a scheme name).</summary>
  static bool Typing()
  {
    if (Panel.Typing)
    {
      return true;
    }
    var go = UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject;
    var input = go == null ? null : go.GetComponent<TMPro.TMP_InputField>();
    return input != null && input.isFocused;
  }

  /// <summary>The pieces against the last step: a difference is a new one.</summary>
  internal static void Look()
  {
    if (_at < 0)
    {
      return;
    }
    var text = PieceParts.EditSnapshot(_scheme);
    if (text == Steps[_at])
    {
      return;
    }
    Steps.RemoveRange(_at + 1, Steps.Count - _at - 1);
    Steps.Add(text);
    if (Steps.Count > MaxSteps)
    {
      Steps.RemoveAt(0);
    }
    _at = Steps.Count - 1;
    _piecesAt = Time.unscaledTime;
  }

  internal static string Undo()
  {
    if (Shared.On)
    {
      return Shared.Step(false);
    }
    Look();
    return _at > 0 && Go(_at - 1) ? $"Undone ({UndoCount} more)" : "Nothing to undo";
  }

  internal static string Redo()
  {
    if (Shared.On)
    {
      return Shared.Step(true);
    }
    Look();
    return _at >= 0 && _at < Steps.Count - 1 && Go(_at + 1) ? $"Redone ({RedoCount} more)" : "Nothing to redo";
  }

  static bool Go(int to)
  {
    if (!PieceParts.EditRestore(_scheme, Steps[to]))
    {
      return false;
    }
    _at = to;
    _tookFrame = Time.frameCount;
    // The text as the restore left it, so the next look finds no difference of its own.
    Steps[to] = PieceParts.EditSnapshot(_scheme);
    Panel.Refresh();
    return true;
  }

  static void Say(string line)
  {
    Attach.Status = _said = line;
    _saidUntil = Time.unscaledTime + 4f;
    Panel.Refresh();
  }

  /// <summary>For the dev bridge.</summary>
  internal static string State() =>
    $"pieces of {_scheme}: step {_at} of {Steps.Count - 1}, {(Shared.On ? "DoW4 Painter's shared history has them" : "own history")}, last changed: {(OursLast ? "pieces" : "the scheme, or nothing")}\n"
    + string.Join("\n", Steps.Select((s, i) => $"  {(i == _at ? ">" : " ")} {i} {s.Length} chars"));

  /// <summary>DoW4 Painter's shared history, by name: optional.</summary>
  static class Shared
  {
    static bool _looked;
    static Func<bool>? _on;
    static Func<string>? _undo, _redo;

    internal static bool On
    {
      get
      {
        if (!_looked)
        {
          _looked = true;
          var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("DoW4Painter.InGame.SharedHistory")).FirstOrDefault(t => t != null);
          _on = type?.GetProperty("On", BindingFlags.Public | BindingFlags.Static)?.GetGetMethod()?.CreateDelegate<Func<bool>>();
          _undo = type?.GetMethod("Undo")?.CreateDelegate<Func<string>>();
          _redo = type?.GetMethod("Redo")?.CreateDelegate<Func<string>>();
        }
        return _on?.Invoke() == true;
      }
    }

    internal static string Step(bool redo) => (redo ? _redo : _undo)?.Invoke() ?? "";
  }
}
