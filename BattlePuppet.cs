using System.Text;
using Assets.Code.Entities;
using Assets.Code.Gameplay.Puppet;
using KingArt.Dow.Pool;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace DoW4.Armoury;

/// <summary>
/// Dev bridge only: how the game animates a battle unit, read from its own animation graph (VisualPuppetController). Dec 30,
/// Imperial555551: the Captain with an added helmet stands still in his aiming pose while he moves, since 0.5.7 only while
/// he turns. "battle puppet" lists the graph with every weight, "battle film" writes a line a frame, so a Captain without
/// pieces and one with a helmet can be compared.
/// </summary>
internal static class BattlePuppet
{
  static RunAndGunVisualPuppet? Of(int entity) =>
    VisualPuppetResolverService.Instance is { } r && r.TryGetTargetProvider(entity, out var tp) && tp != null ? tp.TryCast<RunAndGunVisualPuppet>() : null;

  /// <summary>Models on the field whose descriptor (or entity number) fits the text.</summary>
  static List<(int Entity, string Name, RunAndGunVisualPuppet Puppet)> Find(string text)
  {
    var o = new List<(int, string, RunAndGunVisualPuppet)>();
    var all = ModelInstance.ModelFactory?.Value?.TryCast<ModelFactory>()?._entityIdToModelInstance;
    if (all == null)
    {
      return o;
    }
    foreach (var kv in all)
    {
      var name = kv.Value?.Descriptor?.Identifier ?? "";
      if ((name.Contains(text, StringComparison.OrdinalIgnoreCase) || kv.Key.ToString() == text) && Of(kv.Key) is { } p)
      {
        o.Add((kv.Key, name, p));
      }
    }
    return o;
  }

  static VisualPuppetController? ControllerOf(RunAndGunVisualPuppet p) =>
    p._model is { } m && !m.WasCollected && m.transform is { } root ? root.GetComponentInChildren<VisualPuppetController>(true) ?? root.GetComponentInParent<VisualPuppetController>() : null;

  internal static string Command(string[] a)
  {
    var sub = a.Length > 2 ? a[2] : "";
    if (sub is "rebind" or "reset" or "reload" or "init")
    {
      var n = 0;
      foreach (var (_, _, p) in Find(a.Length > 3 ? a[3] : "captain"))
      {
        var c = ControllerOf(p);
        switch (sub)
        {
          case "rebind":
            c?.Animator.Rebind();
            break;
          case "reset":
            c?.Reset(false, false);
            c?.Play();
            break;
          case "reload":
            p.ReloadVisualPuppet();
            break;
        }
        n++;
      }
      return $"{sub} on {n}";
    }
    var o = new StringBuilder();
    foreach (var (entity, name, p) in Find(sub).Take(a.Length > 3 && int.TryParse(a[3], out var most) ? most : 1))
    {
      var c = ControllerOf(p);
      o.AppendLine($"{entity} {name}: {(c == null ? "no controller" : $"controller {c.gameObject.name}, initialized {c.Initialized}, graph {(c._graph.IsValid() ? $"valid, playing {c._graph.IsPlaying()}, {c._graph.GetPlayableCount()} playables" : "INVALID")}")}");
      o.AppendLine("  " + Line(p));
      if (c == null || !c._graph.IsValid())
      {
        continue;
      }
      var an = c.Animator;
      o.AppendLine($"  animator {an.gameObject.name}: whole {an.hasTransformHierarchy}, ready {an.isInitialized}, bound {an.hasBoundPlayables}, culling {an.cullingMode}, human {an.isHuman}, avatar {an.avatar?.name}, children {an.transform.childCount}");
      o.AppendLine("  renderers: " + string.Join("; ", an.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(r => $"{r.name} {(r.enabled ? "on" : "off")} {(r.gameObject.activeInHierarchy ? "active" : "inactive")} root {r.rootBone?.name} bones {r.bones?.Length} mesh {BattleHide.MeshOf(r)?.name}")));
      Tree(o, c._output.GetHandle().GetSourcePlayable(), 1f, 1, false);
    }
    return o.Length == 0 ? $"no model on the field with \"{sub}\"" : o.ToString();
  }

  static void Tree(StringBuilder o, PlayableHandle h, float weight, int depth, bool all)
  {
    if (!h.IsValid() || depth > 12)
    {
      return;
    }
    var type = h.GetPlayableType()?.Name ?? "?";
    var clip = "";
    if (type == "AnimationClipPlayable")
    {
      var c = AnimationClipPlayable.GetAnimationClipInternal(ref h);
      clip = c == null ? " NO CLIP" : $" {c.name} {c.length:0.00} s";
    }
    o.AppendLine($"{new string(' ', depth * 2)}{weight:0.00} {type}{clip} at {h.GetTime():0.00} {h.GetPlayState()}");
    for (var i = 0; i < h.GetInputCount(); i++)
    {
      var w = h.GetInputWeight(i);
      if (w > 0.001f || all)
      {
        Tree(o, h.GetInputHandle(i), w, depth + 1, all);
      }
    }
  }

