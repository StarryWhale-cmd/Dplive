using UnityEngine;

namespace DeskPet.Import
{
    /// <summary>挂在外部模型 root 上的运行时动作数据/采样器引用；随 root 销毁，不创建 Unity 资产。</summary>
    [DisallowMultipleComponent]
    public sealed class RuntimeMotionBinding : MonoBehaviour
    {
        public RuntimeMotionData Data { get; private set; }
        public RuntimeMotionSampler Sampler { get; private set; }

        public void Init(RuntimeMotionData data)
        {
            Data = data;
            Sampler = data != null && data.HasMotions ? new RuntimeMotionSampler(data) : null;
        }

        public void Dispose()
        {
            Data = null;
            Sampler = null;
        }
    }
}
