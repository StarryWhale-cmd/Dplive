using Live2D.Cubism.Framework;
using UnityEngine;

namespace DeskPet
{
    /// <summary>
    /// 外部模型的 CubismUpdateController 独立于内置控制器。
    /// 在物理之后、渲染之前，把宿主组的待机/视线重新写一遍。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ExternalModelUpdater : MonoBehaviour, ICubismUpdatable
    {
        public PetFinalApply Target;

        public int ExecutionOrder { get { return 1001; } }
        public bool NeedsUpdateOnEditing { get { return false; } }
        public bool HasUpdateController { get; set; }

        public void OnLateUpdate()
        {
            if (Target != null) Target.ApplyExternalLateFrame();
        }
    }
}
