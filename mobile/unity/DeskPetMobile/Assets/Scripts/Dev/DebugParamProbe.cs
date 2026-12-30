#if DEVELOPMENT_BUILD
using System.IO;
using System.Reflection;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using Live2D.Cubism.Framework.Physics;
using UnityEngine;

namespace DeskPet.Dev
{
    /// <summary>
    /// 开发期只读探针：每秒打印头/腰/发丝/眼睑/物理/poke 的窗口统计，内置模型作对照。
    /// 可选注入：persistentDataPath/probe_inject 存在时，固定 ParamAngleX 观察物理输出是否跟随。
    /// </summary>
    [DefaultExecutionOrder(20000)]
    public sealed class DebugParamProbe : MonoBehaviour
    {
        private ModelHost _host;
        private ParamBridge _bridge;

        private float _nextLog;
        private float _nextPhysLog;
        private int _frames;
        private Window _cur;
        private Window _bi;
        private CubismModel _curModel;
        private CubismModel _biModel;
        private FieldInfo _pokeActive;
        private FieldInfo _pokeZone;
        private FieldInfo _rigField;
        private FieldInfo _remainField;
        private bool _pokeWas;
        private bool _inject;
        private float _h1AtUpdate;
        private float _axAtUpdate;
        private float _nextInjectLog;
        private int _injectFrames;

        private void Start()
        {
            _host = GetComponent<ModelHost>();
            _bridge = GetComponent<ParamBridge>();
            _pokeActive = typeof(PetPokeFx).GetField("_active", BindingFlags.NonPublic | BindingFlags.Instance);
            _pokeZone = typeof(PetPokeFx).GetField("_zone", BindingFlags.NonPublic | BindingFlags.Instance);
            _rigField = typeof(CubismPhysicsController).GetField("_rig", BindingFlags.NonPublic | BindingFlags.Instance);
            _remainField = typeof(CubismPhysicsRig).GetField("_currentRemainTime", BindingFlags.NonPublic | BindingFlags.Instance);
            _inject = File.Exists(Path.Combine(Application.persistentDataPath, "probe_inject"));
            var settings = SettingsStore.Current;
            Debug.Log("CI_PROBE start host=" + (_host != null)
                + " root=" + gameObject.name
                + " preview=" + (GetComponent<ModelIdlePreview>() != null)
                + " finalApply=" + (GetComponent<PetFinalApply>() != null)
                + " inject=" + _inject
                + " blinkSet=" + (settings == null || settings.blinkEnabled)
                + " swaySet=" + (settings != null && settings.swayEnabled)
                + " headGain=" + (settings != null ? settings.headGain.ToString("F2") : "?"));
        }

        private void Update()
        {
            if (_host == null) return;
            var cur = _host.CurrentModel;
            var bi = _host.BuiltInModel;
            if (cur == null) return;
            if (cur != _curModel || bi != _biModel)
            {
                _curModel = cur;
                _biModel = bi;
                _cur = new Window(cur);
                _bi = bi != null && bi != cur ? new Window(bi) : null;
                LogModelSetup();
            }

            _frames++;
            _cur.Push();
            if (_bi != null) _bi.Push();
            _h1AtUpdate = _cur.Raw("h1");
            _axAtUpdate = _cur.Raw("ax");

            var pokeNow = PokeActive();
            if (pokeNow != _pokeWas)
            {
                _pokeWas = pokeNow;
                Debug.Log("CI_PROBE_POKE active=" + pokeNow + " zone=" + PokeZone()
                    + " angleX=" + _cur.F("ax") + " hair1=" + _cur.F("h1") + " front1=" + _cur.F("f1")
                    + " t=" + Time.unscaledTime.ToString("F2"));
            }

            if (Time.unscaledTime >= _nextPhysLog)
            {
                _nextPhysLog = Time.unscaledTime + 5f;
                Debug.Log(PhysLine("cur") + " | " + PhysLine("bi"));
            }

            if (_cur != null) _cur.SampleRig(_rigField, _remainField, Time.deltaTime);

            if (Time.unscaledTime < _nextLog) return;
            _nextLog = Time.unscaledTime + 1f;
            Debug.Log(Line());
            _cur.Reset();
            if (_bi != null) _bi.Reset();
        }

