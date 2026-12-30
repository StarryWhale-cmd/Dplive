using System.Collections.Generic;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using UnityEngine;

namespace DeskPet
{
    /// <summary>
    /// 戳一戳的部位物理反馈：对照 app.js:2275-2325 的 partFx + 3548-3605 的弹簧摆动。
    /// 发丝/裙摆/尾巴/耳朵按部位做 1.25s 的慢摆；头/脸顺带播一次动作。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(10000)]
    [AddComponentMenu("DeskPet/Pet Poke Fx")]
    public sealed class PetPokeFx : MonoBehaviour
    {
        private static readonly string[] HairX = { "SideHairX1", "SideHairX2", "SideHairX3", "SideHairX4" };
        private static readonly string[] FrontX = { "FrontHairX1", "FrontHairX2", "FrontHairX3", "FrontHairX4" };
        private static readonly string[] FrontY = { "FrontHairY1", "FrontHairY2", "FrontHairY3", "FrontHairY4" };
        private static readonly string[] SkirtX = { "SkirtX1", "SkirtX2", "SkirtX3" };

        [SerializeField]
        private ParamBridge _bridge;

        private CubismModel _model;
        private bool _modelBound;
        private readonly Dictionary<string, CubismParameter> _params = new Dictionary<string, CubismParameter>();
        private readonly List<CubismParameter> _touched = new List<CubismParameter>();
        private readonly List<float> _saved = new List<float>();
        private PetExpressions _expressions;
        private PetIdleMotion _motion;
        private PetPresetRunner _presetRunner;
        private PetZone _zone;
        private float _dir = 1f;
        private float _start;
        private bool _active;


        public CubismModel BoundModel { get { return _model; } }


        private void Start()
        {
            if (!_modelBound)
            {
                var model = GetComponent<CubismModel>();
                if (model == null)
                {
                    model = GetComponentInChildren<CubismModel>(true);
                }
                BindModel(model);
            }
        }

        /// <summary>M3 ModelHost 重绑：清掉旧参数缓存和旧反馈。</summary>
        public void BindModel(CubismModel model)
        {
            _model = model;
            _modelBound = true;
            _bridge = GetComponent<ParamBridge>();
            if (_bridge == null) _bridge = GetComponentInParent<ParamBridge>();
            _expressions = GetComponent<PetExpressions>();
            _motion = GetComponent<PetIdleMotion>();
            _presetRunner = null;
            _params.Clear();
            _touched.Clear();
            _saved.Clear();
            _active = false;
        }

        /// <summary>头部/身体槽位 → 实际表情名；null 表示不播放（不触发或当前模型没有可用表情）。</summary>
        private string ResolveFlashExpression(bool bodyZone)
        {
            if (_expressions == null)
            {
                return null;
            }

            var host = GetComponent<ModelHost>();
            var modelId = host != null ? host.CurrentId : string.Empty;
            var name = PokeExpressionResolver.ResolveForModel(
                SettingsStore.Current, modelId, bodyZone, _expressions.Names);
            Debug.Log("CI_POKE_EXPR body=" + bodyZone + " model=[" + modelId
                + "] use=" + (name ?? "none"));
            return name;
        }

        private CubismParameter Find(string id)
        {
            if (_model == null)
            {
                return null;
            }

            CubismParameter parameter;
            if (_params.TryGetValue(id, out parameter))
            {
                return parameter;
            }

            var parameters = _model.Parameters;
            for (var i = 0; i < parameters.Length; i++)
            {
                if (parameters[i].Id == id)
                {
                    _params[id] = parameters[i];
                    return parameters[i];
                }
            }

            _params[id] = null;
            return null;
        }

        public void Trigger(PetZone zone, float direction)
        {
            if (_model == null || _bridge == null || !_bridge.IsReady)
            {
                return;
            }

            _zone = zone;
            _dir = direction >= 0f ? 1f : -1f;
            _start = Time.unscaledTime;
            _active = true;
            _touched.Clear();
            _saved.Clear();

            var flash = ResolveFlashExpression(PokeExpressionResolver.IsBodyZone(zone));
            if (_expressions != null && flash != null)
            {
                _expressions.Flash(flash, 2f);
            }

            if ((zone == PetZone.Head || zone == PetZone.Face) && _motion != null)
            {
                _motion.PlayAutoAction("狗尾草切换出来", 2.6f);
            }

            var expected = new List<string>();
            expected.AddRange(HairX);
            expected.AddRange(FrontX);
            expected.AddRange(FrontY);
            expected.AddRange(SkirtX);
            expected.Add("Param_Angle_Rotation86");
            expected.Add("Param_Angle_Rotation88");
            expected.Add("REar3");
            var found = 0;
            var missing = string.Empty;
            foreach (var id in expected)
            {
                if (Find(id) != null) found++;
                else missing += (missing.Length > 0 ? "," : "") + id;
            }
            Debug.Log("CI_POKE_FX_EXPECT found=" + found + "/" + expected.Count
                + " missing=" + missing + " bridge=" + (_bridge != null)
                + " model=" + (_model != null ? _model.name : "null"));
            Debug.Log("CI_POKE fx zone=" + zone + " dir=" + _dir + " expr=" + (flash ?? "none"));
        }

