using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace DeskPet
{
    public enum ChatSendStatus
    {
        Ok,
        Error,
        Empty,
        Busy,
        Cancelled
    }

    public sealed class ChatRequestContext
    {
        public string ModelId = string.Empty;
        public string FallbackName = string.Empty;
        public IReadOnlyList<string> ExpressionNames;
        public IReadOnlyList<string> ActionNames;
        public IReadOnlyList<CustomPreset> Presets;
        public float MouthRate = 4.5f;
        public bool TalkFixedOn;
        public float TalkFixedSec = 1.5f;
    }

    public sealed class ChatSendOutcome
    {
        public ChatSendStatus Status;
        public string Error = string.Empty;
        public string StoredText = string.Empty;
        public string RawReply = string.Empty;
        public string CleanReply = string.Empty;
        public int TalkingMs;
        public ActionTokenParseResult Parsed;
        public bool ExprControl;
        public string ModelId = string.Empty;
        public bool RestoreDraft;
        public bool InputAccepted;
        public string UserText = string.Empty;

        public bool Ok
        {
            get { return Status == ChatSendStatus.Ok; }
        }
    }

    public sealed class ChatSendStart
    {
        public bool Accepted;
        public ChatSendOutcome ImmediateOutcome;
        public string UserText = string.Empty;
        public string ModelId = string.Empty;
        public string BaseUrl = string.Empty;
        public string Model = string.Empty;
        internal string ApiKey = string.Empty;
        public List<ChatMessage> RequestMessages;
        public IReadOnlyList<string> ExpressionNames;
        public IReadOnlyList<string> ActionNames;
        public IReadOnlyList<CustomPreset> Presets;
        public float MouthRate = 4.5f;
        public bool TalkFixedOn;
        public float TalkFixedSec = 1.5f;
        public bool ExprControl = true;
        public bool Cancelled;
        public int Generation;
    }

    /// <summary>
    /// D-1 聊天业务状态机（纯 C#）：busy 锁、历史存 200/喂 49、错误入历史、
    /// 动作/预设解析；UI 只做绑定与展示。
    /// </summary>
    public sealed class ChatService
    {
        private readonly LlmClient _client;
        private bool _busy;
        private ChatSendStart _active;
        private int _generation;

        public ChatService(LlmClient client = null)
        {
            _client = client ?? new LlmClient();
        }

        public LlmClient Client
        {
            get { return _client; }
        }

        public bool Busy
        {
            get { return _busy; }
        }

        public static ChatSendOutcome MakeOutcome(ChatSendStatus status, string error, bool restoreDraft)
        {
            return new ChatSendOutcome
            {
                Status = status,
                Error = error ?? string.Empty,
                RestoreDraft = restoreDraft
            };
        }

        private static ChatSendStart Rejected(ChatSendOutcome outcome)
        {
            return new ChatSendStart { Accepted = false, ImmediateOutcome = outcome };
        }

        /// <summary>
        /// 发送前同步阶段：校验配置、写入用户消息、拼装 system+历史（最近 49 条）。
        /// 返回 Accepted=true 后由调用方异步请求，再调 CompleteSend；可随时 CancelSend。
        /// </summary>
        public ChatSendStart StartSend(string rawText, ChatRequestContext context)
        {
            if (_busy)
            {
                return Rejected(MakeOutcome(ChatSendStatus.Busy, string.Empty, false));
            }

            var text = (rawText ?? string.Empty).Trim();
            var ctx = context ?? new ChatRequestContext();
            if (text.Length == 0)
            {
                return Rejected(MakeOutcome(ChatSendStatus.Empty, string.Empty, false));
            }

            var llm = ChatConfigStore.LoadLlm();
            if (string.IsNullOrEmpty(llm.baseUrl))
            {
                return Rejected(ValidationError(ctx.ModelId, ChatTexts.NoBaseUrl, true));
            }

            if (string.IsNullOrEmpty(llm.model))
            {
                return Rejected(ValidationError(ctx.ModelId, ChatTexts.NoModel, true));
            }

            if (!LlmClient.IsValidBaseUrl(llm.baseUrl))
            {
                return Rejected(ValidationError(ctx.ModelId, ChatTexts.InvalidBaseUrl, true));
            }

            var history = ChatConfigStore.LoadHistory(ctx.ModelId);
            history.Add(new ChatMessage("user", text));
            if (!ChatConfigStore.TrySaveHistory(ctx.ModelId, history))
            {
                return Rejected(MakeOutcome(ChatSendStatus.Error, ChatTexts.HistorySaveFailed, true));
            }

            var modelConfig = ChatConfigStore.LoadModelConfig(ctx.ModelId);
            var persona = modelConfig.persona ?? new ChatPersona();
            var systemPrompt = PromptBuilder.BuildSystemPrompt(new ChatPromptInput
            {
                Persona = persona,
                ModelId = ctx.ModelId,
                FallbackName = ctx.FallbackName,
                ExprControl = modelConfig.exprControl,
                ExpressionNames = ctx.ExpressionNames,
                ActionNames = ctx.ActionNames,
                Presets = ctx.Presets,
                FreePrompt = persona.freePrompt,
                FreePromptEnabled = persona.freePromptEnabled
            });
            var messages = PromptBuilder.BuildMessages(systemPrompt, history);

            var start = new ChatSendStart
            {
                Accepted = true,
                UserText = text,
                ModelId = ctx.ModelId ?? string.Empty,
                BaseUrl = llm.baseUrl,
                Model = llm.model,
                ApiKey = llm.apiKey,
                RequestMessages = messages,
                ExpressionNames = Snapshot(ctx.ExpressionNames),
                ActionNames = Snapshot(ctx.ActionNames),
                Presets = SnapshotPresets(ctx.Presets),
                MouthRate = ctx.MouthRate,
                TalkFixedOn = ctx.TalkFixedOn,
                TalkFixedSec = ctx.TalkFixedSec,
                ExprControl = modelConfig.exprControl,
                Generation = ++_generation
            };
            _active = start;
            _busy = true;
            return start;
        }

        private ChatSendOutcome ValidationError(string modelId, string error, bool restoreDraft)
        {
            AppendAssistantError(modelId, error);
            return new ChatSendOutcome
            {
                Status = ChatSendStatus.Error,
                Error = error,
                StoredText = string.Format(ChatTexts.ErrorFormat, error),
                RestoreDraft = restoreDraft,
                InputAccepted = false
            };
        }

        public Task<LlmChatResult> RequestAsync(ChatSendStart start, CancellationToken token)
        {
            if (start == null || !start.Accepted)
            {
                return Task.FromResult(LlmChatResult.Fail(ChatTexts.UnknownError));
            }

            return _client.ChatAsync(start.BaseUrl, start.ApiKey, start.Model, start.RequestMessages, token);
        }

        public Task<LlmModelsResult> FetchModelsAsync(string baseUrl, string apiKey, CancellationToken token)
        {
            return _client.FetchModelsAsync((baseUrl ?? string.Empty).Trim(), apiKey, token);
        }

        public async Task<ChatSendOutcome> SendAsync(string rawText, ChatRequestContext context,
            CancellationToken token)
        {
            var start = StartSend(rawText, context);
            if (!start.Accepted)
            {
                return start.ImmediateOutcome;
            }

            LlmChatResult result;
            try
            {
                result = await RequestAsync(start, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                result = LlmChatResult.Cancel();
            }
            catch (Exception e)
            {
                result = LlmChatResult.Fail(ChatTexts.NetworkErrorFormat.Replace("{0}",
                    LlmClient.ScrubSecret(e.Message ?? e.GetType().Name, start.ApiKey)));
            }

            return CompleteSend(start, result);
        }

        /// <summary>请求完成后的同步阶段（主线程调用）：更新历史、解析回复、释放 busy。</summary>
        public ChatSendOutcome CompleteSend(ChatSendStart start, LlmChatResult result)
        {
            if (start == null || !start.Accepted)
            {
                return MakeOutcome(ChatSendStatus.Error, ChatTexts.UnknownError, false);
            }

            if (start.Cancelled || !ReferenceEquals(_active, start)
                || start.Generation != _generation)
            {
                return CancelledOutcome(start, false);
            }

            _active = null;
            _busy = false;
            result = result ?? LlmChatResult.Fail(ChatTexts.UnknownError);

            if (result.Kind == LlmResultKind.Cancelled)
            {
                RollbackUserMessage(start);
                return CancelledOutcome(start, true);
            }

            if (result.Kind == LlmResultKind.Error)
            {
                var error = string.IsNullOrEmpty(result.Error) ? ChatTexts.UnknownError : result.Error;
                var stored = AppendAssistantError(start.ModelId, error);
                return new ChatSendOutcome
                {
                    Status = ChatSendStatus.Error,
                    Error = error,
                    StoredText = stored,
                    ExprControl = start.ExprControl,
                    ModelId = start.ModelId,
                    RestoreDraft = false,
                    InputAccepted = true,
                    UserText = start.UserText
                };
            }

            var raw = (result.Content ?? string.Empty).Trim();
            var vocab = AiLabelVocab.BuildChatVocabSafe(start.ModelId, start.ExpressionNames,
                start.ActionNames);
            var parsed = ActionTokenParser.Parse(raw, vocab);
            var clean = parsed.StrippedText ?? string.Empty;
            if (clean.Length == 0)
            {
                clean = ChatTexts.EmptyReply;
            }

            var history = ChatConfigStore.LoadHistory(start.ModelId);
            history.Add(new ChatMessage("assistant", clean));
            if (!ChatConfigStore.TrySaveHistory(start.ModelId, history))
            {
                return new ChatSendOutcome
                {
                    Status = ChatSendStatus.Error,
                    Error = ChatTexts.HistorySaveFailed,
                    StoredText = string.Empty,
                    ExprControl = start.ExprControl,
                    ModelId = start.ModelId,
                    RestoreDraft = false,
                    InputAccepted = true,
                    UserText = start.UserText
                };
            }

            return new ChatSendOutcome
            {
                Status = ChatSendStatus.Ok,
                StoredText = clean,
                RawReply = raw,
                CleanReply = clean,
                TalkingMs = PromptBuilder.TalkMsForAiReply(clean, start.TalkFixedOn, start.TalkFixedSec),
                Parsed = parsed,
                ExprControl = start.ExprControl,
                ModelId = start.ModelId,
                RestoreDraft = false,
                InputAccepted = true,
                UserText = start.UserText
            };
        }

        /// <summary>取消当前请求：立即清 busy、回滚刚写入的用户消息、释放等待；不写错误历史。</summary>
        public void CancelSend(ChatSendStart start)
        {
            if (start == null || !start.Accepted)
            {
                return;
            }

            if (start.Cancelled)
            {
                if (ReferenceEquals(_active, start))
                {
                    _active = null;
                    _busy = false;
                }

                return;
            }

            start.Cancelled = true;
            _generation++;
            if (ReferenceEquals(_active, start))
            {
                _active = null;
                _busy = false;
            }

            // 仅当用户消息仍是被取消请求写入的最后一条时回滚
            RollbackUserMessage(start);
        }

        public void AbortAndReset()
        {
            var active = _active;
            if (active != null)
            {
                CancelSend(active);
                return;
            }

            _active = null;
            _busy = false;
        }

        private ChatSendOutcome CancelledOutcome(ChatSendStart start, bool restoreDraft)
        {
            if (ReferenceEquals(_active, start))
            {
                _active = null;
                _busy = false;
            }

            return new ChatSendOutcome
            {
                Status = ChatSendStatus.Cancelled,
                ExprControl = start != null && start.ExprControl,
                ModelId = start != null ? start.ModelId : string.Empty,
                RestoreDraft = restoreDraft,
                InputAccepted = true,
                UserText = start != null ? start.UserText : string.Empty
            };
        }

        private static void RollbackUserMessage(ChatSendStart start)
        {
            if (start == null)
            {
                return;
            }

            var history = ChatConfigStore.LoadHistory(start.ModelId);
            if (history.Count > 0)
            {
                var last = history[history.Count - 1];
                if (last != null && last.role == "user" && last.content == start.UserText)
                {
                    history.RemoveAt(history.Count - 1);
                    ChatConfigStore.SaveHistory(start.ModelId, history);
                }
            }
        }

        private static string AppendAssistantError(string modelId, string error)
        {
            var wrapped = string.Format(ChatTexts.ErrorFormat,
                string.IsNullOrEmpty(error) ? ChatTexts.UnknownError : error);
            var history = ChatConfigStore.LoadHistory(modelId);
            history.Add(new ChatMessage("assistant", wrapped));
            ChatConfigStore.SaveHistory(modelId, history);
            return wrapped;
        }

        private static IReadOnlyList<string> Snapshot(IReadOnlyList<string> source)
        {
            if (source == null)
            {
                return new string[0];
            }

            var copy = new List<string>(source.Count);
            for (var i = 0; i < source.Count; i++)
            {
                copy.Add(source[i] ?? string.Empty);
            }

            return copy;
        }

        private static IReadOnlyList<CustomPreset> SnapshotPresets(IReadOnlyList<CustomPreset> source)
        {
            if (source == null)
            {
                return new CustomPreset[0];
            }

            var copy = new List<CustomPreset>(source.Count);
            for (var i = 0; i < source.Count; i++)
            {
                if (source[i] != null)
                {
                    copy.Add(source[i]);
                }
            }

            return copy;
        }
    }
}