        private void LateUpdate()
        {
            if (_cur == null || _curModel == null) return;
            _cur.PushLate(_h1AtUpdate, _axAtUpdate);

            if (!_inject) return;
            var now = Time.unscaledTime;
            if (now < 8f || now > 12f) return;
            var angle = _curModel.Parameters.FindById("ParamAngleX");
            if (angle == null) return;
            if (_bridge != null) _bridge.SetRaw(angle, 25f);
            _injectFrames++;
            if (now < _nextInjectLog) return;
            _nextInjectLog = now + 0.5f;
            Debug.Log("CI_PROBE_INJECT angleX=25 frame=" + Time.frameCount
                + " hair1=" + _cur.F("h1") + " front1=" + _cur.F("f1")
                + " h1Chg=" + _cur.Hair1Changes + " f1Chg=" + _cur.Front1Changes
                + " lateH1=" + _cur.HairLateWrites + " lateAx=" + _cur.AxLateWrites
                + " t=" + now.ToString("F2"));
        }

        private string Line()
        {
            var settings = SettingsStore.Current;
            var line = "CI_PARAMS frame=" + Time.frameCount
                + " t=" + Time.unscaledTime.ToString("F2")
                + " mode=" + (_host.IsExternalLoaded ? "external" : "builtin")
                + " id=" + _host.CurrentId
                + " angleX=" + _cur.F("ax") + " ax=" + _cur.W("ax")
                + " ay=" + _cur.W("ay")
                + " bx=" + _cur.W("bx")
                + " breath=" + _cur.F("br")
                + " eyeX=" + _cur.F("ebx")
                + " eyeL=" + _cur.F("el") + " el=" + _cur.W("el") + " blinkN=" + _cur.Blinks
                + " hair1=" + _cur.F("h1") + " h1=" + _cur.W("h1") + " h1Chg=" + _cur.Hair1Changes
                + " front1=" + _cur.F("f1") + " f1=" + _cur.W("f1") + " f1Chg=" + _cur.Front1Changes
                + " skirt1=" + _cur.F("s1")
                + " h1Def=" + _cur.F("h1d") + " f1Def=" + _cur.F("f1d")
                + " lateH1=" + _cur.HairLateWrites + " lateAx=" + _cur.AxLateWrites
                + " physX=" + _cur.F("physX") + " physChg=" + _cur.PhysChanges
                + " inAx=" + _cur.F("inAx") + " inSame=" + _cur.InSame + " outAx=" + _cur.F("outAx")
                + " physRoot=" + _cur.F("physRoot")
                + " dRem=" + _cur.RemainDelta.ToString("F5") + " dt=" + _cur.DtSum.ToString("F3")
                + " physics=" + PhysicsEnabled(_curModel)
                + " poke=" + PokeActive()
                + " applied=" + AppliedFrames()
                + " blinkSet=" + (settings == null || settings.blinkEnabled)
                + " swaySet=" + (settings != null && settings.swayEnabled);

            if (_bi == null) return line;
            return line
                + " | bi ax=" + _bi.W("ax") + " bi_el=" + _bi.W("el") + " bi_blinkN=" + _bi.Blinks
                + " bi_h1=" + _bi.W("h1") + " bi_h1Chg=" + _bi.Hair1Changes
                + " bi_f1=" + _bi.W("f1") + " bi_f1Chg=" + _bi.Front1Changes
                + " bi_physics=" + PhysicsEnabled(_biModel);
        }

