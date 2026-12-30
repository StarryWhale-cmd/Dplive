using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DeskPet.Story;

namespace DeskPet
{
    public enum LlmResultKind
    {
        Ok,
        Error,
        Cancelled
    }

    public sealed class LlmChatResult
    {
        public LlmResultKind Kind;
        public string Content = string.Empty;
        public string Error = string.Empty;

        public bool Ok
        {
            get { return Kind == LlmResultKind.Ok; }
        }

        public bool Cancelled
        {
            get { return Kind == LlmResultKind.Cancelled; }
        }

        public static LlmChatResult Success(string content)
        {
            return new LlmChatResult { Kind = LlmResultKind.Ok, Content = content ?? string.Empty };
        }

        public static LlmChatResult Fail(string error)
        {
            return new LlmChatResult { Kind = LlmResultKind.Error, Error = error ?? string.Empty };
        }

        public static LlmChatResult Cancel()
        {
            return new LlmChatResult { Kind = LlmResultKind.Cancelled };
        }
    }

    public sealed class LlmModelsResult
    {
        public LlmResultKind Kind;
        public readonly List<string> Models = new List<string>();
        public string Error = string.Empty;

        public bool Ok
        {
            get { return Kind == LlmResultKind.Ok; }
        }

        public bool Cancelled
        {
            get { return Kind == LlmResultKind.Cancelled; }
        }

        public static LlmModelsResult Success(List<string> models)
        {
            var result = new LlmModelsResult { Kind = LlmResultKind.Ok };
            if (models != null)
            {
                result.Models.AddRange(models);
            }

            return result;
        }

        public static LlmModelsResult Fail(string error)
        {
            return new LlmModelsResult { Kind = LlmResultKind.Error, Error = error ?? string.Empty };
        }

        public static LlmModelsResult Cancel()
        {
            return new LlmModelsResult { Kind = LlmResultKind.Cancelled };
        }
    }

    /// <summary>
    /// OpenAI 兼容传输：POST /chat/completions、GET /models。
    /// 异步可取消、默认 45s 超时、错误可读、密钥只进 Authorization 头不进错误/日志。
    /// </summary>
    public sealed class LlmClient
    {
        public const float DefaultTimeoutSeconds = 45f;
        public const float MinTimeoutSeconds = 1f;

        public float TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;

        public static string NormalizeBaseUrl(string baseUrl)
        {
            return (baseUrl ?? string.Empty).Trim().TrimEnd('/');
        }

        public static bool IsValidBaseUrl(string baseUrl)
        {
            var normalized = NormalizeBaseUrl(baseUrl);
            if (normalized.Length == 0)
            {
                return false;
            }

            Uri uri;
            return Uri.TryCreate(normalized, UriKind.Absolute, out uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
        }

        public async Task<LlmChatResult> ChatAsync(string baseUrl, string apiKey, string model,
            IReadOnlyList<ChatMessage> messages, CancellationToken token)
        {
            var url = NormalizeBaseUrl(baseUrl);
            if (url.Length == 0)
            {
                return LlmChatResult.Fail(ChatTexts.NoBaseUrl);
            }

            if (string.IsNullOrWhiteSpace(model))
            {
                return LlmChatResult.Fail(ChatTexts.NoModel);
            }

            if (!IsValidBaseUrl(url))
            {
                return LlmChatResult.Fail(ChatTexts.InvalidBaseUrl);
            }

            if (token.IsCancellationRequested)
            {
                return LlmChatResult.Cancel();
            }

            var body = BuildChatRequestJson(model.Trim(), messages);
            using (var client = new HttpClient())
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (var request = new HttpRequestMessage(HttpMethod.Post, url + "/chat/completions"))
            {
                linked.CancelAfter(TimeSpan.FromSeconds(Math.Max(MinTimeoutSeconds, TimeoutSeconds)));
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                ApplyAuth(request, apiKey);
                try
                {
                    using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead,
                        linked.Token).ConfigureAwait(false))
                    {
                        var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        if (!response.IsSuccessStatusCode)
                        {
                            return LlmChatResult.Fail(FormatHttpError((int)response.StatusCode, text, apiKey));
                        }

                        var content = ParseChatContent(text);
                        if (content == null)
                        {
                            return LlmChatResult.Fail(ChatTexts.InvalidResponse);
                        }

                        return LlmChatResult.Success(content);
                    }
                }
                catch (OperationCanceledException)
                {
                    if (token.IsCancellationRequested)
                    {
                        return LlmChatResult.Cancel();
                    }

                    return LlmChatResult.Fail(FormatTimeoutError());
                }
                catch (HttpRequestException e)
                {
                    return LlmChatResult.Fail(FormatNetworkError(e, apiKey));
                }
                catch (Exception e)
                {
                    return LlmChatResult.Fail(ChatTexts.NetworkErrorFormat.Replace("{0}",
                        ScrubSecret(e.Message ?? e.GetType().Name, apiKey)));
                }
            }
        }

