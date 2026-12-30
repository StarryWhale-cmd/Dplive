using Live2D.Cubism.Framework;
using UnityEngine;

namespace DeskPet
{
    /// <summary>
    /// 无内置 CubismUpdateController 的宿主根（Release）驱动 PetFinalApply 主流程。
    /// 执行顺序早于外部模型 CubismUpdateController（默认 0），对应 Dev 内置控制器内 PetFinalApply(1000) 的同一入口。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-100)]
    [AddComponentMenu("DeskPet/Model Host Update Driver")]
    public sealed class ModelHostUpdateDriver : MonoBehaviour
    {
        [SerializeField]
        private PetFinalApply _finalApply;

        private CubismUpdateController _cubismUpdateController;
        private bool _resolved;

        public bool IsHostDriven
        {
            get { return _finalApply != null && _cubismUpdateController == null; }
        }

        private void Awake()
        {
            Resolve();
        }

        private void Start()
        {
            Resolve();
        }

        public void Resolve()
        {
            if (_finalApply == null) _finalApply = GetComponent<PetFinalApply>();
            _cubismUpdateController = GetComponent<CubismUpdateController>();
            _resolved = true;
        }

        private void LateUpdate()
        {
            if (!_resolved) Resolve();
            if (_cubismUpdateController != null) return;
            if (_finalApply == null) return;
            _finalApply.OnLateUpdate();
        }
    }
}
