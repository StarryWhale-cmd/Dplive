using DeskPet.Story;
using UnityEngine;

namespace DeskPet
{
    /// <summary>
    /// 场景方向：进入场景时锁竖屏/横屏。
    /// 编辑器 Game 视图不会跟随 Screen.orientation，真机（Player Settings 开着 Auto Rotation）会自动转。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("DeskPet/Scene Orientation")]
    public sealed class SceneOrientation : MonoBehaviour
    {
        [Tooltip("true = 横屏（剧情场景）；false = 竖屏（桌宠主界面）")]
        [SerializeField]
        private bool _landscape;

        public bool IsLandscape { get { return _landscape; } }

        private void Start()
        {
            StoryFlow.ApplyOrientation(_landscape);
        }
    }
}
