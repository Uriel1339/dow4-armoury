using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DoW4.Armoury;

/// <summary>
/// Dec 23, the panel's search box: while it has the keyboard the game's keyboard (the Input System's, which the camera
/// keys, hotkeys and Esc read) is off, and back on once the box lets go and every key is up (a second at most), the way
/// DoW4 Painter's Freehand text box does it. The box gets its letters through Unity's own text events.
/// </summary>
internal static class TypeGuard
{
  static Keyboard? _blocked;
  static bool _failed;
  static bool _settling;
  static float _settleBy;

  internal static bool Off => _blocked != null;

  internal static void Tick(bool typing)
  {
    if (typing)
    {
      _settling = true;
      _settleBy = Time.unscaledTime + 1f;
      if (_blocked == null && !_failed)
      {
        Block();
      }
      return;
    }
    if (!_settling)
    {
      return;
    }
    if (Time.unscaledTime < _settleBy && AnyKeyHeld())
    {
      return;
    }
    _settling = false;
    Unblock();
  }

  static void Block()
  {
    try
    {
      var kb = Keyboard.current;
      if (kb == null)
      {
        return;
      }
      InputSystem.DisableDevice(kb, false);
      _blocked = kb;
    }
    catch (Exception e)
    {
      _failed = true;
      Plugin.Logger.LogWarning("Armoury: the game's keyboard can't be switched off while typing a search: " + e.Message);
    }
  }

  static void Unblock()
  {
    var kb = _blocked;
    _blocked = null;
    if (kb == null)
    {
      return;
    }
    try
    {
      if (!kb.WasCollected)
      {
        InputSystem.EnableDevice(kb);
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Armoury: the game's keyboard not switched back on: " + e.Message);
    }
  }

  [DllImport("user32.dll")]
  static extern short GetAsyncKeyState(int vk);

  static bool AnyKeyHeld()
  {
    // keyboard keys only (0x01 to 0x06 are the mouse buttons)
    for (var vk = 0x08; vk <= 0xFE; vk++)
    {
      if ((GetAsyncKeyState(vk) & 0x8000) != 0)
      {
        return true;
      }
    }
    return false;
  }
}
