using System;
using System.Collections.Generic;
using Live2D.Cubism.Framework.Json;
using UnityEngine;

namespace DeskPet.Import
{
    public sealed class RuntimeMotionCurve
    {
        public string Id;
        public AnimationCurve Curve;
        public float FadeInTime = -1f;
        public float FadeOutTime = -1f;
    }

    public sealed class RuntimeMotionClipData
    {
        public string Name;
        public string RelativePath;
        public float Duration;
        public bool Loop;
        public float FadeInTime = 1f;
        public float FadeOutTime = 1f;
        public bool IsSyntheticIdle;
        public bool IsRealIdle;
        public int MissingParameterCount;
        public int UnsupportedCurveCount;
        public readonly List<RuntimeMotionCurve> Curves = new List<RuntimeMotionCurve>();

        public bool HasParameterCurves
        {
            get { return Curves.Count > 0; }
        }
    }

    /// <summary>外部模型的动作采样数据集；IdleIndex 固定 0（无真实 IDLE 时为无曲线合成 IDLE）。</summary>
    public sealed class RuntimeMotionData
    {
        public readonly List<RuntimeMotionClipData> Clips = new List<RuntimeMotionClipData>();
        public int IdleIndex = -1;
        public int RealCount;
        public bool HasRealIdle;
        public bool SyntheticIdle;
        public int MissingParameters;
        public int UnsupportedCurves;

        public bool HasMotions
        {
            get { return RealCount > 0 && Clips.Count > 0; }
        }

        public int Count
        {
            get { return Clips.Count; }
        }

        public string NameAt(int index)
        {
            return index >= 0 && index < Clips.Count && Clips[index] != null
                ? Clips[index].Name
                : string.Empty;
        }

        public RuntimeMotionClipData ClipAt(int index)
        {
            return index >= 0 && index < Clips.Count ? Clips[index] : null;
        }

        public int IndexOf(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return -1;
            }

            for (var i = 0; i < Clips.Count; i++)
            {
                if (Clips[i] != null && Clips[i].Name == name)
                {
                    return i;
                }
            }

            return -1;
        }
    }

    public static class RuntimeMotionDataBuilder
    {
        public const float DefaultFadeTime = 1f;

        public static float ResolveFade(float metaValue)
        {
            return metaValue < 0f ? DefaultFadeTime : metaValue;
        }

        public static RuntimeMotionData Build(MotionScanResult scan, HashSet<string> knownParameters = null)
        {
            var data = new RuntimeMotionData();
            if (scan == null || scan.Motions.Count == 0)
            {
                return data;
            }

            var built = new List<RuntimeMotionClipData>();
            foreach (var source in scan.Motions)
            {
                if (source == null || source.IsSyntheticIdle || source.Json == null)
                {
                    continue;
                }

                var json = source.Json;
                var clip = new RuntimeMotionClipData
                {
                    Name = source.Name,
                    RelativePath = source.RelativePath,
                    Duration = json.Meta.Duration > 0f ? json.Meta.Duration : source.Duration,
                    Loop = json.Meta.Loop,
                    FadeInTime = ResolveFade(json.Meta.FadeInTime),
                    FadeOutTime = ResolveFade(json.Meta.FadeOutTime),
                    IsRealIdle = source.IsIdle
                };

                var maxTime = 0f;
                if (json.Curves != null)
                {
                    for (var i = 0; i < json.Curves.Length; i++)
                    {
                        var curve = json.Curves[i];
                        if (curve.Target != "Parameter")
                        {
                            clip.UnsupportedCurveCount++;
                            continue;
                        }

                        if (string.IsNullOrEmpty(curve.Id)
                            || (knownParameters != null && !knownParameters.Contains(curve.Id)))
                        {
                            clip.MissingParameterCount++;
                            continue;
                        }

                        if (curve.Segments == null || curve.Segments.Length < 2)
                        {
                            clip.MissingParameterCount++;
                            continue;
                        }

                        Keyframe[] keys;
                        try
                        {
                            keys = CubismMotion3Json.ConvertCurveSegmentsToKeyframes(curve.Segments);
                        }
                        catch (Exception)
                        {
                            clip.MissingParameterCount++;
                            continue;
                        }

                        if (keys == null || keys.Length == 0)
                        {
                            clip.MissingParameterCount++;
                            continue;
                        }

                        var animationCurve = new AnimationCurve(keys);
                        var lastKey = keys[keys.Length - 1].time;
                        if (lastKey > maxTime) maxTime = lastKey;
                        clip.Curves.Add(new RuntimeMotionCurve
                        {
                            Id = curve.Id,
                            Curve = animationCurve,
                            FadeInTime = curve.FadeInTime,
                            FadeOutTime = curve.FadeOutTime
                        });
                    }
                }

                if (clip.Curves.Count == 0)
                {
                    data.MissingParameters += clip.MissingParameterCount;
                    data.UnsupportedCurves += clip.UnsupportedCurveCount;
                    continue;
                }

                if (clip.Duration <= 0f)
                {
                    clip.Duration = maxTime;
                }

                if (clip.Duration <= 0f)
                {
                    data.MissingParameters += clip.MissingParameterCount;
                    data.UnsupportedCurves += clip.UnsupportedCurveCount;
                    continue;
                }

                data.MissingParameters += clip.MissingParameterCount;
                data.UnsupportedCurves += clip.UnsupportedCurveCount;
                built.Add(clip);
                data.RealCount++;
            }

            if (built.Count == 0)
            {
                data.RealCount = 0;
                data.IdleIndex = -1;
                return data;
            }

            var idleIndex = -1;
            for (var i = 0; i < built.Count; i++)
            {
                if (!built[i].IsRealIdle)
                {
                    continue;
                }

                idleIndex = i;
                break;
            }

            if (idleIndex > 0)
            {
                var idle = built[idleIndex];
                built.RemoveAt(idleIndex);
                built.Insert(0, idle);
            }

            if (idleIndex >= 0)
            {
                data.HasRealIdle = true;
                data.IdleIndex = 0;
            }
            else
            {
                built.Insert(0, new RuntimeMotionClipData
                {
                    Name = "IDLE",
                    RelativePath = string.Empty,
                    Duration = 0f,
                    Loop = true,
                    FadeInTime = DefaultFadeTime,
                    FadeOutTime = DefaultFadeTime,
                    IsSyntheticIdle = true
                });
                data.SyntheticIdle = true;
                data.IdleIndex = 0;
            }

            data.Clips.AddRange(built);
            return data;
        }
    }
}
