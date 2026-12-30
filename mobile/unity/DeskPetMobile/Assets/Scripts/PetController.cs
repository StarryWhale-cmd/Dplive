using UnityEngine;

namespace DeskPet
{
    /// <summary>宠物状态（交接说明 §6 / 步骤 2）。</summary>
    public enum PetState
    {
        Idle = 0,
        Poke = 1,
        Rua = 2,
        Sleep = 3,
        Talk = 4
    }

    /// <summary>
    /// 宠物状态机骨架：idle / poke / rua / sleep / talk。
    ///
    /// 这一步只搭「状态流转 + 计时 + 睡意阶段」，具体表情/动作/台词留到步骤 3
    /// （表情是参数组，台词表在 reference/desktop-renderer/app.js 的 PET_LINES）。
    ///
    /// 睡意规则见交接说明 §6 第 4 条：App 内计时，前台 4 分钟无操作 → 犯困，三阶段 + 唤醒曲线。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("DeskPet/Pet Controller")]
    public sealed class PetController : MonoBehaviour
    {
        /// <summary>默认犯困阈值：4 分钟（交接说明 §6 第 4 条）。</summary>
        public const float DefaultSleepAfterSeconds = 240f;

        [Header("引用（留空自动找）")]
        [SerializeField]
        private ParamBridge _bridge;

        [SerializeField]
        private MouthSync _mouth;

        [Header("睡意")]
        [Tooltip("无操作多久开始犯困（秒）。桌面版/交接说明：前台 4 分钟")]
        [SerializeField, Range(10f, 1800f)]
        private float _sleepAfterSeconds = DefaultSleepAfterSeconds;

        [Tooltip("犯困阶段：0 清醒 / 1 犯困 / 2 快睡着。先只暴露数值，表现留到步骤 3")]
        [SerializeField, Range(0, 2)]
        private int _sleepStage;

        public PetState State { get; private set; }

        public float IdleSeconds
        {
            get { return _idleSeconds; }
        }

        public int SleepStage
        {
            get { return _sleepStage; }
        }

        public ParamBridge Bridge
        {
            get { return _bridge; }
        }

        public MouthSync Mouth
        {
            get { return _mouth; }
        }

        private float _idleSeconds;

        private void Awake()
        {
            ResolveRefs();
        }

        private void OnEnable()
        {
            _idleSeconds = 0f;
            _sleepStage = 0;
            State = PetState.Idle;
        }

        private void Update()
        {
            _idleSeconds += Time.unscaledDeltaTime;
            UpdateSleepiness();
        }

        private void ResolveRefs()
        {
            if (_bridge == null)
            {
                _bridge = GetComponent<ParamBridge>() ?? GetComponentInChildren<ParamBridge>(true);
            }

            if (_mouth == null)
            {
                _mouth = GetComponent<MouthSync>() ?? GetComponentInChildren<MouthSync>(true);
            }
        }

        /// <summary>有操作（触摸/戳/rua）时调用：清计时、从睡意里唤醒，状态回 idle。</summary>
        public void NotifyActivity()
        {
            _idleSeconds = 0f;
            _sleepStage = 0;

            if (State == PetState.Sleep || State == PetState.Rua || State == PetState.Poke)
            {
                SetState(PetState.Idle);
            }
        }

        /// <summary>切换状态，触发进入/退出回调。</summary>
        public void SetState(PetState next)
        {
            if (next == State)
            {
                return;
            }

            OnExitState(State);
            State = next;
            OnEnterState(next);
        }

        // ------------------------------------------------------------------ 外部事件入口

        public void Poke()
        {
            NotifyActivity();
            SetState(PetState.Poke);
        }

        public void RuaBegin()
        {
            NotifyActivity();
            SetState(PetState.Rua);
        }

        public void RuaEnd()
        {
            if (State == PetState.Rua)
            {
                SetState(PetState.Idle);
            }
        }

        /// <summary>说一句（气泡 / 剧情）。返回张嘴时长。</summary>
        public float Say(string line, float seconds)
        {
            NotifyActivity();
            SetState(PetState.Talk);

            var duration = 0f;
            if (_mouth != null)
            {
                duration = _mouth.Speak(line, seconds);
            }

            return duration;
        }

        /// <summary>剧情台词：只对「」里的内容开口。返回张嘴时长。</summary>
        public float SayStoryLine(string line)
        {
            SetState(PetState.Talk);

            var duration = 0f;
            if (_mouth != null)
            {
                duration = _mouth.SpeakStory(line);
            }

            return duration;
        }

        // ------------------------------------------------------------------ 内部

        private void UpdateSleepiness()
        {
            var ratio = _idleSeconds / Mathf.Max(1f, _sleepAfterSeconds);
            var stage = ratio < 1f ? 0 : (ratio < 1.5f ? 1 : 2);

            if (stage == _sleepStage)
            {
                return;
            }

            _sleepStage = stage;

            // 犯困到第二阶段自动进睡眠；表现（三阶段 + 唤醒曲线）留给步骤 3。
            if (_sleepStage >= 2 && State == PetState.Idle)
            {
                SetState(PetState.Sleep);
            }
        }

        private void OnEnterState(PetState state)
        {
            // 先留空：表情 / 动作 / 台词在步骤 3 接（表情按参数组写，跳过 exp3）。
        }

        private void OnExitState(PetState state)
        {
            // 先留空：退出时把表情参数归位（ParamBridge.ResetToDefault）。
        }
    }
}
