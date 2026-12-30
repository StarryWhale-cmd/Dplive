using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeskPet.Import
{
    /// <summary>
    /// 运行时动作采样层：在现有 idleMotion 步内求值 motion3 曲线，经 ParamBridge 写入。
    /// 支持 IDLE loop、手动一次播放+hold、取消/回 IDLE、1s 缺省 fade、缺参/NaN/Inf 保护。
    /// </summary>
    public sealed class RuntimeMotionSampler
    {
        private sealed class Layer
        {
            public RuntimeMotionClipData Clip;
            public int Index;
            public float Time;
            public float Age;
            public bool Loop;
            public bool SkipFadeIn;
            public bool FadingOut;
            public float FadeOutAge;
            public float FadeOutDuration;
            public bool Finished;
        }

        private readonly RuntimeMotionData _data;
        private readonly List<Layer> _layers = new List<Layer>();
        private readonly Dictionary<string, float> _baseline = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly HashSet<string> _missingLogged = new HashSet<string>(StringComparer.Ordinal);
        private bool _nanLogged;

        public Func<string, bool> HoldSkipParameter;
        public Func<string, float?> BaselineOverride;
        public int CurrentIndex { get; private set; } = -1;
        public string CurrentActionName { get; private set; } = string.Empty;
        public int ActiveLayerCount { get { return _layers.Count; } }
        public bool HasActiveLayers { get { return _layers.Count > 0; } }

        public float CurrentTime
        {
            get
            {
                var layer = CurrentLayer();
                return layer != null ? layer.Time : 0f;
            }
        }

        public bool UsesParameter(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }

            for (var i = 0; i < _layers.Count; i++)
            {
                var curves = _layers[i].Clip.Curves;
                for (var c = 0; c < curves.Count; c++)
                {
                    if (curves[c] != null && curves[c].Id == id)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        public bool IsPlaying
        {
            get
            {
                var layer = CurrentLayer();
                return layer != null && !layer.Finished;
            }
        }

        public bool IsHolding
        {
            get
            {
                var layer = CurrentLayer();
                return layer != null && layer.Finished;
            }
        }

        public bool IsFading
        {
            get
            {
                for (var i = 0; i < _layers.Count; i++)
                {
                    var layer = _layers[i];
                    if (layer.FadingOut)
                    {
                        return true;
                    }
                    if (!layer.SkipFadeIn && layer.Clip.FadeInTime > 0f && layer.Age < layer.Clip.FadeInTime)
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        public RuntimeMotionData Data
        {
            get { return _data; }
        }

        public RuntimeMotionSampler(RuntimeMotionData data)
        {
            _data = data;
            if (_data != null && _data.Clips.Count > 0)
            {
                var idle = _data.IdleIndex >= 0 && _data.IdleIndex < _data.Clips.Count
                    ? _data.IdleIndex : 0;
                CurrentIndex = idle;
                CurrentActionName = _data.NameAt(idle);
            }
        }

        public bool PlayIdle()
        {
            if (_data == null || _data.IdleIndex < 0 || _data.IdleIndex >= _data.Clips.Count)
            {
                return false;
            }
            return Play(_data.IdleIndex, true);
        }

        public bool PlayAction(string name, bool loop = false)
        {
            if (_data == null)
            {
                return false;
            }
            var index = _data.IndexOf(name);
            if (index < 0)
            {
                return false;
            }
            return Play(index, loop || index == _data.IdleIndex);
        }

        public bool Play(int index, bool loop)
        {
            if (_data == null || index < 0 || index >= _data.Clips.Count)
            {
                return false;
            }

            var clip = _data.Clips[index];
            if (clip == null)
            {
                return false;
            }

            if (clip.IsSyntheticIdle)
            {
                CurrentIndex = index;
                CurrentActionName = clip.Name;
                BeginFadeOutAll();
                return true;
            }

            if (!clip.HasParameterCurves)
            {
                return false;
            }

            var hadActive = _layers.Count > 0;
            BeginFadeOutAll();
            _layers.Add(new Layer
            {
                Clip = clip,
                Index = index,
                Time = 0f,
                Age = 0f,
                Loop = loop && clip.Duration > 0f,
                SkipFadeIn = !hadActive || clip.FadeInTime <= 0f,
                FadingOut = false,
                FadeOutDuration = 0f
            });
            CurrentIndex = index;
            CurrentActionName = clip.Name;
            return true;
        }

        public void StopImmediate()
        {
            _layers.Clear();
            _baseline.Clear();
            if (_data != null && _data.Clips.Count > 0)
            {
                var idle = _data.IdleIndex >= 0 && _data.IdleIndex < _data.Clips.Count
                    ? _data.IdleIndex : 0;
                CurrentIndex = idle;
                CurrentActionName = _data.NameAt(idle);
            }
            else
            {
                CurrentIndex = -1;
                CurrentActionName = string.Empty;
            }
        }

        public void ApplyFrame(ParamBridge bridge, float deltaTime)
        {
            if (bridge == null)
            {
                return;
            }

            Step(deltaTime,
                id =>
                {
                    var parameter = bridge.Find(id);
                    return parameter != null ? (float?)parameter.Value : null;
                },
                (id, value) =>
                {
                    var parameter = bridge.Find(id);
                    if (parameter != null)
                    {
                        bridge.SetRaw(parameter, value);
                    }
                });
        }

        /// <summary>推进一层并采样；readCurrent 返回 null 表示模型无此参数（跳过）。</summary>
        public void Step(float deltaTime, Func<string, float?> readCurrent,
            Action<string, float> writeValue)
        {
            if (_data == null || _layers.Count == 0 || readCurrent == null || writeValue == null)
            {
                return;
            }

            var dt = deltaTime > 0f ? deltaTime : 0f;
            for (var i = 0; i < _layers.Count; i++)
            {
                var layer = _layers[i];
                layer.Age += dt;
                if (layer.FadingOut)
                {
                    layer.FadeOutAge += dt;
                }

                if (layer.Loop && layer.Clip.Duration > 0f)
                {
                    layer.Time += dt;
                    layer.Time = Mathf.Repeat(layer.Time, layer.Clip.Duration);
                }
                else
                {
                    layer.Time += dt;
                    if (layer.Clip.Duration <= 0f)
                    {
                        layer.Time = 0f;
                        layer.Finished = true;
                    }
                    else if (layer.Time >= layer.Clip.Duration)
                    {
                        layer.Time = layer.Clip.Duration;
                        layer.Finished = true;
                    }
                }
            }

            var values = new Dictionary<string, float>(StringComparer.Ordinal);
            var missing = new HashSet<string>(StringComparer.Ordinal);
            var failed = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < _layers.Count; i++)
            {
                var layer = _layers[i];
                var holding = IsHoldingLayer(layer);
                for (var c = 0; c < layer.Clip.Curves.Count; c++)
                {
                    var curve = layer.Clip.Curves[c];
                    if (curve == null || string.IsNullOrEmpty(curve.Id) || curve.Curve == null)
                    {
                        continue;
                    }
                    if (holding && HoldSkipParameter != null && HoldSkipParameter(curve.Id))
                    {
                        continue;
                    }
                    if (missing.Contains(curve.Id))
                    {
                        continue;
                    }
                    if (!_baseline.ContainsKey(curve.Id))
                    {
                        var injected = BaselineOverride != null ? BaselineOverride(curve.Id) : null;
                        if (injected.HasValue && IsFinite(injected.Value))
                        {
                            _baseline[curve.Id] = injected.Value;
                        }
                        else
                        {
                            var current = readCurrent(curve.Id);
                            if (!current.HasValue)
                            {
                                missing.Add(curve.Id);
                                LogMissing(curve.Id);
                                continue;
                            }
                            _baseline[curve.Id] = IsFinite(current.Value) ? current.Value : 0f;
                        }
                    }
                    values[curve.Id] = _baseline[curve.Id];
                }
            }

            for (var i = 0; i < _layers.Count; i++)
            {
                var layer = _layers[i];
                if (layer.Clip.IsSyntheticIdle)
                {
                    continue;
                }
                var weight = ComputeWeight(layer);
                var holding = IsHoldingLayer(layer);
                for (var c = 0; c < layer.Clip.Curves.Count; c++)
                {
                    var curve = layer.Clip.Curves[c];
                    if (curve == null || string.IsNullOrEmpty(curve.Id) || curve.Curve == null)
                    {
                        continue;
                    }
                    if (missing.Contains(curve.Id))
                    {
                        continue;
                    }
                    if (holding && HoldSkipParameter != null && HoldSkipParameter(curve.Id))
                    {
                        continue;
                    }
                    float curveValue;
                    try
                    {
                        curveValue = curve.Curve.Evaluate(layer.Time);
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                    if (!IsFinite(curveValue))
                    {
                        failed.Add(curve.Id);
                        LogNan(curve.Id);
                        continue;
                    }
                    float currentValue;
                    if (!values.TryGetValue(curve.Id, out currentValue))
                    {
                        currentValue = _baseline[curve.Id];
                    }
                    var blended = currentValue + (curveValue - currentValue) * weight;
                    if (!IsFinite(blended))
                    {
                        failed.Add(curve.Id);
                        LogNan(curve.Id);
                        continue;
                    }
                    values[curve.Id] = blended;
                }
            }

            foreach (var entry in values)
            {
                if (failed.Contains(entry.Key) || !IsFinite(entry.Value))
                {
                    continue;
                }
                writeValue(entry.Key, entry.Value);
            }

            for (var i = _layers.Count - 1; i >= 0; i--)
            {
                var layer = _layers[i];
                if (!layer.FadingOut)
                {
                    continue;
                }
                if (layer.FadeOutDuration <= 0f || layer.FadeOutAge >= layer.FadeOutDuration)
                {
                    _layers.RemoveAt(i);
                }
            }

            PruneBaseline();
        }

        private void BeginFadeOutAll()
        {
            for (var i = 0; i < _layers.Count; i++)
            {
                var layer = _layers[i];
                if (layer.FadingOut)
                {
                    continue;
                }
                layer.FadingOut = true;
                layer.FadeOutAge = 0f;
                layer.FadeOutDuration = Mathf.Max(0f, layer.Clip.FadeOutTime);
            }
        }

        private Layer CurrentLayer()
        {
            for (var i = _layers.Count - 1; i >= 0; i--)
            {
                var layer = _layers[i];
                if (!layer.FadingOut && layer.Index == CurrentIndex)
                {
                    return layer;
                }
            }
            for (var i = _layers.Count - 1; i >= 0; i--)
            {
                if (!_layers[i].FadingOut)
                {
                    return _layers[i];
                }
            }
            return null;
        }

        private static bool IsHoldingLayer(Layer layer)
        {
            return layer.Finished && !layer.Loop && !layer.FadingOut;
        }

        private static float ComputeWeight(Layer layer)
        {
            var fadeIn = 1f;
            if (!layer.SkipFadeIn && layer.Clip.FadeInTime > 0f)
            {
                fadeIn = Ease(layer.Age / layer.Clip.FadeInTime);
            }
            var fadeOut = 1f;
            if (layer.FadingOut)
            {
                fadeOut = layer.FadeOutDuration <= 0f
                    ? 0f
                    : Ease(1f - layer.FadeOutAge / layer.FadeOutDuration);
            }
            return fadeIn * fadeOut;
        }

        private static float Ease(float value)
        {
            if (value <= 0f)
            {
                return 0f;
            }
            if (value >= 1f)
            {
                return 1f;
            }
            return 0.5f - 0.5f * Mathf.Cos(value * Mathf.PI);
        }

        private void PruneBaseline()
        {
            if (_baseline.Count == 0)
            {
                return;
            }

            HashSet<string> used = null;
            if (_layers.Count > 0)
            {
                used = new HashSet<string>(StringComparer.Ordinal);
                for (var i = 0; i < _layers.Count; i++)
                {
                    var curves = _layers[i].Clip.Curves;
                    for (var c = 0; c < curves.Count; c++)
                    {
                        if (curves[c] != null && !string.IsNullOrEmpty(curves[c].Id))
                        {
                            used.Add(curves[c].Id);
                        }
                    }
                }
            }

            if (used == null || used.Count == 0)
            {
                _baseline.Clear();
                return;
            }

            var remove = new List<string>();
            foreach (var id in _baseline.Keys)
            {
                if (!used.Contains(id)) remove.Add(id);
            }
            for (var i = 0; i < remove.Count; i++)
            {
                _baseline.Remove(remove[i]);
            }
        }

        private void LogMissing(string id)
        {
            if (!_missingLogged.Add(id))
            {
                return;
            }
            Debug.LogWarning("CI_MOTION skip=" + id + " reason=missingParam");
        }

        private void LogNan(string id)
        {
            if (_nanLogged)
            {
                return;
            }
            _nanLogged = true;
            Debug.LogWarning("CI_MOTION skip=" + id + " reason=NaN/Inf");
        }

        public static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