        public async Task<LlmModelsResult> FetchModelsAsync(string baseUrl, string apiKey,
            CancellationToken token)
        {
            var url = NormalizeBaseUrl(baseUrl);
            if (url.Length == 0)
            {
                return LlmModelsResult.Fail(ChatTexts.NoBaseUrl);
            }

            if (!IsValidBaseUrl(url))
            {
                return LlmModelsResult.Fail(ChatTexts.InvalidBaseUrl);
            }

            if (token.IsCancellationRequested)
            {
                return LlmModelsResult.Cancel();
            }

            using (var client = new HttpClient())
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (var request = new HttpRequestMessage(HttpMethod.Get, url + "/models"))
            {
                linked.CancelAfter(TimeSpan.FromSeconds(Math.Max(MinTimeoutSeconds, TimeoutSeconds)));
                ApplyAuth(request, apiKey);
                try
                {
                    using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead,
                        linked.Token).ConfigureAwait(false))
                    {
                        var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        if (!response.IsSuccessStatusCode)
                        {
                            return LlmModelsResult.Fail(FormatHttpError((int)response.StatusCode, text, apiKey));
                        }

                        List<string> models;
                        if (!TryParseModels(text, out models))
                        {
                            return LlmModelsResult.Fail(ChatTexts.InvalidResponse);
                        }

                        return LlmModelsResult.Success(models);
                    }
                }
                catch (OperationCanceledException)
                {
                    if (token.IsCancellationRequested)
                    {
                        return LlmModelsResult.Cancel();
                    }

                    return LlmModelsResult.Fail(FormatTimeoutError());
                }
                catch (HttpRequestException e)
                {
                    return LlmModelsResult.Fail(FormatNetworkError(e, apiKey));
                }
                catch (Exception e)
                {
                    return LlmModelsResult.Fail(ChatTexts.NetworkErrorFormat.Replace("{0}",
                        ScrubSecret(e.Message ?? e.GetType().Name, apiKey)));
                }
            }
        }

        private static void ApplyAuth(HttpRequestMessage request, string apiKey)
        {
            if (!string.IsNullOrEmpty(apiKey))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
            }
        }

        private string FormatTimeoutError()
        {
            var seconds = Math.Max(1, (int)Math.Round(TimeoutSeconds));
            return string.Format(CultureInfo.InvariantCulture, ChatTexts.TimeoutFormat, seconds);
        }

        private static string FormatNetworkError(HttpRequestException e, string apiKey)
        {
            var detail = e.InnerException != null && !string.IsNullOrEmpty(e.InnerException.Message)
                ? e.InnerException.Message
                : (e.Message ?? e.GetType().Name);
            return string.Format(CultureInfo.InvariantCulture, ChatTexts.NetworkErrorFormat,
                ScrubSecret(detail, apiKey));
        }

        public static string BuildChatRequestJson(string model, IReadOnlyList<ChatMessage> messages)
        {
            var sb = new StringBuilder();
            sb.Append("{\"model\":\"").Append(EscapeJson(model ?? string.Empty)).Append("\",");
            sb.Append("\"messages\":[");
            if (messages != null)
            {
                var first = true;
                for (var i = 0; i < messages.Count; i++)
                {
                    var message = messages[i];
                    if (message == null)
                    {
                        continue;
                    }

                    if (!first)
                    {
                        sb.Append(',');
                    }

                    first = false;
                    sb.Append("{\"role\":\"").Append(EscapeJson(message.role ?? string.Empty))
                        .Append("\",\"content\":\"").Append(EscapeJson(message.content ?? string.Empty))
                        .Append("\"}");
                }
            }

            sb.Append("],\"temperature\":0.85,\"max_tokens\":512,\"stream\":false}");
            return sb.ToString();
        }

        private static string EscapeJson(string value)
        {
            var sb = new StringBuilder(value.Length + 16);
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                        {
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }

                        break;
                }
            }

            return sb.ToString();
        }

        /// <summary>解析 choices[0].message.content；空回复返回 ""；结构不对返回 null。</summary>
        public static string ParseChatContent(string json)
        {
            try
            {
                var root = MiniJson.ParseObject(json);
                if (root == null)
                {
                    return null;
                }

                object choicesObj;
                if (!root.TryGetValue("choices", out choicesObj))
                {
                    return null;
                }

                var choices = MiniJson.AsArray(choicesObj);
                if (choices == null || choices.Count == 0)
                {
                    return null;
                }

                var first = MiniJson.AsObject(choices[0]);
                if (first == null)
                {
                    return null;
                }

                object messageObj;
                if (!first.TryGetValue("message", out messageObj))
                {
                    return null;
                }

                var message = MiniJson.AsObject(messageObj);
                if (message == null)
                {
                    return null;
                }

                object contentObj;
                if (!message.TryGetValue("content", out contentObj))
                {
                    return null;
                }

                return contentObj == null ? string.Empty : MiniJson.AsString(contentObj, string.Empty);
            }
            catch (Exception)
            {
                // 响应不是合法 JSON / 结构异常时按无法解析处理
                return null;
            }
        }

        /// <summary>兼容 data[].id 与 models[].name，去重保序。</summary>
        public static bool TryParseModels(string json, out List<string> models)
        {
            models = new List<string>();
            try
            {
                var root = MiniJson.ParseObject(json);
                if (root == null)
                {
                    return false;
                }

                var seen = new HashSet<string>(StringComparer.Ordinal);
                AppendModelArray(root, "data", "id", models, seen);
                AppendModelArray(root, "models", "name", models, seen);
                AppendModelArray(root, "models", "id", models, seen);
                return true;
            }
            catch (Exception)
            {
                // JSON 解析失败返回 false，由调用方给出可读错误
                models = new List<string>();
                return false;
            }
        }

        private static void AppendModelArray(Dictionary<string, object> root, string key, string field,
            List<string> output, HashSet<string> seen)
        {
            object listObj;
            if (!root.TryGetValue(key, out listObj))
            {
                return;
            }

            var list = MiniJson.AsArray(listObj);
            if (list == null)
            {
                return;
            }

            for (var i = 0; i < list.Count; i++)
            {
                string name = null;
                var obj = MiniJson.AsObject(list[i]);
                if (obj != null)
                {
                    object val;
                    if (obj.TryGetValue(field, out val))
                    {
                        name = MiniJson.AsString(val, string.Empty);
                    }
                }
                else if (list[i] is string)
                {
                    name = (string)list[i];
                }

                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                var trimmed = name.Trim();
                if (trimmed.Length > 0 && seen.Add(trimmed))
                {
                    output.Add(trimmed);
                }
            }
        }

        public static string FormatHttpError(int status, string responseBody, string apiKey)
        {
            var message = ExtractErrorMessage(responseBody);
            message = ScrubSecret(message, apiKey);
            if (message.Length > 240)
            {
                message = message.Substring(0, 240);
            }

            if (message.Length == 0)
            {
                message = ChatTexts.RequestFailed;
            }

            var suffix = string.Empty;
            if (status == 401)
            {
                suffix = "（" + ChatTexts.UnauthorizedHint + "）";
            }
            else if (status == 429)
            {
                suffix = "（" + ChatTexts.RateLimitHint + "）";
            }
            else if (status >= 500)
            {
                suffix = "（" + ChatTexts.ServerErrorHint + "）";
            }

            return "HTTP " + status + ": " + message + suffix;
        }

        private static string ExtractErrorMessage(string responseBody)
        {
            if (string.IsNullOrWhiteSpace(responseBody))
            {
                return string.Empty;
            }

            try
            {
                var root = MiniJson.ParseObject(responseBody);
                if (root != null)
                {
                    object errorObj;
                    if (root.TryGetValue("error", out errorObj))
                    {
                        var errorDict = MiniJson.AsObject(errorObj);
                        if (errorDict != null)
                        {
                            object msg;
                            if (errorDict.TryGetValue("message", out msg))
                            {
                                var text = MiniJson.AsString(msg, string.Empty).Trim();
                                if (text.Length > 0)
                                {
                                    return text;
                                }
                            }
                        }
                        else if (errorObj is string)
                        {
                            var text = ((string)errorObj).Trim();
                            if (text.Length > 0)
                            {
                                return text;
                            }
                        }
                    }

                    object topMessage;
                    if (root.TryGetValue("message", out topMessage))
                    {
                        var text = MiniJson.AsString(topMessage, string.Empty).Trim();
                        if (text.Length > 0)
                        {
                            return text;
                        }
                    }

                    object detail;
                    if (root.TryGetValue("detail", out detail))
                    {
                        var text = MiniJson.AsString(detail, string.Empty).Trim();
                        if (text.Length > 0)
                        {
                            return text;
                        }
                    }
                }
            }
            catch (Exception)
            {
                // 非 JSON 错误页回退纯文本摘要
            }

            return responseBody.Trim();
        }

        public static string ScrubSecret(string value, string apiKey)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            var key = (apiKey ?? string.Empty).Trim();
            if (key.Length > 0 && value.IndexOf(key, StringComparison.Ordinal) >= 0)
            {
                value = value.Replace(key, "***");
            }

            return value;
        }
    }
}