  /// <summary>What the walk cycle does now: speed, channel, weights, the running clips' weights and times.</summary>
  static string Line(RunAndGunVisualPuppet p)
  {
    string F(IEnumerable<float>? v) => v == null ? "-" : string.Join(" ", v.Select(x => x.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)));
    var w = p.WalkCycle;
    if (w == null)
    {
      return "no walk cycle";
    }
    var r = w._runVars;
    var times = new List<string>();
    for (var i = 0; r?._clips != null && i < r._clips.Length; i++)
    {
      var h = r._clips[i].GetHandle();
      times.Add(h.IsValid() ? h.GetTime().ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : "-");
    }
    var v = p.Velocity;
    return $"speed {new Vector2(v.x, v.z).magnitude:0.00} aiming {p.IsAiming} aim weight {w.AimWeight:0.00} channel {w.Current} weights {F(w.CalculatedWeights)} | run {r?.CurrentLocomotionState} {F(r?._calculatedWeights)} applied {F(r?._appliedWeights)} times {string.Join(" ", times)} | combat {F(p.CombatLayer?._appliedWeights)}";
  }

  // --- units with an animator controller of their own (commanders, walkers: VehicleData) ---

  static List<(int Entity, string Name, ModelInstance Model, Animator Animator)> Vehicles(string text)
  {
    var o = new List<(int, string, ModelInstance, Animator)>();
    var all = ModelInstance.ModelFactory?.Value?.TryCast<ModelFactory>()?._entityIdToModelInstance;
    if (all == null)
    {
      return o;
    }
    foreach (var kv in all)
    {
      var name = kv.Value?.Descriptor?.Identifier ?? "";
      if ((name.Contains(text, StringComparison.OrdinalIgnoreCase) || kv.Key.ToString() == text) && kv.Value!.Animator?.Component is { } an && an != null && an.runtimeAnimatorController != null)
      {
        o.Add((kv.Key, name, kv.Value, an));
      }
    }
    return o;
  }

  /// <summary>battle anim [text]: every value of the unit's animator next to the one the game thinks it has set.</summary>
  internal static string Anim(string[] a)
  {
    var o = new StringBuilder();
    foreach (var (entity, name, model, an) in Vehicles(a.Length > 2 ? a[2] : "cpt"))
    {
      o.AppendLine($"{entity} {name}: {an.runtimeAnimatorController.name}, whole {an.hasTransformHierarchy}, ready {an.isInitialized}, {an.layerCount} layers");
      var set = new Dictionary<int, KingArt.Animation.WrappedAnimatorParameter>();
      if (model.AnimatorParams?._wrappers is { } ps)
      {
        foreach (var kv in ps)
        {
          if (kv.Value != null)
          {
            set[kv.Value._paramHash] = kv.Value;
          }
        }
      }
      for (var i = 0; i < an.parameterCount; i++)
      {
        var p = an.GetParameter(i);
        var has = p.type switch { AnimatorControllerParameterType.Float => an.GetFloat(p.nameHash).ToString("0.###"), AnimatorControllerParameterType.Int => an.GetInteger(p.nameHash).ToString(), _ => an.GetBool(p.nameHash).ToString() };
        var w = set.TryGetValue(p.nameHash, out var x) ? p.type switch { AnimatorControllerParameterType.Float => x._floatValue.ToString("0.###"), AnimatorControllerParameterType.Int => x._intValue.ToString(), _ => x._booleanValue.ToString() } : "-";
        o.AppendLine($"  {p.type} {p.name} = {has} (game: {w}){(w != "-" && w != has && p.type != AnimatorControllerParameterType.Trigger ? "  DIFFERENT" : "")}");
      }
      o.AppendLine("  " + Layers(an));
    }
    return o.Length == 0 ? "no such unit with an animator controller" : o.ToString();
  }

  static string Layers(Animator an)
  {
    var o = new List<string>();
    for (var i = 0; i < an.layerCount; i++)
    {
      var s = an.GetCurrentAnimatorStateInfo(i);
      var clips = an.GetCurrentAnimatorClipInfo(i).Select(c => $"{c.clip?.name}*{c.weight:0.00}");
      o.Add($"{an.GetLayerName(i)}[{an.GetLayerWeight(i):0.00}] {s.m_NormalizedTime:0.00}{(an.IsInTransition(i) ? ">" : "")} {string.Join("+", clips)}");
    }
    return string.Join(" | ", o);
  }

  // --- a line a frame ---

  static readonly List<string> Lines = new();
  static string _text = "";
  static float _until;

  /// <summary>battle film [text] [seconds]: written to BepInEx/config/DoW4Painter/puppet-film.txt when the time is over.</summary>
  internal static string Film(string[] a)
  {
    _text = a.Length > 2 ? a[2] : "captain";
    _until = Time.unscaledTime + (a.Length > 3 && float.TryParse(a[3], out var s) ? s : 5f);
    Lines.Clear();
    return $"filming {string.Join(", ", Find(_text).Select(x => $"{x.Entity} {x.Name}").Concat(Vehicles(_text).Select(x => $"{x.Entity} {x.Name}")))}";
  }

  internal static void Tick()
  {
    if (_until <= 0f)
    {
      return;
    }
    if (Time.unscaledTime > _until)
    {
      _until = 0f;
      var path = Path.Combine(BepInEx.Paths.ConfigPath, "DoW4Painter", "puppet-film.txt");
      Directory.CreateDirectory(Path.GetDirectoryName(path)!);
      File.WriteAllLines(path, Lines);
      Plugin.Logger.LogInfo($"Armoury: battle film: {Lines.Count} lines in {path}");
      return;
    }
    foreach (var (entity, _, model, an) in Vehicles(_text).Take(4))
    {
      var p = model.transform.position;
      var f = model.transform.eulerAngles.y;
      var v = string.Join(" ", Enumerable.Range(0, an.parameterCount).Select(i => an.GetParameter(i)).Where(x => x.type == AnimatorControllerParameterType.Float).Select(x => $"{x.name}={an.GetFloat(x.nameHash):0.00}"));
      Lines.Add($"{Time.unscaledTime:0.000} {entity} at {p.x:0.00} {p.z:0.00} turned {f:0} {v} || {Layers(an)}");
    }
    foreach (var (entity, _, p) in Find(_text).Take(4))
    {
      Lines.Add($"{Time.unscaledTime:0.000} {entity} at {p.Position.x:0.00} {p.Position.z:0.00} {Line(p)}");
    }
  }
}