        private string PhysLine(string tag)
        {
            var model = tag == "cur" ? _curModel : _biModel;
            if (model == null) return tag + ":none";
            var physics = model.gameObject.GetComponent<CubismPhysicsController>();
            if (physics == null) return tag + ":noController";
            var rig = _rigField != null ? _rigField.GetValue(physics) as CubismPhysicsRig : null;
            var remain = rig != null && _remainField != null
                ? (float)_remainField.GetValue(rig) : float.NaN;
            var alpha = rig != null && rig.Fps > 0f ? remain * rig.Fps : float.NaN;
            var update = model.gameObject.GetComponent<CubismUpdateController>();
            var curAx = model.Parameters.FindById("ParamAngleX");
            var rigAx = rig != null && rig.Controller != null && rig.Controller.Parameters != null
                ? rig.Controller.Parameters.FindById("ParamAngleX") : null;
            return tag + ":fps=" + (rig != null ? rig.Fps.ToString("F0") : "?")
                + " remain=" + remain.ToString("F4")
                + " alpha=" + alpha.ToString("F3")
                + " params=" + (physics.Parameters != null ? physics.Parameters.Length : -1)
                + " modelParams=" + model.Parameters.Length
                + " sameAx=" + (curAx != null && ReferenceEquals(curAx, rigAx))
                + " rigCtrlParams=" + (rig != null && rig.Controller != null && rig.Controller.Parameters != null
                    ? rig.Controller.Parameters.Length : -1)
                + " hasUpd=" + physics.HasUpdateController
                + " updChain=" + UpdateChain(update, physics)
                + " updateCtl=" + (update != null)
                + " updateEnabled=" + (update != null && update.enabled);
        }

        private void LogModelSetup()
        {
            var cur = _curModel;
            var bi = _biModel;
            var curBlink = cur.gameObject.GetComponent<CubismEyeBlinkController>();
            var biBlink = bi != null ? bi.gameObject.GetComponent<CubismEyeBlinkController>() : null;
            Debug.Log("CI_PROBE_MODEL cur=" + cur.gameObject.name
                + " parent=" + (cur.transform.parent != null ? cur.transform.parent.name : "null")
                + " mode=" + (_host.IsExternalLoaded ? "external" : "builtin")
                + " blinkCtl=" + (curBlink != null) + " blinkOpen=" + (curBlink != null ? curBlink.EyeOpening.ToString("F2") : "?")
                + " blinkParams=" + CountBlinkParams(cur)
                + " autoBlinkModel=" + (cur.gameObject.GetComponent<CubismAutoEyeBlinkInput>() != null)
                + " autoBlinkHost=" + (GetComponent<CubismAutoEyeBlinkInput>() != null)
                + " preview=" + (cur.gameObject.GetComponent<ModelIdlePreview>() != null)
                + " bi=" + (bi != null ? bi.gameObject.name : "none")
                + " biBlinkCtl=" + (biBlink != null) + " biBlinkOpen=" + (biBlink != null ? biBlink.EyeOpening.ToString("F2") : "?")
                + " biAutoBlink=" + (bi != null && bi.gameObject.GetComponent<CubismAutoEyeBlinkInput>() != null));
        }

        private static int CountBlinkParams(CubismModel model)
        {
            var tags = model.GetComponentsInChildren<CubismEyeBlinkParameter>(true);
            return tags != null ? tags.Length : 0;
        }

        private static string UpdateChain(CubismUpdateController update, CubismPhysicsController physics)
        {
            if (update == null) return "no-ctl";
            var field = typeof(CubismUpdateController).GetField("_onLateUpdate",
                BindingFlags.NonPublic | BindingFlags.Instance);
            var del = field != null ? field.GetValue(update) as System.Delegate : null;
            if (del == null) return "empty";
            var list = del.GetInvocationList();
            var hasPhysics = false;
            foreach (var d in list)
            {
                if (ReferenceEquals(d.Target, physics)) hasPhysics = true;
            }

            return list.Length + (hasPhysics ? ",phys" : ",noPhys");
        }

        private static bool PhysicsEnabled(CubismModel model)
        {
            if (model == null) return false;
            var physics = model.gameObject.GetComponent<CubismPhysicsController>();
            return physics != null && physics.enabled;
        }

        private int AppliedFrames()
        {
            var final = GetComponent<PetFinalApply>();
            return final != null ? final.AppliedFrames : -1;
        }

        private bool PokeActive()
        {
            var poke = GetComponent<PetPokeFx>();
            if (poke == null || _pokeActive == null) return false;
            return (bool)_pokeActive.GetValue(poke);
        }

        private string PokeZone()
        {
            var poke = GetComponent<PetPokeFx>();
            if (poke == null || _pokeZone == null) return "?";
            return _pokeZone.GetValue(poke).ToString();
        }

