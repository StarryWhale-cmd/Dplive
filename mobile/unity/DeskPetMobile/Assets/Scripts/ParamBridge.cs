using System;
using System.Collections.Generic;
using Live2D.Cubism.Core;
using UnityEngine;

namespace DeskPet
{
    /// <summary>
    /// 参数桥：缓存「参数名 → CubismParameter」，提供带范围钳制的安全写入 + 能力检查。
    ///
    /// 桌面版对应逻辑：reference/desktop-renderer/app.js 的 setParamByRatio / setParameterValueByIndex。
    /// 约定：
    ///   - 参数不存在时 TryXxx 返回 false，绝不抛异常（模型可能没有某个参数）。
    ///   - 写入一律钳到参数自身的 [MinimumValue, MaximumValue]，不越界。
    ///   - 时机：写在 Cubism 物理计算之后、渲染之前。目前挂在 LateUpdate（见 MouthSync 注释），
    ///     如果后面发现被物理/动作覆盖，再改成 ICubismUpdatable 按 CubismUpdateExecutionOrder 排序。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("DeskPet/Param Bridge")]
    public sealed class ParamBridge : MonoBehaviour
    {
        [Tooltip("留空则自动从本物体或子物体里找 CubismModel")]
        [SerializeField]
        private CubismModel _model;

        private readonly Dictionary<string, CubismParameter> _byId =
            new Dictionary<string, CubismParameter>(StringComparer.Ordinal);

        /// <summary>模型在不在、参数缓存建好没有。</summary>
        public bool IsReady { get; private set; }

        public CubismModel Model
        {
            get { return _model; }
        }

        /// <summary>缓存到的参数个数（正常应该等于模型参数总数）。</summary>
        public int CachedCount
        {
            get { return _byId.Count; }
        }

        private void Awake()
        {
            ResolveModel();
            RebuildCache();
        }

        private void OnEnable()
        {
            if (IsReady)
            {
                return;
            }

            ResolveModel();
            RebuildCache();
        }

        private void ResolveModel()
        {
            if (_model != null)
            {
                return;
            }

            _model = GetComponent<CubismModel>();
            if (_model == null)
            {
                _model = GetComponentInChildren<CubismModel>(true);
            }
        }

        /// <summary>M3 ModelHost 重绑：切换模型后重建参数索引。</summary>
        public void BindModel(CubismModel model)
        {
            _model = model;
            RebuildCache();
        }

        /// <summary>重建缓存（模型重导入 / 参数变动后调用）。返回缓存到的参数个数。</summary>
        public int RebuildCache()
        {
            _byId.Clear();

            if (_model == null)
            {
                IsReady = false;
                return 0;
            }

            var parameters = _model.Parameters;
            if (parameters != null)
            {
                for (var i = 0; i < parameters.Length; i++)
                {
                    var parameter = parameters[i];
                    if (parameter == null || string.IsNullOrEmpty(parameter.Id))
                    {
                        continue;
                    }

                    // 重名取最后一个，和桌面版「Overwrite 取最后一个」的语义一致。
                    _byId[parameter.Id] = parameter;
                }
            }

            IsReady = _byId.Count > 0;
            return _byId.Count;
        }

        public CubismParameter Find(string parameterId)
        {
            if (string.IsNullOrEmpty(parameterId))
            {
                return null;
            }

            CubismParameter parameter;
            return _byId.TryGetValue(parameterId, out parameter) ? parameter : null;
        }

        /// <summary>能力检查：这个模型有没有某个参数（嘴巴 / 呼吸 / 某根手指……）。</summary>
        public bool Supports(string parameterId)
        {
            return Find(parameterId) != null;
        }

        /// <summary>最终写入层的统一入口：只有这里可以动 parameter.Value。</summary>
        public bool SetRaw(CubismParameter parameter, float value)
        {
            if (parameter == null)
            {
                return false;
            }

            parameter.Value = Mathf.Clamp(value, parameter.MinimumValue, parameter.MaximumValue);
            return true;
        }

        /// <summary>在当前值上叠加（随风摇摆等，不能压掉最终层的视线/姿态）。</summary>
        public bool AddRaw(CubismParameter parameter, float delta)
        {
            if (parameter == null)
            {
                return false;
            }

            parameter.Value = Mathf.Clamp(parameter.Value + delta, parameter.MinimumValue, parameter.MaximumValue);
            return true;
        }

        /// <summary>按参数自身范围钳制后写入。</summary>
        public bool TrySet(string parameterId, float value)
        {
            var parameter = Find(parameterId);
            if (parameter == null)
            {
                return false;
            }

            parameter.Value = Mathf.Clamp(value, parameter.MinimumValue, parameter.MaximumValue);
            return true;
        }

        /// <summary>0~1 归一化写入（桌面版 setParamByRatio）。</summary>
        public bool TrySetRatio(string parameterId, float ratio01)
        {
            var parameter = Find(parameterId);
            if (parameter == null)
            {
                return false;
            }

            parameter.Value = Mathf.Lerp(
                parameter.MinimumValue,
                parameter.MaximumValue,
                Mathf.Clamp01(ratio01));
            return true;
        }

        public bool TryGet(string parameterId, out float value)
        {
            var parameter = Find(parameterId);
            if (parameter == null)
            {
                value = 0f;
                return false;
            }

            value = parameter.Value;
            return true;
        }

        public float Get(string parameterId, float fallback = 0f)
        {
            float value;
            return TryGet(parameterId, out value) ? value : fallback;
        }

        /// <summary>把参数放回模型默认值（退出表情/动作后的归位）。</summary>
        public bool ResetToDefault(string parameterId)
        {
            var parameter = Find(parameterId);
            if (parameter == null)
            {
                return false;
            }

            parameter.Value = parameter.DefaultValue;
            return true;
        }
    }
}