        // 外部模型有独立 CubismPhysicsController；它会在内置 update controller 之后
        // 再跑一遍并覆盖自定义参数。外部模型在全部 LateUpdate 结束后补写一次。
        private void LateUpdate()
        {
            if (!_active) return;
            var host = GetComponent<ModelHost>();
            if (host == null || !host.IsExternalLoaded || _model == host.BuiltInModel) return;
            if (Time.unscaledTime - _start > 1.25f) return;
            ApplyFrame();
        }

        public void ApplyFrame()
        {
            ApplyFrameAt(Time.unscaledTime - _start);
        }

        /// <summary>验收用：指定时间点采样弹簧，不改生产时序。</summary>
        public void ApplyFrameForTest(float elapsed)
        {
            ApplyFrameAt(elapsed);
        }

        private void ApplyFrameAt(float elapsed)
        {
            if (!_active || _model == null)
            {
                return;
            }

            if (elapsed > 1.25f)
            {
                Restore();
                _active = false;
                return;
            }

            // 桌面 partFx 的 omega/tau 以毫秒为单位（app.js:3548-3605），这里统一换成 ms
            var t = elapsed * 1000f;
            var fade = elapsed > 1f ? Mathf.Clamp01(1f - (elapsed - 1f) / 0.25f) : 1f;

            switch (_zone)
            {
                case PetZone.Hair:
                case PetZone.Head:
                case PetZone.Face:
                    Swing(HairX, new[] { 0.26f, 0.22f, 0.19f, 0.16f }, 0.011f, 560f, t, 0.55f, fade);
                    Swing(FrontX, new[] { 0.22f, 0.19f, 0.16f, 0.13f }, 0.012f, 540f, t, 0.9f, fade);
                    Swing(FrontY, new[] { 0.09f, 0.09f, 0.09f, 0.09f }, 0.010f, 540f, t, 1.3f, fade);
                    break;
                case PetZone.Skirt:
                    Swing(SkirtX, new[] { 0.42f, 0.36f, 0.30f }, 0.009f, 620f, t, 0.6f, fade);
                    break;
                case PetZone.Tail:
                    Set("Param_Angle_Rotation86", 13f * Spring(t, 0.008f, 600f, 0f) * fade);
                    Set("Param_Angle_Rotation88", 9f * Spring(t, 0.008f, 600f, 0.9f) * fade);
                    break;
                case PetZone.Ear:
                    Set("REar3", 0.26f * Spring(t, 0.014f, 380f, 0f) * fade);
                    break;
            }
        }

        private void Swing(string[] ids, float[] amps, float omega, float tau, float t,
            float phaseStep, float fade)
        {
            for (var i = 0; i < ids.Length; i++)
            {
                var amplitude = amps != null && i < amps.Length ? amps[i] : 0.1f;
                Set(ids[i], amplitude * Spring(t, omega, tau, i * phaseStep) * fade);
            }
        }

        private float Spring(float t, float omega, float tau, float phase)
        {
            return Mathf.Sin(t * omega + phase) * Mathf.Exp(-t / tau) * _dir;
        }

        private void Set(string id, float value)
        {
            var parameter = Find(id);
            if (parameter == null)
            {
                return;
            }

            if (!_touched.Contains(parameter))
            {
                _touched.Add(parameter);
                _saved.Add(PrePresetValue(parameter));
            }

            if (_bridge != null)
            {
                _bridge.SetRaw(parameter, value);
            }
        }

        private float PrePresetValue(CubismParameter parameter)
        {
            if (parameter == null)
            {
                return 0f;
            }

            if (_presetRunner == null)
            {
                _presetRunner = GetComponent<PetPresetRunner>();
                if (_presetRunner == null)
                {
                    _presetRunner = GetComponentInParent<PetPresetRunner>();
                }
            }

            float baseValue;
            if (_presetRunner != null && _presetRunner.TryGetPrePresetBaseValue(parameter.Id, out baseValue))
            {
                return baseValue;
            }

            return parameter.Value;
        }

        private void Restore()
        {
            var host = GetComponent<ModelHost>();
            var external = host != null && host.IsExternalLoaded && _model == host.CurrentModel;
            for (var i = 0; i < _touched.Count && i < _saved.Count; i++)
            {
                if (_touched[i] != null)
                {
                    if (_bridge != null)
                    {
                        _bridge.SetRaw(_touched[i],
                            external ? _touched[i].DefaultValue : _saved[i]);
                    }
                }
            }

            _touched.Clear();
            _saved.Clear();
        }
    }
}
