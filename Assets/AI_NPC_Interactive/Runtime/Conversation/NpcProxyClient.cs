using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace AI_NPC_Interactive
{
    /// <summary>Unity-side client for the local proxy. Provider credentials are never sent to or stored in Unity.</summary>
    public sealed class NpcProxyClient
    {
        private readonly NpcRuntimeConfig config;
        private readonly HashSet<UnityWebRequest> activeRequests = new HashSet<UnityWebRequest>();

        public NpcProxyClient(NpcRuntimeConfig config)
        {
            this.config = config;
        }

        public NpcChatRequest CreateChatRequest(List<NpcChatMessage> messages)
        {
            return new NpcChatRequest
            {
                model = config.model,
                messages = messages.ToArray(),
                stream = true,
                max_tokens = Mathf.Clamp(config.maxReplyTokens, 128, 8192),
                thinking = new NpcThinking { type = "disabled" },
                tools = new[] { CreateNpcActionTool() },
                tool_choice = "auto"
            };
        }

        public void CancelAllRequests()
        {
            foreach (UnityWebRequest request in activeRequests)
            {
                if (request != null && !request.isDone)
                    request.Abort();
            }
            activeRequests.Clear();
        }

        public IEnumerator CheckHealth(Action<NpcServiceCapabilities> onSuccess)
        {
            using (var request = UnityWebRequest.Get(config.NormalizedServiceUrl + "/health"))
            {
                request.timeout = 8;
                AddAccessToken(request);
                yield return request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success)
                {
                    onSuccess?.Invoke(new NpcServiceCapabilities());
                    yield break;
                }

                try
                {
                    onSuccess?.Invoke(JsonUtility.FromJson<NpcServiceCapabilities>(request.downloadHandler.text)
                                      ?? new NpcServiceCapabilities());
                }
                catch
                {
                    onSuccess?.Invoke(new NpcServiceCapabilities());
                }
            }
        }

        public IEnumerator StreamChat(
            NpcChatRequest body,
            Action<string> onText,
            Action<NpcToolCallDelta[]> onToolDeltas,
            Action<string> onError)
        {
            string url = config.NormalizedServiceUrl + "/v1/chat/completions";
            byte[] json = Encoding.UTF8.GetBytes(JsonUtility.ToJson(body));
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST)
                {
                    uploadHandler = new UploadHandlerRaw(json),
                    downloadHandler = new NpcSseDownloadHandler(),
                    timeout = Mathf.Clamp(config.requestTimeoutSeconds, 15, 300)
                };
                request.SetRequestHeader("Content-Type", "application/json; charset=utf-8");
                request.SetRequestHeader("Accept", "text/event-stream");
                AddAccessToken(request);

                bool retry = false;
                float retryDelay = 1f;
                using (request)
                {
                    activeRequests.Add(request);
                    NpcSseDownloadHandler handler = (NpcSseDownloadHandler)request.downloadHandler;
                    UnityWebRequestAsyncOperation operation;
                    try
                    {
                        operation = request.SendWebRequest();
                    }
                    catch (Exception exception)
                    {
                        activeRequests.Remove(request);
                        onError?.Invoke("无法连接到 NPC 服务：" + exception.Message);
                        yield break;
                    }

                    while (!operation.isDone)
                    {
                        DrainEvents(handler.Events, onText, onToolDeltas, onError);
                        yield return null;
                    }

                    handler.Finish();
                    DrainEvents(handler.Events, onText, onToolDeltas, onError);

                    if (request.result != UnityWebRequest.Result.Success)
                    {
                        string detail = GetApiError(handler.ErrorBody);
                        if (string.IsNullOrEmpty(detail))
                            detail = request.error;
                        if (string.IsNullOrEmpty(detail))
                            detail = "HTTP " + request.responseCode;

                        long statusCode = request.responseCode;
                        retry = attempt == 0 && !handler.HasParsedEvents &&
                                (statusCode == 429 || statusCode == 502 || statusCode == 503 || statusCode == 504);
                        retryDelay = GetRetryDelay(request);
                        if (!retry)
                            onError?.Invoke("对话请求失败：" + detail);
                    }
                    activeRequests.Remove(request);
                }

                if (!retry)
                    yield break;
                if (retryDelay > 10f)
                {
                    onError?.Invoke("请求受到限流，请稍后重试。");
                    yield break;
                }
                yield return new WaitForSecondsRealtime(retryDelay);
            }
        }

        public IEnumerator Transcribe(byte[] wav, Action<string> onSuccess, Action<string> onError)
        {
            var form = new WWWForm();
            form.AddField("model", string.IsNullOrWhiteSpace(config.transcriptionModel) ? "whisper-1" : config.transcriptionModel.Trim());
            form.AddBinaryData("file", wav, "voice.wav", "audio/wav");
            using (UnityWebRequest request = UnityWebRequest.Post(config.NormalizedServiceUrl + "/v1/audio/transcriptions", form))
            {
                activeRequests.Add(request);
                request.timeout = Mathf.Clamp(config.requestTimeoutSeconds, 15, 300);
                AddAccessToken(request);
                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    onError?.Invoke("语音识别失败：" + GetRequestError(request));
                    activeRequests.Remove(request);
                    yield break;
                }

                try
                {
                    NpcTranscriptionResponse response = JsonUtility.FromJson<NpcTranscriptionResponse>(request.downloadHandler.text);
                    if (response == null || string.IsNullOrWhiteSpace(response.text))
                        onError?.Invoke("没有识别到清晰的语音，请再试一次。");
                    else
                        onSuccess?.Invoke(response.text.Trim());
                }
                catch (Exception exception)
                {
                    onError?.Invoke("无法读取语音识别结果：" + exception.Message);
                }
                activeRequests.Remove(request);
            }
        }

        public IEnumerator SynthesizeSpeech(string text, Action<AudioClip> onSuccess, Action<string> onError)
        {
            var body = new NpcSpeechRequest
            {
                model = string.IsNullOrWhiteSpace(config.speechModel) ? "tts-1" : config.speechModel.Trim(),
                input = text,
                voice = string.IsNullOrWhiteSpace(config.speechVoice) ? "alloy" : config.speechVoice.Trim(),
                response_format = "mp3"
            };

            string url = config.NormalizedServiceUrl + "/v1/audio/speech";
            using (var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST))
            {
                activeRequests.Add(request);
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(body)));
                request.downloadHandler = new DownloadHandlerAudioClip(url, AudioType.MPEG);
                request.timeout = Mathf.Clamp(config.requestTimeoutSeconds, 15, 300);
                request.SetRequestHeader("Content-Type", "application/json; charset=utf-8");
                request.SetRequestHeader("Accept", "audio/mpeg");
                AddAccessToken(request);
                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    onError?.Invoke("语音合成失败：" + GetRequestError(request));
                    activeRequests.Remove(request);
                    yield break;
                }

                AudioClip clip = DownloadHandlerAudioClip.GetContent(request);
                if (clip == null)
                    onError?.Invoke("语音服务没有返回可播放的音频。");
                else
                    onSuccess?.Invoke(clip);
                activeRequests.Remove(request);
            }
        }

        private void AddAccessToken(UnityWebRequest request)
        {
            if (!string.IsNullOrWhiteSpace(config.proxyAccessToken))
                request.SetRequestHeader("Authorization", "Bearer " + config.proxyAccessToken.Trim());
        }

        private static NpcChatTool CreateNpcActionTool()
        {
            return new NpcChatTool
            {
                function = new NpcChatToolFunction
                {
                    name = "npc_action",
                    description = "执行一个安全的 NPC 外观动作并设置角色情绪。不控制场景外设备或资源。",
                    parameters = new NpcActionParameters
                    {
                        type = "object",
                        additionalProperties = false,
                        required = new[] { "action", "mood" },
                        properties = new NpcActionProperties
                        {
                            action = new NpcStringEnumProperty
                            {
                                type = "string",
                                description = "只选择一个外观动作。",
                                @enum = new[] { "idle", "wave", "nod", "point_left", "point_right" }
                            },
                            mood = new NpcStringEnumProperty
                            {
                                type = "string",
                                description = "NPC 面部和颜色表现。",
                                @enum = new[] { "calm", "happy", "curious", "concerned" }
                            }
                        }
                    }
                }
            };
        }

        private static void DrainEvents(
            ConcurrentQueue<NpcServerSentEvent> events,
            Action<string> onText,
            Action<NpcToolCallDelta[]> onToolDeltas,
            Action<string> onError)
        {
            while (events.TryDequeue(out NpcServerSentEvent serverEvent))
            {
                if (serverEvent.Data == "[DONE]")
                    continue;

                try
                {
                    NpcStreamEnvelope envelope = JsonUtility.FromJson<NpcStreamEnvelope>(serverEvent.Data);
                    if (envelope == null)
                        continue;
                    if (envelope.error != null && !string.IsNullOrEmpty(envelope.error.message))
                    {
                        onError?.Invoke(envelope.error.message);
                        continue;
                    }

                    if (envelope.choices == null)
                        continue;
                    foreach (NpcStreamChoice choice in envelope.choices)
                    {
                        if (choice == null || choice.delta == null)
                            continue;
                        if (!string.IsNullOrEmpty(choice.delta.content))
                            onText?.Invoke(choice.delta.content);
                        if (choice.delta.tool_calls != null && choice.delta.tool_calls.Length > 0)
                            onToolDeltas?.Invoke(choice.delta.tool_calls);
                    }
                }
                catch (Exception exception)
                {
                    onError?.Invoke("无法解析流式响应：" + exception.Message);
                }
            }
        }

        private static string GetRequestError(UnityWebRequest request)
        {
            string detail = GetApiError(request.downloadHandler != null ? request.downloadHandler.text : null);
            if (!string.IsNullOrEmpty(detail))
                return detail;
            return string.IsNullOrEmpty(request.error) ? "HTTP " + request.responseCode : request.error;
        }

        private static float GetRetryDelay(UnityWebRequest request)
        {
            string value = request.GetResponseHeader("Retry-After");
            if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float seconds))
                return Mathf.Clamp(seconds, 1f, 60f);
            return 1f;
        }

        private static string GetApiError(string response)
        {
            if (string.IsNullOrEmpty(response))
                return string.Empty;
            try
            {
                NpcStreamEnvelope envelope = JsonUtility.FromJson<NpcStreamEnvelope>(response);
                return envelope != null && envelope.error != null ? envelope.error.message : string.Empty;
            }
            catch
            {
                return response.Length > 500 ? response.Substring(0, 500) : response;
            }
        }

        [Serializable]
        private sealed class NpcSpeechRequest
        {
            public string model;
            public string input;
            public string voice;
            public string response_format;
        }

        private sealed class NpcSseDownloadHandler : DownloadHandlerScript
        {
            private readonly NpcSseParser parser = new NpcSseParser();
            private readonly List<byte> errorBytes = new List<byte>();
            public readonly ConcurrentQueue<NpcServerSentEvent> Events = new ConcurrentQueue<NpcServerSentEvent>();
            public string ErrorBody { get { return Encoding.UTF8.GetString(errorBytes.ToArray()); } }
            public bool HasParsedEvents { get; private set; }

            public NpcSseDownloadHandler() : base(new byte[8192])
            {
                parser.EventReceived += serverEvent =>
                {
                    HasParsedEvents = true;
                    Events.Enqueue(serverEvent);
                };
            }

            protected override bool ReceiveData(byte[] data, int dataLength)
            {
                if (data != null && dataLength > 0)
                {
                    parser.Feed(data, dataLength);
                    int remaining = 32768 - errorBytes.Count;
                    for (int i = 0; i < dataLength && i < remaining; i++)
                        errorBytes.Add(data[i]);
                }
                return true;
            }

            protected override void CompleteContent()
            {
                parser.Complete();
            }

            public void Finish()
            {
                parser.Complete();
            }
        }
    }
}