        private sealed class Window
        {
            private readonly CubismParameter _ax;
            private readonly CubismParameter _ay;
            private readonly CubismParameter _bx;
            private readonly CubismParameter _br;
            private readonly CubismParameter _ebx;
            private readonly CubismParameter _el;
            private readonly CubismParameter _h1;
            private readonly CubismParameter _f1;
            private readonly CubismParameter _s1;
            private float _axMin, _axMax, _ayMin, _ayMax, _bxMin, _bxMax;
            private float _elMin, _elMax, _h1Min, _h1Max, _f1Min, _f1Max;
            private float _lastH1, _lastF1, _lastEl;
            private bool _primed;
            private CubismPhysicsRig _rig;
            private int _subRig = -1;
            private int _inputAx = -1;
            private float _lastPhysX;

            public bool InSame { get; private set; }

            public int Hair1Changes { get; private set; }
            public int Front1Changes { get; private set; }
            public int HairLateWrites { get; private set; }
            public int AxLateWrites { get; private set; }
            public int Blinks { get; private set; }
            public int PhysChanges { get; private set; }
            public float RemainDelta { get; private set; }
            public float DtSum { get; private set; }
            private float _lastRemain;
            private bool _remainPrimed;

            public Window(CubismModel model)
            {
                _ax = model.Parameters.FindById("ParamAngleX");
                _ay = model.Parameters.FindById("ParamAngleY");
                _bx = model.Parameters.FindById("ParamBodyAngleX");
                _br = model.Parameters.FindById("ParamBreath");
                _ebx = model.Parameters.FindById("ParamEyeBallX");
                _el = model.Parameters.FindById("ParamEyeLOpen");
                _h1 = model.Parameters.FindById("SideHairX1");
                _f1 = model.Parameters.FindById("FrontHairX1");
                _s1 = model.Parameters.FindById("SkirtX1");
                var physics = model.gameObject.GetComponent<CubismPhysicsController>();
                var rigField = typeof(CubismPhysicsController).GetField("_rig",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                _rig = physics != null && rigField != null ? rigField.GetValue(physics) as CubismPhysicsRig : null;
                if (_rig != null && _rig.SubRigs != null)
                {
                    for (var i = 0; i < _rig.SubRigs.Length; i++)
                    {
                        var sub = _rig.SubRigs[i];
                        if (sub.Output == null) continue;
                        var hit = false;
                        for (var j = 0; j < sub.Output.Length; j++)
                        {
                            if (sub.Output[j].DestinationId == "SideHairX1") hit = true;
                        }
                        if (hit && sub.Particles != null && sub.Particles.Length > 1)
                        {
                            _subRig = i;
                            _lastPhysX = sub.Particles[sub.Particles.Length - 1].Position.x;
                            for (var k = 0; k < sub.Input.Length; k++)
                            {
                                if (sub.Input[k].SourceId == "ParamAngleX") _inputAx = k;
                            }
                            break;
                        }
                    }
                }
                Reset();
                _primed = false;
            }

            public void Reset()
            {
                _axMin = _axMax = Val(_ax);
                _ayMin = _ayMax = Val(_ay);
                _bxMin = _bxMax = Val(_bx);
                _elMin = _elMax = Val(_el);
                _h1Min = _h1Max = Val(_h1);
                _f1Min = _f1Max = Val(_f1);
                Hair1Changes = 0;
                Front1Changes = 0;
                HairLateWrites = 0;
                AxLateWrites = 0;
                Blinks = 0;
                PhysChanges = 0;
                RemainDelta = 0f;
                DtSum = 0f;
            }

            public void SampleRig(FieldInfo rigField, FieldInfo remainField, float dt)
            {
                if (rigField == null || remainField == null || _rig == null) return;
                var remain = (float)remainField.GetValue(_rig);
                if (_remainPrimed) RemainDelta += Mathf.Abs(remain - _lastRemain);
                _lastRemain = remain;
                _remainPrimed = true;
                DtSum += dt;
            }

            public void Push()
            {
                var h1 = Val(_h1);
                var f1 = Val(_f1);
                var el = Val(_el);
                var physX = PhysX();
                if (!float.IsNaN(physX))
                {
                    if (Mathf.Abs(physX - _lastPhysX) > 0.0001f) PhysChanges++;
                    _lastPhysX = physX;
                }
                if (!_primed)
                {
                    _primed = true;
                    _lastH1 = h1;
                    _lastF1 = f1;
                    _lastEl = el;
                    return;
                }

                Track(ref _axMin, ref _axMax, Val(_ax));
                Track(ref _ayMin, ref _ayMax, Val(_ay));
                Track(ref _bxMin, ref _bxMax, Val(_bx));
                Track(ref _elMin, ref _elMax, el);
                Track(ref _h1Min, ref _h1Max, h1);
                Track(ref _f1Min, ref _f1Max, f1);
                if (Mathf.Abs(h1 - _lastH1) > 0.0001f) Hair1Changes++;
                if (Mathf.Abs(f1 - _lastF1) > 0.0001f) Front1Changes++;
                if (_lastEl >= 0.9f && el < 0.5f) Blinks++;
                _lastH1 = h1;
                _lastF1 = f1;
                _lastEl = el;
            }

            public void PushLate(float hairAtUpdate, float angleAtUpdate)
            {
                if (Mathf.Abs(Val(_h1) - hairAtUpdate) > 0.0001f) HairLateWrites++;
                if (Mathf.Abs(Val(_ax) - angleAtUpdate) > 0.0001f) AxLateWrites++;
            }

            private static void Track(ref float min, ref float max, float value)
            {
                if (value < min) min = value;
                if (value > max) max = value;
            }

            public float Raw(string key)
            {
                return Val(Param(key));
            }

            private float PhysX()
            {
                if (_rig == null || _subRig < 0) return float.NaN;
                var sub = _rig.SubRigs[_subRig];
                if (sub.Particles == null || sub.Particles.Length < 2) return float.NaN;
                return sub.Particles[sub.Particles.Length - 1].Position.x;
            }

            public string F(string key)
            {
                if (key == "h1d") return _h1 != null ? _h1.DefaultValue.ToString("F3") : "na";
                if (key == "f1d") return _f1 != null ? _f1.DefaultValue.ToString("F3") : "na";
                if (key == "physX") return PhysX().ToString("F4");
                if (key == "physRoot")
                {
                    var sub = _rig != null && _subRig >= 0 ? _rig.SubRigs[_subRig] : null;
                    return sub != null && sub.Particles.Length > 0
                        ? sub.Particles[0].Position.x.ToString("F4") : "na";
                }
                if (key == "inAx")
                {
                    var src = InputSource();
                    return src != null ? src.Value.ToString("F3") : "null";
                }

                if (key == "outAx")
                {
                    var sub = _rig != null && _subRig >= 0 ? _rig.SubRigs[_subRig] : null;
                    var dest = sub != null && sub.Output.Length > 0 ? sub.Output[0].Destination : null;
                    return dest != null ? dest.Value.ToString("F3") : "null";
                }

                return Val(Param(key)).ToString("F3");
            }

            private CubismParameter InputSource()
            {
                if (_rig == null || _subRig < 0 || _inputAx < 0) return null;
                var sub = _rig.SubRigs[_subRig];
                if (sub.Input == null || _inputAx >= sub.Input.Length) return null;
                var src = sub.Input[_inputAx].Source;
                InSame = src != null && ReferenceEquals(src, _ax);
                return src;
            }

            public string W(string key)
            {
                float min;
                float max;
                switch (key)
                {
                    case "ax": min = _axMin; max = _axMax; break;
                    case "ay": min = _ayMin; max = _ayMax; break;
                    case "bx": min = _bxMin; max = _bxMax; break;
                    case "el": min = _elMin; max = _elMax; break;
                    case "h1": min = _h1Min; max = _h1Max; break;
                    case "f1": min = _f1Min; max = _f1Max; break;
                    default: return "na";
                }

                return min.ToString("F3") + "," + max.ToString("F3");
            }

            private CubismParameter Param(string key)
            {
                switch (key)
                {
                    case "ax": return _ax;
                    case "ay": return _ay;
                    case "bx": return _bx;
                    case "br": return _br;
                    case "ebx": return _ebx;
                    case "el": return _el;
                    case "h1": return _h1;
                    case "f1": return _f1;
                    case "s1": return _s1;
                    default: return null;
                }
            }

            private static float Val(CubismParameter parameter)
            {
                return parameter != null ? parameter.Value : float.NaN;
            }
        }
    }
}
#endif
