using Live2D.Cubism.Core;
using Live2D.Cubism.Rendering;
using UnityEngine;

namespace DeskPet
{
    /// <summary>
    /// 前倾阴影：作者模型里带乘法混合的遮光层（app.js:341-348 / 1175-1180）。
    /// 桌面默认关掉（opacity 0）；滑块 >0 时按透明度保留。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("DeskPet/Pet Shadow")]
    public sealed class PetShadow : MonoBehaviour
    {
        private CubismModel _model;
        private bool _modelBound;
        private CubismRenderer[] _multiply;
        private float _applied = -1f;

        public int MultiplyCount
        {
            get { return _multiply != null ? _multiply.Length : 0; }
        }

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

            if (_model == null)
            {
                return;
            }

            Debug.Log("CI_SHADOW multiply=" + MultiplyCount);
            Apply(SettingsStore.Current != null ? SettingsStore.Current.shadowOpacity : 0f);
        }

        /// <summary>M3 ModelHost 重绑：按新模型重建 multiply 层列表。</summary>
        public void BindModel(CubismModel model)
        {
            _model = model;
            _modelBound = true;
            _applied = -1f;
            _multiply = null;
            if (_model == null) return;
            var renderers = _model.GetComponentsInChildren<CubismRenderer>(true);
            var count = 0;
            for (var i = 0; i < renderers.Length; i++)
            {
                if (IsMultiply(renderers[i])) count++;
            }

            _multiply = new CubismRenderer[count];
            var index = 0;
            for (var i = 0; i < renderers.Length; i++)
            {
                if (IsMultiply(renderers[i])) _multiply[index++] = renderers[i];
            }
        }

        private static bool IsMultiply(CubismRenderer renderer)
        {
            if (renderer == null)
            {
                return false;
            }

            var drawable = renderer.GetComponent<CubismDrawable>();
            return drawable != null && drawable.MultiplyBlend;
        }

        public void ApplyFrame()
        {
            var opacity = SettingsStore.Current != null ? SettingsStore.Current.shadowOpacity : 0f;
            if (Mathf.Abs(opacity - _applied) > 0.001f)
            {
                Apply(opacity);
            }
        }

        private void Apply(float opacity)
        {
            _applied = opacity;
            if (_multiply == null)
            {
                return;
            }

            // 不要 disabled：这些层参与 Cubism 遮罩/合成，禁用会露出白眼球/碎片
            for (var i = 0; i < _multiply.Length; i++)
            {
                var renderer = _multiply[i];
                if (renderer == null)
                {
                    continue;
                }

                renderer.Color = new Color(1f, 1f, 1f, Mathf.Clamp01(opacity));
            }
        }
    }
}
