using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace DeskPet
{
    public delegate Task<LlmChatResult> MultiChatInvoker(string baseUrl, string apiKey, string model,
        List<ChatMessage> messages, CancellationToken token);

    public sealed class MultiSendContext
    {
        public string SessionId = string.Empty;
        public long HistoryEpoch;
        public string ModelAId = string.Empty;
        public string ModelBId = string.Empty;
        public ChatPersona PersonaA;
        public ChatPersona PersonaB;
        public string NameA = string.Empty;
        public string NameB = string.Empty;
        public string World = string.Empty;
        public string Mode = "random";
        public int TurnGeneration;
        public bool ExprControl = true;
        public IReadOnlyList<string> ExpressionNamesA;
        public IReadOnlyList<string> ActionNamesA;
        public IReadOnlyList<string> ExpressionNamesB;
        public IReadOnlyList<string> ActionNamesB;
        public IReadOnlyList<CustomPreset> Presets;
        public float MouthRateA = 4.5f;
        public float MouthRateB = 4.5f;
        public bool TalkFixedOn;
        public float TalkFixedSec = 1.5f;
        public string SceneRule = string.Empty;

        public MultiSendContext Clone()
        {
            return new MultiSendContext
            {
                SessionId = SessionId ?? string.Empty,
                HistoryEpoch = HistoryEpoch,
                ModelAId = ModelAId ?? string.Empty,
                ModelBId = ModelBId ?? string.Empty,
                PersonaA = PersonaA != null ? PersonaA.Clone() : null,
                PersonaB = PersonaB != null ? PersonaB.Clone() : null,
                NameA = NameA ?? string.Empty,
                NameB = NameB ?? string.Empty,
                World = World ?? string.Empty,
                Mode = Mode ?? "random",
                TurnGeneration = TurnGeneration,
                ExprControl = ExprControl,
                ExpressionNamesA = CopyStrings(ExpressionNamesA),
                ActionNamesA = CopyStrings(ActionNamesA),
                ExpressionNamesB = CopyStrings(ExpressionNamesB),
                ActionNamesB = CopyStrings(ActionNamesB),
                Presets = Presets,
                MouthRateA = MouthRateA,
                MouthRateB = MouthRateB,
                TalkFixedOn = TalkFixedOn,
                TalkFixedSec = TalkFixedSec,
                SceneRule = SceneRule
            };
        }

        private static IReadOnlyList<string> CopyStrings(IReadOnlyList<string> source)
        {
            var list = new List<string>();
            if (source != null)
            {
                for (var i = 0; i < source.Count; i++) list.Add(source[i] ?? string.Empty);
            }

            return list;
        }
    }

    public sealed class MultiReplyItem
    {
        public string Role = "A";
        public string SessionId = string.Empty;
        public string ModelId = string.Empty;
        public string ModelAId = string.Empty;
        public string ModelBId = string.Empty;
        public int TurnGeneration;
        public bool Ok;
        public string Error = string.Empty;
        public string RawReply = string.Empty;
        public string CleanReply = string.Empty;
        public string StoredText = string.Empty;
        public int TalkingMs;
        public ActionTokenParseResult Parsed;
        public bool ExprControl;
        public string UserText = string.Empty;
        public bool RespondsToPeer;
        public int ChainIndex;
    }

    public sealed class MultiTurnStart
    {
        public bool Accepted;
        public ChatSendStatus ImmediateStatus;
        public string ImmediateError = string.Empty;
        public bool RestoreDraft;
        public string UserText = string.Empty;
        public string Generation = string.Empty;
        public int TurnGeneration;
        public string SessionId = string.Empty;
        public string ModelAId = string.Empty;
        public string ModelBId = string.Empty;
        public MultiSendContext Context;
    }

    public sealed class MultiTurnResult
    {
        public ChatSendStatus Status = ChatSendStatus.Ok;
        public string Error = string.Empty;
        public string UserText = string.Empty;
        public bool Cancelled;
        public bool StillActive = true;
        public readonly List<MultiReplyItem> Replies = new List<MultiReplyItem>();
    }

    /// <summary>
    /// 控制器在途回合守卫：当前 pair（aId/bId）+ turnGeneration + 活动回合绑定。
    /// 旧回合（切 B / 画质重载 / 退出后）即使回复到达，也只能写旧 pair 历史，不能改新 B 的视觉或继续自动接话。
    /// </summary>
    public sealed class MultiTurnGuard
    {
        public string CurrentAId { get; private set; } = string.Empty;
        public string CurrentBId { get; private set; } = string.Empty;
        public string CurrentSessionId { get; private set; } = string.Empty;
        public MultiTurnStart ActiveStart { get; private set; }
        public bool Active { get; private set; }

        public void SetPair(string aId, string bId)
        {
            SetPair(aId, bId, string.Empty);
        }

        public void SetPair(string aId, string bId, string sessionId)
        {
            CurrentAId = aId ?? string.Empty;
            CurrentBId = bId ?? string.Empty;
            CurrentSessionId = sessionId ?? string.Empty;
            Detach();
        }

        public void Begin(MultiTurnStart start, string aId, string bId)
        {
            Begin(start, aId, bId, start != null ? start.SessionId : string.Empty);
        }

        public void Begin(MultiTurnStart start, string aId, string bId, string sessionId)
        {
            CurrentAId = aId ?? string.Empty;
            CurrentBId = bId ?? string.Empty;
            CurrentSessionId = sessionId ?? string.Empty;
            ActiveStart = start;
            Active = start != null;
        }

        public void Detach()
        {
            ActiveStart = null;
            Active = false;
        }

        public bool IsCurrentPair(string aId, string bId)
        {
            return string.Equals(aId ?? string.Empty, CurrentAId, StringComparison.Ordinal)
                && string.Equals(bId ?? string.Empty, CurrentBId, StringComparison.Ordinal);
        }

        public bool IsCurrentSession(string sessionId)
        {
            return string.Equals(sessionId ?? string.Empty, CurrentSessionId, StringComparison.Ordinal);
        }

        public bool IsStillActive(MultiTurnStart start, bool open, bool exiting, bool initialized = true)
        {
            if (!open || exiting || !initialized || !Active || start == null) return false;
            if (!ReferenceEquals(ActiveStart, start)) return false;
            if (start.TurnGeneration <= 0) return false;
            if (!IsCurrentPair(start.ModelAId, start.ModelBId)) return false;
            if (!string.Equals(start.SessionId ?? string.Empty, CurrentSessionId, StringComparison.Ordinal)) return false;
            if (start.Context != null
                && (start.Context.TurnGeneration != start.TurnGeneration
                    || !string.Equals(start.Context.ModelAId, CurrentAId, StringComparison.Ordinal)
                    || !string.Equals(start.Context.ModelBId, CurrentBId, StringComparison.Ordinal)
                    || !string.Equals(start.Context.SessionId ?? string.Empty, CurrentSessionId, StringComparison.Ordinal)))
            {
                return false;
            }

            return true;
        }

        public bool AcceptReply(MultiTurnStart start, MultiReplyItem item, bool open, bool exiting,
            bool initialized = true)
        {
            if (item == null || start == null) return false;
            if (!IsStillActive(start, open, exiting, initialized)) return false;
            if (item.TurnGeneration != start.TurnGeneration) return false;
            if (!string.Equals(item.ModelAId, start.ModelAId, StringComparison.Ordinal)) return false;
            if (!string.Equals(item.ModelBId, start.ModelBId, StringComparison.Ordinal)) return false;
            if (!string.Equals(item.SessionId ?? string.Empty, start.SessionId ?? string.Empty,
                    StringComparison.Ordinal)) return false;
            if (!IsCurrentPair(item.ModelAId, item.ModelBId)) return false;
            if (!IsCurrentSession(item.SessionId)) return false;
            return true;
        }
    }

    /// <summary>
    /// D-2 多人剧场调度/请求/历史状态机（纯 C# + 可注入 invoker）：
    /// 随机/轮流/导演、点名、自动接话 ≤2 层且去重、每角色一轮一次、busy 锁、取消、错误/空回复入历史。
    /// </summary>
    public sealed class MultiChatService
    {
        private readonly LlmClient _client;
        private readonly MultiChatInvoker _invoker;
        private bool _busy;
        private CancellationTokenSource _cts;
        private int _generation;
        private string _typingRole = string.Empty;

        public MultiChatService(MultiChatInvoker invoker = null)
        {
            _invoker = invoker;
            _client = new LlmClient();
        }

        public bool Busy { get { return _busy; } }

        public string TypingRole
        {
            get { return _typingRole; }
        }

        public Func<bool> RandomPickA = () => UnityEngine.Random.value < 0.5f;

        public void ResetForTest()
        {
            CancelTurn();
            _typingRole = string.Empty;
            _busy = false;
            _generation++;
        }

        public MultiTurnStart StartTurn(string rawText, MultiSendContext context)
        {
            if (_busy)
            {
                return new MultiTurnStart
                {
                    Accepted = false,
                    ImmediateStatus = ChatSendStatus.Busy
                };
            }

            var text = (rawText ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                return new MultiTurnStart
                {
                    Accepted = false,
                    ImmediateStatus = ChatSendStatus.Empty
                };
            }

            var ctx = context != null ? context.Clone() : new MultiSendContext();
            var validation = ValidateContext(ctx);
            if (!string.IsNullOrEmpty(validation))
            {
                return new MultiTurnStart
                {
                    Accepted = false,
                    ImmediateStatus = ChatSendStatus.Error,
                    ImmediateError = validation,
                    RestoreDraft = true,
                    UserText = text
                };
            }

            if (!string.IsNullOrEmpty(ctx.SessionId))
            {
                ctx.HistoryEpoch = ChatConfigStore.GetMultiTheaterHistoryEpoch(ctx.SessionId);
            }

            var history = LoadHistoryFor(ctx);
            history.Add(new MultiMessage("user", text));
            if (!SaveHistoryFor(ctx, history))
            {
                return new MultiTurnStart
                {
                    Accepted = false,
                    ImmediateStatus = ChatSendStatus.Error,
                    ImmediateError = ChatTexts.HistorySaveFailed,
                    RestoreDraft = true,
                    UserText = text
                };
            }

            _generation++;
            ctx.TurnGeneration = _generation;
            _busy = true;
            _typingRole = string.Empty;
            return new MultiTurnStart
            {
                Accepted = true,
                UserText = text,
                Generation = _generation.ToString(),
                TurnGeneration = _generation,
                SessionId = ctx.SessionId,
                ModelAId = ctx.ModelAId,
                ModelBId = ctx.ModelBId,
                Context = ctx
            };
        }

        private static List<MultiMessage> LoadHistoryFor(MultiSendContext ctx)
        {
            if (!string.IsNullOrEmpty(ctx.SessionId))
            {
                return ChatConfigStore.LoadMultiTheaterHistory(ctx.SessionId);
            }

            return ChatConfigStore.LoadMultiHistory(ctx.ModelAId, ctx.ModelBId);
        }

        private static bool SaveHistoryFor(MultiSendContext ctx, List<MultiMessage> history)
        {
            if (!string.IsNullOrEmpty(ctx.SessionId))
            {
                if (ctx.HistoryEpoch != ChatConfigStore.GetMultiTheaterHistoryEpoch(ctx.SessionId))
                {
                    Debug.Log("CI_MULTI history stale epoch session=[" + ctx.SessionId + "] captured="
                        + ctx.HistoryEpoch + " current="
                        + ChatConfigStore.GetMultiTheaterHistoryEpoch(ctx.SessionId));
                    return true;
                }

                return ChatConfigStore.TrySaveMultiTheaterHistory(ctx.SessionId, history);
            }

            return ChatConfigStore.TrySaveMultiHistory(ctx.ModelAId, ctx.ModelBId, history);
        }

        private static string ValidateContext(MultiSendContext ctx)
        {
            if (string.IsNullOrEmpty(ctx.ModelAId) || string.IsNullOrEmpty(ctx.ModelBId))
            {
                return "角色模型未就绪";
            }

            var nameA = (ctx.NameA ?? string.Empty).Trim();
            var nameB = (ctx.NameB ?? string.Empty).Trim();
            if (nameA.Length == 0 || nameB.Length == 0) return MultiTexts.NameEmptyError;
            if (string.Equals(nameA, nameB, StringComparison.Ordinal)) return MultiTexts.NameDuplicateError;
            var apiA = ChatConfigStore.ResolveRoleApi(ctx.ModelAId);
            var errA = ValidateApi(apiA, "角色 A");
            if (!string.IsNullOrEmpty(errA)) return errA;
            var apiB = ChatConfigStore.ResolveRoleApi(ctx.ModelBId);
            var errB = ValidateApi(apiB, "角色 B");
            if (!string.IsNullOrEmpty(errB)) return errB;
            return string.Empty;
        }

        private static string ValidateApi(MultiRoleApi api, string label)
        {
            if (api == null || string.IsNullOrEmpty(api.baseUrl))
            {
                return label + "：" + ChatTexts.NoBaseUrl;
            }

            if (!LlmClient.IsValidBaseUrl(api.baseUrl))
            {
                return label + "：" + ChatTexts.InvalidBaseUrl;
            }

            if (string.IsNullOrEmpty(api.model))
            {
                return label + "：" + ChatTexts.NoModel;
            }

            return string.Empty;
        }

        public async Task<MultiTurnResult> RunTurnAsync(MultiTurnStart start, Func<bool> stillActive,
            CancellationToken externalToken = default(CancellationToken),
            Action<MultiReplyItem> onReply = null)
        {
            var result = new MultiTurnResult();
            if (start == null || !start.Accepted)
            {
                result.Status = start != null ? start.ImmediateStatus : ChatSendStatus.Error;
                result.Error = start != null ? start.ImmediateError : MultiTexts.UnknownError;
                result.UserText = start != null ? start.UserText : string.Empty;
                return result;
            }

            var ctx = start.Context;
            var gen = start.TurnGeneration;
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(externalToken))
            {
                _cts = linked;
                var token = linked.Token;
                var spoken = new HashSet<string>(StringComparer.Ordinal);
                var queue = new List<string>();
                var chain = 0;
                var cancelled = false;
                try
                {
                    var mention = MultiPromptBuilder.ResolveMention(start.UserText, ctx.NameA, ctx.NameB);
                    if (!string.IsNullOrEmpty(mention))
                    {
                        queue.Add(mention);
                        Debug.Log("CI_MULTI schedule reason=mention who=" + mention);
                    }
                    else if (ctx.Mode == "round")
                    {
                        queue.Add("A");
                        queue.Add("B");
                        Debug.Log("CI_MULTI schedule reason=round");
                    }
                    else if (ctx.Mode == "director")
                    {
                        _typingRole = "director";
                        var directorChoice = await DecideDirectorAsync(ctx, start.UserText, token);
                        if (token.IsCancellationRequested)
                        {
                            cancelled = true;
                        }
                        else
                        {
                            queue.Add(directorChoice);
                            Debug.Log("CI_MULTI schedule reason=director who=" + directorChoice);
                        }
                    }
                    else
                    {
                        var pick = RandomPickA() ? "A" : "B";
                        queue.Add(pick);
                        Debug.Log("CI_MULTI schedule reason=random who=" + pick);
                    }

                    while (queue.Count > 0 && !cancelled && !token.IsCancellationRequested)
                    {
                        var role = queue[0];
                        queue.RemoveAt(0);
                        if (!spoken.Add(role)) continue;
                        if (stillActive != null && !stillActive()) break;
                        _typingRole = role;
                        Debug.Log("CI_MULTI request role=" + role + " model="
                            + (role == "A" ? ctx.ModelAId : ctx.ModelBId));
                        var item = await RequestRoleAsync(ctx, role, start.UserText, token);
                        if (item != null)
                        {
                            item.RespondsToPeer = chain > 0;
                            item.ChainIndex = chain;
                        }
                        if (token.IsCancellationRequested)
                        {
                            cancelled = true;
                            break;
                        }

                        if (item == null)
                        {
                            cancelled = true;
                            break;
                        }

                        result.Replies.Add(item);
                        if (onReply != null)
                        {
                            try { onReply(item); }
                            catch (Exception e)
                            {
                                Debug.LogWarning("[MultiChatService] onReply 回调异常：" + e.Message);
                            }
                        }

                        _typingRole = string.Empty;
                        if (item.Ok && stillActive != null && !stillActive()) continue;
                        if (item.Ok && stillActiveActive(stillActive))
                        {
                            var other = role == "A" ? "B" : "A";
                            var otherName = other == "A" ? ctx.NameA : ctx.NameB;
                            if (chain < 2 && !spoken.Contains(other) && !queue.Contains(other)
                                && MultiPromptBuilder.MentionsName(item.CleanReply, otherName))
                            {
                                chain++;
                                queue.Add(other);
                                Debug.Log("CI_MULTI autoChain from=" + role + " to=" + other + " chain=" + chain);
                            }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                }
                catch (Exception e)
                {
                    result.Status = ChatSendStatus.Error;
                    result.Error = LlmClient.ScrubSecret(e.GetType().Name + ": " + e.Message, string.Empty);
                    Debug.LogWarning("CI_MULTI turn exception=" + result.Error);
                }
                finally
                {
                    if (ReferenceEquals(_cts, linked)) _cts = null;
                    if (gen == _generation)
                    {
                        _busy = false;
                        _typingRole = string.Empty;
                    }
                }

                result.UserText = start.UserText;
                result.Cancelled = cancelled;
                result.StillActive = stillActive == null || stillActive();
                if (result.Status != ChatSendStatus.Error)
                {
                    result.Status = cancelled ? ChatSendStatus.Cancelled
                        : (result.Replies.Count > 0 ? ChatSendStatus.Ok : ChatSendStatus.Error);
                    if (result.Status == ChatSendStatus.Error && string.IsNullOrEmpty(result.Error))
                    {
                        result.Error = MultiTexts.UnknownError;
                    }
                }

                Debug.Log("CI_MULTI turn end status=" + result.Status + " replies=" + result.Replies.Count
                    + " cancelled=" + cancelled + " stillActive=" + result.StillActive);
                return result;
            }
        }

        private static bool stillActiveActive(Func<bool> stillActive)
        {
            return stillActive == null || stillActive();
        }

        private async Task<string> DecideDirectorAsync(MultiSendContext ctx, string userText,
            CancellationToken token)
        {
            var fallback = RandomPickA() ? "A" : "B";
            var api = ChatConfigStore.ResolveRoleApi(ctx.ModelAId);
            var err = ValidateApi(api, "角色 A");
            if (!string.IsNullOrEmpty(err))
            {
                Debug.LogWarning("CI_MULTI director fallback=random reason=" + err);
                return fallback;
            }

            var messages = BuildDirectorMessages(ctx.NameA, ctx.NameB, userText);
            try
            {
                var res = await InvokeAsync(api, messages, token);
                if (res != null && res.Kind == LlmResultKind.Ok)
                {
                    var choice = MultiPromptBuilder.ResolveDirectorChoice(res.Content, fallback == "A");
                    Debug.Log("CI_MULTI director raw=[" + (res.Content ?? string.Empty).Trim() + "] who=" + choice);
                    return choice;
                }

                Debug.Log("CI_MULTI director fallback=random reason="
                    + (res != null && res.Kind == LlmResultKind.Cancelled ? "cancelled" : "error"));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                Debug.LogWarning("CI_MULTI director fallback=random reason="
                    + LlmClient.ScrubSecret(e.Message, api.apiKey));
            }

            return fallback;
        }

        public static List<ChatMessage> BuildDirectorMessages(string nameA, string nameB, string userText)
        {
            return new List<ChatMessage>
            {
                new ChatMessage("system", MultiPromptBuilder.BuildDirectorSystemPrompt(nameA, nameB)),
                new ChatMessage("user", userText ?? string.Empty)
            };
        }

        private async Task<MultiReplyItem> RequestRoleAsync(MultiSendContext ctx, string role,
            string userText, CancellationToken token)
        {
            var isA = role == "A";
            var modelId = isA ? ctx.ModelAId : ctx.ModelBId;
            var fallbackName = isA ? ctx.NameA : ctx.NameB;
            var otherName = isA ? ctx.NameB : ctx.NameA;
            var item = new MultiReplyItem
            {
                Role = role,
                SessionId = ctx.SessionId,
                ModelId = modelId,
                ModelAId = ctx.ModelAId,
                ModelBId = ctx.ModelBId,
                TurnGeneration = ctx.TurnGeneration,
                ExprControl = ctx.ExprControl,
                UserText = userText
            };
            ChatPersona persona = null;
            if (isA && ctx.PersonaA != null) persona = ctx.PersonaA.Clone();
            else if (!isA && ctx.PersonaB != null) persona = ctx.PersonaB.Clone();
            if (persona == null)
            {
                var cfg = ChatConfigStore.LoadModelConfig(modelId);
                persona = cfg.persona != null ? cfg.persona.Clone() : new ChatPersona();
            }

            var system = MultiPromptBuilder.BuildSystemPrompt(new MultiPromptContext
            {
                ModelId = modelId,
                FallbackName = fallbackName,
                OtherName = otherName,
                Persona = persona,
                World = ctx.World,
                ExprControl = ctx.ExprControl,
                ExpressionNames = isA ? ctx.ExpressionNamesA : ctx.ExpressionNamesB,
                ActionNames = isA ? ctx.ActionNamesA : ctx.ActionNamesB,
                Presets = ctx.Presets,
                SceneRule = ctx.SceneRule ?? string.Empty
            });
            var history = LoadHistoryFor(ctx);
            var messages = MultiPromptBuilder.BuildPerspectiveMessages(role, system, history,
                ctx.NameA, ctx.NameB);
            var api = ChatConfigStore.ResolveRoleApi(modelId);
            var err = ValidateApi(api, role == "A" ? "角色 A" : "角色 B");
            if (!string.IsNullOrEmpty(err))
            {
                return AppendError(ctx, item, err);
            }

            LlmChatResult res;
            try
            {
                res = await InvokeAsync(api, messages, token);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                res = LlmChatResult.Fail(ChatTexts.NetworkErrorFormat.Replace("{0}",
                    LlmClient.ScrubSecret(e.Message ?? e.GetType().Name, api.apiKey)));
            }

            if (token.IsCancellationRequested || res == null || res.Kind == LlmResultKind.Cancelled)
            {
                return null;
            }

            if (res.Kind == LlmResultKind.Error)
            {
                var error = string.IsNullOrEmpty(res.Error) ? ChatTexts.UnknownError : res.Error;
                return AppendError(ctx, item, error);
            }

            var raw = (res.Content ?? string.Empty).Trim();
            var exprNames = isA ? ctx.ExpressionNamesA : ctx.ExpressionNamesB;
            var actionNames = isA ? ctx.ActionNamesA : ctx.ActionNamesB;
            var parsed = ActionTokenParser.Parse(raw,
                AiLabelVocab.BuildChatVocabSafe(modelId, exprNames, actionNames));
            var clean = parsed.StrippedText ?? string.Empty;
            if (clean.Length == 0) clean = MultiTexts.EmptyReply;
            var live = LoadHistoryFor(ctx);
            live.Add(new MultiMessage(role, clean));
            if (!SaveHistoryFor(ctx, live))
            {
                return AppendError(ctx, item, ChatTexts.HistorySaveFailed);
            }

            item.Ok = true;
            item.RawReply = raw;
            item.CleanReply = clean;
            item.StoredText = clean;
            item.Parsed = parsed;
            item.TalkingMs = PromptBuilder.TalkMsForAiReply(clean, ctx.TalkFixedOn, ctx.TalkFixedSec);
            item.Error = string.Empty;
            Debug.Log("CI_MULTI reply role=" + role + " model=" + modelId
                + " len=" + clean.Length + " talkingMs=" + item.TalkingMs
                + " actions=" + (parsed != null ? parsed.Matches.Count : 0)
                + " presets=" + (parsed != null ? parsed.PresetTokens.Count : 0));
            return item;
        }

        private static MultiReplyItem AppendError(MultiSendContext ctx, MultiReplyItem item, string error)
        {
            var wrapped = string.Format(MultiTexts.ErrorFormat,
                string.IsNullOrEmpty(error) ? MultiTexts.UnknownError : error);
            var live = LoadHistoryFor(ctx);
            live.Add(new MultiMessage(item.Role, wrapped));
            SaveHistoryFor(ctx, live);
            item.Ok = false;
            item.Error = error ?? MultiTexts.UnknownError;
            item.StoredText = wrapped;
            item.CleanReply = wrapped;
            item.Parsed = null;
            item.TalkingMs = 0;
            Debug.Log("CI_MULTI reply role=" + item.Role + " error=[" + item.Error + "]");
            return item;
        }

        private Task<LlmChatResult> InvokeAsync(MultiRoleApi api, List<ChatMessage> messages,
            CancellationToken token)
        {
            if (_invoker != null)
            {
                return _invoker(api.baseUrl, api.apiKey, api.model, messages, token);
            }

            return _client.ChatAsync(api.baseUrl, api.apiKey, api.model, messages, token);
        }

        /// <summary>取消当前回合：立即释放 busy、停止后续角色/自动接话；已保存的历史不回滚。</summary>
        public void CancelTurn()
        {
            var cts = _cts;
            _cts = null;
            if (cts != null)
            {
                try { cts.Cancel(); }
                catch (Exception e) { Debug.LogWarning("[MultiChatService] 取消失败：" + e.Message); }
            }

            _generation++;
            _busy = false;
            _typingRole = string.Empty;
            Debug.Log("CI_MULTI cancel");
        }
    }
}
