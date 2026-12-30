using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeskPet.Story
{
    /// <summary>
    /// 竖屏 ↔ 横屏剧情的切换：方向、场景、返回键约定（交接说明 §12.1）。
    /// </summary>
    public static class StoryFlow
    {
        public const string PortraitSceneName = "PetPortrait";
        public const string StorySceneName = "StoryLandscape";
        public const string ReleasePortraitSceneName = "PetPortraitRelease";
        public const string ReleaseStorySceneName = "StoryLandscapeRelease";
        public const string ChapterKey = "story.chapter";
        public const string StoryKey = "story.story";

        public static string ResolvePortraitSceneName()
        {
            return Application.CanStreamedLevelBeLoaded(ReleasePortraitSceneName)
                ? ReleasePortraitSceneName : PortraitSceneName;
        }

        public static string ResolveStorySceneName()
        {
            return Application.CanStreamedLevelBeLoaded(ReleaseStorySceneName)
                ? ReleaseStorySceneName : StorySceneName;
        }

        public static void EnterStory(string chapterId)
        {
            EnterStory(chapterId, null);
        }

        public static void EnterStory(string chapterId, string storyId)
        {
            if (!StoryTransition.TryStart(ResolveStorySceneName(), true))
            {
                return;
            }

            // 剧情与聊天/剧场互斥：进入单人剧情前先关闭聊天并清掉剧场运行时状态
            CloseOpenChat();
            MultiTheaterSession.Leave();
            MultiBudget.Deactivate();
            PetModeGuard.EndActiveIdlePreset("story");
            PetModeGuard.Enter(PetModeGuardKind.Story);

            if (!string.IsNullOrEmpty(storyId))
            {
                PlayerPrefs.SetString(StoryKey, storyId);
            }

            if (!string.IsNullOrEmpty(chapterId))
            {
                PlayerPrefs.SetString(ChapterKey, chapterId);
            }

            if (!string.IsNullOrEmpty(storyId) || !string.IsNullOrEmpty(chapterId))
            {
                PlayerPrefs.Save();
            }
        }

        /// <summary>多人剧场独立入口：不写单人剧情进度；和聊天互斥；on 仅为运行时标志。</summary>
        public static bool EnterMultiTheater()
        {
            if (!StoryTransition.TryStart(ResolveStorySceneName(), true))
            {
                MultiTheaterSession.Leave();
                MultiBudget.Deactivate();
                return false;
            }

            CloseOpenChat();
            PetModeGuard.EndActiveIdlePreset("multi");
            PetModeGuard.Enter(PetModeGuardKind.Multi);
            return true;
        }

        private static void CloseOpenChat()
        {
            var panels = UnityEngine.Object.FindObjectsOfType<ChatPanel>();
            for (var i = 0; i < panels.Length; i++)
            {
                if (panels[i] != null && panels[i].IsOpen)
                {
                    panels[i].Close();
                }
            }
        }

        public static void ExitStory()
        {
            SwitchScene(ResolvePortraitSceneName(), false);
        }

        private static void SwitchScene(string sceneName, bool landscape)
        {
            StoryTransition.TryStart(sceneName, landscape);
        }

        public static bool LastAppliedLandscape { get; private set; }

        /// <summary>横屏 = 只允许左右横屏；竖屏 = 只允许竖屏。Player Settings 里要开着 Auto Rotation。</summary>
        public static void ApplyOrientation(bool landscape)
        {
            LastAppliedLandscape = landscape;
            Screen.autorotateToPortrait = !landscape;
            Screen.autorotateToPortraitUpsideDown = false;
            Screen.autorotateToLandscapeLeft = landscape;
            Screen.autorotateToLandscapeRight = landscape;
            Screen.orientation = landscape ? ScreenOrientation.LandscapeLeft : ScreenOrientation.Portrait;
        }
    }
}
