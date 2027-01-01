using UnityEngine;

namespace DoW4.Armoury;

/// <summary>
/// What a unit's animator holds: every value the game has set, the layers' weights and the state each layer plays.
/// Bringing out a bone builds the animator anew and empties all of it, and the game sends a value only when it changes,
/// so a Captain with an added helmet kept walking and turning on zeros (Imperial555551, Dec 30: he slides along in his
/// aiming pose). Read before the bones come out, put back after. Units of the infantry kind have no such controller
/// (they play a graph of their own) and nothing is read for them.
/// </summary>
internal sealed class AnimatorKeep
{
  readonly List<(int Id, AnimatorControllerParameterType Type, float Number, int Whole, bool On)> _values = new();
  readonly List<(float Weight, int State, float Time)> _layers = new();
  readonly RuntimeAnimatorController _controller;

  AnimatorKeep(RuntimeAnimatorController controller) => _controller = controller;

  /// <summary>Dev bridge only ("battle keep off"): leaves the animator emptied, to see the difference.</summary>
  internal static bool On = true;

  internal int Values => _values.Count;

  internal static AnimatorKeep? Of(Animator a)
  {
    var controller = a.runtimeAnimatorController;
    if (!On || controller == null || !a.isInitialized || a.layerCount == 0)
    {
      return null;
    }
    var k = new AnimatorKeep(controller);
    for (var i = 0; i < a.parameterCount; i++)
    {
      var p = a.GetParameter(i);
      var id = p.nameHash;
      // a value one of the running clips drives can't be set
      if (a.IsParameterControlledByCurve(id))
      {
        continue;
      }
      k._values.Add(p.type switch
      {
        AnimatorControllerParameterType.Float => (id, p.type, a.GetFloat(id), 0, false),
        AnimatorControllerParameterType.Int => (id, p.type, 0f, a.GetInteger(id), false),
        _ => (id, p.type, 0f, 0, a.GetBool(id)),
      });
    }
    for (var i = 0; i < a.layerCount; i++)
    {
      // on its way to another state: that one, from its own time on
      var s = a.IsInTransition(i) ? a.GetNextAnimatorStateInfo(i) : a.GetCurrentAnimatorStateInfo(i);
      k._layers.Add((a.GetLayerWeight(i), s.m_FullPath, s.m_NormalizedTime));
    }
    return k;
  }

  /// <summary>Puts everything back on the same animator.</summary>
  internal void Back(Animator a)
  {
    if (a.runtimeAnimatorController is not { } now || now.Pointer != _controller.Pointer)
    {
      return;
    }
    if (!a.isInitialized)
    {
      a.Rebind();
    }
    foreach (var (id, type, number, whole, on) in _values)
    {
      switch (type)
      {
        case AnimatorControllerParameterType.Float:
          a.SetFloat(id, number);
          break;
        case AnimatorControllerParameterType.Int:
          a.SetInteger(id, whole);
          break;
        case AnimatorControllerParameterType.Bool:
          a.SetBool(id, on);
          break;
        case AnimatorControllerParameterType.Trigger when on:
          a.SetTrigger(id);
          break;
      }
    }
    for (var i = 0; i < _layers.Count && i < a.layerCount; i++)
    {
      var (weight, state, time) = _layers[i];
      if (i > 0)
      {
        a.SetLayerWeight(i, weight);
      }
      if (state != 0)
      {
        a.Play(state, i, time);
      }
    }
  }
}
